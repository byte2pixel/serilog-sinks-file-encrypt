using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Tests;

public class RsaOaepKeyWriterTests : IDisposable
{
    private readonly RSA _publicRsa = RSA.Create();
    private readonly RSA _privateRsa = RSA.Create();

    public RsaOaepKeyWriterTests()
    {
        (string publicKey, string privateKey) keyPair = CryptographicUtils.GenerateRsaKeyPair(
            format: KeyFormat.Xml
        );
        _publicRsa.FromString(keyPair.publicKey);
        _privateRsa.FromString(keyPair.privateKey);
    }

    public void Dispose()
    {
        _publicRsa.Dispose();
        _privateRsa.Dispose();
    }

    [Fact]
    public void CreateSession_ProtectsKeyAndNonceForTheReader()
    {
        // Arrange
        RsaOaepKeyWriter writer = new(_publicRsa);

        // Act
        SessionKeyMaterial session = writer.CreateSession("");

        // Assert: the body is the 32-byte key id field and one RSA block, and decrypting the block with
        // the private key yields the AES key followed by the nonce, the layout the reader expects.
        session.HeaderBody.Length.ShouldBe(HeaderMetadata.KeyIdLength + _publicRsa.KeySize / 8);
        session.AesKey.Length.ShouldBe(EncryptionConstants.SessionKeyLength);
        session.Nonce.Length.ShouldBe(EncryptionConstants.NonceLength);

        byte[] payload = _privateRsa.Decrypt(
            session.HeaderBody[HeaderMetadata.KeyIdLength..],
            HeaderMetadata.Padding
        );
        payload.ShouldBe([.. session.AesKey, .. session.Nonce]);
    }

    [Fact]
    public void CreateSession_CreatesFreshKeyMaterialForEachSession()
    {
        // Arrange
        RsaOaepKeyWriter writer = new(_publicRsa);

        // Act
        SessionKeyMaterial first = writer.CreateSession("");
        SessionKeyMaterial second = writer.CreateSession("");

        // Assert: sessions never share a key or nonce.
        first.AesKey.ShouldNotBe(second.AesKey);
        first.Nonce.ShouldNotBe(second.Nonce);
    }

    [Fact]
    public void CreateSession_PadsKeyIdToThirtyTwoBytes()
    {
        // Arrange
        RsaOaepKeyWriter writer = new(_publicRsa);

        // Act
        SessionKeyMaterial session = writer.CreateSession("TestKeyId");

        // Assert: v1/v2 store the key id zero-padded in a fixed 32-byte field.
        byte[] expected = new byte[HeaderMetadata.KeyIdLength];
        Encoding.UTF8.GetBytes("TestKeyId").CopyTo(expected, 0);
        session.HeaderBody[..HeaderMetadata.KeyIdLength].ShouldBe(expected);
    }

    [Fact]
    public void CreateSession_WithKeyIdLongerThanThirtyTwoBytes_Throws()
    {
        // Arrange
        RsaOaepKeyWriter writer = new(_publicRsa);
        string keyId = new('A', HeaderMetadata.KeyIdLength + 1);

        // Act & Assert
        Should
            .Throw<InvalidOperationException>(() => writer.CreateSession(keyId))
            .Message.ShouldContain(
                "KeyId is too long for the header format. Maximum length is 32 bytes, but was 33 bytes."
            );
    }
}
