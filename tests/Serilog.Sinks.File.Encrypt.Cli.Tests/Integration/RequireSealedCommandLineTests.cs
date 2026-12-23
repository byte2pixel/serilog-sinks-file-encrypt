using System.Text.Json;
using System.Text.RegularExpressions;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs <c>decrypt --require-sealed</c> through the configured command app on a log rotated from
/// one RSA key to another. Source: a defect found in the 7.0.0 acceptance run, where the flag
/// passed a log although one of its sessions could not be decrypted and was missing from the output.
/// </summary>
public sealed class RequireSealedCommandLineTests : CliIntegrationTestBase
{
    private static readonly string _log = Path.Join("logs", "app.log");
    private static readonly string[] _oldKeyOnly = ["-k", "old.pem", "--id", "old"];
    private static readonly string[] _bothKeys = [.. _oldKeyOnly, "-k", "new.pem", "--id", "new"];

    private readonly MockFileSystem _fileSystem;
    private readonly byte[] _oldKeySession;
    private readonly byte[] _newKeySession;

    public RequireSealedCommandLineTests()
        : this(new MockFileSystem()) { }

    private RequireSealedCommandLineTests(MockFileSystem fileSystem)
        : base(fileSystem)
    {
        _fileSystem = fileSystem;
        _oldKeySession = AddKeyAndWriteSession("old");
        _newKeySession = AddKeyAndWriteSession("new");
        _fileSystem.AddFile(_log, new MockFileData([.. _oldKeySession, .. _newKeySession]));
    }

    [Fact]
    public async Task SessionWithoutItsKey_ExitsNotSealed_AndTheJsonReportIsNotAllSealed()
    {
        CommandAppResult result = await RunAsync([_log, .. _oldKeyOnly, "--json"]);

        result.ExitCode.ShouldBe(ExitCodes.NotSealed);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement file = report.RootElement.GetProperty("files")[0];
        file.GetProperty("outcome").GetString().ShouldBe("Success");
        file.GetProperty("failedHeaders").GetInt32().ShouldBe(1);
        file.GetProperty("allSessionsSealed").GetBoolean().ShouldBeFalse();
        SummaryAllSessionsSealed(report).ShouldBeFalse();
    }

    [Fact]
    public async Task SessionWithoutItsKey_NamesTheReason_AndDoesNotCallTheFileComplete()
    {
        CommandAppResult result = await RunAsync([_log, .. _oldKeyOnly]);

        string output = Regex.Replace(result.Output, @"\s+", " ");
        output.ShouldContain("--require-sealed: at least one session could not be decrypted");
        output.ShouldNotContain("sealed and complete");
    }

    [Fact]
    public async Task EverySessionDecrypted_Succeeds()
    {
        CommandAppResult result = await RunAsync([_log, .. _bothKeys, "--json"]);

        result.ExitCode.ShouldBe(ExitCodes.Success);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        SummaryAllSessionsSealed(report).ShouldBeTrue();
    }

    [Fact]
    public async Task FileThatDecryptedNothing_KeepsTheRunFromBeingAllSealed()
    {
        _fileSystem.AddFile(Path.Join("run", "readable.log"), new MockFileData(_oldKeySession));
        _fileSystem.AddFile(Path.Join("run", "rotated.log"), new MockFileData(_newKeySession));

        CommandAppResult result = await RunAsync([
            Path.Join("run", "*.log"),
            .. _oldKeyOnly,
            "--json",
        ]);

        result.ExitCode.ShouldBe(ExitCodes.NothingDecrypted);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        report.RootElement.GetProperty("summary").GetProperty("succeeded").GetInt32().ShouldBe(1);
        SummaryAllSessionsSealed(report).ShouldBeFalse();
    }

    private static bool SummaryAllSessionsSealed(JsonDocument report) =>
        report.RootElement.GetProperty("summary").GetProperty("allSessionsSealed").GetBoolean();

    private Task<CommandAppResult> RunAsync(string[] args) =>
        Tester.RunAsync(
            ["decrypt", .. args, "--require-sealed"],
            TestContext.Current.CancellationToken
        );

    /// <summary>
    /// Adds the private key as <c>{keyId}.pem</c> and returns one cleanly closed session under it.
    /// </summary>
    private byte[] AddKeyAndWriteSession(string keyId)
    {
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        _fileSystem.AddFile($"{keyId}.pem", new MockFileData(privateKey));

        using MemoryStream session = new();
        using (LogWriter writer = new(session, EncryptionKey.FromPem(publicKey), keyId))
        {
            writer.Write(
                Encoding.UTF8.GetBytes($"2026-12-23 10:00:00 [INF] Written with the {keyId} key\n")
            );
        }

        return session.ToArray();
    }
}
