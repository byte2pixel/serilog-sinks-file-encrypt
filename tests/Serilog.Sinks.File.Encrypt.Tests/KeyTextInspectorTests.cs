namespace Serilog.Sinks.File.Encrypt.Tests;

public class KeyTextInspectorTests
{
    [Fact]
    public void Classify_Pkcs1PublicPem_ReturnsRsaPkcs1Public()
    {
        using RSA rsa = RSA.Create(2048);
        string text = new(PemEncoding.Write("RSA PUBLIC KEY", rsa.ExportRSAPublicKey()));

        KeyTextInspector.Classify(text).ShouldBe(KeyTextKind.RsaPkcs1Public);
    }

    [Fact]
    public void Classify_Pkcs1PrivatePem_ReturnsRsaPkcs1Private()
    {
        using RSA rsa = RSA.Create(2048);
        string text = new(PemEncoding.Write("RSA PRIVATE KEY", rsa.ExportRSAPrivateKey()));

        KeyTextInspector.Classify(text).ShouldBe(KeyTextKind.RsaPkcs1Private);
    }

    [Fact]
    public void Classify_SpkiPublicPem_ReturnsSpkiPublic()
    {
        using RSA rsa = RSA.Create(2048);

        KeyTextInspector
            .Classify(rsa.ExportSubjectPublicKeyInfoPem())
            .ShouldBe(KeyTextKind.SpkiPublic);
    }

    [Fact]
    public void Classify_Pkcs8PrivatePem_ReturnsPkcs8Private()
    {
        using RSA rsa = RSA.Create(2048);

        KeyTextInspector
            .Classify(rsa.ExportPkcs8PrivateKeyPem())
            .ShouldBe(KeyTextKind.Pkcs8Private);
    }

    [Fact]
    public void Classify_EncryptedPkcs8PrivatePem_ReturnsEncryptedPkcs8Private()
    {
        (_, string encryptedPrivateKey) = CryptographicUtils.GenerateRsaKeyPair(
            2048,
            KeyFormat.Pem,
            "correct horse battery staple".AsSpan()
        );

        KeyTextInspector.Classify(encryptedPrivateKey).ShouldBe(KeyTextKind.EncryptedPkcs8Private);
    }

    [Fact]
    public void Classify_XmlPublicKey_ReturnsXml()
    {
        using RSA rsa = RSA.Create(2048);

        KeyTextInspector
            .Classify(rsa.ToXmlString(includePrivateParameters: false))
            .ShouldBe(KeyTextKind.Xml);
    }

    [Fact]
    public void Classify_XmlWithLeadingWhitespace_ReturnsXml()
    {
        KeyTextInspector
            .Classify("\r\n  <RSAKeyValue><Modulus>AQAB</Modulus></RSAKeyValue>")
            .ShouldBe(KeyTextKind.Xml);
    }

    [Fact]
    public void Classify_UnrecognizedText_ReturnsUnknown()
    {
        KeyTextInspector.Classify("this is not a key").ShouldBe(KeyTextKind.Unknown);
    }

    [Fact]
    public void Classify_Null_ThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => KeyTextInspector.Classify(null!));
    }
}
