namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// ML-KEM support in <see cref="LocalKeyProvider"/>, and tests that pin the exact key bytes the
/// experimental .NET 10 PEM and PKCS#8 APIs produce and the FIPS 203 result of decapsulation.
/// </summary>
public sealed class MLKemKeyProviderTests
{
    private const string Passphrase = "correct horse battery staple";

    // ---------------------------------------------------------------------
    // Pinned key bytes
    // ---------------------------------------------------------------------

    [Fact]
    public void PinnedMLKem768_PrivateKey_ReExportsToTheSameSeedFormPem_AndPublicKey()
    {
        Pqc.RequireOrSkip();
        using MLKem key = PqcKeys.Import(PqcPublicKeyFixtures.MLKem768Private);

        ComparablePem(PqcKeys.ExportPrivatePem(key))
            .ShouldBe(ComparablePem(PqcPublicKeyFixtures.MLKem768Private));
        ComparablePem(PqcKeys.ExportPublicPem(key))
            .ShouldBe(ComparablePem(PqcPublicKeyFixtures.MLKem768Public));
    }

    [Fact]
    public void PinnedMLKem1024_PrivateKey_ReExportsToTheSameSeedFormPem_AndPublicKey()
    {
        Pqc.RequireOrSkip();
        using MLKem key = PqcKeys.Import(PqcPublicKeyFixtures.MLKem1024Private);

        ComparablePem(PqcKeys.ExportPrivatePem(key))
            .ShouldBe(ComparablePem(PqcPublicKeyFixtures.MLKem1024Private));
        ComparablePem(PqcKeys.ExportPublicPem(key))
            .ShouldBe(ComparablePem(PqcPublicKeyFixtures.MLKem1024Public));
    }

