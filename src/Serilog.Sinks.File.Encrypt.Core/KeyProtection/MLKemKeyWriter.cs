using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Protects a session by encapsulating a fresh shared secret to the log's ML-KEM public key and
/// deriving the AES key, nonce and key check from it (see <see cref="V3Layout"/>). Writes the v3 header.
/// </summary>
internal sealed class MLKemKeyWriter : IKeyProtectionWriter
{
    private readonly MLKemSuite _suite;
    private readonly byte[] _encapsulationKey;

    /// <summary>
    /// Initializes the writer from an ML-KEM encapsulation (public) key.
    /// </summary>
    /// <param name="algorithm">The ML-KEM parameter set of the key.</param>
    /// <param name="encapsulationKey">The raw FIPS 203 encapsulation key.</param>
    internal MLKemKeyWriter(KeyAlgorithm algorithm, byte[] encapsulationKey)
    {
        _suite = MLKemSuite.For(algorithm);
        _encapsulationKey = encapsulationKey;
    }

    /// <inheritdoc />
    public byte FormatVersion => EncryptionConstants.FormatVersionV3;

    /// <inheritdoc />
    public int MaxKeyIdLength => V3Layout.MaxKeyIdLength;

    /// <inheritdoc />
    public SessionKeyMaterial CreateSession(string keyId)
    {
        byte[] keyIdBytes = Encoding.UTF8.GetBytes(keyId);
        if (keyIdBytes.Length > V3Layout.MaxKeyIdLength)
        {
            throw new InvalidOperationException(
                $"KeyId is too long for the header format. Maximum length is {V3Layout.MaxKeyIdLength} bytes, but was {keyIdBytes.Length} bytes."
            );
        }

        // A key instance is imported per session instead of shared: the BCL does not promise that one
        // instance is safe for concurrent use, and importing a public key is cheap next to a file open.
        byte[] encapsulation;
        byte[] sharedSecret;
        using (MLKem key = MLKem.ImportEncapsulationKey(_suite.ParameterSet, _encapsulationKey))
        {
            key.Encapsulate(out encapsulation, out sharedSecret);
        }

        // header = suite | key id | no extensions | encapsulation | key check; the key check is last
        // because it depends on the hash of everything before it.
        int prefixLength =
            sizeof(ushort)
            + sizeof(byte)
            + keyIdBytes.Length
            + sizeof(ushort)
            + sizeof(ushort)
            + encapsulation.Length;
        byte[] headerBody = new byte[prefixLength + V3Layout.KeyCheckLength];
        Span<byte> body = headerBody;
        int offset = 0;
        BinaryPrimitives.WriteUInt16BigEndian(body[offset..], _suite.Id);
        offset += sizeof(ushort);
        body[offset++] = (byte)keyIdBytes.Length;
        keyIdBytes.CopyTo(body[offset..]);
        offset += keyIdBytes.Length;
        BinaryPrimitives.WriteUInt16BigEndian(body[offset..], 0);
        offset += sizeof(ushort);
        BinaryPrimitives.WriteUInt16BigEndian(body[offset..], (ushort)encapsulation.Length);
        offset += sizeof(ushort);
        encapsulation.CopyTo(body[offset..]);

        byte[] prefixHash = HashPrefix(FormatVersion, body[..prefixLength]);
        Span<byte> derived = stackalloc byte[V3Layout.DerivedLength];
        try
        {
            V3Layout.Derive(sharedSecret, prefixHash, derived);
            byte[] aesKey = derived[..EncryptionConstants.SessionKeyLength].ToArray();
            byte[] nonce = derived
                .Slice(EncryptionConstants.SessionKeyLength, EncryptionConstants.NonceLength)
                .ToArray();
            derived[(EncryptionConstants.SessionKeyLength + EncryptionConstants.NonceLength)..]
                .CopyTo(body[prefixLength..]);
            return new SessionKeyMaterial(aesKey, nonce, headerBody);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    /// <summary>
    /// SHA-256 of the magic bytes, the version byte and the header body through the encapsulation:
    /// the exact on-disk bytes the reader sees, so both sides derive from the same value.
    /// </summary>
    internal static byte[] HashPrefix(byte version, ReadOnlySpan<byte> bodyThroughEncapsulation)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(CryptographicUtils.MagicBytes);
        hash.AppendData([version]);
        hash.AppendData(bodyThroughEncapsulation);
        return hash.GetHashAndReset();
    }
}
