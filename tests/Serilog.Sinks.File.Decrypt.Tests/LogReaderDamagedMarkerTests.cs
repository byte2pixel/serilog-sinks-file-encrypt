namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// What the reader reports for a session whose 8-byte start marker is damaged, or cut off by the end
/// of the file, and for stray bytes in its place. Source: defects found while fixing
/// <c>decrypt --require-sealed</c> for 7.0.0: <see cref="DecryptionResult.AllSessionsSealed"/> was
/// true for these logs, and a marker cut off after four bytes or more passed <c>--strict</c> as well.
/// The reports for a v1 log with a damaged message, and for an input that is no encrypted log, had
/// to stay as they were.
/// </summary>
public sealed class LogReaderDamagedMarkerTests : EncryptionTestBase
{
    private const string Later = "2026-12-23 10:00:00 [INF] after the restart\n";

    // One session shorter and one longer than the 8,192 bytes the search for a header reads at once.
    [Theory]
    [InlineData(1, 0, 8_191)]
    [InlineData(200, 8_193, int.MaxValue)]
    public async Task FirstSession_CountsAsAFailedHeader_AndIsNotAllSealed(
        int messages,
        int minLength,
        int maxLength
    )
    {
        string[] lines =
        [
            .. Enumerable.Range(0, messages).Select(i => $"2026-12-23 [INF] order {i} shipped\n"),
        ];
        byte[] first = CreateEncryptedStream(lines).ToArray();
        first.Length.ShouldBeInRange(minLength, maxLength);
        first.AsSpan(0, CryptographicUtils.MagicBytes.Length).Clear();

        (string text, DecryptionResult result) = await DecryptAsync([
            .. first,
            .. CreateEncryptedStream(Later).ToArray(),
        ]);

        text.ShouldBe(Later);
        result.FailedHeaders.ShouldBe(1);
        result.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Sealed]);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    // The first four marker bytes are enough to end the session before it, so damage in the last
    // four is not reported as data after that session's seal.
    [Fact]
    public async Task LastSession_DamagedInTheSecondHalfOfItsMarker_CountsAsAFailedHeader()
    {
        byte[] last = CreateEncryptedStream("lost\n").ToArray();
        last.AsSpan(sizeof(int), sizeof(int)).Clear();

        (string text, DecryptionResult result) = await DecryptAsync([
            .. CreateEncryptedStream(Later).ToArray(),
            .. last,
        ]);

        text.ShouldBe(Later);
        result.FailedHeaders.ShouldBe(1);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    // Fewer than four bytes are too few for a length prefix, so the reader handles them apart; eight
    // are a whole marker.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    public async Task LastSession_CutOffInsideItsMarker_CountsAsAFailedHeader(int bytesLeft)
    {
        (string text, DecryptionResult result) = await DecryptAsync([
            .. CreateEncryptedStream(Later).ToArray(),
            .. CryptographicUtils.MagicBytes[..bytesLeft],
        ]);

        text.ShouldBe(Later);
        result.FailedHeaders.ShouldBe(1);
        result.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Sealed]);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    // A line break added by another tool, and zeros a file system left after a power loss.
    [Theory]
    [InlineData("\n")]
    [InlineData("\0\0\0")]
    public async Task OneToThreeStrayBytes_AfterTheSeal_MakeItInvalid(string stray)
    {
        (string text, DecryptionResult result) = await DecryptAsync([
            .. CreateEncryptedStream(Later).ToArray(),
            .. Encoding.UTF8.GetBytes(stray),
        ]);

        text.ShouldBe(Later);
        result.FailedHeaders.ShouldBe(0);
        result.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.SealInvalid]);
        result.AllSessionsSealed.ShouldBeFalse();
    }

    // A writer stopped twice: while sealing one session, then while starting the next.
    [Fact]
    public async Task LastSession_CutOffInsideItsMarker_AfterABareSealMarker_CountsAsAFailedHeader()
    {
        byte[] first = CreateEncryptedStream(Later).ToArray();

        (string text, DecryptionResult result) = await DecryptAsync([
            .. first[..^EncryptionConstants.SealRecordRemainderLength],
            .. CryptographicUtils.MagicBytes[..6],
        ]);

        text.ShouldBe(Later);
        result.FailedHeaders.ShouldBe(1);
        result.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Unsealed]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public async Task LastSession_CutOffInsideItsMarker_FailsInThrowExceptionMode(int bytesLeft)
    {
        byte[] first = CreateEncryptedStream(Later).ToArray();
        DecryptionOptions strict = new()
        {
            KeyProvider = DecryptOptions.KeyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
        };

        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(() =>
            DecryptAsync([.. first, .. CryptographicUtils.MagicBytes[..bytesLeft]], strict)
        );

        ex.Message.ShouldContain($"position {first.Length} is cut off");
    }

    [Fact]
    public async Task V1SessionWithADamagedMessage_IsNoFailedHeader_AndStaysAllSealed()
    {
        using var rsa = RSA.Create();
        rsa.FromString(RsaKeyPair.publicKey);
        using MemoryStream log = new();
        V1TestStreamBuilder.WriteSession(log, rsa, "", ["damaged\n"]);
        int lastByteOfTheMessage = (int)log.Length - 1;
        V1TestStreamBuilder.WriteSession(log, rsa, "", [Later]);

        (string text, DecryptionResult result) = await DecryptAsync(
            TestUtils.CorruptData(log.ToArray(), lastByteOfTheMessage)
        );

        text.ShouldBe(Later);
        result.FailedMessages.ShouldBe(1);
        result.FailedHeaders.ShouldBe(0);
        result.AllSessionsSealed.ShouldBeTrue();
    }

    // The second input is shorter than a start marker.
    [Theory]
    [InlineData("2026-12-23 10:00:00 [INF] a log that was never encrypted\n")]
    [InlineData("ready\n")]
    public async Task InputWithoutAnySession_HasNoFailedHeader(string content)
    {
        (_, DecryptionResult result) = await DecryptAsync(Encoding.UTF8.GetBytes(content));

        result.NothingDecrypted.ShouldBeTrue();
        result.FailedHeaders.ShouldBe(0);
    }

    private async Task<(string Text, DecryptionResult Result)> DecryptAsync(
        byte[] log,
        DecryptionOptions? options = null
    )
    {
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            CreateMemoryStream(log),
            output,
            options ?? DecryptOptions,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
