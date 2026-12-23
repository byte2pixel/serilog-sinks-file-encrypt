namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Source: issue #141's re-encryption part, which rewrites a log session by session and frame by
/// frame. <see cref="LogReader.DecryptToSinkAsync"/> must hand over each frame on its own, end each
/// session before the next session's first frame, and name each header it could not decrypt.
/// </summary>
public sealed class LogReaderRecordSinkTests : EncryptionTestBase
{
    [Fact]
    public async Task DecryptToSinkAsync_KeepsFrameAndSessionBoundariesInFileOrder()
    {
        MemoryStream input = await CreateEncryptedStreamAsync(["a1\n", "a2\n"]);
        input = await CreateAppendedMemoryStream(input, "b1\n");
        RecordingSink sink = new();

        using LogReader reader = new(input, DecryptOptions);
        await reader.DecryptToSinkAsync(sink, TestContext.Current.CancellationToken);

        sink.Records.ShouldBe([
            "frame a1\n",
            "frame a2\n",
            "end Sealed",
            "frame b1\n",
            "end Sealed",
        ]);
        sink.FailedHeaders.ShouldBeEmpty();
    }

    [Fact]
    public async Task DecryptToSinkAsync_NamesTheOffsetOfAHeaderItCannotDecrypt()
    {
        (string otherPublic, _) = CryptographicUtils.GenerateRsaKeyPair();
        MemoryStream input = await CreateEncryptedStreamAsync(["kept\n"]);
        long otherSessionOffset = input.Length;
        input = await CreateAppendedMemoryStream(
            input,
            "unreadable\n",
            CreateEncryptionOptions(otherPublic)
        );
        RecordingSink sink = new();

        using LogReader reader = new(input, DecryptOptions);
        await reader.DecryptToSinkAsync(sink, TestContext.Current.CancellationToken);

        sink.Records.ShouldBe(["frame kept\n", "end Sealed"]);
        sink.FailedHeaders.ShouldBe([otherSessionOffset]);
    }

    // Copilot's review of the re-encryption pull request: a header cut off by the end of the file
    // was taken for a clean end, so nothing reported the damage.
    [Fact]
    public async Task DecryptToSinkAsync_NamesAHeaderCutOffByTheEndOfTheFile()
    {
        MemoryStream input = await CreateEncryptedStreamAsync(["kept\n"]);
        long cutSessionOffset = input.Length;
        input = await CreateAppendedMemoryStream(input, "cut off\n");
        // The marker (8 bytes), the version byte and part of the key id: a writer stopped mid-header.
        MemoryStream truncated = new(input.ToArray()[..(int)(cutSessionOffset + 20)]);
        RecordingSink sink = new();

        using LogReader reader = new(truncated, DecryptOptions);
        DecryptionResult result = await reader.DecryptToSinkAsync(
            sink,
            TestContext.Current.CancellationToken
        );

        sink.Records.ShouldBe(["frame kept\n", "end Sealed"]);
        sink.FailedHeaders.ShouldBe([cutSessionOffset]);
        result.FailedHeaders.ShouldBe(1);
    }

    // The captain's choice on the review of the re-encryption pull request: strict mode fails a
    // header cut off by the end of the file instead of passing it as a clean end.
    [Fact]
    public async Task DecryptToSinkAsync_InThrowExceptionMode_FailsOnAHeaderCutOffByTheEndOfTheFile()
    {
        MemoryStream input = await CreateEncryptedStreamAsync(["kept\n"]);
        long cutSessionOffset = input.Length;
        input = await CreateAppendedMemoryStream(input, "cut off\n");
        MemoryStream truncated = new(input.ToArray()[..(int)(cutSessionOffset + 20)]);
        DecryptionOptions strict = new()
        {
            KeyProvider = DecryptOptions.KeyProvider,
            ErrorHandlingMode = ErrorHandlingMode.ThrowException,
        };

        using LogReader reader = new(truncated, strict);
        CryptographicException ex = await Should.ThrowAsync<CryptographicException>(() =>
            reader.DecryptToSinkAsync(new RecordingSink(), TestContext.Current.CancellationToken)
        );

        ex.Message.ShouldContain($"position {cutSessionOffset} is cut off");
    }

    private sealed class RecordingSink : IDecryptedRecordSink
    {
        public List<string> Records { get; } = [];
        public List<long> FailedHeaders { get; } = [];

        public ValueTask WriteFrameAsync(
            ReadOnlyMemory<byte> plaintext,
            CancellationToken cancellationToken
        )
        {
            Records.Add("frame " + Encoding.UTF8.GetString(plaintext.Span));
            return ValueTask.CompletedTask;
        }

        public void EndSession(SessionResult session) => Records.Add($"end {session.SealStatus}");

        public void HeaderFailed(long position, string reason) => FailedHeaders.Add(position);
    }
}
