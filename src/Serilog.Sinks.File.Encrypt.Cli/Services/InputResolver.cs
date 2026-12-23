using System.IO.Abstractions;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <inheritdoc />
public class InputResolver(IFileSystem fileSystem) : IInputResolver
{
    /// <inheritdoc />
    public IReadOnlyList<string> ResolveFiles(string inputPath)
    {
        List<string> files = [];

        // Check if it's a direct file path
        if (fileSystem.File.Exists(inputPath))
        {
            files.Add(inputPath);
            return files;
        }

        // Check if it's a glob pattern (e.g., *.log, logs/*.txt)
        if (!FileCommandRules.IsGlob(inputPath))
        {
            return files;
        }

        string? directory = fileSystem.Path.GetDirectoryName(inputPath);
        string pattern = fileSystem.Path.GetFileName(inputPath);

        if (string.IsNullOrEmpty(directory))
        {
            directory = fileSystem.Directory.GetCurrentDirectory();
        }

        if (!fileSystem.Directory.Exists(directory) || string.IsNullOrEmpty(pattern))
        {
            return files;
        }

        string[] foundFiles = fileSystem.Directory.GetFiles(
            directory,
            pattern,
            SearchOption.TopDirectoryOnly
        );
        files.AddRange(FilterDecryptedFiles(foundFiles));

        return files;
    }

    /// <summary>
    /// Leaves out earlier decrypt outputs (<c>app.decrypted.log</c>, or <c>app.decrypted</c> for
    /// an input with no extension), which hold plaintext, so a second run over the same glob does
    /// not try to decrypt them.
    /// </summary>
    /// <param name="files">The list of files to filter.</param>
    /// <returns>Filtered list excluding already-decrypted files.</returns>
    private IEnumerable<string> FilterDecryptedFiles(string[] files)
    {
        return files.Where(f =>
            !FileCommandRules.IsOutputName(
                fileSystem.Path.GetFileName(f),
                OutputResolver.DecryptedSuffix
            )
        );
    }
}
