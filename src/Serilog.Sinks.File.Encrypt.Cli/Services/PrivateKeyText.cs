using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// Recognizes private key text where a public key is expected, from its markers, so that a private
/// key that is encrypted, damaged or unusable on this platform is still named for what it is.
/// </summary>
internal static partial class PrivateKeyText
{
    /// <summary>
    /// Whether the text holds a private key: a PEM block labelled as one, or RSA XML with its
    /// private exponent.
    /// </summary>
    public static bool IsPrivate(string keyText) =>
        PemLabel().IsMatch(keyText)
        || (
            keyText.TrimStart().StartsWith('<') && keyText.Contains("<D>", StringComparison.Ordinal)
        );

    /// <summary>
    /// The CLI name of a private key's algorithm, or <c>null</c> when the text does not show it.
    /// </summary>
    public static string? AlgorithmName(string keyText)
    {
        if (CryptographicUtils.IsEncryptedPem(keyText))
        {
            // Encryption hides each block's algorithm. Only the hybrid key has two blocks.
            return PqcKeyText.IsEncryptedKeyPair(keyText) ? KeyAlgorithmNames.MLKem768P256 : null;
        }

        try
        {
            // The OIDs name an ML-KEM or hybrid key without importing it, which a platform without
            // ML-KEM cannot do.
            if (!PqcKeyText.TryGetMLKemAlgorithm(keyText, out KeyAlgorithm algorithm))
            {
                algorithm = EncryptionKey.FromPem(keyText).Algorithm;
            }

            return KeyAlgorithmNames.ToName(algorithm);
        }
        catch (Exception ex)
            when (ex is CryptographicException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    [GeneratedRegex("-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PemLabel();
}
