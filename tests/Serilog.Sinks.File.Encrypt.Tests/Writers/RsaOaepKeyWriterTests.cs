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
        SessionKeyMaterial session = writer.CreateSession();

        // Assert: the body is one RSA block, and decrypting it with the private key yields the AES key
        // followed by the nonce, the same plaintext layout the reader expects.
        session.HeaderBody.Length.ShouldBe(_publicRsa.KeySize / 8);
        session.AesKey.Length.ShouldBe(EncryptionConstants.SessionKeyLength);
        session.Nonce.Length.ShouldBe(EncryptionConstants.NonceLength);

        byte[] payload = _privateRsa.Decrypt(session.HeaderBody, HeaderMetadata.Padding);
        payload.ShouldBe([.. session.AesKey, .. session.Nonce]);
    }

    [Fact]
    public void CreateSession_CreatesFreshKeyMaterialForEachSession()
    {
        // Arrange
        RsaOaepKeyWriter writer = new(_publicRsa);

        // Act
        SessionKeyMaterial first = writer.CreateSession();
        SessionKeyMaterial second = writer.CreateSession();

        // Assert: sessions never share a key or nonce.
        first.AesKey.ShouldNotBe(second.AesKey);
        first.Nonce.ShouldNotBe(second.Nonce);
    }
}
