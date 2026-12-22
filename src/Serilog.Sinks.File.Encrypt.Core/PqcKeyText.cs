using System.Formats.Asn1;
using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.KeyProtection;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt;

/// <summary>
/// Recognizes post-quantum key text by the algorithm OIDs inside its PEM blocks, without importing
/// a key, so a caller can pick the key type (and fail early on an unsupported platform) before any
/// platform crypto is touched. A pure ML-KEM key is one PEM block; a hybrid ML-KEM-768 + P-256 key is
/// two blocks of the same label, the ML-KEM-768 key first and the P-256 key second.
/// </summary>
internal static class PqcKeyText
{
    // NIST CSOR object identifiers for the FIPS 203 parameter sets.
    private const string MLKem512Oid = "2.16.840.1.101.3.4.4.1";
    private const string MLKem768Oid = "2.16.840.1.101.3.4.4.2";
    private const string MLKem1024Oid = "2.16.840.1.101.3.4.4.3";

    // RFC 5480 id-ecPublicKey; the curve is the AlgorithmIdentifier's namedCurve parameter.
    private const string EcPublicKeyOid = "1.2.840.10045.2.1";

    private const string PublicKeyLabel = "PUBLIC KEY";
    private const string PrivateKeyLabel = "PRIVATE KEY";
    private const string EncryptedPrivateKeyLabel = "ENCRYPTED PRIVATE KEY";

    /// <summary>
    /// The message for key text whose blocks do not form a supported post-quantum key.
    /// </summary>
    internal const string UnsupportedLayoutMessage =
        "Unsupported post-quantum key text. A key file holds one ML-KEM-768 or ML-KEM-1024 PEM block, "
        + "or, for the hybrid ML-KEM-768 + P-256 key, exactly two PEM blocks of the same kind "
        + "(both public or both private): the ML-KEM-768 key first, then the P-256 key.";

    /// <summary>
    /// The kind of key an unencrypted PEM block holds.
    /// </summary>
    private enum BlockKind
    {
        Other,
        MLKem512,
        MLKem768,
        MLKem1024,
        EcP256,
        EcOtherCurve,
    }

    /// <summary>
    /// One PEM block: its label and its decoded DER bytes.
    /// </summary>
    internal sealed record PemBlock(string Label, byte[] Der)
    {
        /// <summary>Whether the block is a SubjectPublicKeyInfo.</summary>
        public bool IsPublic => Label == PublicKeyLabel;

        /// <summary>Whether the block is an unencrypted PKCS#8 private key.</summary>
        public bool IsPrivate => Label == PrivateKeyLabel;

        /// <summary>Whether the block is a passphrase-encrypted PKCS#8 private key.</summary>
        public bool IsEncrypted => Label == EncryptedPrivateKeyLabel;
    }

    /// <summary>
    /// Returns every well-formed PEM block in <paramref name="keyText"/>, in order. Text between and
    /// around the blocks is ignored, as PEM allows.
    /// </summary>
    public static IReadOnlyList<PemBlock> ReadBlocks(string keyText)
    {
        List<PemBlock> blocks = [];
        ReadOnlySpan<char> rest = keyText;
        while (PemEncoding.TryFind(rest, out PemFields fields))
        {
            byte[] der = new byte[fields.DecodedDataLength];
            if (!Convert.TryFromBase64Chars(rest[fields.Base64Data], der, out int written))
            {
                break;
            }

            blocks.Add(new PemBlock(rest[fields.Label].ToString(), der[..written]));
            rest = rest[fields.Location.End..];
        }

        return blocks;
    }

