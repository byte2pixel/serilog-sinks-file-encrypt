namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// How the reader finds the next session header after data it cannot read. Source: the 7.0.0 release
/// review: the search examined only its first 8 KiB, so sessions further on were lost without a
/// word. The header is found however much unreadable data comes first, at any 64-bit offset.
/// </summary>
public sealed class LogReaderSessionSearchTests : EncryptionTestBase
{
    private const string Later = "2026-12-23 09:00:00 [INF] after the unreadable data\n";

    [Fact]
    public async Task SessionAfterAnUnreadableSpanOver8KiB_IsDecrypted()
    {
        using UnreadablePrefixStream log = new(100_000, CreateEncryptedStream(Later).ToArray());

        string text = await DecryptStreamToStringAsync(log);

        text.ShouldBe(Later);
    }

    // The search starts at offset 1, one byte past the failed read at 0. Its first read is 8,192
    // bytes and each later one adds 8,185 to the 7 kept, so an 8-byte header marker at 8,186 to
    // 8,192 straddles the first two reads and one at 16,371 to 16,377 the next two.
    public static TheoryData<int> SplitHeaderOffsets =>
        [.. Enumerable.Range(8_186, 7), .. Enumerable.Range(16_371, 7)];

    [Theory]
    [MemberData(nameof(SplitHeaderOffsets))]
    public async Task HeaderSplitAcrossTwoReadsOfTheSearch_IsFound(int headerOffset)
    {
        using UnreadablePrefixStream log = new(
            headerOffset,
            CreateEncryptedStream(Later).ToArray()
        );

        string text = await DecryptStreamToStringAsync(log);

        text.ShouldBe(Later);
    }

    // A seekable stream such as a cloud blob's may return fewer bytes than asked.
    [Fact]
    public async Task StreamReturningFewerBytesThanAMarker_StillFindsTheSession()
    {
        using UnreadablePrefixStream log = new(
            10_000,
            CreateEncryptedStream(Later).ToArray(),
            maxRead: 5
        );

        string text = await DecryptStreamToStringAsync(log);

        text.ShouldBe(Later);
    }

    [Fact]
    public async Task SessionPast2GiB_IsDecrypted()
    {
        using UnreadablePrefixStream log = new(
            int.MaxValue + 100L,
            CreateEncryptedStream(Later).ToArray()
        );

        string text = await DecryptStreamToStringAsync(log);

        text.ShouldBe(Later);
    }

    [Fact]
    public async Task MixedRsaAndHybridLog_WithOnlyTheHybridKey_GivesEveryLaterMessage()
    {
        const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;
        Pqc.RequireOrSkip(Hybrid);
        (string hybridPublic, string hybridPrivate) = CryptographicUtils.GenerateKeyPair(Hybrid);
        byte[] rsaSession = CreateEncryptedStream(Lines("before rotation")).ToArray();
        rsaSession.Length.ShouldBeGreaterThan(8_192);
        string[] later = Lines("after rotation");
        using MemoryStream hybridSession = new();
        using (LogWriter writer = new(hybridSession, EncryptionKey.FromPem(hybridPublic)))
        {
            foreach (string line in later)
            {
                writer.Write(Encoding.UTF8.GetBytes(line));
            }
        }

        using LocalKeyProvider keys = new("", hybridPrivate);
        using MemoryStream log = new([.. rsaSession, .. hybridSession.ToArray()]);
        using MemoryStream output = new();

        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            log,
            output,
            new DecryptionOptions { KemKeyProvider = keys },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Encoding.UTF8.GetString(output.ToArray()).ShouldBe(string.Concat(later));
        result.DecryptedMessages.ShouldBe(200);
        result.FailedHeaders.ShouldBe(1);
    }

    private static string[] Lines(string phase) =>
        [.. Enumerable.Range(0, 200).Select(i => $"2026-12-23 [INF] {phase}: order {i} shipped\n")];

    /// <summary>
    /// A read-only log of <c>prefix</c> zero bytes followed by <c>tail</c>, as a file system can
    /// leave after a power loss. The zeros are generated, so a prefix past 2 GiB costs no memory.
    /// <c>maxRead</c> caps what one read returns.
    /// </summary>
    private sealed class UnreadablePrefixStream(
        long prefix,
        byte[] tail,
        int maxRead = int.MaxValue
    ) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => prefix + tail.Length;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = (int)Math.Clamp(Length - Position, 0, Math.Min(count, maxRead));
            Span<byte> target = buffer.AsSpan(offset, read);
            int zeros = (int)Math.Clamp(prefix - Position, 0, read);
            target[..zeros].Clear();
            if (zeros < read)
            {
                tail.AsSpan((int)(Position + zeros - prefix), read - zeros).CopyTo(target[zeros..]);
            }

            Position += read;
            return read;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
