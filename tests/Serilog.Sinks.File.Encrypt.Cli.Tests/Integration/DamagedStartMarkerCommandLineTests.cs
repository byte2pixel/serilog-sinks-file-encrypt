using System.Text.Json;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs <c>decrypt</c> through the configured command app on a log whose first session lost its
/// 8-byte start marker. Source: a defect found while fixing <c>--require-sealed</c> for 7.0.0:
/// that flag passed such a log with the first session's messages missing, and <c>--strict</c> ended
/// the whole run with the usage-error code.
/// </summary>
public sealed class DamagedStartMarkerCommandLineTests : CliIntegrationTestBase
{
    private const string Later = "2026-12-23 10:00:00 [INF] After the restart\n";
    private static readonly string _damagedLog = Path.Join("logs", "a-damaged.log");
    private static readonly string _intactLog = Path.Join("logs", "b-intact.log");

    private readonly MockFileSystem _fileSystem;

    public DamagedStartMarkerCommandLineTests()
        : this(new MockFileSystem()) { }

    private DamagedStartMarkerCommandLineTests(MockFileSystem fileSystem)
        : base(fileSystem)
    {
        _fileSystem = fileSystem;
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        _fileSystem.AddFile("private.pem", new MockFileData(privateKey));

        byte[] damaged = Session(publicKey, "2026-12-23 09:00:00 [INF] Before the restart\n");
        damaged.AsSpan(0, CryptographicUtils.MagicBytes.Length).Clear();
        byte[] intact = Session(publicKey, Later);
        _fileSystem.AddFile(_damagedLog, new MockFileData([.. damaged, .. intact]));
        _fileSystem.AddFile(_intactLog, new MockFileData(intact));
    }

    [Fact]
    public async Task RequireSealed_ExitsNotSealed_AndTheJsonReportIsNotAllSealed()
    {
        CommandAppResult result = await RunAsync(_damagedLog, "--require-sealed");

        result.ExitCode.ShouldBe(ExitCodes.NotSealed);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement file = report.RootElement.GetProperty("files")[0];
        file.GetProperty("outcome").GetString().ShouldBe("Success");
        file.GetProperty("allSessionsSealed").GetBoolean().ShouldBeFalse();
        report
            .RootElement.GetProperty("summary")
            .GetProperty("allSessionsSealed")
            .GetBoolean()
            .ShouldBeFalse();
    }

    [Fact]
    public async Task Strict_FailsOnlyThatFile_AndReportsTheRun()
    {
        CommandAppResult result = await RunAsync(Path.Join("logs", "*.log"), "--strict");

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        report
            .RootElement.GetProperty("files")
            .EnumerateArray()
            .Select(f => f.GetProperty("outcome").GetString())
            .ShouldBe(["Failed", "Success"]);
        _fileSystem.File.ReadAllText(Path.Join("logs", "b-intact.decrypted.log")).ShouldBe(Later);
    }

    private Task<CommandAppResult> RunAsync(string path, string flag) =>
        Tester.RunAsync(
            ["decrypt", path, "-k", "private.pem", flag, "--json"],
            TestContext.Current.CancellationToken
        );

    private static byte[] Session(string publicKey, string line)
    {
        using MemoryStream session = new();
        using (LogWriter writer = new(session, EncryptionKey.FromPem(publicKey)))
        {
            writer.Write(Encoding.UTF8.GetBytes(line));
        }

        return session.ToArray();
    }
}
