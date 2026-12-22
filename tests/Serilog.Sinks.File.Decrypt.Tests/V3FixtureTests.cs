using System.Buffers.Binary;

namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Byte-exact compatibility gate for the frozen v3 fixtures in <c>Fixtures/v3</c>. They pin the v3
/// on-disk format (suite id, key id, extensions, encapsulation, key check, AAD-bound frames, seal).
/// The fixture bytes must never change; see the README in that folder.
/// </summary>
public sealed class V3FixtureTests
{
    [Theory]
    [InlineData("single-session", 1)]
    [InlineData("multi-session", 3)]
    public async Task V3Fixtures_DecryptByteExact_AllSessionsSealed(
        string fixtureName,
        int expectedSessions
    )
    {
        Pqc.RequireOrSkip();
        (string text, DecryptionResult result) = await DecryptFixtureAsync(
            fixtureName,
            "768",
            keyId: ""
        );

        text.ShouldBe(await ExpectedAsync(fixtureName));
        result.FailedMessages.ShouldBe(0);
        result.Sessions.Count.ShouldBe(expectedSessions);
        result.Sessions.ShouldAllBe(s =>
            s.FormatVersion == EncryptionConstants.FormatVersionV3
            && s.KeyAlgorithm == KeyAlgorithm.MLKem768
            && s.SealStatus == SealStatus.Sealed
        );
        result.AllSessionsSealed.ShouldBeTrue();
    }

    [Fact]
    public async Task V3Fixture_WithKeyId_Mlkem1024_DecryptsThroughKeyIdLookupOnly()
    {
        Pqc.RequireOrSkip();
        (string text, DecryptionResult result) = await DecryptFixtureAsync(
            "with-keyid",
            "1024",
            keyId: "fixture-key"
        );

        text.ShouldBe(await ExpectedAsync("with-keyid"));
        SessionResult session = result.Sessions.ShouldHaveSingleItem();
        session.KeyId.ShouldBe("fixture-key");
        session.KeyAlgorithm.ShouldBe(KeyAlgorithm.MLKem1024);
        session.SealStatus.ShouldBe(SealStatus.Sealed);
    }

    [Fact]
    public async Task V3Fixture_UnsealedCrash_DecryptsByteExact_ReportedUnsealed()
    {
        Pqc.RequireOrSkip();
        (string text, DecryptionResult result) = await DecryptFixtureAsync(
            "unsealed-crash",
            "768",
            keyId: ""
        );

        text.ShouldBe(await ExpectedAsync("unsealed-crash"));
        SessionResult session = result.Sessions.ShouldHaveSingleItem();
        session.SealStatus.ShouldBe(SealStatus.Unsealed);
        session.DeclaredFrameCount.ShouldBeNull();
    }

    [Fact]
    public async Task V3Fixture_UnsealedCrash_RequireSealed_ThrowMode_Throws()
    {
        Pqc.RequireOrSkip();
        await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptFixtureAsync("unsealed-crash", "768", keyId: "", requireSealed: true)
        );
    }

    [Fact]
    public void V3Fixture_Header_MatchesTheSpecification_Byte_ForByte()
    {
        // Typed from the specification, not read back through the library: version, suite, key id,
        // no extensions, the 1088-byte ML-KEM-768 encapsulation, the 16-byte key check, then frame one.
        byte[] log = System.IO.File.ReadAllBytes(FixturePath("single-session.log"));

        log.AsSpan(0, 8).ToArray().ShouldBe([0xFF, 0x42, 0x32, 0x50, 0xFF, 0xDA, 0x7E, 0x00]);
        log[8].ShouldBe((byte)0x03);
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(9)).ShouldBe((ushort)0x0101);
        log[11].ShouldBe((byte)0); // empty key id
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(12)).ShouldBe((ushort)0); // no extensions
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(14)).ShouldBe((ushort)1088);
        const int HeaderLength = 8 + 1 + 2 + 1 + 2 + 2 + 1088 + 16;
        int firstFrame = BinaryPrimitives.ReadInt32BigEndian(log.AsSpan(HeaderLength));
        firstFrame.ShouldBe("v3 single message 1\n".Length + 16);
    }

    private static string FixturePath(string fileName) =>
        Path.Join(AppContext.BaseDirectory, "Fixtures", "v3", fileName);

    private static async Task<string> ExpectedAsync(string fixtureName) =>
        await System.IO.File.ReadAllTextAsync(
            FixturePath($"{fixtureName}.expected.txt"),
            TestContext.Current.CancellationToken
        );

    private static async Task<(string Text, DecryptionResult Result)> DecryptFixtureAsync(
        string fixtureName,
        string parameterSet,
        string keyId,
        bool requireSealed = false
    )
    {
        string privateKey = System.IO.File.ReadAllText(
            FixturePath($"fixture-mlkem{parameterSet}-private-key.pem")
        );
        using LocalKeyProvider keys = new(keyId, privateKey);
        await using FileStream input = System.IO.File.OpenRead(FixturePath($"{fixtureName}.log"));
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            input,
            output,
            new DecryptionOptions
            {
                KemKeyProvider = keys,
                ErrorHandlingMode = ErrorHandlingMode.ThrowException,
                RequireSealed = requireSealed,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
