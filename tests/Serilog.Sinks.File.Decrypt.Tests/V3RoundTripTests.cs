using System.Buffers.Binary;

namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Round trips for the v3 (ML-KEM) format, and proof that the real writer's bytes follow the written
/// format specification, checked with a reader typed from that specification (<see cref="V3TestSessionBuilder"/>).
/// </summary>
public sealed class V3RoundTripTests
{
    private static readonly string[] _messages = ["first v3 line\n", "second v3 line\n", "third\n"];

    public static TheoryData<KeyAlgorithm> Algorithms =>
        new() { KeyAlgorithm.MLKem768, KeyAlgorithm.MLKem1024 };

    [Theory]
    [MemberData(nameof(Algorithms))]
    public async Task MLKemKey_RoundTrips_AsV3_ReportingAlgorithmAndSeal(KeyAlgorithm algorithm)
    {
        Pqc.RequireOrSkip();
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);

        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "rotating-key", _messages);
        (string text, DecryptionResult result) = await DecryptAsync(
            log,
            "rotating-key",
            privateKey
        );

        text.ShouldBe(string.Concat(_messages));
        SessionResult session = result.Sessions.ShouldHaveSingleItem();
        session.FormatVersion.ShouldBe(EncryptionConstants.FormatVersionV3);
        session.KeyAlgorithm.ShouldBe(algorithm);
        session.KeyId.ShouldBe("rotating-key");
        session.SealStatus.ShouldBe(SealStatus.Sealed);
        session.DeclaredFrameCount.ShouldBe((ulong)_messages.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(255)]
    public async Task V3_KeyIdsOfAnyLength_UpTo255Bytes_RoundTrip(int keyIdLength)
    {
        Pqc.RequireOrSkip();
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768
        );
        string keyId = new('x', keyIdLength);

        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), keyId, _messages);
        (string text, DecryptionResult result) = await DecryptAsync(log, keyId, privateKey);

        text.ShouldBe(string.Concat(_messages));
        result.Sessions.ShouldHaveSingleItem().KeyId.ShouldBe(keyId);
    }

    [Fact]
    public void V3_KeyIdLongerThan255Bytes_IsRejected_AtConstruction()
    {
        Pqc.RequireOrSkip();
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);

        Should
            .Throw<ArgumentException>(() => new EncryptHooks(publicKey, new string('k', 256)))
            .Message.ShouldContain("Maximum length is 255 bytes");
    }

    [Fact]
    public async Task EncryptHooks_WithMLKemPublicKeyText_WritesV3_AndRsaKeyStillWritesV2()
    {
        Pqc.RequireOrSkip();
        (string kemPublic, string kemPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem1024
        );
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );

        byte[] kemLog = WriteThroughHooks(new EncryptHooks(kemPublic, "id"));
        byte[] rsaLog = WriteThroughHooks(new EncryptHooks(rsaPublic, "id"));

        kemLog[CryptographicUtils.MagicBytes.Length].ShouldBe(EncryptionConstants.FormatVersionV3);
        rsaLog[CryptographicUtils.MagicBytes.Length].ShouldBe(EncryptionConstants.FormatVersionV2);

        // One provider holds both keys under one id and reads both logs.
        using LocalKeyProvider keys = new([new("id", kemPrivate), new("id", rsaPrivate)], null);
        (string kemText, DecryptionResult kemResult) = await DecryptAsync(kemLog, keys);
        (string rsaText, DecryptionResult rsaResult) = await DecryptAsync(rsaLog, keys);

        kemText.ShouldBe(string.Concat(_messages));
        rsaText.ShouldBe(string.Concat(_messages));
        kemResult.Sessions.ShouldHaveSingleItem().KeyAlgorithm.ShouldBe(KeyAlgorithm.MLKem1024);
        rsaResult.Sessions.ShouldHaveSingleItem().KeyAlgorithm.ShouldBe(KeyAlgorithm.Rsa);
    }

    [Fact]
    public async Task EncryptionKey_FromMLKem_UsesOnlyThePublicPart_AndSurvivesDisposal()
    {
        Pqc.RequireOrSkip();
        EncryptionKey encryptionKey;
        string privateKey;
        using (MLKem key = MLKem.GenerateKey(MLKemAlgorithm.MLKem768))
        {
            encryptionKey = EncryptionKey.FromMLKem(key);
            privateKey = PqcKeys.ExportPrivatePem(key);
        }

        byte[] log = WriteLog(encryptionKey, "", _messages);
        (string text, _) = await DecryptAsync(log, "", privateKey);

        text.ShouldBe(string.Concat(_messages));
        encryptionKey.Algorithm.ShouldBe(KeyAlgorithm.MLKem768);
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void RealWriterBytes_FollowTheWrittenSpecification(KeyAlgorithm algorithm)
    {
        Pqc.RequireOrSkip();
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);
        using MLKem key = PqcKeys.Import(privateKey);
        byte[] log = WriteLog(EncryptionKey.FromPem(publicKey), "spec-key", ["spec frame\n"]);

        // Parse by the specification: magic | 03 | suite | kid len | kid | ext len | enc len | enc | key check.
        int o = 8;
        log[o++].ShouldBe((byte)3);
        ushort suite = BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(o));
        suite.ShouldBe(
            algorithm == KeyAlgorithm.MLKem768
                ? V3TestSessionBuilder.SuiteMLKem768
                : V3TestSessionBuilder.SuiteMLKem1024
        );
        o += 2;
        int keyIdLength = log[o++];
        Encoding.UTF8.GetString(log, o, keyIdLength).ShouldBe("spec-key");
        o += keyIdLength;
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(o)).ShouldBe((ushort)0); // writers emit no extensions
        o += 2;
        int encapsulationLength = BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(o));
        encapsulationLength.ShouldBe(algorithm == KeyAlgorithm.MLKem768 ? 1088 : 1568);
        o += 2;
        byte[] encapsulation = log[o..(o + encapsulationLength)];
        o += encapsulationLength;
        byte[] prefixHash = SHA256.HashData(log.AsSpan(0, o));
        byte[] keyCheck = log[o..(o + 16)];
        o += 16;

        byte[] okm = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            key.Decapsulate(encapsulation),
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
    public void EachSession_UsesAFreshEncapsulationAndKey()
    {
        Pqc.RequireOrSkip();
        (string publicKey, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);
        EncryptionKey key = EncryptionKey.FromPem(publicKey);

        byte[] first = WriteLog(key, "", ["x\n"]);
        byte[] second = WriteLog(key, "", ["x\n"]);

        // Same plaintext and key id, so any difference after the fixed prefix comes from fresh randomness.
        first.AsSpan(15, 1088).SequenceEqual(second.AsSpan(15, 1088)).ShouldBeFalse();
    }

    [Fact]
    public void EncryptHooks_OnThisPlatform_ConstructsMLKemKey_OrReportsPlatformNotSupported()
    {
        // Runs on every platform: where ML-KEM exists the hook is built, where it does not the
        // failure is the documented one and happens at construction, not on the first write.
        string publicKey = PqcPublicKeyFixtures.MLKem768Public;
        if (CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768))
        {
            Should.NotThrow(() => new EncryptHooks(publicKey));
        }
        else
        {
            Should.Throw<PlatformNotSupportedException>(() => new EncryptHooks(publicKey));
        }
    }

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

    private static byte[] WriteThroughHooks(EncryptHooks hooks)
    {
        using MemoryStream sink = new();
        using (Stream stream = hooks.OnFileOpened("unused.log", sink, Encoding.UTF8))
        {
            foreach (string message in _messages)
            {
                stream.Write(Encoding.UTF8.GetBytes(message));
            }
        }

        return sink.ToArray();
    }

    private static async Task<(string Text, DecryptionResult Result)> DecryptAsync(
        byte[] log,
        string keyId,
        string privateKey
    )
    {
        using LocalKeyProvider keys = new(keyId, privateKey);
        return await DecryptAsync(log, keys);
    }

    private static async Task<(string Text, DecryptionResult Result)> DecryptAsync(
        byte[] log,
        LocalKeyProvider keys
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
                ErrorHandlingMode = ErrorHandlingMode.ThrowException,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
