using System.Text.Json;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs <c>decrypt --strict</c> through the configured command app over three logs whose second one
/// cannot be opened. Source: a defect found while fixing damaged start markers for 7.0.0: such a log
/// ended the whole run, so the third log was never read and no summary or JSON report was written.
/// </summary>
public sealed class StrictRunCommandLineTests : CliIntegrationTestBase
{
    private const string KeyId = "app-2026";
    private const string LastLine = "2026-12-03 09:00:00 [INF] Third day\n";

    private readonly MockFileSystem _fileSystem;
    private readonly EncryptionKey _key;

    public StrictRunCommandLineTests()
        : this(new MockFileSystem()) { }

    private StrictRunCommandLineTests(MockFileSystem fileSystem)
        : base(fileSystem)
    {
        _fileSystem = fileSystem;
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        _key = EncryptionKey.FromPem(publicKey);
        _fileSystem.AddFile("private.pem", new MockFileData(privateKey));
    }

    [Fact]
    public async Task UnknownFormatVersion_FailsOnlyThatFile_AndReportsTheRun()
    {
        byte[] log = Session("2026-12-02 09:00:00 [INF] Second day\n", KeyId);
        log[CryptographicUtils.MagicBytes.Length] = 9;

        await RunFailsOnlyTheSecondLogAsync(log, "Unsupported encryption version");
    }

    [Fact]
    public async Task KeyIdWithoutAKey_FailsOnlyThatFile_AndReportsTheRun()
    {
        byte[] log = Session("2026-12-02 09:00:00 [INF] Second day\n", "app-2027");

        await RunFailsOnlyTheSecondLogAsync(log, "No private key found");
    }

    private async Task RunFailsOnlyTheSecondLogAsync(byte[] secondLog, string reason)
    {
        // The mock file system lists files in the order they are added, so this order is what puts
        // a log after the unreadable one.
        AddLog("app20261201.log", Session("2026-12-01 09:00:00 [INF] First day\n", KeyId));
        AddLog("app20261202.log", secondLog);
        AddLog("app20261203.log", Session(LastLine, KeyId));

        CommandAppResult result = await Tester.RunAsync(
            [
                "decrypt",
                Path.Join("logs", "*.log"),
                "-k",
                "private.pem",
                "--id",
                KeyId,
                "--strict",
                "--json",
            ],
            TestContext.Current.CancellationToken
        );

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement files = report.RootElement.GetProperty("files");
        files
            .EnumerateArray()
            .Select(f => f.GetProperty("outcome").GetString())
            .ShouldBe(["Success", "Failed", "Success"]);
        files[1].GetProperty("error").GetString().ShouldNotBeNull().ShouldContain(reason);
        _fileSystem
            .File.ReadAllText(Path.Join("logs", "app20261203.decrypted.log"))
            .ShouldBe(LastLine);
    }

    private void AddLog(string name, byte[] content) =>
        _fileSystem.AddFile(Path.Join("logs", name), new MockFileData(content));

    private byte[] Session(string line, string keyId)
    {
        using MemoryStream session = new();
        using (LogWriter writer = new(session, _key, keyId))
        {
            writer.Write(Encoding.UTF8.GetBytes(line));
        }

        return session.ToArray();
    }
}