    [Fact]
    public void MLKem512Key_IsRejected_AsUnsupported_NotTreatedAsRsa()
    {
        Pqc.RequireOrSkip();
        string private512;
        using (MLKem key = MLKem.GenerateKey(MLKemAlgorithm.MLKem512))
        {
            private512 = PqcKeys.ExportPrivatePem(key);
        }

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("id", private512)
        );
        ex.Message.ShouldContain("ML-KEM-512");
    }

    [Fact]
    public void EncryptedMLKem512Key_IsRejected_AsUnsupported()
    {
        Pqc.RequireOrSkip();
        string private512;
        using (MLKem key = MLKem.GenerateKey(MLKemAlgorithm.MLKem512))
        {
            private512 = PqcKeys.ExportEncryptedPrivatePem(key, Passphrase);
        }

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("id", private512, Passphrase)
        );
        ex.Message.ShouldContain("'id'");
        ex.Message.ShouldContain("ML-KEM-512");
    }

    [Fact]
    public void EmptyKeyList_IsRejected()
    {
        // An empty collection expression would bind to the Dictionary overload, so pass the
        // IEnumerable type explicitly to reach the key-pairs constructor.
        ArgumentException ex = Should.Throw<ArgumentException>(() =>
            new LocalKeyProvider(Array.Empty<KeyValuePair<string, string>>(), null)
        );
        ex.ParamName.ShouldBe("keys");
    }

    [Fact]
    public void SeedFormPkcs8_IsEightySixBytesForMLKem768_NotTheExpandedKey()
    {
        // The seed form keeps private key files small; an expanded-key export would be about 2.4 kB.
        string pem = PqcPublicKeyFixtures.MLKem768Private;
        Convert.FromBase64String(pem[PemEncoding.Find(pem).Base64Data]).Length.ShouldBe(86);
    }

    [Theory]
    [InlineData(KeyAlgorithm.MLKem768)]
    [InlineData(KeyAlgorithm.MLKem1024)]
    public async Task PinnedEncapsulation_DecapsulatesToThePinnedSharedSecret(
        KeyAlgorithm algorithm
    )
    {
        Pqc.RequireOrSkip();
        bool is768 = algorithm == KeyAlgorithm.MLKem768;
        using LocalKeyProvider provider = new(
            "k",
            is768 ? PqcPublicKeyFixtures.MLKem768Private : PqcPublicKeyFixtures.MLKem1024Private
        );
        byte[] encapsulation = Convert.FromBase64String(
            is768
                ? PqcPublicKeyFixtures.MLKem768EncapsulationBase64
                : PqcPublicKeyFixtures.MLKem1024EncapsulationBase64
        );

        byte[] secret = await provider.DecapsulateAsync(
            new KemDecapsulationRequest("k", algorithm, encapsulation),
            TestContext.Current.CancellationToken
        );

        Convert
            .ToHexString(secret)
            .ShouldBe(
                is768
                    ? PqcPublicKeyFixtures.MLKem768SharedSecretHex
                    : PqcPublicKeyFixtures.MLKem1024SharedSecretHex
            );
    }

    // The fixtures are raw string literals, which take the source file's line endings: CRLF in a
    // Windows working tree, LF in git and on Linux. Compare both sides with LF line endings.
    private static string ComparablePem(string pem) => pem.ReplaceLineEndings("\n").Trim();

    // ---------------------------------------------------------------------
    // Provider behavior
    // ---------------------------------------------------------------------

    [Fact]
    public async Task EncryptedPkcs8_WithPassphrase_LoadsAndDecapsulates()
    {
        Pqc.RequireOrSkip();
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768,
            Passphrase
        );
        privateKey.ShouldContain("ENCRYPTED PRIVATE KEY");
        using MLKem recipient = PqcKeys.Import(publicKey);
        recipient.Encapsulate(out byte[] encapsulation, out byte[] expected);

        using LocalKeyProvider provider = new("k", privateKey, Passphrase);
        byte[] secret = await provider.DecapsulateAsync(
            new KemDecapsulationRequest("k", KeyAlgorithm.MLKem768, encapsulation),
            TestContext.Current.CancellationToken
        );

        secret.ShouldBe(expected);
    }

    [Fact]
    public void EncryptedPkcs8_WithWrongPassphrase_Throws()
    {
        Pqc.RequireOrSkip();
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768,
            Passphrase
        );

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("k", privateKey, "wrong")
        );

        // Both algorithms are named, so a wrong passphrase on an ML-KEM key is not reported as an RSA-only failure.
        ex.Message.ShouldContain("neither a valid RSA key");
        ex.Message.ShouldContain("ML-KEM");
    }

    [Fact]
    public void EncryptedPkcs8_WithoutPassphrase_Throws()
    {
        Pqc.RequireOrSkip();
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768,
            Passphrase
        );

        Should.Throw<CryptographicException>(() => new LocalKeyProvider("k", privateKey));
    }

    [Fact]
    public void PublicKeyText_IsRejected_AsNotAPrivateKey()
    {
        Pqc.RequireOrSkip();

        Should
            .Throw<CryptographicException>(() =>
                new LocalKeyProvider("k", PqcPublicKeyFixtures.MLKem768Public)
            )
            .Message.ShouldContain("private key");
    }

    [Fact]
    public async Task RsaAndMLKemKeys_UnderOneKeyId_ServeTheirOwnSessions()
    {
        Pqc.RequireOrSkip();
        (_, string rsaPrivate) = CryptographicUtils.GenerateRsaKeyPair();
        using LocalKeyProvider provider = new(
            [new("id", rsaPrivate), new("id", PqcPublicKeyFixtures.MLKem768Private)],
            null
        );

        (await provider.GetKeySizeAsync("id", TestContext.Current.CancellationToken)).ShouldBe(
            2048
        );
        byte[] secret = await provider.DecapsulateAsync(
            new KemDecapsulationRequest(
                "id",
                KeyAlgorithm.MLKem768,
                Convert.FromBase64String(PqcPublicKeyFixtures.MLKem768EncapsulationBase64)
            ),
            TestContext.Current.CancellationToken
        );
        Convert.ToHexString(secret).ShouldBe(PqcPublicKeyFixtures.MLKem768SharedSecretHex);
    }

    [Fact]
    public void TwoMLKemKeys_UnderOneKeyId_AreRejected()
    {
        Pqc.RequireOrSkip();

        Should.Throw<ArgumentException>(() =>
            new LocalKeyProvider(
                [
                    new("id", PqcPublicKeyFixtures.MLKem768Private),
                    new("id", PqcPublicKeyFixtures.MLKem1024Private),
                ],
                null
            )
        );
    }

    [Fact]
    public async Task UnknownKeyId_Throws_NamingTheKeyId()
    {
        Pqc.RequireOrSkip();
        using LocalKeyProvider provider = new("known", PqcPublicKeyFixtures.MLKem768Private);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            async () =>
                await provider.DecapsulateAsync(
                    new KemDecapsulationRequest("missing", KeyAlgorithm.MLKem768, new byte[1088]),
                    TestContext.Current.CancellationToken
                )
        );
        ex.Message.ShouldContain("missing");
    }

    [Fact]
    public async Task KeyOfAnotherParameterSet_Throws()
    {
        Pqc.RequireOrSkip();
        using LocalKeyProvider provider = new("k", PqcPublicKeyFixtures.MLKem768Private);

        await Should.ThrowAsync<CryptographicException>(async () =>
            await provider.DecapsulateAsync(
                new KemDecapsulationRequest("k", KeyAlgorithm.MLKem1024, new byte[1568]),
                TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task WrongKey_Decapsulates_ToAnUnrelatedSecret_NotAnError()
    {
        // Implicit rejection: this is why the reader needs the header's key check to catch a wrong key.
        Pqc.RequireOrSkip();
        (_, string otherPrivate) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);
        using LocalKeyProvider provider = new("k", otherPrivate);

        byte[] secret = await provider.DecapsulateAsync(
            new KemDecapsulationRequest(
                "k",
                KeyAlgorithm.MLKem768,
                Convert.FromBase64String(PqcPublicKeyFixtures.MLKem768EncapsulationBase64)
            ),
            TestContext.Current.CancellationToken
        );

        secret.Length.ShouldBe(32);
        Convert.ToHexString(secret).ShouldNotBe(PqcPublicKeyFixtures.MLKem768SharedSecretHex);
    }
}
