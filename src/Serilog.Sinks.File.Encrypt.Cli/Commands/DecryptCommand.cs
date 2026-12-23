using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.Cli.Infrastructure;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Serilog.Sinks.File.Encrypt.Cli.Commands;

/// <summary>
/// Command to decrypt encrypted log files with one or more RSA, ML-KEM or hybrid private keys.
/// </summary>
/// <param name="writer">The verbosity-aware console writer</param>
/// <param name="fileSystem">The file system</param>
/// <param name="inputResolver">The service that resolves file paths from input (supports files, directories, and glob patterns)</param>
/// <param name="outputResolver">The service that resolves the output path where the decrypted file will be saved.</param>
/// <param name="passphraseResolver">Resolves the private-key passphrase when the key file is encrypted.</param>
/// <param name="reporter">Renders the per-file/session report tables and the --json payload.</param>
/// <param name="algorithmSupport">Tells which key algorithms this platform can use.</param>
[SuppressMessage("ReSharper", "ClassNeverInstantiated.Global")]
public sealed class DecryptCommand(
    IConsoleWriter writer,
    IFileSystem fileSystem,
    IInputResolver inputResolver,
    IOutputResolver outputResolver,
    IPassphraseResolver passphraseResolver,
    IDecryptReporter reporter,
    IAlgorithmSupport algorithmSupport
) : AsyncCommand<DecryptCommand.Settings>
{
    /// <summary>
    /// The settings for the DecryptCommand
    /// </summary>
    public sealed class Settings : GlobalCommandSettings
    {
        /// <summary>
        /// The path to an encrypted log file or directory containing encrypted log files.
        /// </summary>
        [CommandArgument(0, "<PATH>")]
        [Description(
            @"Path to encrypted log file, for a directory append <PATH>\*.log or <PATH>\*.txt (Not recursive)"
        )]
        public string InputPath { get; init; } = string.Empty;

        /// <summary>
        /// The default private key file name looked for when --key is not given.
        /// </summary>
        internal const string DefaultKeyFile = "private_key.pem";

        /// <summary>
        /// The private key files: RSA in XML or PEM format, ML-KEM or hybrid ML-KEM-768 + P-256
        /// in PEM format. The key type is read from each file. Passphrase-encrypted PKCS#8 PEM
        /// keys are supported; one passphrase, resolved from
        /// --passphrase-file/--passphrase-env/SERILOG_ENCRYPT_PASSPHRASE or an interactive
        /// prompt, serves every encrypted key. Empty means <see cref="DefaultKeyFile"/>.
        /// </summary>
        [CommandOption("-k|--key <KEY>")]
        [Description(
            "A private key file: RSA (XML or PEM), ML-KEM or hybrid (PEM); encrypted PKCS#8 PEM supported. Repeat for several keys; the key type is read from the file (default: private_key.pem)"
        )]
        public string[] KeyFiles { get; init; } = [];

        /// <summary>
        /// Name of an environment variable holding the private-key passphrase.
        /// </summary>
        [CommandOption("--passphrase-env <NAME>")]
        [Description("Read the private-key passphrase from the named environment variable")]
        public string? PassphraseEnv { get; init; }

        /// <summary>
        /// Path of a file whose first line is the private-key passphrase.
        /// </summary>
        [CommandOption("--passphrase-file <PATH>")]
        [Description("Read the private-key passphrase from the first line of the given file")]
        public string? PassphraseFile { get; init; }

        /// <summary>
        /// The key ids, matching exactly the ids used during encryption. Give none for the
        /// default id "" (empty string), one to apply to every key, or one per key in the order
        /// of the keys.
        /// </summary>
        [CommandOption("--id <ID>")]
        [Description(
            "The key id used during encryption. One --id applies to every key; repeat it to pair one id with each --key in order (default: \"\")"
        )]
        public string[] KeyIds { get; init; } = [];

        /// <summary>
        /// The key files to load: <see cref="KeyFiles"/>, or <see cref="DefaultKeyFile"/> when none was given.
        /// </summary>
        internal IReadOnlyList<string> EffectiveKeyFiles =>
            KeyFiles is { Length: > 0 } ? KeyFiles : [DefaultKeyFile];

        /// <summary>
        /// Pairs each key file with its key id: no --id gives every key the empty id, one --id
        /// applies to every key, otherwise the ids pair with the keys in order. Validation has
        /// already refused any other count.
        /// </summary>
        internal IReadOnlyList<(string KeyFile, string KeyId)> KeyAssignments()
        {
            string[] ids = KeyIds ?? [];
            return
            [
                .. EffectiveKeyFiles.Select(
                    (file, i) =>
                        (
                            file,
                            ids.Length switch
                            {
                                0 => string.Empty,
                                1 => ids[0],
                                _ => ids[i],
                            }
                        )
                ),
            ];
        }

        /// <summary>
        /// The output directory or file path. If not specified, files are decrypted in place with .decrypted extension.
        /// </summary>
        [CommandOption("-o|--output <OUTPUT>")]
        [Description(
            "Output directory or file path (default: adds .decrypted to original filename)"
        )]
        public string? OutputPath { get; init; }

        /// <summary>
        /// Overwrite existing output files. Without this flag, a file whose output already
        /// exists is refused (and the run exits with the usage-error code).
        /// </summary>
        [CommandOption("-f|--force")]
        [Description("Overwrite existing output files (default: refuse existing outputs)")]
        [DefaultValue(false)]
        public bool Force { get; init; }

        /// <summary>
        /// Fail immediately on first decryption error instead of continuing with remaining files.
        /// </summary>
        [CommandOption("-s|--strict")]
        [Description(
            "Fail immediately on first decryption error (default: false, continues processing)"
        )]
        [DefaultValue(false)]
        public bool Strict { get; init; }

        /// <summary>
        /// Treat any session that is not cryptographically verified as sealed as an error.
        /// On its own, an unsealed (crashed or truncated) or v1-format session makes the
        /// run exit with code 5 after reporting normally; combined with --strict it fails
        /// the file immediately.
        /// </summary>
        [CommandOption("--require-sealed")]
        [Description(
            "Treat sessions without a verified end-of-log seal (crashed, truncated, or v1-format) as errors: exit code 5, or an immediate failure with --strict."
        )]
        [DefaultValue(false)]
        public bool RequireSealed { get; init; }

        /// <summary>
        /// Emit a machine-readable JSON report on standard output; all human-facing text is
        /// redirected to standard error.
        /// </summary>
        [CommandOption("--json")]
        [Description(
            "Write a machine-readable JSON report to stdout (schemaVersion 1); human output goes to stderr"
        )]
        [DefaultValue(false)]
        public bool Json { get; init; }

        /// <summary>
        /// Path to write detailed audit information. If not specified, a temporary file will be used.
        /// </summary>
        [CommandOption("--audit-log <PATH>")]
        [Description(
            "Write detailed audit information to a separate log file. Rolls on 10 MB with up to 7 retained files."
        )]
        public string? AuditLogPath { get; init; }
    }

    private bool IsFile { get; set; }
    private bool IsGlobPattern { get; set; }
    private bool IsValidInput => IsFile || IsGlobPattern;

    private ILogger? _logger;

    /// <inheritdoc />
    public override ValidationResult Validate(CommandContext context, Settings settings)
    {
        // Validate inputs
        if (string.IsNullOrWhiteSpace(settings.InputPath))
        {
            return ValidationResult.Error("✗ Error: Input path is required.");
        }

        int keyCount = settings.EffectiveKeyFiles.Count;
        int idCount = settings.KeyIds?.Length ?? 0;
        if (idCount > 1 && idCount != keyCount)
        {
            return ValidationResult.Error(
                $"✗ Error: {keyCount} key file(s) and {idCount} --id value(s) given. Give one --id for every key, or one --id per --key in the same order."
            );
        }

        foreach (string keyFile in settings.EffectiveKeyFiles)
        {
            if (fileSystem.File.Exists(keyFile))
            {
                continue;
            }

            // 6.0.0 changed the default from private_key.xml to private_key.pem — point
            // users with an old key at the fix instead of a bare not-found error.
            string hint =
                keyFile == Settings.DefaultKeyFile && fileSystem.File.Exists("private_key.xml")
                    ? " Found 'private_key.xml' — pass -k private_key.xml to use it."
                    : string.Empty;
            return ValidationResult.Error($"✗ Error: Key file '{keyFile}' does not exist.{hint}");
        }

        if (fileSystem.Directory.Exists(settings.InputPath))
        {
            return ValidationResult.Error(
                "✗ Error: Input path cannot be a directory. Please specify a file or add a pattern (<PATH>\\*.log) to select files within the directory."
            );
        }

        // Check if settings.InputPath is a valid file or directory with pattern
        IsFile = fileSystem.File.Exists(settings.InputPath);
        IsGlobPattern = settings.InputPath.Contains('*') || settings.InputPath.Contains('?');
        if (!IsValidInput)
        {
            return ValidationResult.Error(
                $"✗ Error: Input path '{settings.InputPath}' is not a valid file or directory with pattern."
            );
        }

        return ValidationResult.Success();
    }

    /// <summary>
    /// Decrypts the specified encrypted log file(s) using the provided RSA private key and writes the decrypted content to output file(s).
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The decrypt settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns></returns>
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        writer.Verbosity = settings.Verbosity;
        if (settings.Json)
        {
            // Keep stdout clean for the JSON payload; humans read stderr.
            writer.UseErrorChannel();
        }

        try
        {
            List<KeyValuePair<string, string>> keys = [];
            foreach ((string keyFile, string keyId) in settings.KeyAssignments())
            {
                writer.Info($"[blue]Reading private key from:[/] {keyFile}");
                keys.Add(
                    new(keyId, await fileSystem.File.ReadAllTextAsync(keyFile, cancellationToken))
                );
            }

            string? passphrase = null;
            if (keys.Exists(key => CryptographicUtils.IsEncryptedPem(key.Value)))
            {
                try
                {
                    passphrase = passphraseResolver.Resolve(
                        settings.PassphraseFile,
                        settings.PassphraseEnv,
                        confirm: false
                    );
                }
                catch (PassphraseResolutionException ex)
                {
                    writer.Error($"[red]✗ {ex.Message}[/]");
                    return ExitCodes.UsageError;
                }

                if (passphrase is null)
                {
                    writer.Error(
                        $"[red]✗ The private key is passphrase-encrypted but no passphrase source is available in a non-interactive session.[/]"
                    );
                    writer.Warning(
                        $"[yellow]Provide --passphrase-env or --passphrase-file, or set {IPassphraseResolver.DefaultEnvironmentVariable}.[/]"
                    );
                    return ExitCodes.UsageError;
                }
            }

            IReadOnlyList<string> filesToDecrypt = inputResolver.ResolveFiles(settings.InputPath);

            if (filesToDecrypt.Count == 0)
            {
                writer.Warning(
                    $"[yellow]⚠ No files found matching the specified path or pattern.[/]"
                );
                return ExitCodes.NoFilesMatched;
            }

            writer.Info($"[blue]Found {filesToDecrypt.Count} file(s) to decrypt[/]");

            // Configure streaming options based on user settings
            ErrorHandlingMode errorMode = settings.Strict
                ? ErrorHandlingMode.ThrowException
                : ErrorHandlingMode.Skip;

            string auditLog = settings.AuditLogPath
                ?? Path.Join(Path.GetTempPath(), Path.GetRandomFileName() + ".log");
            writer.Info($"[dim]Audit log:[/] {auditLog}");
            _logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.File(
                    auditLog,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                    fileSizeLimitBytes: 10 * 1024 * 1024, // 10 MB
                    shared: true,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: 7
                )
                .CreateLogger();

            LocalKeyProvider keyProvider;
            try
            {
                keyProvider = new LocalKeyProvider(keys, passphrase);
            }
            catch (PlatformNotSupportedException ex)
            {
                writer.Error($"[red]✗ {ex.Message}[/]");
                writer.Warning($"[yellow]{KeyAlgorithmNames.PlatformRequirement}[/]");
                return ExitCodes.RuntimeFailure;
            }
            catch (ArgumentException ex)
            {
                // Two keys of one kind under one id: the --id values given pair the keys wrongly.
                writer.Error($"[red]✗ {ex.Message}[/]");
                writer.Warning(
                    $"[yellow]Each key id holds at most one RSA key and one ML-KEM or hybrid key; check the --id values.[/]"
                );
                return ExitCodes.UsageError;
            }

            using LocalKeyProvider ownedKeyProvider = keyProvider;
            PlatformCheckingKemKeyProvider kemKeyProvider = new(keyProvider, algorithmSupport);

            DecryptionOptions decryptionOptions = new()
            {
                KeyProvider = keyProvider,
                KemKeyProvider = kemKeyProvider,
                ErrorHandlingMode = errorMode,
                RequireSealed = settings.RequireSealed,
            };

            writer.BlankLine();

            List<FileReport> fileReports = await ProcessFilesAsync(
                settings,
                filesToDecrypt,
                decryptionOptions,
                kemKeyProvider,
                cancellationToken
            );

            RunSummary summary = BuildSummary(fileReports);
            int exitCode = DetermineExitCode(settings, summary);

            // Summary
            writer.BlankLine();
            reporter.ReportSummary(summary);
            if (settings.RequireSealed && !summary.AllSessionsSealed)
            {
                writer.Warning(
                    $"[yellow]⚠ --require-sealed: at least one session is not cryptographically verified as sealed.[/]"
                );
            }

            if (settings.Json)
            {
                DecryptRunReport report = new(
                    DecryptRunReport.CurrentSchemaVersion,
                    fileReports,
                    summary,
                    exitCode
                );
                writer.Raw(reporter.ToJson(report) + Environment.NewLine);
            }

            await Log.CloseAndFlushAsync();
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
        catch (CryptographicException ex)
        {
            writer.Error($"[red]✗ Decryption failed: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
        catch (FormatException ex)
        {
            writer.Error($"[red]✗ Invalid key or file format: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
        catch (InvalidOperationException ex)
        {
            writer.Error($"[red]✗ Invalid file: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
    }

    /// <summary>
    /// Loops through and processes each file for decryption.
    /// </summary>
    /// <param name="settings">The command settings.</param>
    /// <param name="filesToDecrypt">The list of files to decrypt</param>
    /// <param name="decryptionOptions">The decryption options.</param>
    /// <param name="kemKeyProvider">The ML-KEM provider that keeps the sessions this platform refused.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns></returns>
    private async Task<List<FileReport>> ProcessFilesAsync(
        Settings settings,
        IReadOnlyList<string> filesToDecrypt,
        DecryptionOptions decryptionOptions,
        PlatformCheckingKemKeyProvider kemKeyProvider,
        CancellationToken cancellationToken
    )
    {
        List<FileReport> reports = [];
        foreach (string inputFile in filesToDecrypt)
        {
            string outputFile;
            try
            {
                outputFile = outputResolver.ResolveOutputPath(
                    inputFile,
                    settings.InputPath,
                    settings.OutputPath
                );
            }
            catch (InvalidOperationException ex)
            {
                // Path containment violation — refuse this file, keep processing the rest
                writer.Error($"[red]✗ Refused:[/] {inputFile} - {ex.Message}");
                _logger?.Error("Refused {InputFile}: {Reason}", inputFile, ex.Message);
                reports.Add(EmptyReport(inputFile, null, FileOutcome.Refused, ex.Message));
                continue;
            }

            if (fileSystem.File.Exists(outputFile))
            {
                if (!settings.Force)
                {
                    writer.Warning(
                        $"[yellow]⚠ Refused:[/] {outputFile} already exists (use --force to overwrite)"
                    );
                    _logger?.Warning(
                        "Refused to overwrite existing output {OutputFile} without --force.",
                        outputFile
                    );
                    reports.Add(
                        EmptyReport(
                            inputFile,
                            outputFile,
                            FileOutcome.Refused,
                            "Output file already exists (use --force to overwrite)."
                        )
                    );
                    continue;
                }

                writer.Info($"[dim]{outputFile} will be overwritten.[/]");
            }

            // A file that failed partway leaves its refused sessions recorded; drop them so they
            // are never reported under the next file's name.
            kemKeyProvider.TakeUnsupported();

            try
            {
                writer.Info($"[cyan]⧗ Decrypting:[/] {inputFile}");

                string? outputDir = fileSystem.Path.GetDirectoryName(outputFile);
                if (!string.IsNullOrEmpty(outputDir) && !fileSystem.Directory.Exists(outputDir))
                {
                    fileSystem.Directory.CreateDirectory(outputDir);
                }

                // Perform the decryption using streaming API
                DecryptionResult result;
                await using (FileSystemStream inputStream = fileSystem.File.OpenRead(inputFile))
                await using (FileSystemStream outputStream = fileSystem.File.Create(outputFile))
                {
                    result = await DecryptionUtils.DecryptLogFileAsync(
                        inputStream,
                        outputStream,
                        decryptionOptions,
                        _logger,
                        cancellationToken: cancellationToken
                    );
                }

                ReportUnsupportedSessions(inputFile, kemKeyProvider);

                if (result.NothingDecrypted)
                {
                    writer.Warning(
                        $"[yellow]⚠ Nothing decrypted:[/] {inputFile} — no sessions could be decrypted (wrong key, wrong --id, or not an encrypted log)"
                    );
                    _logger?.Warning(
                        "Nothing decrypted from {InputFile}: {FailedHeaders} failed header(s), {FailedMessages} failed message(s). Wrong key, wrong key id, or unrecognized file format.",
                        inputFile,
                        result.FailedHeaders,
                        result.FailedMessages
                    );
                    fileSystem.File.Delete(outputFile);
                    writer.Info($"  [dim]Removed empty output file {outputFile}[/]");
                    reports.Add(MapReport(inputFile, null, FileOutcome.NothingDecrypted, result));
                    continue;
                }

                if (result.FailedHeaders > 0 || result.FailedMessages > 0)
                {
                    writer.Warning(
                        $"[yellow]⚠ Decryption completed with {result.FailedHeaders} failed headers and {result.FailedMessages} failed messages.\nCheck audit log.[/]"
                    );
                }
                else
                {
                    writer.Info($"[green]✓ Decrypted:[/] {inputFile}");
                }

                writer.Verbose(
                    $"  [dim]sessions: {result.DecryptedSessions}, messages: {result.DecryptedMessages}, failed headers: {result.FailedHeaders}, failed messages: {result.FailedMessages}, resync attempts: {result.ResyncAttempts}[/]"
                );

                FileReport report = MapReport(inputFile, outputFile, FileOutcome.Success, result);
                reporter.ReportSessions(report);
                ReportSealStatus(result);

                writer.Info($"  [dim]→ {outputFile}[/]");
                reports.Add(report);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                writer.Error($"[red]✗ Failed:[/] {inputFile} - {ex.Message}");
                reports.Add(EmptyReport(inputFile, outputFile, FileOutcome.Failed, ex.Message));
            }
            catch (CryptographicException ex)
            {
                writer.Error($"[red]✗ Decryption failed:[/] {inputFile} - {ex.Message}");
                reports.Add(EmptyReport(inputFile, outputFile, FileOutcome.Failed, ex.Message));
            }
            catch (PlatformNotSupportedException ex)
            {
                // --strict stops at the first session this platform cannot read.
                writer.Error($"[red]✗ Decryption failed:[/] {inputFile} - {ex.Message}");
                reports.Add(EmptyReport(inputFile, outputFile, FileOutcome.Failed, ex.Message));
            }
        }

        return reports;
    }

    /// <summary>
    /// Names the ML-KEM sessions of <paramref name="inputFile"/> that this platform could not
    /// decrypt, which the reader itself only counts as failed headers.
    /// </summary>
    private void ReportUnsupportedSessions(
        string inputFile,
        PlatformCheckingKemKeyProvider kemKeyProvider
    )
    {
        foreach (
            IGrouping<
                (KeyAlgorithm Algorithm, string KeyId),
                (string KeyId, KeyAlgorithm Algorithm)
            > group in kemKeyProvider
                .TakeUnsupported()
                .GroupBy(session => (session.Algorithm, session.KeyId))
        )
        {
            string algorithm = KeyAlgorithmNames.ToName(group.Key.Algorithm);
            writer.Error(
                $"[red]✗ {group.Count()} session(s) use {algorithm} (key id '{group.Key.KeyId}'), which this platform cannot decrypt.[/] {KeyAlgorithmNames.PlatformRequirement}"
            );
            _logger?.Error(
                "{InputFile}: {Count} {Algorithm} session(s) under key id {KeyId} skipped: this platform has no ML-KEM support.",
                inputFile,
                group.Count(),
                algorithm,
                group.Key.KeyId
            );
        }
    }

    private static FileReport MapReport(
        string inputFile,
        string? outputFile,
        FileOutcome outcome,
        DecryptionResult result
    )
    {
        return new FileReport(
            inputFile,
            outputFile,
            outcome,
            result.DecryptedSessions,
            result.DecryptedMessages,
            result.FailedHeaders,
            result.FailedMessages,
            result.ResyncAttempts,
            result.AllSessionsSealed,
            result
                .Sessions.Select(s => new SessionReport(
                    s.Index,
                    s.FormatVersion,
                    s.KeyId,
                    KeyAlgorithmNames.ToName(s.KeyAlgorithm),
                    s.SealStatus.ToString(),
                    s.DeclaredFrameCount,
                    s.DecryptedMessages,
                    s.FailedMessages
                ))
                .ToList(),
            Error: null
        );
    }

    private static FileReport EmptyReport(
        string inputFile,
        string? outputFile,
        FileOutcome outcome,
        string error
    )
    {
        return new FileReport(
            inputFile,
            outputFile,
            outcome,
            DecryptedSessions: 0,
            DecryptedMessages: 0,
            FailedHeaders: 0,
            FailedMessages: 0,
            ResyncAttempts: 0,
            AllSessionsSealed: false,
            Sessions: [],
            Error: error
        );
    }

    private static RunSummary BuildSummary(List<FileReport> reports)
    {
        return new RunSummary(
            reports.Count,
            reports.Count(r => r.Outcome == FileOutcome.Success),
            reports.Count(r => r.Outcome == FileOutcome.Failed),
            reports.Count(r => r.Outcome == FileOutcome.Refused),
            reports.Count(r => r.Outcome == FileOutcome.NothingDecrypted),
            reports.Sum(r => r.DecryptedMessages),
            reports.Sum(r => r.ResyncAttempts),
            // Strict, matching the library's RequireSealed semantics: a v1 session
            // (NotApplicable) cannot be verified and therefore counts as not sealed.
            // A run with zero successful files verified nothing, so it is never "all sealed".
            reports.Any(r => r.Outcome == FileOutcome.Success)
                && reports
                    .Where(r => r.Outcome == FileOutcome.Success)
                    .All(r => r.Sessions.All(s => s.SealStatus == nameof(SealStatus.Sealed)))
        );
    }

    private static int DetermineExitCode(Settings settings, RunSummary summary)
    {
        if (summary.Failed > 0)
        {
            return ExitCodes.RuntimeFailure;
        }
        if (summary.Refused > 0)
        {
            return ExitCodes.UsageError;
        }
        if (summary.NothingDecrypted > 0)
        {
            return ExitCodes.NothingDecrypted;
        }
        if (settings.RequireSealed && !summary.AllSessionsSealed)
        {
            return ExitCodes.NotSealed;
        }
        return ExitCodes.Success;
    }

    /// <summary>
    /// Reports the end-of-log seal verification status of each decrypted session, so the operator
    /// can tell verified-complete logs apart from crashed, truncated, or tampered ones.
    /// </summary>
    /// <param name="result">The decryption result to report on.</param>
    private void ReportSealStatus(DecryptionResult result)
    {
        foreach (SessionResult session in result.Sessions)
        {
            switch (session.SealStatus)
            {
                case SealStatus.Sealed:
                    _logger?.Information(
                        "Session {Index}: sealed and complete ({Messages} message(s)).",
                        session.Index,
                        session.DecryptedMessages
                    );
                    break;
                case SealStatus.NotApplicable:
                    writer.Info(
                        $"  [dim]• Session {session.Index} (v1): legacy format, completeness cannot be verified[/]"
                    );
                    _logger?.Information(
                        "Session {Index}: v1 format, no seal support.",
                        session.Index
                    );
                    break;
                case SealStatus.Unsealed:
                    writer.Warning(
                        $"  [yellow]⚠ Session {session.Index}: UNSEALED — the log was truncated or the application did not close cleanly[/]"
                    );
                    _logger?.Warning(
                        "Session {Index}: unsealed (crash or truncation; {Messages} message(s) recovered).",
                        session.Index,
                        session.DecryptedMessages
                    );
                    break;
                case SealStatus.SealCountMismatch:
                    writer.Error(
                        $"  [red]✗ Session {session.Index}: seal count mismatch — seal declares {session.DeclaredFrameCount} frame(s), {session.DecryptedMessages} decrypted (tail truncated)[/]"
                    );
                    _logger?.Error(
                        "Session {Index}: seal declares {Declared} frame(s) but {Decrypted} were decrypted — tail truncated.",
                        session.Index,
                        session.DeclaredFrameCount,
                        session.DecryptedMessages
                    );
                    break;
                case SealStatus.SealInvalid:
                    writer.Error(
                        $"  [red]✗ Session {session.Index}: invalid seal — the end of the session was tampered with or corrupted[/]"
                    );
                    _logger?.Error(
                        "Session {Index}: seal record failed verification (tampering or corruption).",
                        session.Index
                    );
                    break;
                default:
                    break;
            }
        }

        if (
            result.Sessions.Count > 0
            && result.Sessions.All(s => s.SealStatus == SealStatus.Sealed)
        )
        {
            writer.Info(
                $"  [green]✓ All {result.Sessions.Count} session(s) sealed and complete[/]"
            );
        }
    }
}
