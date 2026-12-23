namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// What <see cref="ErrorHandlingMode.Skip"/> reports for a session whose 8-byte start marker is
/// damaged. Source: a defect found while fixing <c>decrypt --require-sealed</c> for 7.0.0: such a
/// session was missing from the output while <see cref="DecryptionResult.AllSessionsSealed"/> was
/// true. The reports for a v1 log with a damaged message, and for an input that is no encrypted log,
/// had to stay as they were.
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

    [Fact]
    public async Task InputWithoutAnySession_HasNoFailedHeader()
    {
        (_, DecryptionResult result) = await DecryptAsync(
            Encoding.UTF8.GetBytes("2026-12-23 10:00:00 [INF] a log that was never encrypted\n")
        );

        result.NothingDecrypted.ShouldBeTrue();
        result.FailedHeaders.ShouldBe(0);
    }

    private async Task<(string Text, DecryptionResult Result)> DecryptAsync(byte[] log)
    {
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            CreateMemoryStream(log),
            output,
            DecryptOptions,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return (Encoding.UTF8.GetString(output.ToArray()), result);
    }
}
