using System.Buffers.Binary;

namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// The hybrid ML-KEM-768 + P-256 suite (0x0201) end to end: two-block key files, the writer's bytes
/// against the written specification, and the rule that a session needs both halves of the key.
/// </summary>
public sealed class V3HybridTests
{
    private const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;

    // Header length with an empty key id: magic | version | suite | kid len | ext len | enc len | enc | key check.
    private const int HeaderLength = 8 + 1 + 2 + 1 + 2 + 2 + 1153 + 16;

    private static readonly string[] _messages = ["first hybrid line\n", "second\n", "third\n"];

    [Fact]
    public async Task HybridKey_RoundTrips_AsV3_ReportingAlgorithmAndSeal()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);

        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "hybrid-key", _messages);
        using LocalKeyProvider keys = new("hybrid-key", privateKey);
        (string text, DecryptionResult result) = await DecryptAsync(log, keys);

        text.ShouldBe(string.Concat(_messages));
        SessionResult session = result.Sessions.ShouldHaveSingleItem();
        session.FormatVersion.ShouldBe(EncryptionConstants.FormatVersionV3);
        session.KeyAlgorithm.ShouldBe(Hybrid);
        session.KeyId.ShouldBe("hybrid-key");
        session.SealStatus.ShouldBe(SealStatus.Sealed);
        session.DeclaredFrameCount.ShouldBe((ulong)_messages.Length);
    }

    [Fact]
    public async Task PassphraseProtectedHybridKey_RoundTrips_AndAWrongPassphraseIsRejected()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            Hybrid,
            "correct horse"
        );
        PemBlockLabels(privateKey).ShouldBe(["ENCRYPTED PRIVATE KEY", "ENCRYPTED PRIVATE KEY"]);

        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "", _messages);
        using LocalKeyProvider keys = new("", privateKey, "correct horse");
        (string text, _) = await DecryptAsync(log, keys);

        text.ShouldBe(string.Concat(_messages));
        Should
            .Throw<CryptographicException>(() => new LocalKeyProvider("", privateKey, "wrong"))
            .Message.ShouldContain("passphrase");
    }

    [Fact]
    public void EncryptHooks_WithHybridKeyText_WritesTheWrittenSpecification()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] log = WriteThroughHooks(
            new EncryptHooks(PqcKeys.HybridPublicPem(mlKem, ecdh), "spec-key"),
            ["spec frame\n"]
        );

        // Parse by the specification: magic | 03 | suite | kid len | kid | ext len | enc len | enc | key check.
        int o = 8;
        log[o++].ShouldBe((byte)3);
        BinaryPrimitives
            .ReadUInt16BigEndian(log.AsSpan(o))
            .ShouldBe(V3TestSessionBuilder.SuiteMLKem768WithECDiffieHellmanP256);
        o += 2;
        int keyIdLength = log[o++];
        Encoding.UTF8.GetString(log, o, keyIdLength).ShouldBe("spec-key");
        o += keyIdLength;
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(o)).ShouldBe((ushort)0);
        o += 2;
        int encapsulationLength = BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(o));
        encapsulationLength.ShouldBe(1088 + 65); // ML-KEM-768 ciphertext, then an uncompressed P-256 point
        o += 2;
        byte[] encapsulation = log[o..(o + encapsulationLength)];
        encapsulation[1088].ShouldBe((byte)0x04);
        o += encapsulationLength;
        byte[] prefixHash = SHA256.HashData(log.AsSpan(0, o));
        byte[] keyCheck = log[o..(o + 16)];
        o += 16;

        byte[] okm = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            V3TestSessionBuilder.DecapsulateHybrid(mlKem, ecdh, encapsulation),
            60,
            salt: [],
            info: [.. Encoding.ASCII.GetBytes(V3TestSessionBuilder.InfoLabel), .. prefixHash]
        );
        keyCheck.ShouldBe(okm[44..60]);

        // First frame: length | ciphertext | tag, AAD = SHA-256(full header) | sequence 0 | type 0.
        int frameLength = BinaryPrimitives.ReadInt32BigEndian(log.AsSpan(o));
        byte[] aad = [.. SHA256.HashData(log.AsSpan(0, o)), 0, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] plaintext = new byte[frameLength - 16];
        using AesGcm aes = new(okm[..32], 16);
        aes.Decrypt(
            okm[32..44],
            log.AsSpan(o + 4, plaintext.Length),
            log.AsSpan(o + 4 + plaintext.Length, 16),
            plaintext,
            aad
        );
        Encoding.UTF8.GetString(plaintext).ShouldBe("spec frame\n");
    }

    [Fact]
    public void EachSession_UsesAFreshEncapsulationAndEphemeralPoint()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);
        EncryptionKey key = EncryptionKey.FromPem(publicKey);

        byte[] first = WriteLog(key, "", ["x\n"]);
        byte[] second = WriteLog(key, "", ["x\n"]);

        // Same plaintext and key id, so any difference after the fixed prefix comes from fresh randomness.
        first.AsSpan(16, 1088).SequenceEqual(second.AsSpan(16, 1088)).ShouldBeFalse();
        first.AsSpan(16 + 1088, 65).SequenceEqual(second.AsSpan(16 + 1088, 65)).ShouldBeFalse();
    }

    public static TheoryData<string> WrongKeys => new() { "other", "other-p256", "other-mlkem" };

    [Theory]
    [MemberData(nameof(WrongKeys))]
    public async Task AKeyMissingEitherRightHalf_FailsAtTheHeader_BeforeAnyFrame(string wrongKey)
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using MLKem otherMLKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman otherEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] log = WriteLog(
            EncryptionKey.FromMLKemWithECDiffieHellman(mlKem, ecdh),
            "id",
            _messages
        );
        string privateKey = wrongKey switch
        {
            "other" => PqcKeys.HybridPrivatePem(otherMLKem, otherEcdh),
            "other-p256" => PqcKeys.HybridPrivatePem(mlKem, otherEcdh),
            _ => PqcKeys.HybridPrivatePem(otherMLKem, ecdh),
        };
        using LocalKeyProvider wrong = new("id", privateKey);

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, wrong)
        );
        ex.Message.ShouldContain("key check");

        (string text, DecryptionResult result) = await DecryptAsync(
            log,
            wrong,
            ErrorHandlingMode.Skip
        );
        text.ShouldBeEmpty();
        result.FailedHeaders.ShouldBe(1);
        result.FailedMessages.ShouldBe(0, "the mismatch is caught at the header, not on a frame");
    }

    [Fact]
    public async Task APureMLKemKey_UnderTheSameKeyId_IsRejected_AsAnotherAlgorithm()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] log = WriteLog(
            EncryptionKey.FromMLKemWithECDiffieHellman(mlKem, ecdh),
            "id",
            _messages
        );
        using LocalKeyProvider mlKemOnly = new("id", PqcKeys.ExportPrivatePem(mlKem));

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, mlKemOnly)
        );
        ex.Message.ShouldContain("decapsulation");
        ex.InnerException!.Message.ShouldContain($"is {KeyAlgorithm.MLKem768},");
        ex.InnerException.Message.ShouldContain($"written with {Hybrid}");
    }

    [Theory]
    [InlineData(0)] // the point's format byte
    [InlineData(1)] // the x-coordinate
    public async Task AnAlteredEphemeralPoint_FailsAtTheHeader(int pointOffset)
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);
        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "", _messages);
        log[16 + 1088 + pointOffset] ^= 0x01;
        using LocalKeyProvider keys = new("", privateKey);

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, keys)
        );
        ex.Message.ShouldContain("decapsulation");

        (string text, DecryptionResult result) = await DecryptAsync(
            log,
            keys,
            ErrorHandlingMode.Skip
        );
        text.ShouldBeEmpty();
        result.FailedHeaders.ShouldBe(1);
    }

    [Theory]
    [InlineData(0)] // the first byte of the ML-KEM-768 ciphertext
    [InlineData(544)]
    [InlineData(1087)] // its last byte, just before the ephemeral point
    public async Task AnAlteredMLKemCiphertext_FailsTheKeyCheck_AtTheHeader(int ciphertextOffset)
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid);
        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "", _messages);
        log[16 + ciphertextOffset] ^= 0x01;
        using LocalKeyProvider keys = new("", privateKey);

        // ML-KEM's implicit rejection turns an altered ciphertext into an unrelated secret instead of
        // an error, and the key schedule also hashes every header byte, so either one alone makes the
        // header's key check fail; this test fails only if both are lost.
        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, keys)
        );
        ex.Message.ShouldContain("key check");

        (string text, DecryptionResult result) = await DecryptAsync(
            log,
            keys,
            ErrorHandlingMode.Skip
        );
        text.ShouldBeEmpty();
        result.FailedHeaders.ShouldBe(1);
        result.FailedMessages.ShouldBe(0, "the alteration is caught at the header, not on a frame");
    }

    [Fact]
    public void HeaderWithAnEmptyKeyId_Is1185Bytes()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);

        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "", ["x\n"]);

        HeaderLength.ShouldBe(1185);
        BinaryPrimitives.ReadInt32BigEndian(log.AsSpan(HeaderLength)).ShouldBe("x\n".Length + 16);
    }

    [Fact]
    public async Task OneProvider_HoldsAHybridKeyAndAnRsaKey_UnderOneKeyId()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string hybridPublic, string hybridPrivate) = CryptographicUtils.GenerateKeyPair(Hybrid);
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        byte[] hybridLog = WriteThroughHooks(new EncryptHooks(hybridPublic, "id"), _messages);
        byte[] rsaLog = WriteThroughHooks(new EncryptHooks(rsaPublic, "id"), _messages);

        using LocalKeyProvider keys = new([new("id", hybridPrivate), new("id", rsaPrivate)], null);
        (string hybridText, DecryptionResult hybridResult) = await DecryptAsync(hybridLog, keys);
        (string rsaText, _) = await DecryptAsync(rsaLog, keys);

        hybridText.ShouldBe(string.Concat(_messages));
        rsaText.ShouldBe(string.Concat(_messages));
        hybridResult.Sessions.ShouldHaveSingleItem().KeyAlgorithm.ShouldBe(Hybrid);
    }

    [Fact]
    public void OneProvider_RejectsAHybridKeyAndAnMLKemKey_UnderOneKeyId()
    {
        Pqc.RequireOrSkip(Hybrid);
        (_, string hybridPrivate) = CryptographicUtils.GenerateKeyPair(Hybrid);
        (_, string mlKemPrivate) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);

        Should
            .Throw<ArgumentException>(() =>
                new LocalKeyProvider([new("id", hybridPrivate), new("id", mlKemPrivate)], null)
            )
            .Message.ShouldContain("'id'");
    }

    [Fact]
    public void LocalKeyProvider_RejectsHybridPublicKeyText_AsAPrivateKey()
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(Hybrid);

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("id", publicKey)
        );
        ex.Message.ShouldContain("private key");
        ex.Message.ShouldContain("'id'");
    }

    [Fact]
    public void LocalKeyProvider_RejectsHybridBlocksInTheOtherOrder_NamingTheKeyId()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        string swapped = ecdh.ExportPkcs8PrivateKeyPem() + "\n" + PqcKeys.ExportPrivatePem(mlKem);

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("rotated", swapped)
        );
        ex.Message.ShouldContain("'rotated'");
        ex.Message.ShouldContain("ML-KEM-768 key first");
    }

    // Without the check, a damaged second block loads the private key as ML-KEM-768 alone.
    [Theory]
    [MemberData(nameof(PqcKeys.HybridKeyDamages), MemberType = typeof(PqcKeys))]
    public void LocalKeyProvider_RejectsADamagedHybridPrivateKey_NamingTheKeyId(string damage) =>
        AssertDamagedPrivateKeyIsRejected(damage, passphrase: null);

    // Encrypted blocks take their own load path, and serilog-encrypt generate writes them by default.
    [Theory]
    [MemberData(nameof(PqcKeys.HybridKeyDamages), MemberType = typeof(PqcKeys))]
    public void LocalKeyProvider_RejectsADamagedEncryptedHybridPrivateKey_NamingTheKeyId(
        string damage
    ) => AssertDamagedPrivateKeyIsRejected(damage, "correct horse");

    private static void AssertDamagedPrivateKeyIsRejected(string damage, string? passphrase)
    {
        Pqc.RequireOrSkip(Hybrid);
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(Hybrid, passphrase);
        string damaged = PqcKeys.DamageHybridKey(privateKey, damage);

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("rotated", damaged, passphrase)
        );
        ex.Message.ShouldContain("'rotated'");
        ex.Message.ShouldContain("Damaged key text");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("correct horse")]
    public async Task HybridKeyFilesCutAfterTheFirstBlock_WriteAndReadAsMLKem768(string? passphrase)
    {
        Pqc.RequireOrSkip(Hybrid);
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            Hybrid,
            passphrase
        );

        byte[] log = WriteLog(
            EncryptionKey.FromPem(PqcKeys.FirstBlock(publicKey)),
            "cut",
            _messages
        );
        using LocalKeyProvider keys = new("cut", PqcKeys.FirstBlock(privateKey), passphrase);
        (string text, DecryptionResult result) = await DecryptAsync(log, keys);

        text.ShouldBe(string.Concat(_messages));
        result.Sessions.ShouldHaveSingleItem().KeyAlgorithm.ShouldBe(KeyAlgorithm.MLKem768);
    }

    // Encrypted blocks hide their algorithms until they are decrypted, so the check after
    // decryption is the only guard here; unencrypted key text is checked by its OIDs first.
    [Theory]
    [InlineData("ML-KEM-1024 + P-256")]
    [InlineData("ML-KEM-768 + P-384")]
    public void LocalKeyProvider_RejectsEncryptedBlocksOfOtherAlgorithms_NamingTheKeyId(
        string layout
    )
    {
        Pqc.RequireOrSkip(Hybrid);
        const string Passphrase = "correct horse";
        using MLKem mlKem = MLKem.GenerateKey(
            layout.StartsWith("ML-KEM-1024", StringComparison.Ordinal)
                ? MLKemAlgorithm.MLKem1024
                : MLKemAlgorithm.MLKem768
        );
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(
            layout.EndsWith("P-384", StringComparison.Ordinal)
                ? ECCurve.NamedCurves.nistP384
                : ECCurve.NamedCurves.nistP256
        );
        string keyText =
            PqcKeys.ExportEncryptedPrivatePem(mlKem, Passphrase)
            + "\n"
            + ecdh.ExportEncryptedPkcs8PrivateKeyPem(Passphrase, PqcKeys.FastPbe);

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("rotated", keyText, Passphrase)
        );
        ex.Message.ShouldContain("'rotated'");
        ex.Message.ShouldContain("ML-KEM-768 key followed by a P-256");
    }

    [Fact]
    public void LocalKeyProvider_RejectsAP256BlockWithTrailingBytes_NamingTheKeyId()
    {
        Pqc.RequireOrSkip(Hybrid);
        using MLKem mlKem = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        string keyText =
            PqcKeys.ExportPrivatePem(mlKem)
            + "\n"
            + PemEncoding.WriteString("PRIVATE KEY", [.. ecdh.ExportPkcs8PrivateKey(), 0x00]);

        CryptographicException ex = Should.Throw<CryptographicException>(() =>
            new LocalKeyProvider("id", keyText)
        );
        ex.Message.ShouldContain("'id'");
        ex.Message.ShouldContain("trailing data");
    }

    // The key-text detection that recognizes hybrid keys also reads RSA keys in these standard
    // forms, which must keep loading as RSA and writing v2.
    [Fact]
    public async Task RsaKeysInSubjectPublicKeyInfoAndPkcs8Pem_StillWriteAndReadAsRsa()
    {
        using RSA rsa = RSA.Create(3072);
        EncryptionKey publicKey = EncryptionKey.FromPem(rsa.ExportSubjectPublicKeyInfoPem());
        publicKey.Algorithm.ShouldBe(KeyAlgorithm.Rsa);

        byte[] log = WriteLog(publicKey, "rsa", _messages);
        using LocalKeyProvider keys = new("rsa", rsa.ExportPkcs8PrivateKeyPem());
        (string text, DecryptionResult result) = await DecryptAsync(log, keys);

        text.ShouldBe(string.Concat(_messages));
        SessionResult session = result.Sessions.ShouldHaveSingleItem();
        session.FormatVersion.ShouldBe(EncryptionConstants.FormatVersionV2);
        session.KeyAlgorithm.ShouldBe(KeyAlgorithm.Rsa);
    }

    private static string[] PemBlockLabels(string keyText) =>
        [
            .. keyText
                .Split('\n')
                .Where(line => line.StartsWith("-----BEGIN ", StringComparison.Ordinal))
                .Select(line => line.Trim()["-----BEGIN ".Length..^"-----".Length]),
        ];

    private static byte[] WriteLog(EncryptionKey key, string keyId, IEnumerable<string> messages)
    {
        using MemoryStream sink = new();
        using (LogWriter writer = new(sink, key, keyId))
        {
            foreach (string message in messages)
            {
                writer.Write(Encoding.UTF8.GetBytes(message));
            }
        }

        return sink.ToArray();
    }

    private static byte[] WriteThroughHooks(EncryptHooks hooks, IEnumerable<string> messages)
    {
        using MemoryStream sink = new();
        using (Stream stream = hooks.OnFileOpened("unused.log", sink, Encoding.UTF8))
        {
            foreach (string message in messages)
            {
                stream.Write(Encoding.UTF8.GetBytes(message));
            }
        }

        return sink.ToArray();
    }

    private static async Task<(string Text, DecryptionResult Result)> DecryptAsync(
        byte[] log,
        LocalKeyProvider keys,
        ErrorHandlingMode mode = ErrorHandlingMode.ThrowException
    )
    {
        using MemoryStream input = new(log);
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            input,
            output,
            new DecryptionOptions
            {
                KeyProvider = keys,
                KemKeyProvider = keys,
                ErrorHandlingMode = mode,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
