namespace Serilog.Sinks.File.Encrypt.Tests;

/// <summary>
/// Key loading and key generation for both algorithms: <see cref="EncryptionKey"/>,
/// <see cref="CryptographicUtils.GenerateKeyPair"/> and <see cref="CryptographicUtils.IsAlgorithmSupported"/>.
/// </summary>
public sealed class EncryptionKeyTests
{
    [Fact]
    public void FromPem_MLKem512PublicKey_IsRejected_AsNotSupported()
    {
        Pqc.RequireOrSkip();
        string public512;
        using (MLKem key = MLKem.GenerateKey(MLKemAlgorithm.MLKem512))
        {
            public512 = PqcKeys.ExportPublicPem(key);
        }

        NotSupportedException ex = Should.Throw<NotSupportedException>(() =>
            EncryptionKey.FromPem(public512)
        );
        ex.Message.ShouldContain("ML-KEM-512");
        Should.Throw<NotSupportedException>(() => new EncryptHooks(public512));
    }

    [Fact]
    public void IsAlgorithmSupported_Rsa_IsAlwaysTrue_AndMLKemFollowsThePlatform()
    {
        CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.Rsa).ShouldBeTrue();
        CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768).ShouldBe(MLKem.IsSupported);
        CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem1024).ShouldBe(MLKem.IsSupported);
    }

    [Fact]
    public void IsAlgorithmSupported_UndefinedValue_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() =>
            CryptographicUtils.IsAlgorithmSupported((KeyAlgorithm)99)
        );
    }

    [Fact]
    public void GenerateKeyPair_Rsa_Makes3072BitPemKeys_ThatEncryptHooksAccepts()
    {
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );

        using RSA rsa = RSA.Create();
        rsa.FromString(privateKey);
        rsa.KeySize.ShouldBe(3072);
        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(KeyAlgorithm.Rsa);
    }

    [Theory]
    [InlineData(KeyAlgorithm.MLKem768, "BEGIN PUBLIC KEY", "BEGIN PRIVATE KEY")]
    [InlineData(KeyAlgorithm.MLKem1024, "BEGIN PUBLIC KEY", "BEGIN PRIVATE KEY")]
    public void GenerateKeyPair_MLKem_MakesSpkiPublicAndPkcs8PrivatePem(
        KeyAlgorithm algorithm,
        string publicMarker,
        string privateMarker
    )
    {
        Pqc.RequireOrSkip();

        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);

        publicKey.ShouldContain(publicMarker);
        privateKey.ShouldContain(privateMarker);
        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(algorithm);
    }

    [Fact]
    public void GenerateKeyPair_WithPassphrase_EncryptsThePrivateKey_ForBothAlgorithms()
    {
        Pqc.RequireOrSkip();

        foreach (KeyAlgorithm algorithm in new[] { KeyAlgorithm.Rsa, KeyAlgorithm.MLKem768 })
        {
            (_, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm, "pass phrase");

            CryptographicUtils.IsEncryptedPem(privateKey).ShouldBeTrue();
        }
    }

    [Fact]
    public void EncryptionKey_FromPem_DetectsMLKemFromThePemContents()
    {
        Pqc.RequireOrSkip();

        EncryptionKey
            .FromPem(PqcPublicKeyFixtures.MLKem768Public)
            .Algorithm.ShouldBe(KeyAlgorithm.MLKem768);
        EncryptionKey
            .FromPem(PqcPublicKeyFixtures.MLKem1024Public)
            .Algorithm.ShouldBe(KeyAlgorithm.MLKem1024);

        // A private key works too: only its public part is used.
        EncryptionKey
            .FromPem(PqcPublicKeyFixtures.MLKem768Private)
            .Algorithm.ShouldBe(KeyAlgorithm.MLKem768);
    }

    [Fact]
    public void EncryptionKey_MaxKeyIdLength_Is32ForRsaAnd255ForMLKem()
    {
        Pqc.RequireOrSkip();

        EncryptionKey
            .FromPem(CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa).publicKey)
            .MaxKeyIdLength.ShouldBe(32);
        EncryptionKey.FromPem(PqcPublicKeyFixtures.MLKem768Public).MaxKeyIdLength.ShouldBe(255);
    }

    [Fact]
    public void EncryptionKey_FromPem_MLKem512_IsRejected()
    {
        Pqc.RequireOrSkip();
        using MLKem key = MLKem.GenerateKey(MLKemAlgorithm.MLKem512);

        Should
            .Throw<NotSupportedException>(() => EncryptionKey.FromPem(PqcKeys.ExportPublicPem(key)))
            .Message.ShouldContain("ML-KEM-512");
        Should.Throw<NotSupportedException>(() => EncryptionKey.FromMLKem(key));
    }

    [Fact]
    public void EncryptionKey_FromPem_EncryptedMLKemPrivateKey_IsRejected()
    {
        Pqc.RequireOrSkip();
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768, "pw");

        Should.Throw<CryptographicException>(() => EncryptionKey.FromPem(privateKey));
    }

    [Fact]
    public void EncryptionKey_FromPem_Garbage_ThrowsCryptographicException()
    {
        Should.Throw<CryptographicException>(() => EncryptionKey.FromPem("not a key"));
    }

    [Fact]
    public void EncryptionKey_FromPem_PublicKeyBlockThatIsNotDer_ThrowsCryptographicException()
    {
        // A SEQUENCE that declares 5 content bytes but holds 1.
        string keyText = PemEncoding.WriteString("PUBLIC KEY", [0x30, 0x05, 0x02]);

        Should.Throw<CryptographicException>(() => EncryptionKey.FromPem(keyText));
    }

    [Fact]
    public void EncryptionKey_FromRsa_TooSmall_Throws()
    {
        using RSA small = RSA.Create(1024);

        Should.Throw<CryptographicException>(() => EncryptionKey.FromRsa(small));
    }

    [Fact]
    public void EncryptionKey_FromRsa_AcceptsXmlKeys_ViaFromPem()
    {
        (string publicKey, _) = CryptographicUtils.GenerateRsaKeyPair(format: KeyFormat.Xml);

        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(KeyAlgorithm.Rsa);
    }

    [Fact]
    public void EncryptHooks_MLKemKeyIdOf33Bytes_IsAccepted_ButRsaKeyIdOf33Bytes_IsNot()
    {
        Pqc.RequireOrSkip();
        string longId = new('k', 33);
        (string rsaPublic, _) = CryptographicUtils.GenerateRsaKeyPair();

        Should.NotThrow(() => new EncryptHooks(PqcPublicKeyFixtures.MLKem768Public, longId));
        Should.Throw<ArgumentException>(() => new EncryptHooks(rsaPublic, longId));
    }
}
