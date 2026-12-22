using System.Security.Cryptography;
using System.Text;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The wire constants and key schedule of the v3 session header, shared by the writer and the reader
/// so the two cannot drift. The header after the magic bytes is:
/// version(1) | suite id(2, big-endian) | key id length(1) + key id | extensions length(2) + TLVs |
/// encapsulation length(2) + encapsulation | key check(16).
/// </summary>
internal static class V3Layout
{
    /// <summary>
    /// Suite id of ML-KEM-768 session-key protection.
    /// </summary>
    public const ushort SuiteMLKem768 = 0x0101;

    /// <summary>
    /// Suite id of ML-KEM-1024 session-key protection.
    /// </summary>
    public const ushort SuiteMLKem1024 = 0x0102;

    /// <summary>
    /// Suite id of the hybrid MLKEM768-ECDH-P256-SHA3-256 session-key protection: ML-KEM-768 and
    /// ECDH on P-256 joined by the IETF composite ML-KEM combiner (see <see cref="CompositeKem"/>).
    /// </summary>
    public const ushort SuiteMLKem768WithECDiffieHellmanP256 = 0x0201;

    /// <summary>
    /// Suite id reserved for RSA-OAEP. RSA keys write v2, so a v3 header never carries it; a reader
    /// rejects it as unsupported instead of treating it as unknown.
    /// </summary>
    public const ushort SuiteRsaOaepReserved = 0x0001;

    /// <summary>
    /// Maximum key id length in bytes; the length field is one byte.
    /// </summary>
    public const int MaxKeyIdLength = byte.MaxValue;

    /// <summary>
    /// Length of the key check that proves the reader derived the writer's key.
    /// </summary>
    public const int KeyCheckLength = 16;

    /// <summary>
    /// Bytes of an extension's header: type(2, big-endian) + value length(2, big-endian).
    /// </summary>
    public const int ExtensionHeaderLength = 4;

    /// <summary>
    /// An extension type with this bit set is critical: a reader that does not know it must reject
    /// the session instead of skipping it.
    /// </summary>
    public const ushort ExtensionCriticalBit = 0x8000;

    /// <summary>
    /// Bytes HKDF derives from the KEM secret: AES-256 key, GCM nonce, then the key check.
    /// </summary>
    public const int DerivedLength =
        EncryptionConstants.SessionKeyLength + EncryptionConstants.NonceLength + KeyCheckLength;

    private static readonly byte[] _infoLabel = Encoding.ASCII.GetBytes(
        "serilog-sinks-file-encrypt/v3"
    );

    /// <summary>
    /// Derives the session key, nonce and key check from the KEM shared secret. The info binds the
    /// hash of every header byte up to and including the encapsulation, so a header altered anywhere
    /// before the key check derives different secrets.
    /// </summary>
    /// <param name="sharedSecret">The KEM shared secret.</param>
    /// <param name="prefixHash">SHA-256 of the header from the magic bytes through the encapsulation.</param>
    /// <param name="derived">Receives <see cref="DerivedLength"/> bytes: key, nonce, key check.</param>
    public static void Derive(
        ReadOnlySpan<byte> sharedSecret,
        ReadOnlySpan<byte> prefixHash,
        Span<byte> derived
    )
    {
        Span<byte> info = stackalloc byte[_infoLabel.Length + prefixHash.Length];
        _infoLabel.CopyTo(info);
        prefixHash.CopyTo(info[_infoLabel.Length..]);
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            derived,
            salt: ReadOnlySpan<byte>.Empty,
            info
        );
    }
}
