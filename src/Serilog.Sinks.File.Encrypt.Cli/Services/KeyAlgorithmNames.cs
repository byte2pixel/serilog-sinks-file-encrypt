using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// The CLI's names for key algorithms. One vocabulary serves <c>generate --algorithm</c>, the
/// decrypt session table and the <c>keyAlgorithm</c> field of <c>decrypt --json</c>, so scripts
/// can feed one into the other.
/// </summary>
public static class KeyAlgorithmNames
{
    /// <summary>RSA-OAEP key protection (format v1 and v2).</summary>
    public const string Rsa = "rsa";

    /// <summary>ML-KEM-768 (format v3).</summary>
    public const string MLKem768 = "ml-kem-768";

    /// <summary>ML-KEM-1024 (format v3).</summary>
    public const string MLKem1024 = "ml-kem-1024";

    /// <summary>Hybrid ML-KEM-768 + ECDH P-256 (format v3).</summary>
    public const string MLKem768P256 = "ml-kem-768-p256";

    /// <summary>
    /// The algorithm <c>generate</c> uses when neither <c>--algorithm</c> nor an RSA-only option
    /// is given: the hybrid suite the documentation recommends.
    /// </summary>
    public const KeyAlgorithm Default = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;

    /// <summary>
    /// What ML-KEM needs from the platform, for messages shown when it is missing.
    /// </summary>
    public const string PlatformRequirement =
        "ML-KEM needs Linux with OpenSSL 3.5 or later, Windows 11 24H2 or Windows Server 2025; "
        + ".NET 10 has no ML-KEM on macOS.";

    /// <summary>Every accepted name, in the order help text lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [Rsa, MLKem768, MLKem1024, MLKem768P256];

    /// <summary>
    /// Parses a CLI algorithm name, ignoring case.
    /// </summary>
    /// <param name="name">The name given on the command line.</param>
    /// <param name="algorithm">The algorithm when the result is <c>true</c>.</param>
    public static bool TryParse(string? name, out KeyAlgorithm algorithm)
    {
        switch (name?.Trim().ToLowerInvariant())
        {
            case Rsa:
                algorithm = KeyAlgorithm.Rsa;
                return true;
            case MLKem768:
                algorithm = KeyAlgorithm.MLKem768;
                return true;
            case MLKem1024:
                algorithm = KeyAlgorithm.MLKem1024;
                return true;
            case MLKem768P256:
                algorithm = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;
                return true;
            default:
                algorithm = default;
                return false;
        }
    }

    /// <summary>
    /// Returns the CLI name of <paramref name="algorithm"/>.
    /// </summary>
    /// <param name="algorithm">The algorithm.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown for an undefined value.</exception>
    public static string ToName(KeyAlgorithm algorithm) =>
        algorithm switch
        {
            KeyAlgorithm.Rsa => Rsa,
            KeyAlgorithm.MLKem768 => MLKem768,
            KeyAlgorithm.MLKem1024 => MLKem1024,
            KeyAlgorithm.MLKem768WithECDiffieHellmanP256 => MLKem768P256,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, null),
        };
}
