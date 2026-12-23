using System.Buffers.Binary;

namespace Serilog.Sinks.File.Tests.Shared;

/// <summary>
/// Builds a v3 session from the format's written specification, using only BCL primitives and none
/// of the library's writer code. Tests use it two ways: to make sessions the real writer never emits
/// (an extension, an unknown suite, a wrong length) and to prove the real writer's bytes follow the spec.
/// </summary>
public static class V3TestSessionBuilder
{
    private static readonly byte[] _magic = [0xFF, 0x42, 0x32, 0x50, 0xFF, 0xDA, 0x7E, 0x00];

    /// <summary>The HKDF info label, typed from the format specification.</summary>
    public const string InfoLabel = "serilog-sinks-file-encrypt/v3";

    /// <summary>Suite id of ML-KEM-768.</summary>
    public const ushort SuiteMLKem768 = 0x0101;

    /// <summary>Suite id of ML-KEM-1024.</summary>
    public const ushort SuiteMLKem1024 = 0x0102;

    /// <summary>Suite id of the hybrid ML-KEM-768 + P-256 composite KEM.</summary>
    public const ushort SuiteMLKem768WithECDiffieHellmanP256 = 0x0201;

    /// <summary>
    /// The composite KEM's domain-separation label, typed from draft-ietf-lamps-pq-composite-kem
    /// (MLKEM768-ECDH-P256-SHA3-256).
    /// </summary>
    public const string HybridLabel = "MLKEM768-P256";

    /// <summary>
    /// A built session and the offsets of its header fields.
    /// </summary>
    public sealed record Session(
        byte[] Bytes,
        int SuiteOffset,
        int KeyIdLengthOffset,
        int ExtensionsLengthOffset,
        int EncapsulationLengthOffset,
        int EncapsulationOffset,
        int KeyCheckOffset,
        int HeaderLength
    );

    /// <summary>
    /// Builds a sealed (or unsealed) v3 session.
    /// </summary>
    /// <param name="recipient">The ML-KEM key whose encapsulation key the session is written to.</param>
    /// <param name="suite">The suite id to write; need not match the key.</param>
    /// <param name="keyId">The key id.</param>
    /// <param name="messages">Plaintext frames.</param>
    /// <param name="extensions">Raw extension bytes (TLVs), or empty.</param>
    /// <param name="declaredEncapsulationLength">Overrides the written encapsulation length, or null to write the real one.</param>
    /// <param name="seal">Whether to write the end-of-log seal.</param>
    public static Session Build(
        MLKem recipient,
        ushort suite,
        string keyId,
        IReadOnlyList<string> messages,
        byte[]? extensions = null,
        ushort? declaredEncapsulationLength = null,
        bool seal = true
    )
    {
        extensions ??= [];
        byte[] keyIdBytes = Encoding.UTF8.GetBytes(keyId);
        recipient.Encapsulate(out byte[] encapsulation, out byte[] sharedSecret);

        using MemoryStream header = new();
        header.Write(_magic);
        header.WriteByte(3);
        int suiteOffset = (int)header.Length;
        header.Write(UInt16Be(suite));
        int keyIdLengthOffset = (int)header.Length;
        header.WriteByte((byte)keyIdBytes.Length);
        header.Write(keyIdBytes);
        int extensionsLengthOffset = (int)header.Length;
        header.Write(UInt16Be((ushort)extensions.Length));
        header.Write(extensions);
        int encapsulationLengthOffset = (int)header.Length;
        header.Write(UInt16Be(declaredEncapsulationLength ?? (ushort)encapsulation.Length));
        int encapsulationOffset = (int)header.Length;
        header.Write(encapsulation);

        byte[] prefixHash = SHA256.HashData(header.ToArray());
        byte[] okm = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            outputLength: 60,
            salt: [],
            info: [.. Encoding.ASCII.GetBytes(InfoLabel), .. prefixHash]
        );
        byte[] aesKey = okm[..32];
        byte[] nonce = okm[32..44];
        int keyCheckOffset = (int)header.Length;
        header.Write(okm[44..60]);
        byte[] headerBytes = header.ToArray();
        byte[] headerHash = SHA256.HashData(headerBytes);

