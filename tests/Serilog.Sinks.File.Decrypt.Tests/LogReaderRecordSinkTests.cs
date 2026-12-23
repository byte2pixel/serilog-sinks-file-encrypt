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
