namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Byte-exact compatibility gate for the frozen v2 fixtures in <c>Fixtures/v2</c>, written by the
/// v6.0.0 writer. They pin the v2 on-disk format (AAD-bound frames, end-of-log seal, key id header).
/// The fixture bytes must never change; see the README in that folder.
/// </summary>
public sealed class V2FixtureTests
{
    [Theory]
    [InlineData("single-session", 1)]
    [InlineData("multi-session", 3)]
    public async Task V2Fixtures_DecryptByteExact_AllSessionsSealed(
        string fixtureName,
        int expectedSessions
    )
    {
        using LocalKeyProvider keyProvider = CreateFixtureKeyProvider();
        DecryptionOptions options = new()
        {
            KeyProvider = keyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
        };

        await using FileStream input = System.IO.File.OpenRead(FixturePath($"{fixtureName}.log"));
        (string text, DecryptionResult result) = await DecryptWithResultAsync(input, options);

        string expected = await System.IO.File.ReadAllTextAsync(
            FixturePath($"{fixtureName}.expected.txt"),
            TestContext.Current.CancellationToken
        );
        text.ShouldBe(expected);
        result.FailedMessages.ShouldBe(0);
        result.Sessions.Count.ShouldBe(expectedSessions);
        result.Sessions.ShouldAllBe(s =>
            s.FormatVersion == EncryptionConstants.FormatVersionV2
            && s.SealStatus == SealStatus.Sealed
        );
        result.AllSessionsSealed.ShouldBeTrue();
        result.UnsealedSessions.ShouldBe(0);
    }

    [Fact]
    public async Task V2Fixture_WithKeyId_DecryptsThroughKeyIdLookupOnly()
    {
        // Only the key id entry is mapped, so decryption succeeds only if the header's key id
        // is used to select the private key.
        using LocalKeyProvider keyProvider = CreateFixtureKeyProvider(keyId: "fixture-key");
        DecryptionOptions options = new()
        {
            KeyProvider = keyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
        };

        await using FileStream input = System.IO.File.OpenRead(FixturePath("with-keyid.log"));
        (string text, DecryptionResult result) = await DecryptWithResultAsync(input, options);

        string expected = await System.IO.File.ReadAllTextAsync(
            FixturePath("with-keyid.expected.txt"),
            TestContext.Current.CancellationToken
        );
        text.ShouldBe(expected);
        result.Sessions.Count.ShouldBe(1);
        result.Sessions[0].SealStatus.ShouldBe(SealStatus.Sealed);
    }

    [Fact]
    public async Task V2Fixture_UnsealedCrash_DecryptsByteExact_ReportedUnsealed()
    {
        using LocalKeyProvider keyProvider = CreateFixtureKeyProvider();
        DecryptionOptions options = new()
        {
            KeyProvider = keyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
        };

        await using FileStream input = System.IO.File.OpenRead(FixturePath("unsealed-crash.log"));
        (string text, DecryptionResult result) = await DecryptWithResultAsync(input, options);

        string expected = await System.IO.File.ReadAllTextAsync(
            FixturePath("unsealed-crash.expected.txt"),
            TestContext.Current.CancellationToken
        );
        text.ShouldBe(expected);
        result.FailedMessages.ShouldBe(0);
        result.Sessions.Count.ShouldBe(1);
        result.Sessions[0].SealStatus.ShouldBe(SealStatus.Unsealed);
        result.Sessions[0].DeclaredFrameCount.ShouldBeNull();
        result.UnsealedSessions.ShouldBe(1);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    [Fact]
    public async Task V2Fixture_UnsealedCrash_RequireSealed_ThrowMode_Throws()
    {
        using LocalKeyProvider keyProvider = CreateFixtureKeyProvider();
        DecryptionOptions options = new()
        {
            KeyProvider = keyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
            RequireSealed = true,
        };

        await using FileStream input = System.IO.File.OpenRead(FixturePath("unsealed-crash.log"));
        await Should.ThrowAsync<CryptographicException>(async () =>
            await DecryptWithResultAsync(input, options)
        );
    }

    private static string FixturePath(string fileName) =>
        Path.Join(AppContext.BaseDirectory, "Fixtures", "v2", fileName);

    private static LocalKeyProvider CreateFixtureKeyProvider(string keyId = "")
    {
        string privateKey = System.IO.File.ReadAllText(FixturePath("fixture-private-key.pem"));
        return new LocalKeyProvider(new Dictionary<string, string> { { keyId, privateKey } });
    }

    private static async Task<(string Text, DecryptionResult Result)> DecryptWithResultAsync(
        Stream input,
        DecryptionOptions options
    )
    {
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            input,
            output,
            options,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
