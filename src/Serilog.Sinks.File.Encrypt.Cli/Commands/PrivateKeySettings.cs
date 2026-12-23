using System.ComponentModel;
using System.IO.Abstractions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Serilog.Sinks.File.Encrypt.Cli.Commands;

/// <summary>
/// Settings for commands that read encrypted logs: the private key files, their key ids and the
/// passphrase sources for encrypted keys.
/// </summary>
public abstract class PrivateKeySettings : GlobalCommandSettings
{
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
    /// Refuses an --id count that pairs with no key, and names the first key file that does not
    /// exist.
    /// </summary>
    /// <param name="fileSystem">The file system the key files are read from.</param>
    /// <returns>The validation error, or <c>null</c> when the keys are usable.</returns>
    internal ValidationResult? ValidateKeyFiles(IFileSystem fileSystem)
    {
        int keyCount = EffectiveKeyFiles.Count;
        int idCount = KeyIds?.Length ?? 0;
        if (idCount > 1 && idCount != keyCount)
        {
            return ValidationResult.Error(
                $"✗ Error: {keyCount} key file(s) and {idCount} --id value(s) given. Give one --id for every key, or one --id per --key in the same order."
            );
        }

        foreach (string keyFile in EffectiveKeyFiles)
        {
            if (fileSystem.File.Exists(keyFile))
            {
                continue;
            }

            // 6.0.0 changed the default from private_key.xml to private_key.pem — point
            // users with an old key at the fix instead of a bare not-found error.
            string hint =
                keyFile == DefaultKeyFile && fileSystem.File.Exists("private_key.xml")
                    ? " Found 'private_key.xml' — pass -k private_key.xml to use it."
                    : string.Empty;
            return ValidationResult.Error($"✗ Error: Key file '{keyFile}' does not exist.{hint}");
        }

        return null;
    }
}
