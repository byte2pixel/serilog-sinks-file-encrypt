namespace Serilog.Sinks.File.Encrypt.Tests;

/// <summary>
/// Source: issue #141's re-encryption part, which writes a session without a seal when its source
/// was not verified sealed. <see cref="LogWriter.CloseUnsealed"/> must leave every frame readable and
/// no seal, so the reader reports the session as Unsealed.
/// </summary>
public class LogWriterCloseUnsealedTests
{
    [Fact]
    public async Task CloseUnsealed_KeepsEveryFrameAndWritesNoSeal()
    {
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        string[] lines = ["first\n", "second\n"];
        MemoryStream encrypted = new();
        LogWriter writer = new(encrypted, EncryptionKey.FromPem(publicKey));
        foreach (string line in lines)
        {
            writer.Write(Encoding.UTF8.GetBytes(line));
        }

        writer.CloseUnsealed();

        using LocalKeyProvider provider = new([new("", privateKey)], null);
        using MemoryStream input = new(encrypted.ToArray());
        using MemoryStream output = new();
        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            input,
            output,
            new DecryptionOptions { KeyProvider = provider },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Encoding.UTF8.GetString(output.ToArray()).ShouldBe("first\nsecond\n");
        result.Sessions.Count.ShouldBe(1);
        result.Sessions[0].SealStatus.ShouldBe(SealStatus.Unsealed);
        result.Sessions[0].DecryptedMessages.ShouldBe(lines.Length);
        result.FailedMessages.ShouldBe(0);
    }
}
