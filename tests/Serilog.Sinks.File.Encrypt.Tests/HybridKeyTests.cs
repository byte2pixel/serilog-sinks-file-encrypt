namespace Serilog.Sinks.File.Encrypt.Tests;

/// <summary>
/// Hybrid ML-KEM-768 + P-256 keys on the writing side: key generation as two standard PEM blocks,
/// key loading, and rejection at construction of every other layout of ML-KEM and elliptic-curve blocks.
/// </summary>
public sealed class HybridKeyTests
{
    private const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;
    private const string P256Oid = "1.2.840.10045.3.1.7";

    [Fact]
    public void IsAlgorithmSupported_Hybrid_IsTrue_OnlyWhereAHybridSessionCanBeWritten()
    {
        if (!CryptographicUtils.IsAlgorithmSupported(Hybrid))
        {
            Should.Throw<PlatformNotSupportedException>(() =>
                CryptographicUtils.GenerateKeyPair(Hybrid)
            );
            return;
        }

        // Writing a session runs every primitive the suite needs: ML-KEM-768 and P-256 to
        // encapsulate, and SHA3-256 to combine the two secrets.
        CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768).ShouldBeTrue();
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);
        MemoryStream file = new();
        using (LogWriter writer = new(file, EncryptionKey.FromPem(publicKey)))
        {
            writer.Write("x\n"u8);
        }

        file.ToArray()[9..11].ShouldBe(new byte[] { 0x02, 0x01 }, "the header's suite id");
    }

    [Fact]
    public void GenerateKeyPair_Hybrid_WritesAnMLKem768Block_ThenAP256Block_InEachFile()
    {
        Pqc.RequireOrSkip(Hybrid);

        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        string[] publicBlocks = Blocks(publicKey);
        string[] privateBlocks = Blocks(privateKey);
        publicBlocks.Length.ShouldBe(2);
        privateBlocks.Length.ShouldBe(2);
        publicBlocks.ShouldAllBe(block => block.StartsWith("-----BEGIN PUBLIC KEY-----"));
        privateBlocks.ShouldAllBe(block => block.StartsWith("-----BEGIN PRIVATE KEY-----"));
        using MLKem mlKem = PqcKeys.Import(privateBlocks[0]);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create();
        ecdh.ImportFromPem(privateBlocks[1]);
        mlKem.Algorithm.ShouldBe(MLKemAlgorithm.MLKem768);
        ecdh.ExportParameters(false).Curve.Oid.Value.ShouldBe(P256Oid);

        // Each public block is the public part of the private block in the same position.
        PqcKeys.ExportPublicPem(mlKem).ShouldBe(publicBlocks[0]);
        ecdh.ExportSubjectPublicKeyInfoPem().ShouldBe(publicBlocks[1]);
        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(Hybrid);
    }

    [Fact]
    public void GenerateKeyPair_HybridWithPassphrase_EncryptsBothPrivateBlocks()
    {
        Pqc.RequireOrSkip(Hybrid);

        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid, "s3cret");

        string[] privateBlocks = Blocks(privateKey);
        privateBlocks.Length.ShouldBe(2);
        privateBlocks.ShouldAllBe(block =>
            block.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----")
        );
        using ECDiffieHellman ecdh = ECDiffieHellman.Create();
        ecdh.ImportFromEncryptedPem(privateBlocks[1], "s3cret");
        ecdh.ExportParameters(false).Curve.Oid.Value.ShouldBe(P256Oid);
    }

    [Fact]
    public void GenerateKeyPair_Hybrid_MakesFreshKeysEachCall()
    {
        Pqc.RequireOrSkip(Hybrid);

        (string first, _) = CryptographicUtils.GenerateKeyPair(Hybrid);
        (string second, _) = CryptographicUtils.GenerateKeyPair(Hybrid);

        Blocks(first)[0].ShouldNotBe(Blocks(second)[0]);
        Blocks(first)[1].ShouldNotBe(Blocks(second)[1]);
    }

    [Fact]
    public void FromPem_HybridPrivateKeyText_UsesItsPublicParts()
    {
        Pqc.RequireOrSkip(Hybrid);
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        EncryptionKey.FromPem(privateKey).Algorithm.ShouldBe(Hybrid);
    }

    // A damaged second block must not leave a hybrid key writing as ML-KEM-768 alone.
    [Theory]
    [MemberData(nameof(PqcKeys.HybridKeyDamages), MemberType = typeof(PqcKeys))]
    public void FromPem_AndEncryptHooks_RejectDamagedHybridKeyText(string damage)
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        foreach (
            string damaged in new[] { publicKey, privateKey }.Select(keyText =>
                PqcKeys.DamageHybridKey(keyText, damage)
            )
        )
        {
            Should
                .Throw<CryptographicException>(() => EncryptionKey.FromPem(damaged))
                .Message.ShouldStartWith("Damaged key text");
            Should
                .Throw<CryptographicException>(() => new EncryptHooks(damaged))
                .Message.ShouldStartWith("Damaged key text");
        }
    }

    // The BEGIN line left ahead of the surviving block is the only trace of this damage.
    [Fact]
    public void FromPem_HybridKeyTextWithADamagedFirstBlock_IsReportedAsDamaged()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        foreach (
            string damaged in new[] { publicKey, privateKey }.Select(keyText =>
                keyText.Remove(keyText.IndexOf('\n') + 1, 1)
            )
        )
        {
            Should
                .Throw<CryptographicException>(() => EncryptionKey.FromPem(damaged))
                .Message.ShouldStartWith("Damaged key text");
        }
    }

    // A file cut after its first block is a well-formed ML-KEM-768 key, so nothing can refuse it.
    [Fact]
    public void FromPem_HybridKeyTextCutAfterItsFirstBlock_IsAnMLKem768Key()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        foreach (string keyText in new[] { publicKey, privateKey })
        {
            EncryptionKey
                .FromPem(PqcKeys.FirstBlock(keyText))
                .Algorithm.ShouldBe(KeyAlgorithm.MLKem768);
        }
    }

    // Only what a damaged block would leave behind is refused: PEM allows other text.
    [Fact]
    public void FromPem_HybridKeyTextWithComments_AndCrlfBlankLines_IsStillRead()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);
        string[] blocks = Blocks(publicKey);

        string keyText = $"key of app-2026\r\n{blocks[0]}\r\nP-256 half\r\n{blocks[1]}\r\n\r\n";

        EncryptionKey.FromPem(keyText).Algorithm.ShouldBe(Hybrid);
    }

    public static TheoryData<string> BadLayouts =>
        new()
        {
            "ML-KEM-1024 + P-256",
            "ML-KEM-768 + P-384",
            "P-256 + ML-KEM-768",
            "ML-KEM-768 + P-256 + P-256",
            "P-256 alone",
            "public ML-KEM-768 + private P-256",
        };

    [Theory]
    [MemberData(nameof(BadLayouts))]
    public void FromPem_AndEncryptHooks_RejectOtherBlockLayouts_AtConstruction(string layout)
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem768 = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using MLKem mlKem1024 = MLKem.GenerateKey(MLKemAlgorithm.MLKem1024);
        using ECDiffieHellman p256 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using ECDiffieHellman p384 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP384);
        string keyText = layout switch
        {
            "ML-KEM-1024 + P-256" => Join(PqcKeys.ExportPublicPem(mlKem1024), Spki(p256)),
            "ML-KEM-768 + P-384" => Join(PqcKeys.ExportPublicPem(mlKem768), Spki(p384)),
            "P-256 + ML-KEM-768" => Join(Spki(p256), PqcKeys.ExportPublicPem(mlKem768)),
            "ML-KEM-768 + P-256 + P-256" => Join(
                PqcKeys.ExportPublicPem(mlKem768),
                Spki(p256),
                Spki(p256)
            ),
            "P-256 alone" => Spki(p256),
            _ => Join(PqcKeys.ExportPublicPem(mlKem768), p256.ExportPkcs8PrivateKeyPem()),
        };

        Should
            .Throw<NotSupportedException>(() => EncryptionKey.FromPem(keyText))
            .Message.ShouldContain("ML-KEM-768 + P-256");
        Should.Throw<NotSupportedException>(() => new EncryptHooks(keyText));
    }

    [Fact]
    public void FromMLKemWithECDiffieHellman_AcceptsOnlyMLKem768AndP256()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem768 = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using MLKem mlKem1024 = MLKem.GenerateKey(MLKemAlgorithm.MLKem1024);
        using ECDiffieHellman p256 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using ECDiffieHellman p384 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP384);

        EncryptionKey.FromMLKemWithECDiffieHellman(mlKem768, p256).Algorithm.ShouldBe(Hybrid);
        Should.Throw<NotSupportedException>(() =>
            EncryptionKey.FromMLKemWithECDiffieHellman(mlKem1024, p256)
        );
        Should.Throw<NotSupportedException>(() =>
            EncryptionKey.FromMLKemWithECDiffieHellman(mlKem768, p384)
        );
        Should.Throw<ArgumentNullException>(() =>
            EncryptionKey.FromMLKemWithECDiffieHellman(null!, p256)
        );
        Should.Throw<ArgumentNullException>(() =>
            EncryptionKey.FromMLKemWithECDiffieHellman(mlKem768, null!)
        );
    }

    [Fact]
    public void FromPem_RejectsAP256BlockWithTrailingBytes()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        string keyText =
            PqcKeys.ExportPublicPem(mlKem)
            + "\n"
            + PemEncoding.WriteString("PUBLIC KEY", [.. ecdh.ExportSubjectPublicKeyInfo(), 0x00]);

        Should
            .Throw<CryptographicException>(() => EncryptionKey.FromPem(keyText))
            .Message.ShouldContain("trailing data");
    }

    [Fact]
    public void HybridKey_AllowsKeyIdsUpTo255Bytes()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);

        EncryptionKey.FromPem(publicKey).MaxKeyIdLength.ShouldBe(255);
        Should.NotThrow(() => new EncryptHooks(publicKey, new string('k', 255)));
        Should.Throw<ArgumentException>(() => new EncryptHooks(publicKey, new string('k', 256)));
    }

    private static string Spki(ECDiffieHellman key) => key.ExportSubjectPublicKeyInfoPem();

    private static string Join(params string[] blocks) => string.Join("\n", blocks);

    private static string[] Blocks(string keyText)
    {
        List<string> blocks = [];
        int start = 0;
        while (PemEncoding.TryFind(keyText.AsSpan(start), out PemFields fields))
        {
            blocks.Add(
                keyText[(start + fields.Location.Start.Value)..(start + fields.Location.End.Value)]
            );
            start += fields.Location.End.Value;
        }

        return [.. blocks];
    }
}
