using System.Formats.Asn1;
using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt;

/// <summary>
/// Recognizes ML-KEM keys in PEM text by the algorithm OID inside the DER, without importing the
/// key, so a caller can pick the key type (and fail early on an unsupported platform) before any
/// platform crypto is touched.
/// </summary>
internal static class PqcKeyText
{
    // NIST CSOR object identifiers for the FIPS 203 parameter sets.
    private const string MLKem512Oid = "2.16.840.1.101.3.4.4.1";
    private const string MLKem768Oid = "2.16.840.1.101.3.4.4.2";
    private const string MLKem1024Oid = "2.16.840.1.101.3.4.4.3";

    /// <summary>
    /// Returns whether <paramref name="keyText"/> is a PEM-encoded ML-KEM SubjectPublicKeyInfo or
    /// unencrypted PKCS#8 key, and which parameter set it names.
    /// </summary>
    /// <param name="keyText">The key text.</param>
    /// <param name="algorithm">The ML-KEM algorithm when the result is <c>true</c>.</param>
    /// <exception cref="NotSupportedException">Thrown for an ML-KEM-512 key, which no suite uses.</exception>
    public static bool TryGetMLKemAlgorithm(string keyText, out KeyAlgorithm algorithm)
    {
        algorithm = default;
        if (string.IsNullOrWhiteSpace(keyText) || keyText.TrimStart().StartsWith('<'))
        {
            return false;
        }

        if (!PemEncoding.TryFind(keyText, out PemFields fields))
        {
            return false;
        }

        string label = keyText[fields.Label].ToString();
        if (label is not ("PUBLIC KEY" or "PRIVATE KEY"))
        {
            return false;
        }

        string? oid;
        try
        {
            byte[] der = Convert.FromBase64String(keyText[fields.Base64Data].ToString());
            oid = ReadAlgorithmOid(der, isPrivate: label == "PRIVATE KEY");
        }
        catch (Exception ex) when (ex is FormatException or AsnContentException)
        {
            return false;
        }

        switch (oid)
        {
            case MLKem768Oid:
                algorithm = KeyAlgorithm.MLKem768;
                return true;
            case MLKem1024Oid:
                algorithm = KeyAlgorithm.MLKem1024;
                return true;
            case MLKem512Oid:
                throw new NotSupportedException(
                    "ML-KEM-512 keys are not supported; use ML-KEM-768 or ML-KEM-1024."
                );
            default:
                return false;
        }
    }

    private static string? ReadAlgorithmOid(byte[] der, bool isPrivate)
    {
        AsnReader outer = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();

        // PKCS#8 puts a version INTEGER before the AlgorithmIdentifier; SubjectPublicKeyInfo does not.
        if (isPrivate)
        {
            outer.ReadInteger();
        }

        AsnReader algorithmIdentifier = outer.ReadSequence();
        return algorithmIdentifier.ReadObjectIdentifier();
    }
}
