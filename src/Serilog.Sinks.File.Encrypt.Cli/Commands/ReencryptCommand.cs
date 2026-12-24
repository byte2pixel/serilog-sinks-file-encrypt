using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.Cli.Infrastructure;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Serilog.Sinks.File.Encrypt.Cli.Commands;

/// <summary>
/// Command that rewrites encrypted log files under a new public key, session by session, so logs
/// written under an RSA key can be moved to an ML-KEM or hybrid key. The source file is never
/// changed; the result is written beside it.
/// </summary>
/// <param name="writer">The verbosity-aware console writer.</param>
/// <param name="fileSystem">The file system.</param>
/// <param name="inputResolver">Resolves the input path or glob pattern to files.</param>
/// <param name="outputResolver">Resolves where each re-encrypted file is written.</param>
/// <param name="passphraseResolver">Resolves the passphrase of encrypted private keys.</param>
/// <param name="algorithmSupport">Tells which key algorithms this platform can use.</param>
[SuppressMessage("ReSharper", "ClassNeverInstantiated.Global")]
public sealed class ReencryptCommand(
    IConsoleWriter writer,
    IFileSystem fileSystem,
    IInputResolver inputResolver,
    IOutputResolver outputResolver,
    IPassphraseResolver passphraseResolver,
    IAlgorithmSupport algorithmSupport
) : AsyncCommand<ReencryptCommand.Settings>
{
    /// <summary>
    /// The name part inserted before the extension of each re-encrypted file.
    /// </summary>
    internal const string OutputSuffix = "reencrypted";

    /// <summary>
    /// The settings for the ReencryptCommand.
    /// </summary>
    public sealed class Settings : PrivateKeySettings
    {
        /// <summary>
        /// The encrypted log file, or a glob pattern selecting several.
        /// </summary>
        [CommandArgument(0, "<PATH>")]
        [Description(
            @"Path to an encrypted log file; for a directory append <PATH>\*.log or <PATH>\*.txt (not recursive)"
        )]
        public string InputPath { get; init; } = string.Empty;

        /// <summary>
        /// The new public key file: hybrid ML-KEM-768 + P-256, ML-KEM or RSA, in the formats
        /// <c>generate</c> writes. Its algorithm decides the format of every new session.
        /// </summary>
        [CommandOption("--to <PUBLIC_KEY>")]
        [Description(
            "The new public key file (hybrid, ML-KEM or RSA) every session is re-encrypted under"
        )]
        public string? ToKeyFile { get; init; }

        /// <summary>
        /// The key id written to every new session header.
        /// </summary>
        [CommandOption("--to-id <ID>")]
        [Description("The key id written to every new session (default: \"\")")]
        public string ToKeyId { get; init; } = string.Empty;

        /// <summary>
        /// The output directory or file path. Without it, each file is written beside its input with
        /// <c>.reencrypted</c> inserted before the extension.
        /// </summary>
        [CommandOption("-o|--output <OUTPUT>")]
        [Description(
            "Output directory or file path (default: adds .reencrypted to the original file name); never the input itself"
        )]
        public string? OutputPath { get; init; }

        /// <summary>
        /// Overwrite existing output files. Without it an existing output is refused.
        /// </summary>
        [CommandOption("-f|--force")]
        [Description("Overwrite existing output files (default: refuse existing outputs)")]
        [DefaultValue(false)]
        public bool Force { get; init; }

        /// <summary>
        /// Write damaged sessions unsealed instead of refusing the file.
        /// </summary>
        [CommandOption("--allow-damaged")]
        [Description(
            "Write sessions with a seal count mismatch, an invalid seal or undecryptable frames unsealed, and drop undecryptable sessions, instead of refusing the file (exit code 6)"
        )]
        [DefaultValue(false)]
        public bool AllowDamaged { get; init; }

        /// <summary>
        /// Emit a machine-readable JSON report on standard output; human text goes to standard error.
        /// </summary>
        [CommandOption("--json")]
        [Description(
            "Write a machine-readable JSON report to stdout (schemaVersion 1); human output goes to stderr"
        )]
        [DefaultValue(false)]
        public bool Json { get; init; }
    }

    /// <inheritdoc />
    public override ValidationResult Validate(CommandContext context, Settings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.InputPath))
        {
            return ValidationResult.Error("✗ Error: Input path is required.");
        }

        if (string.IsNullOrWhiteSpace(settings.ToKeyFile))
        {
            return ValidationResult.Error(
                "✗ Error: --to is required: the new public key every session is re-encrypted under."
            );
        }

        if (!fileSystem.File.Exists(settings.ToKeyFile))
        {
            return ValidationResult.Error(
                $"✗ Error: Public key file '{settings.ToKeyFile}' does not exist."
            );
        }

        return settings.ValidateKeyFiles(fileSystem)
            ?? FileCommandRules.ValidateInputPath(fileSystem, settings.InputPath)
            ?? ValidationResult.Success();
    }

    /// <summary>
    /// Re-encrypts each matched file under the new key and reports every session.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The reencrypt settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The process exit code.</returns>
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        writer.Verbosity = settings.Verbosity;
        if (settings.Json)
        {
            writer.UseErrorChannel();
        }

        try
        {
            (EncryptionKey? target, int targetExitCode) = await LoadTargetKeyAsync(
                settings,
                cancellationToken
            );
            if (target is null)
            {
                return targetExitCode;
            }

            LoadedPrivateKeys? keys = await PrivateKeyLoader.ReadAsync(
                settings,
                fileSystem,
                passphraseResolver,
                writer,
                cancellationToken
            );
            if (keys is null)
            {
                return ExitCodes.UsageError;
            }

            IReadOnlyList<string> files = ResolveInputFiles(settings.InputPath);
            if (files.Count == 0)
            {
                writer.Warning(
                    $"[yellow]⚠ No files found matching the specified path or pattern.[/]"
                );
                return ExitCodes.NoFilesMatched;
            }

            writer.Info($"[blue]Found {files.Count} file(s) to re-encrypt[/]");

            LocalKeyProvider? keyProvider;
            try
            {
                keyProvider = PrivateKeyLoader.CreateProvider(keys, writer, out int keyExitCode);
                if (keyProvider is null)
                {
                    return keyExitCode;
                }
            }
            catch (CryptographicException ex)
            {
                // A malformed key or a wrong passphrase. Caught here, not in the shared loader:
                // decrypt reports it from its own outer catch.
                writer.Error($"[red]✗ {ex.Message}[/]");
                writer.Warning(
                    $"[yellow]Check that each --key file is a private key and that the passphrase is right.[/]"
                );
                return ExitCodes.RuntimeFailure;
            }

            using LocalKeyProvider ownedKeyProvider = keyProvider;
            PlatformCheckingKemKeyProvider kemKeyProvider = new(keyProvider, algorithmSupport);
            DecryptionOptions options = new()
            {
                KeyProvider = keyProvider,
                KemKeyProvider = kemKeyProvider,
                ErrorHandlingMode = ErrorHandlingMode.Skip,
            };

            writer.BlankLine();
            List<ReencryptFileReport> reports = [];
            foreach (string inputFile in files)
            {
                kemKeyProvider.TakeUnsupported();
                ReencryptFileReport report = await ReencryptFileAsync(
                    settings,
                    inputFile,
                    target,
                    options,
                    cancellationToken
                );
                FileCommandRules.ReportUnsupportedSessions(writer, inputFile, kemKeyProvider, null);
                reports.Add(report);
            }

            ReencryptSummary summary = BuildSummary(reports);
            int exitCode = DetermineExitCode(summary);

            writer.BlankLine();
            ReportSummary(summary);

            if (settings.Json)
            {
                ReencryptRunReport runReport = new(
                    ReencryptRunReport.CurrentSchemaVersion,
                    KeyAlgorithmNames.ToName(target.Algorithm),
                    settings.ToKeyId,
                    reports,
                    summary,
                    exitCode
                );
                writer.Raw(
                    JsonSerializer.Serialize(
                        runReport,
                        ReencryptReportJsonContext.Default.ReencryptRunReport
                    ) + Environment.NewLine
                );
            }

            return exitCode;
        }
        catch (IOException ex)
        {
            writer.Error($"[red]✗ Error reading or writing files: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
        catch (UnauthorizedAccessException ex)
        {
            writer.Error($"[red]✗ Access denied: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
    }

    /// <summary>
    /// Reads the new public key and checks that this platform can write its format and that the
    /// new key id fits it.
    /// </summary>
    /// <returns>The key, or <c>null</c> with the exit code after writing why it is unusable.</returns>
    private async Task<(EncryptionKey? Key, int ExitCode)> LoadTargetKeyAsync(
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        string keyText = await fileSystem.File.ReadAllTextAsync(
            settings.ToKeyFile!,
            cancellationToken
        );
        writer.Info($"[blue]Re-encrypting under public key:[/] {settings.ToKeyFile!}");

        // EncryptionKey reads the public half of an unencrypted private key, which would hide that
        // the wrong file was named.
        if (PrivateKeyText.IsPrivate(keyText))
        {
            string algorithm = PrivateKeyText.AlgorithmName(keyText) is { } name
                ? $" ({name})"
                : string.Empty;
            writer.Error(
                $"[red]✗ '{settings.ToKeyFile!}' is a private key{algorithm}, not a public key.[/]"
            );
            writer.Warning(
                $"[yellow]--to takes the new public key file, such as public_key.pem.[/]"
            );
            return (null, ExitCodes.UsageError);
        }

        EncryptionKey key;
        try
        {
            key = EncryptionKey.FromPem(keyText);
        }
        catch (PlatformNotSupportedException ex)
        {
            writer.Error($"[red]✗ {ex.Message}[/]");
            writer.Warning($"[yellow]{KeyAlgorithmNames.PlatformRequirement}[/]");
            return (null, ExitCodes.RuntimeFailure);
        }
        catch (Exception ex)
            when (ex is CryptographicException or NotSupportedException or ArgumentException)
        {
            writer.Error(
                $"[red]✗ '{settings.ToKeyFile!}' is not a usable public key: {ex.Message}[/]"
            );
            return (null, ExitCodes.UsageError);
        }

        if (!algorithmSupport.IsSupported(key.Algorithm))
        {
            writer.Error(
                $"[red]✗ This platform cannot write {KeyAlgorithmNames.ToName(key.Algorithm)} sessions.[/]"
            );
            writer.Warning($"[yellow]{KeyAlgorithmNames.PlatformRequirement}[/]");
            return (null, ExitCodes.RuntimeFailure);
        }

        if (Encoding.UTF8.GetByteCount(settings.ToKeyId) > key.MaxKeyIdLength)
        {
            writer.Error(
                $"[red]✗ --to-id is longer than the {key.MaxKeyIdLength} UTF-8 bytes a {KeyAlgorithmNames.ToName(key.Algorithm)} session header holds.[/]"
            );
            return (null, ExitCodes.UsageError);
        }

        return (key, ExitCodes.Success);
    }

    /// <summary>
    /// Resolves the input to files. A glob pattern leaves out earlier re-encrypted outputs, as
    /// decrypt leaves out its own, so a second run over <c>*.log</c> does not re-encrypt them again.
    /// </summary>
    private List<string> ResolveInputFiles(string inputPath)
    {
        IReadOnlyList<string> files = inputResolver.ResolveFiles(inputPath);
        if (!FileCommandRules.IsGlob(inputPath))
        {
            return [.. files];
        }

        return
        [
            .. files.Where(file =>
                !FileCommandRules.IsOutputName(fileSystem.Path.GetFileName(file), OutputSuffix)
            ),
        ];
    }

    private async Task<ReencryptFileReport> ReencryptFileAsync(
        Settings settings,
        string inputFile,
        EncryptionKey target,
        DecryptionOptions options,
        CancellationToken cancellationToken
    )
    {
        string outputFile;
        try
        {
            outputFile = outputResolver.ResolveOutputPath(
                inputFile,
                settings.InputPath,
                settings.OutputPath,
                OutputSuffix
            );
        }
        catch (InvalidOperationException ex)
        {
            writer.Error($"[red]✗ Refused:[/] {inputFile} - {ex.Message}");
            return EmptyReport(inputFile, ReencryptOutcome.Refused, ex.Message);
        }

        if (
            string.Equals(
                fileSystem.Path.GetFullPath(outputFile),
                fileSystem.Path.GetFullPath(inputFile),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            const string InPlace =
                "The output would replace the input; reencrypt never rewrites a log in place.";
            writer.Error($"[red]✗ Refused:[/] {inputFile} - {InPlace}");
            return EmptyReport(inputFile, ReencryptOutcome.Refused, InPlace);
        }

        if (
            FileCommandRules.RefuseExistingOutput(
                fileSystem,
                writer,
                outputFile,
                settings.Force,
                null
            ) is
            { } refusal
        )
        {
            return EmptyReport(inputFile, ReencryptOutcome.Refused, refusal);
        }

        FileCommandRules.EnsureOutputDirectory(fileSystem, outputFile);

        // Sessions are written to a temporary file beside the output and moved into place only when
        // the whole file passes, so a refused or failed file never leaves a partial output.
        string tempFile = $"{outputFile}.{fileSystem.Path.GetRandomFileName()}.tmp";
        writer.Info($"[cyan]⧗ Re-encrypting:[/] {inputFile}");
        try
        {
            DecryptionResult result;
            using ReencryptingSink sink = new(
                fileSystem,
                tempFile,
                target,
                settings.ToKeyId,
                settings.AllowDamaged
            );
            await using (FileSystemStream input = fileSystem.File.OpenRead(inputFile))
            using (LogReader reader = new(input, options))
            {
                result = await reader.DecryptToSinkAsync(sink, cancellationToken);
            }

            sink.Dispose();
            return Conclude(settings, inputFile, outputFile, tempFile, result, sink);
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or CryptographicException
                        or InvalidOperationException
            )
        {
            writer.Error($"[red]✗ Failed:[/] {inputFile} - {ex.Message}");
            return EmptyReport(inputFile, ReencryptOutcome.Failed, ex.Message);
        }
        finally
        {
            if (fileSystem.File.Exists(tempFile))
            {
                fileSystem.File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Decides the file's outcome from what the reader found, moves the output into place when it
    /// passes, and reports the sessions.
    /// </summary>
    private ReencryptFileReport Conclude(
        Settings settings,
        string inputFile,
        string outputFile,
        string tempFile,
        DecryptionResult result,
        ReencryptingSink sink
    )
    {
        List<ReencryptSessionReport> sessions =
        [
            .. sink.Sessions.Select(s => new ReencryptSessionReport(
                s.Session.Index,
                s.Session.FormatVersion,
                s.Session.KeyId,
                KeyAlgorithmNames.ToName(s.Session.KeyAlgorithm),
                s.Session.SealStatus.ToString(),
                s.Session.DeclaredFrameCount,
                s.Session.DecryptedMessages,
                s.Session.FailedMessages,
                s.Damaged,
                s.Action,
                s.FailedAt
            )),
        ];
        List<FailedHeaderReport> failedHeaders =
        [
            .. sink.FailedHeaders.Select(h => new FailedHeaderReport(h.Position, h.Reason)),
        ];

        // A resync means the reader skipped bytes it could not decrypt, even where no header or
        // session failed (for example data before the first session).
        bool damaged =
            sessions.Exists(s => s.Damaged) || failedHeaders.Count > 0 || result.ResyncAttempts > 0;

        ReencryptOutcome outcome;
        string? output = null;
        string? error = null;
        // The order matters: a file whose every header failed is a wrong key, not damage, while a
        // session that opened and then failed on its first frame is damage, though it wrote nothing.
        if (result.NothingDecrypted)
        {
            outcome = ReencryptOutcome.NothingDecrypted;
            error =
                "No session could be decrypted (wrong key, wrong --id, or not an encrypted log).";
            writer.Warning($"[yellow]⚠ Nothing re-encrypted:[/] {inputFile} — {error}");
        }
        else if (damaged && !settings.AllowDamaged)
        {
            outcome = ReencryptOutcome.Damaged;
            error =
                "The file holds damaged sessions or undecryptable bytes; nothing was written. Use --allow-damaged to write them unsealed.";
            writer.Error($"[red]✗ Refused:[/] {inputFile} — {error}");
        }
        else if (!sink.WroteAnySession)
        {
            outcome = ReencryptOutcome.NothingDecrypted;
            error = "No message could be decrypted, so there was nothing to write.";
            writer.Warning($"[yellow]⚠ Nothing re-encrypted:[/] {inputFile} — {error}");
        }
        else
        {
            fileSystem.File.Move(tempFile, outputFile, overwrite: settings.Force);
            outcome = ReencryptOutcome.Success;
            output = outputFile;
            writer.Info($"[green]✓ Re-encrypted:[/] {inputFile}");
        }

        ReencryptFileReport report = new(
            inputFile,
            output,
            outcome,
            sessions,
            failedHeaders,
            result.ResyncAttempts,
            error
        );
        ReportFile(report);
        if (output is not null)
        {
            writer.Info($"  [dim]→ {output}[/]");
        }

        return report;
    }

    private void ReportFile(ReencryptFileReport report)
    {
        if (report.Sessions.Count > 0)
        {
            Table table = new Table()
                .Border(TableBorder.Rounded)
                .AddColumn("Session")
                .AddColumn("Version")
                .AddColumn("KeyId")
                .AddColumn("Algorithm")
                .AddColumn("Messages")
                .AddColumn("Failed")
                .AddColumn("Source seal")
                .AddColumn("Written as");

            foreach (ReencryptSessionReport session in report.Sessions)
            {
                table.AddRow(
                    session.Index.ToString(),
                    $"v{session.FormatVersion}",
                    Markup.Escape(session.KeyId),
                    session.KeyAlgorithm,
                    session.Messages.ToString(),
                    session.FailedMessages.ToString(),
                    FormatSourceSeal(session),
                    FormatAction(session.Action, report.Output is not null)
                );
            }

            writer.Info(table);
        }

        foreach (
            ReencryptSessionReport session in report.Sessions.Where(s =>
                s.FailedAtPosition is not null
            )
        )
        {
            writer.Warning(
                $"  [yellow]⚠ Session {session.Index} could not be decrypted from byte {session.FailedAtPosition} on.[/]"
            );
        }

        foreach (FailedHeaderReport header in report.FailedHeaders)
        {
            writer.Warning(
                $"  [yellow]⚠ Session header at byte {header.Position} could not be decrypted and is not in the output:[/] {header.Reason}"
            );
        }

        if (report.ResyncAttempts > 0)
        {
            writer.Warning(
                $"  [yellow]⚠ The reader skipped undecryptable bytes {report.ResyncAttempts} time(s).[/]"
            );
        }
    }

    private static string FormatSourceSeal(ReencryptSessionReport session) =>
        session.SourceSealStatus switch
        {
            nameof(SealStatus.Sealed) => "[green]Sealed[/]",
            nameof(SealStatus.NotApplicable) => "[dim]v1 (n/a)[/]",
            nameof(SealStatus.Unsealed) when session.FailedMessages > 0 =>
                "[red]Unsealed, frame failed[/]",
            nameof(SealStatus.Unsealed) => "[yellow]Unsealed[/]",
            nameof(SealStatus.SealCountMismatch) =>
                $"[red]Count mismatch (declared {session.DeclaredFrameCount})[/]",
            nameof(SealStatus.SealInvalid) => "[red]Invalid[/]",
            _ => Markup.Escape(session.SourceSealStatus),
        };

    /// <summary>
    /// In a file that was not written, an intact session shows what an --allow-damaged run would
    /// write for it, marked as not written so the table never contradicts the refusal.
    /// </summary>
    private static string FormatAction(SessionAction action, bool fileWritten) =>
        action switch
        {
            SessionAction.Sealed when !fileWritten => "[dim]sealed, not written[/]",
            SessionAction.Unsealed when !fileWritten => "[dim]unsealed, not written[/]",
            SessionAction.Sealed => "[green]sealed[/]",
            SessionAction.Unsealed => "[yellow]unsealed[/]",
            SessionAction.Empty => "[dim]empty, skipped[/]",
            SessionAction.Refused => "[red]refused[/]",
            _ => action.ToString(),
        };

    private void ReportSummary(ReencryptSummary summary)
    {
        Table table = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold]Summary[/]")
            .AddColumn("Files")
            .AddColumn("Re-encrypted")
            .AddColumn("Failed")
            .AddColumn("Refused")
            .AddColumn("Damaged")
            .AddColumn("Nothing decrypted")
            .AddColumn("Sealed sessions")
            .AddColumn("Unsealed sessions");

        table.AddRow(
            summary.Files.ToString(),
            $"[green]{summary.Succeeded}[/]",
            summary.Failed > 0 ? $"[red]{summary.Failed}[/]" : "0",
            summary.Refused > 0 ? $"[yellow]{summary.Refused}[/]" : "0",
            summary.Damaged > 0 ? $"[red]{summary.Damaged}[/]" : "0",
            summary.NothingDecrypted > 0 ? $"[yellow]{summary.NothingDecrypted}[/]" : "0",
            summary.SealedSessions.ToString(),
            summary.UnsealedSessions.ToString()
        );

        writer.Info(table);
    }

    private static ReencryptFileReport EmptyReport(
        string inputFile,
        ReencryptOutcome outcome,
        string error
    ) => new(inputFile, null, outcome, [], [], 0, error);

    private static ReencryptSummary BuildSummary(List<ReencryptFileReport> reports)
    {
        List<ReencryptSessionReport> written =
        [
            .. reports
                .Where(r => r.Outcome == ReencryptOutcome.Success)
                .SelectMany(r => r.Sessions),
        ];
        return new ReencryptSummary(
            reports.Count,
            reports.Count(r => r.Outcome == ReencryptOutcome.Success),
            reports.Count(r => r.Outcome == ReencryptOutcome.Failed),
            reports.Count(r => r.Outcome == ReencryptOutcome.Refused),
            reports.Count(r => r.Outcome == ReencryptOutcome.Damaged),
            reports.Count(r => r.Outcome == ReencryptOutcome.NothingDecrypted),
            written.Count(s => s.Action == SessionAction.Sealed),
            written.Count(s => s.Action == SessionAction.Unsealed)
        );
    }

    private static int DetermineExitCode(ReencryptSummary summary)
    {
        if (summary.Failed > 0)
        {
            return ExitCodes.RuntimeFailure;
        }
        if (summary.Refused > 0)
        {
            return ExitCodes.UsageError;
        }
        if (summary.Damaged > 0)
        {
            return ExitCodes.Damaged;
        }
        if (summary.NothingDecrypted > 0)
        {
            return ExitCodes.NothingDecrypted;
        }
        return ExitCodes.Success;
    }
}
