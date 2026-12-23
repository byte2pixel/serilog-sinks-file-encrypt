using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Cli.Infrastructure;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Serilog.Sinks.File.Encrypt.Cli.Commands;

/// <summary>
/// Generates a new public/private key pair (hybrid ML-KEM-768 + P-256, ML-KEM-768, ML-KEM-1024 or
/// RSA) and saves them to the specified output path. By default the private key is
/// passphrase-encrypted (PKCS#8 PEM); pass --plaintext for an unencrypted key.
/// </summary>
/// <param name="writer">The verbosity-aware console writer.</param>
/// <param name="fileSystem">The file system.</param>
/// <param name="passphraseResolver">Resolves the private-key passphrase from file, environment, or prompt.</param>
/// <param name="keyFileWriter">Writes key files, restricting the private key to the current user.</param>
/// <param name="algorithmSupport">Tells which key algorithms this platform can use.</param>
[SuppressMessage("ReSharper", "ClassNeverInstantiated.Global")]
public sealed class GenerateCommand(
    IConsoleWriter writer,
    IFileSystem fileSystem,
    IPassphraseResolver passphraseResolver,
    IKeyFileWriter keyFileWriter,
    IAlgorithmSupport algorithmSupport
) : Command<GenerateCommand.Settings>
{
    /// <summary>
    /// The settings for the GenerateCommand.
    /// </summary>
    public sealed class Settings : GlobalCommandSettings
    {
        /// <summary>
        /// The output path to write the public/private key pair.
        /// </summary>
        [CommandOption("-o|--output <OUTPUT>", isRequired: true)]
        [Description("The output path to write the public/private key pair")]
        public string OutputPath { get; init; } = string.Empty;

        /// <summary>
        /// The key algorithm, by its CLI name (see <see cref="KeyAlgorithmNames"/>). When it is not
        /// given, --key-size or --format selects RSA, as before these options had an algorithm to
        /// go with; otherwise the hybrid ML-KEM-768 + P-256 suite is generated.
        /// </summary>
        [CommandOption("--algorithm <ALGORITHM>")]
        [Description(
            "The key algorithm: ml-kem-768-p256 (hybrid, recommended), ml-kem-768, ml-kem-1024 or rsa. "
                + "Default: ml-kem-768-p256, or rsa when --key-size or --format is given"
        )]
        public string? Algorithm { get; init; }

        /// <summary>
        /// The size of the RSA key in bits; 3072 when not given. RSA only.
        /// </summary>
        [CommandOption("--key-size <KEY_SIZE>")]
        [Description("The size of the RSA key in bits (default: 3072). RSA only")]
        public int? KeySize { get; init; }

        /// <summary>
        /// The export format for RSA keys; Pem when not given. Xml is legacy: it has no
        /// encrypted representation and requires --plaintext. ML-KEM keys are always Pem.
        /// </summary>
        [CommandOption("-f|--format <FORMAT>")]
        [Description(
            "The encoding format (Pem or Xml) for RSA keys (default: Pem). Xml is legacy, RSA only, and requires --plaintext."
        )]
        public KeyFormat? Format { get; init; }

        /// <summary>
        /// The algorithm this invocation generates: <see cref="Algorithm"/> when given, RSA when
        /// only an RSA option (--key-size or --format) is given, so command lines written before
        /// --algorithm existed keep generating RSA keys, and otherwise <see cref="KeyAlgorithmNames.Default"/>.
        /// Only meaningful after <see cref="Validate"/> succeeded.
        /// </summary>
        internal KeyAlgorithm ResolvedAlgorithm =>
            KeyAlgorithmNames.TryParse(Algorithm, out KeyAlgorithm algorithm) ? algorithm
            : KeySize is not null || Format is not null ? KeyAlgorithm.Rsa
            : KeyAlgorithmNames.Default;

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
        /// Write the private key unencrypted. Required for --format Xml. Without a
        /// passphrase source, an interactive prompt is used; in a non-interactive session
        /// the command fails unless this flag is set.
        /// </summary>
        [CommandOption("--plaintext")]
        [Description(
            "Write the private key unencrypted (required for Xml format). Default is a passphrase-encrypted PKCS#8 private key."
        )]
        [DefaultValue(false)]
        public bool Plaintext { get; init; }

        /// <summary>
        /// Overwrite existing key files. Without this flag, generation is refused when a
        /// key file already exists — overwriting a private key permanently loses access to
        /// all logs encrypted with it.
        /// </summary>
        [CommandOption("--force")]
        [Description("Overwrite existing key files (default: refuse if key files exist)")]
        [DefaultValue(false)]
        public bool Force { get; init; }

        /// <inheritdoc />
        public override ValidationResult Validate()
        {
            if (Algorithm is not null && !KeyAlgorithmNames.TryParse(Algorithm, out _))
            {
                return ValidationResult.Error(
                    $"✗ Error: unknown algorithm '{Algorithm}'. Use one of: {string.Join(", ", KeyAlgorithmNames.All)}."
                );
            }

            if (ResolvedAlgorithm != KeyAlgorithm.Rsa)
            {
                if (KeySize is not null)
                {
                    return ValidationResult.Error(
                        $"✗ Error: --key-size applies to RSA keys only; {Algorithm} keys have a fixed size."
                    );
                }

                if (Format == KeyFormat.Xml)
                {
                    return ValidationResult.Error(
                        $"✗ Error: {Algorithm} keys are written as PEM only; the Xml format is for RSA keys."
                    );
                }
            }

            if (Format == KeyFormat.Xml && !Plaintext)
            {
                return ValidationResult.Error(
                    "✗ Error: the Xml format cannot store an encrypted private key. Pass --plaintext to generate a legacy unencrypted Xml key, or use the Pem format."
                );
            }

            if (Plaintext && (PassphraseEnv is not null || PassphraseFile is not null))
            {
                return ValidationResult.Error(
                    "✗ Error: --plaintext cannot be combined with a passphrase source."
                );
            }

            return base.Validate();
        }
    }

    /// <summary>
    /// Generates a new key pair and writes it to the specified output path.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The generate settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns></returns>
    public override int Execute(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        writer.Verbosity = settings.Verbosity;
        KeyAlgorithm algorithm = settings.ResolvedAlgorithm;
        if (!algorithmSupport.IsSupported(algorithm))
        {
            WritePlatformError(algorithm);
            return ExitCodes.RuntimeFailure;
        }

        try
        {
            // Ensure output directory exists
            if (!fileSystem.Directory.Exists(settings.OutputPath))
            {
                fileSystem.Directory.CreateDirectory(settings.OutputPath);
                writer.Info($"[yellow]Created directory:[/] {settings.OutputPath}");
            }

            string fileExt = (settings.Format ?? KeyFormat.Pem).ToString().ToLowerInvariant();

            // Define file paths
            string privateKeyPath = fileSystem.Path.Join(
                settings.OutputPath,
                $"private_key.{fileExt}"
            );
            string publicKeyPath = fileSystem.Path.Join(
                settings.OutputPath,
                $"public_key.{fileExt}"
            );

            if (!settings.Force)
            {
                string[] existing = new[] { privateKeyPath, publicKeyPath }
                    .Where(fileSystem.File.Exists)
                    .ToArray();
                if (existing.Length > 0)
                {
                    writer.Error(
                        $"[red]✗ Refused: key file(s) already exist: {string.Join(", ", existing)}[/]"
                    );
                    writer.Warning(
                        $"[yellow]Use --force to overwrite. Overwriting a private key permanently loses access to all logs encrypted with it.[/]"
                    );
                    return ExitCodes.UsageError;
                }
            }

            string? passphrase = null;
            if (!settings.Plaintext)
            {
                passphrase = passphraseResolver.Resolve(
                    settings.PassphraseFile,
                    settings.PassphraseEnv,
                    confirm: true
                );
                if (passphrase is null)
                {
                    writer.Error(
                        $"[red]✗ No passphrase source available in a non-interactive session.[/]"
                    );
                    writer.Warning(
                        $"[yellow]Provide --passphrase-env or --passphrase-file (or set {IPassphraseResolver.DefaultEnvironmentVariable}), or pass --plaintext to write an unencrypted private key.[/]"
                    );
                    return ExitCodes.UsageError;
                }
            }

            (string publicKey, string privateKey) keyPair = GenerateKeyPair(
                settings,
                algorithm,
                passphrase
            );

            // Write keys to files; the private key is restricted to the current user
            keyFileWriter.WritePrivateKey(privateKeyPath, keyPair.privateKey);
            keyFileWriter.WritePublicKey(publicKeyPath, keyPair.publicKey);

            // Output success message
            writer.Info($"[green]✓ Successfully generated {DisplayName(algorithm)} key pair![/]");
            writer.BlankLine();
            writer.Info($"[red]Private Key:[/] {privateKeyPath}");
            writer.Info($"[yellow]Public Key:[/] {publicKeyPath}");
            writer.BlankLine();
            if (passphrase is null)
            {
                writer.Warning(
                    $"[yellow]⚠️  The private key is NOT passphrase-protected. Keep it secure and never share it![/]"
                );
            }
            else
            {
                writer.Info(
                    $"[green]The private key is passphrase-encrypted (PKCS#8).[/] [yellow]There is no recovery if the passphrase is lost.[/]"
                );
                writer.Warning($"[yellow]⚠️  Keep your private key secure and never share it![/]");
            }

            return ExitCodes.Success;
        }
        catch (PassphraseResolutionException ex)
        {
            writer.Error($"[red]✗ {ex.Message}[/]");
            return ExitCodes.UsageError;
        }
        catch (IOException ex)
        {
            writer.Error($"[red]Error writing key files: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
        catch (UnauthorizedAccessException ex)
        {
            writer.Error($"[red]Access denied to output path: {ex.Message}[/]");
            return ExitCodes.RuntimeFailure;
        }
        catch (PlatformNotSupportedException)
        {
            WritePlatformError(algorithm);
            return ExitCodes.RuntimeFailure;
        }
        catch (CryptographicException ex)
        {
            writer.Error(
                $"[red]Error generating {DisplayName(algorithm)} key pair: {ex.Message}[/]"
            );
            return ExitCodes.RuntimeFailure;
        }
    }

    private static (string publicKey, string privateKey) GenerateKeyPair(
        Settings settings,
        KeyAlgorithm algorithm,
        string? passphrase
    )
    {
        if (algorithm != KeyAlgorithm.Rsa)
        {
            return CryptographicUtils.GenerateKeyPair(algorithm, passphrase);
        }

        // RSA keeps its own generator for the --key-size and --format options GenerateKeyPair lacks.
        int keySize = settings.KeySize ?? DefaultRsaKeySize;
        KeyFormat format = settings.Format ?? KeyFormat.Pem;
        return passphrase is null
            ? CryptographicUtils.GenerateRsaKeyPair(keySize, format)
            : CryptographicUtils.GenerateRsaKeyPair(keySize, format, passphrase);
    }

    private void WritePlatformError(KeyAlgorithm algorithm)
    {
        writer.Error(
            $"[red]✗ {DisplayName(algorithm)} keys are not supported on this platform.[/] {KeyAlgorithmNames.PlatformRequirement}"
        );
        writer.Warning(
            $"[yellow]Pass --algorithm {KeyAlgorithmNames.Rsa} to generate an RSA key instead.[/]"
        );
    }

    private static string DisplayName(KeyAlgorithm algorithm) =>
        algorithm switch
        {
            KeyAlgorithm.Rsa => "RSA",
            KeyAlgorithm.MLKem768 => "ML-KEM-768",
            KeyAlgorithm.MLKem1024 => "ML-KEM-1024",
            KeyAlgorithm.MLKem768WithECDiffieHellmanP256 => "hybrid ML-KEM-768 + P-256",
            _ => algorithm.ToString(),
        };

    private const int DefaultRsaKeySize = 3072;
}