        using MemoryStream output = new();
        output.Write(headerBytes);
        using AesGcm aes = new(aesKey, 16);
        byte[] frameNonce = (byte[])nonce.Clone();
        for (int i = 0; i < messages.Count; i++)
        {
            byte[] plaintext = Encoding.UTF8.GetBytes(messages[i]);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[16];
            aes.Encrypt(frameNonce, plaintext, ciphertext, tag, Aad(headerHash, (ulong)i, 0x00));
            output.Write(Int32Be(ciphertext.Length + tag.Length));
            output.Write(ciphertext);
            output.Write(tag);
            AddToCounter(frameNonce, 1);
        }

        if (seal)
        {
            byte[] sealNonce = (byte[])nonce.Clone();
            AddToCounter(sealNonce, -1);
            byte[] count = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(count, (ulong)messages.Count);
            byte[] sealCipher = new byte[8];
            byte[] sealTag = new byte[16];
            aes.Encrypt(sealNonce, count, sealCipher, sealTag, Aad(headerHash, 0, 0x01));
            output.Write([0xFF, 0x42, 0x32, 0x53]);
            output.Write(sealCipher);
            output.Write(sealTag);
        }

        return new Session(
            output.ToArray(),
            suiteOffset,
            keyIdLengthOffset,
            extensionsLengthOffset,
            encapsulationLengthOffset,
            encapsulationOffset,
            keyCheckOffset,
            headerBytes.Length
        );
    }

    /// <summary>
    /// Decapsulates a hybrid encapsulation the way the composite KEM draft specifies, using only BCL
    /// primitives: the ML-KEM-768 ciphertext (1088 bytes) then the sender's ephemeral P-256 point
    /// (65 bytes, uncompressed); the secret is
    /// SHA3-256(ML-KEM secret | ECDH x-coordinate | ephemeral point | recipient point | label).
    /// </summary>
    public static byte[] DecapsulateHybrid(MLKem mlKem, ECDiffieHellman ecdh, byte[] encapsulation)
    {
        byte[] mlKemSecret = mlKem.Decapsulate(encapsulation[..1088]);
        byte[] ephemeralPoint = encapsulation[1088..];
        using ECDiffieHellman ephemeral = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = ephemeralPoint[1..33], Y = ephemeralPoint[33..65] },
            }
        );
        byte[] ecdhSecret = ecdh.DeriveRawSecretAgreement(ephemeral.PublicKey);
        ECParameters recipient = ecdh.ExportParameters(false);
        byte[] recipientPoint = [0x04, .. recipient.Q.X!, .. recipient.Q.Y!];
        return SHA3_256.HashData([
            .. mlKemSecret,
            .. ecdhSecret,
            .. ephemeralPoint,
            .. recipientPoint,
            .. Encoding.ASCII.GetBytes(HybridLabel),
        ]);
    }

    /// <summary>
    /// Encodes one extension TLV: type(2) + length(2) + value.
    /// </summary>
    public static byte[] Extension(ushort type, byte[] value) =>
        [.. UInt16Be(type), .. UInt16Be((ushort)value.Length), .. value];

    private static byte[] Aad(byte[] headerHash, ulong sequence, byte frameType)
    {
        byte[] aad = new byte[41];
        headerHash.CopyTo(aad, 0);
        BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(32), sequence);
        aad[40] = frameType;
        return aad;
    }

    private static void AddToCounter(byte[] nonce, long delta)
    {
        Span<byte> counter = nonce.AsSpan(4, 8);
        BinaryPrimitives.WriteInt64LittleEndian(
            counter,
            BinaryPrimitives.ReadInt64LittleEndian(counter) + delta
        );
    }

    private static byte[] UInt16Be(ushort value)
    {
        byte[] bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Int32Be(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}
