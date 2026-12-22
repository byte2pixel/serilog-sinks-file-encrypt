namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// One file holding v1, v2 and v3 sessions, as a log that survived an RSA-to-ML-KEM key rotation
/// (and an older upgrade) looks. A single provider holds the RSA and the ML-KEM key under one key id.
/// </summary>
public sealed class V3MixedFileTests
{
    [Fact]
    public async Task V1_V2_V3_SessionsInOneFile_AllDecrypt_InOrder_WithTheirVersionsAndAlgorithms()
    {
        Pqc.RequireOrSkip();
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateRsaKeyPair();
        (string kemPublic, string kemPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768
        );

        using MemoryStream file = new();
        using (RSA rsa = RSA.Create())
        {
            rsa.FromString(rsaPublic);
            V1TestStreamBuilder.WriteSession(file, rsa, "shared", ["v1 session\n"]);
            using (
                LogWriter writer = new(
                    new NonClosingStream(file),
                    EncryptionKey.FromRsa(rsa),
                    "shared"
                )
            )
            {
                writer.Write(Encoding.UTF8.GetBytes("v2 session\n"));
            }
        }

        using (
            LogWriter writer = new(
                new NonClosingStream(file),
                EncryptionKey.FromPem(kemPublic),
                "shared"
            )
        )
        {
            writer.Write(Encoding.UTF8.GetBytes("v3 session\n"));
        }

        using LocalKeyProvider keys = new(
            [new("shared", rsaPrivate), new("shared", kemPrivate)],
            null
        );
        file.Position = 0;
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            file,
            output,
            new DecryptionOptions
            {
                KeyProvider = keys,
                KemKeyProvider = keys,
                ErrorHandlingMode = ErrorHandlingMode.ThrowException,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Encoding.UTF8.GetString(output.ToArray()).ShouldBe("v1 session\nv2 session\nv3 session\n");
        result
            .Sessions.Select(s => s.FormatVersion)
            .ShouldBe([
                EncryptionConstants.FormatVersionV1,
                EncryptionConstants.FormatVersionV2,
                EncryptionConstants.FormatVersionV3,
            ]);
        result
            .Sessions.Select(s => s.KeyAlgorithm)
            .ShouldBe([KeyAlgorithm.Rsa, KeyAlgorithm.Rsa, KeyAlgorithm.MLKem768]);
        result
            .Sessions.Select(s => s.SealStatus)
            .ShouldBe([SealStatus.NotApplicable, SealStatus.Sealed, SealStatus.Sealed]);
    }

    [Fact]
    public async Task V3_SessionBetweenTwoV2Sessions_DoesNotDisturbTheirResync()
    {
        Pqc.RequireOrSkip();
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateRsaKeyPair();
        (string kemPublic, string kemPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem1024
        );
        using RSA rsa = RSA.Create();
        rsa.FromString(rsaPublic);

        using MemoryStream file = new();
        foreach (
            (EncryptionKey key, string text) in new[]
            {
                (EncryptionKey.FromRsa(rsa), "first v2\n"),
                (EncryptionKey.FromPem(kemPublic), "middle v3\n"),
                (EncryptionKey.FromRsa(rsa), "last v2\n"),
            }
        )
        {
            using LogWriter writer = new(new NonClosingStream(file), key);
            writer.Write(Encoding.UTF8.GetBytes(text));
        }

        using LocalKeyProvider keys = new([new("", rsaPrivate), new("", kemPrivate)], null);
        file.Position = 0;
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            file,
            output,
            new DecryptionOptions
            {
                KeyProvider = keys,
                KemKeyProvider = keys,
                ErrorHandlingMode = ErrorHandlingMode.ThrowException,
                RequireSealed = true,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Encoding.UTF8.GetString(output.ToArray()).ShouldBe("first v2\nmiddle v3\nlast v2\n");
        result.AllSessionsSealed.ShouldBeTrue();
    }

    /// <summary>
    /// Lets several <see cref="LogWriter"/> instances append sessions to one buffer; the writer disposes its stream on close.
    /// </summary>
    private sealed class NonClosingStream(MemoryStream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            inner.Write(buffer, offset, count);
    }
}
