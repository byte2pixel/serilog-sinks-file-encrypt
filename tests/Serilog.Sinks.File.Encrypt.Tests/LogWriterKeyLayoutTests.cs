using System.Buffers.Binary;

namespace Serilog.Sinks.File.Encrypt.Tests;

/// <summary>
/// Checks the on-disk v2 session header and first frame as a reader outside this library would see
/// them, using only the format's stated layout. Nothing here calls the writer's internals.
/// </summary>
public sealed class LogWriterKeyLayoutTests : IDisposable
{
    private const string KeyId = "layout-key";
    private readonly RSA _publicRsa = RSA.Create();
    private readonly RSA _privateRsa = RSA.Create();

    public LogWriterKeyLayoutTests()
    {
        (string publicKey, string privateKey) = CryptographicUtils.GenerateRsaKeyPair(
            format: KeyFormat.Xml
        );
        _publicRsa.FromString(publicKey);
        _privateRsa.FromString(privateKey);
    }

    public void Dispose()
    {
        _publicRsa.Dispose();
        _privateRsa.Dispose();
    }

    [Fact]
    public void FirstFrame_DecryptsWithKeyAndNonceFromTheSessionHeader()
    {
        // Arrange
        byte[] plaintext = "first frame"u8.ToArray();
        using MemoryStream output = new();
        using LogWriter writer = new(output, TestUtils.GetEncryptionOptions(_publicRsa, KeyId));

        // Act
        writer.Write(plaintext);
        writer.Flush();
        byte[] written = output.ToArray();

        // Assert: magic, version 2, then the 32-byte key ID field.
        int bodyLength = _publicRsa.KeySize / 8;
        int bodyStart = CryptographicUtils.MagicBytes.Length + 1 + HeaderMetadata.KeyIdLength;
        written
            .Take(CryptographicUtils.MagicBytes.Length)
            .ToArray()
            .ShouldBe(CryptographicUtils.MagicBytes);
        written[CryptographicUtils.MagicBytes.Length].ShouldBe(EncryptionConstants.FormatVersionV2);

        // Assert: the RSA-OAEP body decrypts to the AES key followed by the nonce.
        byte[] payload = _privateRsa.Decrypt(
            written.AsSpan(bodyStart, bodyLength),
            HeaderMetadata.Padding
        );
        byte[] aesKey = payload[..EncryptionConstants.SessionKeyLength];
        byte[] nonce = payload[EncryptionConstants.SessionKeyLength..];
        nonce.Length.ShouldBe(EncryptionConstants.NonceLength);

        // Assert: the first frame is a 4-byte length, the ciphertext and the tag, and it authenticates
        // with the header hash, frame sequence 0 and the data frame type as associated data.
        int frameStart = bodyStart + bodyLength;
        int frameLength = BinaryPrimitives.ReadInt32BigEndian(
            written.AsSpan(frameStart, sizeof(int))
        );
        frameLength.ShouldBe(plaintext.Length + EncryptionConstants.TagLength);

        int ciphertextStart = frameStart + sizeof(int);
        byte[] ciphertext = written.AsSpan(ciphertextStart, plaintext.Length).ToArray();
        byte[] tag = written
            .AsSpan(ciphertextStart + plaintext.Length, EncryptionConstants.TagLength)
            .ToArray();

        byte[] headerHash = SHA256.HashData(written.AsSpan(0, bodyStart + bodyLength));
        byte[] aad =
        [
            .. headerHash,
            .. new byte[EncryptionConstants.FrameSequenceLength],
            EncryptionConstants.FrameTypeData,
        ];

        byte[] decrypted = new byte[plaintext.Length];
        using AesGcm aes = new(aesKey, EncryptionConstants.TagLength);
        aes.Decrypt(nonce, ciphertext, tag, decrypted, aad);

        decrypted.ShouldBe(plaintext);
    }
}
