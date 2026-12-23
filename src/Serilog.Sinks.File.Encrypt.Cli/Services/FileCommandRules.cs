using System.IO.Abstractions;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// The input, output and platform rules every command that reads encrypted logs into new files
/// shares, so decrypt and reencrypt accept the same paths and refuse the same outputs.
/// </summary>
internal static class FileCommandRules
{
    /// <summary>
    /// Whether <paramref name="path"/> is a glob pattern rather than a file name.
    /// </summary>
    public static bool IsGlob(string path) => path.Contains('*') || path.Contains('?');

    /// <summary>
    /// Whether <paramref name="fileName"/> is a name the output resolver gives a command's output
    /// with <paramref name="suffix"/>, so a glob leaves it out. The suffix goes before the
    /// extension (<c>app.log</c> → <c>app.decrypted.log</c>), or ends the name when the input has
    /// no extension (<c>app</c> → <c>app.decrypted</c>).
    /// </summary>
    public static bool IsOutputName(string fileName, string suffix) =>
        fileName.Contains($".{suffix}.", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith($".{suffix}", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks that <paramref name="inputPath"/> names a file or a glob pattern; a directory is
    /// refused so a whole folder is never read by accident.
    /// </summary>
    /// <returns>The error, or <c>null</c> when the path is acceptable.</returns>
    public static ValidationResult? ValidateInputPath(IFileSystem fileSystem, string? inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return ValidationResult.Error("✗ Error: Input path is required.");
        }

        if (fileSystem.Directory.Exists(inputPath))
        {
            return ValidationResult.Error(
                "✗ Error: Input path cannot be a directory. Please specify a file or add a pattern (<PATH>\\*.log) to select files within the directory."
            );
        }

        if (!fileSystem.File.Exists(inputPath) && !IsGlob(inputPath))
        {
            return ValidationResult.Error(
                $"✗ Error: Input path '{inputPath}' is not a valid file or directory with pattern."
            );
        }

        return null;
    }

    /// <summary>
    /// Applies the <c>--force</c> rule to an output that already exists.
    /// </summary>
    /// <returns>The refusal reason, or <c>null</c> when the output may be written.</returns>
    public static string? RefuseExistingOutput(
        IFileSystem fileSystem,
        IConsoleWriter writer,
        string outputFile,
        bool force,
        ILogger? logger
    )
    {
        if (!fileSystem.File.Exists(outputFile))
        {
            return null;
        }

        if (!force)
        {
            writer.Warning(
                $"[yellow]⚠ Refused:[/] {outputFile} already exists (use --force to overwrite)"
            );
            logger?.Warning(
                "Refused to overwrite existing output {OutputFile} without --force.",
                outputFile
            );
            return "Output file already exists (use --force to overwrite).";
        }

        writer.Info($"[dim]{outputFile} will be overwritten.[/]");
        return null;
    }

    /// <summary>
    /// Creates the folder <paramref name="outputFile"/> goes in when it does not exist yet.
    /// </summary>
    public static void EnsureOutputDirectory(IFileSystem fileSystem, string outputFile)
    {
        string? outputDir = fileSystem.Path.GetDirectoryName(outputFile);
        if (!string.IsNullOrEmpty(outputDir) && !fileSystem.Directory.Exists(outputDir))
        {
            fileSystem.Directory.CreateDirectory(outputDir);
        }
    }

    /// <summary>
    /// Names the ML-KEM sessions of <paramref name="inputFile"/> that this platform could not
    /// decrypt, which the reader itself only counts as failed headers.
    /// </summary>
    public static void ReportUnsupportedSessions(
        IConsoleWriter writer,
        string inputFile,
        PlatformCheckingKemKeyProvider kemKeyProvider,
        ILogger? logger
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
            logger?.Error(
                "{InputFile}: {Count} {Algorithm} session(s) under key id {KeyId} skipped: this platform has no ML-KEM support.",
                inputFile,
                group.Count(),
                algorithm,
                group.Key.KeyId
            );
        }
    }
}
