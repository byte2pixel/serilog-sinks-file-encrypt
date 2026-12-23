using System.IO.Abstractions;
using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Encrypt.Cli.Commands;
using Serilog.Sinks.File.Encrypt.Cli.Infrastructure;
using Spectre.Console;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// The private keys a command read, each paired with its key id, and the passphrase that opens the
/// encrypted ones.
/// </summary>
/// <param name="Keys">Key id to key text, in the order the keys were given.</param>
/// <param name="Passphrase">The passphrase, or <c>null</c> when no key is encrypted.</param>
internal sealed record LoadedPrivateKeys(
    IReadOnlyList<KeyValuePair<string, string>> Keys,
    string? Passphrase
);

/// <summary>
/// Loads the private keys of <see cref="PrivateKeySettings"/> for the commands that read encrypted
/// logs, writing the user-facing error and choosing the exit code when a step fails.
/// </summary>
internal static class PrivateKeyLoader
{
    /// <summary>
    /// Reads every key file and, when any key is passphrase-encrypted, resolves the passphrase.
    /// </summary>
    /// <returns>The keys, or <c>null</c> after writing why no passphrase is available
    /// (<see cref="ExitCodes.UsageError"/>).</returns>
    internal static async Task<LoadedPrivateKeys?> ReadAsync(
        PrivateKeySettings settings,
        IFileSystem fileSystem,
        IPassphraseResolver passphraseResolver,
        IConsoleWriter writer,
        CancellationToken cancellationToken
    )
    {
        List<KeyValuePair<string, string>> keys = [];
        foreach ((string keyFile, string keyId) in settings.KeyAssignments())
        {
            writer.Info($"[blue]Reading private key from:[/] {keyFile}");
            keys.Add(
                new(keyId, await fileSystem.File.ReadAllTextAsync(keyFile, cancellationToken))
            );
        }

        if (!keys.Exists(key => CryptographicUtils.IsEncryptedPem(key.Value)))
        {
            return new LoadedPrivateKeys(keys, null);
        }

        string? passphrase;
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
            return null;
        }

        if (passphrase is null)
        {
            writer.Error(
                $"[red]✗ The private key is passphrase-encrypted but no passphrase source is available in a non-interactive session.[/]"
            );
            writer.Warning(
                $"[yellow]Provide --passphrase-env or --passphrase-file, or set {IPassphraseResolver.DefaultEnvironmentVariable}.[/]"
            );
            return null;
        }

        return new LoadedPrivateKeys(keys, passphrase);
    }

    /// <summary>
    /// Builds the key provider that holds the keys.
    /// </summary>
    /// <param name="keys">The keys <see cref="ReadAsync"/> returned.</param>
    /// <param name="writer">Where the failure is written.</param>
    /// <param name="exitCode">On failure, <see cref="ExitCodes.RuntimeFailure"/> for a key this
    /// platform cannot load, a malformed key or a wrong passphrase, or
    /// <see cref="ExitCodes.UsageError"/> for keys the --id values pair wrongly.</param>
    /// <returns>The provider, which the caller disposes, or <c>null</c> on failure.</returns>
    internal static LocalKeyProvider? CreateProvider(
        LoadedPrivateKeys keys,
        IConsoleWriter writer,
        out int exitCode
    )
    {
        exitCode = ExitCodes.Success;
        try
        {
            return new LocalKeyProvider(keys.Keys, keys.Passphrase);
        }
        catch (PlatformNotSupportedException ex)
        {
            writer.Error($"[red]✗ {ex.Message}[/]");
            writer.Warning($"[yellow]{KeyAlgorithmNames.PlatformRequirement}[/]");
            exitCode = ExitCodes.RuntimeFailure;
        }
        catch (ArgumentException ex)
        {
            // Two keys of one kind under one id: the --id values given pair the keys wrongly.
            writer.Error($"[red]✗ {ex.Message}[/]");
            writer.Warning(
                $"[yellow]Each key id holds at most one RSA key and one ML-KEM or hybrid key; check the --id values.[/]"
            );
            exitCode = ExitCodes.UsageError;
        }
        catch (CryptographicException ex)
        {
            writer.Error($"[red]✗ {Markup.Escape(ex.Message)}[/]");
            writer.Warning(
                $"[yellow]Check that each --key file is a private key and that the passphrase is right.[/]"
            );
            exitCode = ExitCodes.RuntimeFailure;
        }

        return null;
    }
}