    /// <summary>
    /// Returns whether <paramref name="keyText"/> is post-quantum key text made of SubjectPublicKeyInfo
    /// or unencrypted PKCS#8 blocks, and which algorithm it holds: a single ML-KEM-768 or ML-KEM-1024
    /// block, or an ML-KEM-768 block followed by a P-256 block for the hybrid. Text with no ML-KEM or
    /// elliptic-curve block returns <c>false</c>, so RSA keys and encrypted keys take their own path.
    /// </summary>
    /// <param name="keyText">The key text.</param>
    /// <param name="algorithm">The algorithm when the result is <c>true</c>.</param>
    /// <exception cref="NotSupportedException">
    /// Thrown for an ML-KEM-512 key, and for text that holds an ML-KEM or elliptic-curve key in any
    /// other layout, such as an elliptic-curve key alone, ML-KEM-1024 with P-256, another curve, blocks
    /// in the other order, or more than two blocks.
    /// </exception>
    public static bool TryGetMLKemAlgorithm(string keyText, out KeyAlgorithm algorithm)
    {
        algorithm = default;
        if (string.IsNullOrWhiteSpace(keyText) || keyText.TrimStart().StartsWith('<'))
        {
            return false;
        }

        IReadOnlyList<PemBlock> blocks = ReadBlocks(keyText);
        BlockKind[] kinds = [.. blocks.Select(Classify)];
        if (kinds.All(kind => kind == BlockKind.Other))
        {
            return false;
        }

        if (kinds.Contains(BlockKind.MLKem512))
        {
            throw new NotSupportedException(
                "ML-KEM-512 keys are not supported; use ML-KEM-768 or ML-KEM-1024."
            );
        }

        switch (kinds)
        {
            case [BlockKind.MLKem768]:
                algorithm = KeyAlgorithm.MLKem768;
                return true;
            case [BlockKind.MLKem1024]:
                algorithm = KeyAlgorithm.MLKem1024;
                return true;
            case [BlockKind.MLKem768, BlockKind.EcP256] when blocks[0].Label == blocks[1].Label:
                algorithm = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;
                return true;
            default:
                throw new NotSupportedException(UnsupportedLayoutMessage);
        }
    }

    /// <summary>
    /// Returns whether <paramref name="keyText"/> is an encrypted hybrid private key: exactly two
    /// <c>ENCRYPTED PRIVATE KEY</c> blocks. Encryption hides each block's algorithm, so the block count
    /// is what tells it from a single encrypted RSA or ML-KEM key.
    /// </summary>
    public static bool IsEncryptedKeyPair(string keyText) =>
        ReadBlocks(keyText) is [{ IsEncrypted: true }, { IsEncrypted: true }];

    /// <summary>
    /// Returns whether <paramref name="key"/> is a P-256 key, judged from the curve OID in its
    /// SubjectPublicKeyInfo, because key size alone cannot tell P-256 from brainpoolP256r1.
    /// </summary>
    public static bool IsP256(ECDiffieHellman key) =>
        Classify(new PemBlock(PublicKeyLabel, key.ExportSubjectPublicKeyInfo()))
        == BlockKind.EcP256;

    private static BlockKind Classify(PemBlock block)
    {
        if (!block.IsPublic && !block.IsPrivate)
        {
            return BlockKind.Other;
        }

        try
        {
            AsnReader outer = new AsnReader(block.Der, AsnEncodingRules.DER).ReadSequence();

            // PKCS#8 puts a version INTEGER before the AlgorithmIdentifier; SubjectPublicKeyInfo does not.
            if (block.IsPrivate)
            {
                outer.ReadInteger();
            }

            AsnReader algorithmIdentifier = outer.ReadSequence();
            return algorithmIdentifier.ReadObjectIdentifier() switch
            {
                MLKem512Oid => BlockKind.MLKem512,
                MLKem768Oid => BlockKind.MLKem768,
                MLKem1024Oid => BlockKind.MLKem1024,
                EcPublicKeyOid => ReadCurve(algorithmIdentifier),
                _ => BlockKind.Other,
            };
        }
        catch (AsnContentException)
        {
            return BlockKind.Other;
        }
    }

    private static BlockKind ReadCurve(AsnReader algorithmIdentifier)
    {
        // RFC 5480 allows only a named curve here; explicit or implicit parameters are not P-256 for us.
        return
            algorithmIdentifier.HasData
            && algorithmIdentifier.PeekTag().HasSameClassAndValue(Asn1Tag.ObjectIdentifier)
            && algorithmIdentifier.ReadObjectIdentifier() == CompositeKem.P256CurveOid
            ? BlockKind.EcP256
            : BlockKind.EcOtherCurve;
    }
}
