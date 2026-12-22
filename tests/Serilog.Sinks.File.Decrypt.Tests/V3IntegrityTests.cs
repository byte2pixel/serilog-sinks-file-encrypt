namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// End-to-end integrity tests for the v3 format: the header (suite, key id, extensions, encapsulation,
/// key check) and the frames and seal that bind its hash. Sessions come from the spec-typed V3TestSessionBuilder, not the real writer, so a writer bug cannot hide a reader bug,
/// and a header the writer never emits can be built from the specification.
/// </summary>
public sealed class V3IntegrityTests : IDisposable
{
    private static readonly string[] _messages = ["alpha\n", "beta\n", "gamma\n"];

    private readonly string _publicKey;
    private readonly string _privateKey;
    private readonly MLKem _key;
    private readonly LocalKeyProvider _keys;

    public V3IntegrityTests()
    {
        Pqc.RequireOrSkip();
        (_publicKey, _privateKey) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);
        _key = PqcKeys.Import(_privateKey);
        _keys = new LocalKeyProvider("id", _privateKey);
    }

    public void Dispose()
    {
        _keys.Dispose();
        _key.Dispose();
    }

    // ---------------------------------------------------------------------
    // Header
    // ---------------------------------------------------------------------

    [Fact]
    public async Task EveryHeaderByteFlip_IsRejected_AndNothingIsDecrypted()
    {
        V3TestSessionBuilder.Session session = BuildSession();

        // Byte 8 is the version byte: flipping it makes another version's parser read this header.
        for (int i = CryptographicUtils.MagicBytes.Length + 1; i < session.HeaderLength; i++)
        {
            byte[] tampered = (byte[])session.Bytes.Clone();
            tampered[i] ^= 0x01;

            (string text, DecryptionResult result) = await DecryptAsync(tampered);

            text.ShouldBeEmpty($"flipping header byte {i}");
            result.DecryptedMessages.ShouldBe(0, $"flipping header byte {i}");
        }
    }

    [Fact]
    public async Task WrongKey_FailsAtTheHeader_BeforeAnyFrame()
    {
        byte[] log = BuildSession().Bytes;
        (_, string otherPrivate) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768);
        using LocalKeyProvider wrong = new("id", otherPrivate);

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, wrong, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("key check");

        (string text, DecryptionResult result) = await DecryptAsync(log, wrong);
        text.ShouldBeEmpty();
        result.FailedHeaders.ShouldBe(1);
        result.FailedMessages.ShouldBe(0, "the mismatch is caught at the header, not on a frame");
        result.Sessions.ShouldBeEmpty();
    }

    [Fact]
    public async Task KeyOfAnotherParameterSet_ForTheSameKeyId_IsRejected()
    {
        byte[] log = BuildSession().Bytes;
        (_, string key1024) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem1024);
        using LocalKeyProvider other = new("id", key1024);

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, other, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("decapsulation");
        ex.InnerException!.Message.ShouldContain("MLKem1024");
    }

    [Fact]
    public async Task UnknownKeyId_IsRejected_ReportingNoKey()
    {
        byte[] log = BuildSession(keyId: "not-mapped").Bytes;

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            async () =>
                await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("not-mapped");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1087)]
    [InlineData(1089)]
    [InlineData(1568)] // the ML-KEM-1024 length declared under the ML-KEM-768 suite
    [InlineData(65535)]
    public async Task EncapsulationLength_NotEqualToTheSuites_IsRejected_BeforeReadingIt(
        int declared
    )
    {
        byte[] log = BuildSession(declaredEncapsulationLength: (ushort)declared).Bytes;

        // An InvalidDataException, not an end-of-stream or allocation failure, shows the declared
        // length was compared with the suite before it sized any buffer.
        InvalidDataException ex = await Should.ThrowAsync<InvalidDataException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("Encapsulation length");
    }

    [Fact]
    public async Task UnknownSuite_IsRejected()
    {
        byte[] log = BuildSession(suite: 0x0999).Bytes;

        NotSupportedException ex = await Should.ThrowAsync<NotSupportedException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("0x0999");
    }

    [Fact]
    public async Task KeyIdThatIsNotValidUtf8_IsRejected_AtTheHeader()
    {
        // A key id is looked up by text; bytes that are not UTF-8 must fail rather than be
        // decoded to replacement characters that could match another id.
        V3TestSessionBuilder.Session session = BuildSession();
        byte[] log = (byte[])session.Bytes.Clone();
        log[session.KeyIdLengthOffset + 1] = 0xFF;
        log[session.KeyIdLengthOffset + 2] = 0xFE;

        InvalidDataException ex = await Should.ThrowAsync<InvalidDataException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("UTF-8");
    }

    [Fact]
    public async Task ReservedRsaSuite_IsRejected_AsReserved()
    {
        byte[] log = BuildSession(suite: 0x0001).Bytes;

        NotSupportedException ex = await Should.ThrowAsync<NotSupportedException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("reserved");
    }

    [Fact]
    public async Task UnknownCriticalExtension_IsRejected()
    {
        byte[] extension = V3TestSessionBuilder.Extension(0x8001, [1, 2, 3]);
        byte[] log = BuildSession(extensions: extension).Bytes;

        NotSupportedException ex = await Should.ThrowAsync<NotSupportedException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("0x8001");
    }

    [Fact]
    public async Task UnknownNonCriticalExtension_IsSkipped_AndTheSessionDecrypts()
    {
        byte[] extension =
        [
            .. V3TestSessionBuilder.Extension(0x0001, [9, 9, 9]),
            .. V3TestSessionBuilder.Extension(0x0002, []),
        ];
        byte[] log = BuildSession(extensions: extension).Bytes;

        (string text, DecryptionResult result) = await DecryptAsync(
            log,
            _keys,
            ErrorHandlingMode.ThrowException
        );

        text.ShouldBe(string.Concat(_messages));
        result.Sessions.ShouldHaveSingleItem().SealStatus.ShouldBe(SealStatus.Sealed);
    }

    [Fact]
    public async Task TruncatedExtensionList_IsRejected()
    {
        // Three bytes cannot hold a four-byte extension header.
        byte[] log = BuildSession(extensions: [0x00, 0x01, 0x00]).Bytes;

        InvalidDataException ex = await Should.ThrowAsync<InvalidDataException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
        ex.Message.ShouldContain("extension");
    }

    [Fact]
    public async Task ExtensionDeclaringMoreThanItHolds_IsRejected()
    {
        byte[] extension = [0x00, 0x01, 0x00, 0x09, 0xAA]; // declares 9 value bytes, holds 1
        byte[] log = BuildSession(extensions: extension).Bytes;

        await Should.ThrowAsync<InvalidDataException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException)
        );
    }

    // ---------------------------------------------------------------------
    // Frames and seal
    // ---------------------------------------------------------------------

    [Fact]
    public async Task TamperedFrameCiphertext_FailsAuthentication_AndPoisonsTheSession()
    {
        V3TestSessionBuilder.Session session = BuildSession();
        byte[] tampered = (byte[])session.Bytes.Clone();
        tampered[session.HeaderLength + sizeof(int)] ^= 0x01;

        (string text, DecryptionResult result) = await DecryptAsync(tampered);

        text.ShouldBeEmpty();
        result.FailedMessages.ShouldBe(1);
    }

    [Fact]
    public async Task SwappedFrames_FailAuthentication()
    {
        V3TestSessionBuilder.Session session = BuildSession(messages: ["aaaa\n", "bbbb\n"]);
        int frameSize = sizeof(int) + 5 + 16;
        byte[] swapped = (byte[])session.Bytes.Clone();
        session
            .Bytes.AsSpan(session.HeaderLength + frameSize, frameSize)
            .CopyTo(swapped.AsSpan(session.HeaderLength));
        session
            .Bytes.AsSpan(session.HeaderLength, frameSize)
            .CopyTo(swapped.AsSpan(session.HeaderLength + frameSize));

        (string text, DecryptionResult result) = await DecryptAsync(swapped);

        text.ShouldBeEmpty();
        result.FailedMessages.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task FramesFromAnotherSession_AreRejected_UnderThisSessionsHeader()
    {
        V3TestSessionBuilder.Session victim = BuildSession(messages: ["real\n"]);
        V3TestSessionBuilder.Session other = BuildSession(messages: ["fake\n"], seal: false);
        byte[] spliced =
        [
            .. victim.Bytes[..victim.HeaderLength],
            .. other.Bytes[other.HeaderLength..],
        ];

        (string text, DecryptionResult result) = await DecryptAsync(spliced);

        text.ShouldBeEmpty();
        result.FailedMessages.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task DroppedLastFrame_IsReportedAsTruncation_NamingBothCounts()
    {
        V3TestSessionBuilder.Session session = BuildSession(messages: ["one\n", "two\n"]);
        int frameSize = sizeof(int) + 4 + 16;
        int sealLength = 4 + 8 + 16;
        // Remove the second frame and keep the seal, which still declares two.
        byte[] truncated =
        [
            .. session.Bytes[..(session.HeaderLength + frameSize)],
            .. session.Bytes[^sealLength..],
        ];

        (string text, DecryptionResult result) = await DecryptAsync(truncated);

        text.ShouldBe("one\n");
        SessionResult s = result.Sessions.ShouldHaveSingleItem();
        s.SealStatus.ShouldBe(SealStatus.SealCountMismatch);
        s.DeclaredFrameCount.ShouldBe(2UL);
        s.DecryptedMessages.ShouldBe(1);

        await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(truncated, _keys, ErrorHandlingMode.ThrowException)
        );
    }

    [Fact]
    public async Task MissingSeal_IsUnsealed_AndFatalOnlyWhenSealIsRequired()
    {
        byte[] log = BuildSession(seal: false).Bytes;

        (string text, DecryptionResult result) = await DecryptAsync(log);
        text.ShouldBe(string.Concat(_messages));
        result.Sessions.ShouldHaveSingleItem().SealStatus.ShouldBe(SealStatus.Unsealed);

        await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptAsync(log, _keys, ErrorHandlingMode.ThrowException, requireSealed: true)
        );
    }

    [Fact]
    public async Task TamperedSeal_IsReportedInvalid()
    {
        byte[] log = (byte[])BuildSession().Bytes.Clone();
        log[^1] ^= 0x01;

        (string text, DecryptionResult result) = await DecryptAsync(log);

        text.ShouldBe(string.Concat(_messages));
        result.Sessions.ShouldHaveSingleItem().SealStatus.ShouldBe(SealStatus.SealInvalid);
    }

    [Fact]
    public async Task ReaderAcceptsTheSpecBuilderOutput_ForBothParameterSets()
    {
        foreach (KeyAlgorithm algorithm in new[] { KeyAlgorithm.MLKem768, KeyAlgorithm.MLKem1024 })
        {
            (_, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);
            using MLKem key = PqcKeys.Import(privateKey);
            using LocalKeyProvider keys = new("id", privateKey);
            ushort suite =
                algorithm == KeyAlgorithm.MLKem768
                    ? V3TestSessionBuilder.SuiteMLKem768
                    : V3TestSessionBuilder.SuiteMLKem1024;
            byte[] log = V3TestSessionBuilder.Build(key, suite, "id", _messages).Bytes;

            (string text, DecryptionResult result) = await DecryptAsync(
                log,
                keys,
                ErrorHandlingMode.ThrowException
            );

            text.ShouldBe(string.Concat(_messages));
            result.Sessions.ShouldHaveSingleItem().KeyAlgorithm.ShouldBe(algorithm);
        }
    }

    [Fact]
    public async Task ReaderWithOnlyAnRsaProvider_RejectsAnMLKemSession_WithAClearMessage()
    {
        byte[] log = BuildSession().Bytes;
        (_, string rsaPrivate) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        using LocalKeyProvider rsaOnly = new("id", rsaPrivate);
        using MemoryStream input = new(log);
        using MemoryStream output = new();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            async () =>
                await DecryptionUtils.DecryptLogFileAsync(
                    input,
                    output,
                    new DecryptionOptions
                    {
                        KeyProvider = rsaOnly,
                        ErrorHandlingMode = ErrorHandlingMode.ThrowException,
                    },
                    cancellationToken: TestContext.Current.CancellationToken
                )
        );
        ex.Message.ShouldContain("KemKeyProvider");
    }

    private V3TestSessionBuilder.Session BuildSession(
        string keyId = "id",
        ushort suite = V3TestSessionBuilder.SuiteMLKem768,
        byte[]? extensions = null,
        ushort? declaredEncapsulationLength = null,
        bool seal = true,
        string[]? messages = null
    ) =>
        V3TestSessionBuilder.Build(
            _key,
            suite,
            keyId,
            messages ?? _messages,
            extensions,
            declaredEncapsulationLength,
            seal
        );

    private Task<(string Text, DecryptionResult Result)> DecryptAsync(byte[] log) =>
        DecryptAsync(log, _keys, ErrorHandlingMode.Skip);

    private static async Task<(string Text, DecryptionResult Result)> DecryptAsync(
        byte[] log,
        LocalKeyProvider keys,
        ErrorHandlingMode mode = ErrorHandlingMode.Skip,
        bool requireSealed = false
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
                RequireSealed = requireSealed,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
