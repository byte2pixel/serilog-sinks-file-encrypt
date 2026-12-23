namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Tests for the computed signals on <see cref="DecryptionResult"/>:
/// <see cref="DecryptionResult.NothingDecrypted"/> (#84) and
/// <see cref="DecryptionResult.AllSessionsSealed"/> (#83, and #111 for an empty result).
/// </summary>
public sealed class DecryptionResultTests : EncryptionTestBase
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(1, 5, false)]
    public void NothingDecrypted_ReflectsSessionAndMessageCounts(
        int sessions,
        int messages,
        bool expected
    )
    {
        DecryptionResult result = new()
        {
            DecryptedSessions = sessions,
            DecryptedMessages = messages,
        };

        result.NothingDecrypted.ShouldBe(expected);
    }

    [Fact]
    public void NothingDecrypted_TrueEvenWithRecordedFailures()
    {
        DecryptionResult result = new() { FailedHeaders = 2, FailedMessages = 3 };

        result.NothingDecrypted.ShouldBeTrue();
    }

    [Fact]
    public void AllSessionsSealed_FalseWhenNoSessions()
    {
        DecryptionResult result = new();

        result.AllSessionsSealed.ShouldBeFalse();
    }

    [Theory]
    [InlineData(SealStatus.Sealed, true)]
    [InlineData(SealStatus.NotApplicable, true)]
    [InlineData(SealStatus.Unsealed, false)]
    [InlineData(SealStatus.SealCountMismatch, false)]
    [InlineData(SealStatus.SealInvalid, false)]
    public void AllSessionsSealed_ReflectsSealStatus(SealStatus status, bool expected)
    {
        DecryptionResult result = new()
        {
            Sessions =
            [
                new SessionResult
                {
                    Index = 0,
                    FormatVersion = 2,
                    SealStatus = status,
                },
            ],
        };

        result.AllSessionsSealed.ShouldBe(expected);
    }

    [Fact]
    public async Task AllSessionsSealed_FalseWhenASessionHeaderFailed()
    {
        // Source: a defect found in the 7.0.0 acceptance run. A log rotated to a key this reader
        // does not have passed as all sealed with the second session missing from the output.
        MemoryStream log = await CreateEncryptedStreamAsync("before the rotation\n");
        (string rotatedPublicKey, _) = CryptographicUtils.GenerateRsaKeyPair();
        await CreateAppendedMemoryStream(
            log,
            "after the rotation\n",
            CreateEncryptionOptions(rotatedPublicKey, "rotated")
        );
        using var output = new MemoryStream();
        using var reader = new LogReader(log, DecryptOptions);

        DecryptionResult result = await reader.DecryptToStreamAsync(
            output,
            TestContext.Current.CancellationToken
        );

        result.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Sealed]);
        result.FailedHeaders.ShouldBe(1);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    [Fact]
    public async Task SkipMode_WrongKey_ReportsNothingDecrypted()
    {
        // Arrange — encrypt with the test base key, decrypt with a different key
        MemoryStream encryptedStream = await CreateEncryptedStreamAsync("secret message");
        (_, string wrongPrivateKey) = CryptographicUtils.GenerateRsaKeyPair(format: KeyFormat.Pem);
        using var output = new MemoryStream();
        var options = new DecryptionOptions
        {
            KeyProvider = new LocalKeyProvider("", wrongPrivateKey),
            ErrorHandlingMode = ErrorHandlingMode.Skip,
        };
        using var reader = new LogReader(encryptedStream, options);

        // Act
        DecryptionResult result = await reader.DecryptToStreamAsync(
            output,
            TestContext.Current.CancellationToken
        );

        // Assert — the empty-output signal library callers can react to
        result.NothingDecrypted.ShouldBeTrue();
        result.FailedHeaders.ShouldBeGreaterThan(0);
        output.Length.ShouldBe(0);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    [Fact]
    public async Task SkipMode_EmptyStream_ReportsNothingDecrypted()
    {
        // Arrange
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        var options = new DecryptionOptions
        {
            KeyProvider = DecryptOptions.KeyProvider,
            ErrorHandlingMode = ErrorHandlingMode.Skip,
        };
        using var reader = new LogReader(input, options);

        // Act
        DecryptionResult result = await reader.DecryptToStreamAsync(
            output,
            TestContext.Current.CancellationToken
        );

        // Assert
        result.NothingDecrypted.ShouldBeTrue();
        result.FailedHeaders.ShouldBe(0);
        result.FailedMessages.ShouldBe(0);
    }
}
