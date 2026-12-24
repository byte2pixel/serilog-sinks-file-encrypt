using System.Text.Json;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs <c>decrypt --strict</c> through the configured command app. Three logs whose second one
/// cannot be opened, from a defect found while fixing damaged start markers for 7.0.0: such a log
/// ended the whole run, so the third log was never read and no summary or JSON report was written.
/// One log that fails, from the defect found next: its empty output stayed, so a second run with the
/// right key was refused.
/// </summary>
public sealed class StrictRunCommandLineTests
{
    private const string KeyId = "app-2026";
    private const string LastLine = "2026-12-03 09:00:00 [INF] Third day\n";

    private static readonly string _output = Path.Join("logs", "app.decrypted.log");

    private readonly LogFileSystem _fileSystem = new();
    private readonly EncryptionKey _key;

    public StrictRunCommandLineTests()
    {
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

    [Theory]
    [InlineData("app-2027")] // no key for the log's key id
    [InlineData(KeyId)] // a key under the log's key id that does not open it
    public async Task FailureBeforeAnythingDecrypted_LeavesNoOutput_SoTheRightKeyIsNotRefused(
        string otherKeyId
    )
    {
        (_, string otherKey) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        _fileSystem.AddFile("other.pem", new MockFileData(otherKey));
        AddLog("app.log", Session(LastLine, KeyId));

        CommandAppResult failed = await DecryptStrictAsync("app.log", "other.pem", otherKeyId);

        failed.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        _fileSystem.File.Exists(_output).ShouldBeFalse();
        using JsonDocument report = JsonDocument.Parse(failed.Output);
        report.RootElement.GetProperty("files")[0].TryGetProperty("output", out _).ShouldBeFalse();

        CommandAppResult repeated = await DecryptStrictAsync("app.log", "private.pem", KeyId);

        repeated.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem.File.ReadAllText(_output).ShouldBe(LastLine);
    }

    [Fact]
    public async Task LogEndingInsideTheFirstMessageLength_LeavesNoOutput()
    {
        // Leaves two of the four length bytes: the message's text and 16-byte tag and the 28-byte
        // seal go as well. The reader reports this cut, and no other, as an IOException.
        AddLog("app.log", Session(LastLine, KeyId)[..^(2 + LastLine.Length + 16 + 28)]);

        CommandAppResult result = await DecryptStrictAsync("app.log", "private.pem", KeyId);

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        _fileSystem.File.Exists(_output).ShouldBeFalse();
    }

    [Fact]
    public async Task EmptyOutputThatCannotBeRemoved_FailsOnlyThatFile_AndReportsTheRun()
    {
        _fileSystem.RefusesDeletes = true;
        byte[] log = Session("2026-12-02 09:00:00 [INF] Second day\n", "app-2027");

        await RunFailsOnlyTheSecondLogAsync(log, "No private key found");

        _fileSystem.File.Exists(Path.Join("logs", "app20261202.decrypted.log")).ShouldBeTrue();
    }

    [Fact]
    public async Task FailureAfterAMessageDecrypted_KeepsTheOutput()
    {
        byte[] unreadable = Session("2026-12-04 09:00:00 [INF] Fourth day\n", "app-2027");
        AddLog("app.log", [.. Session(LastLine, KeyId), .. unreadable]);

        CommandAppResult result = await DecryptStrictAsync("app.log", "private.pem", KeyId);

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        _fileSystem.File.ReadAllText(_output).ShouldBe(LastLine);
    }

    private async Task RunFailsOnlyTheSecondLogAsync(byte[] secondLog, string reason)
    {
        // The mock file system lists files in the order they are added, so this order is what puts
        // a log after the unreadable one.
        AddLog("app20261201.log", Session("2026-12-01 09:00:00 [INF] First day\n", KeyId));
        AddLog("app20261202.log", secondLog);
        AddLog("app20261203.log", Session(LastLine, KeyId));

        CommandAppResult result = await DecryptStrictAsync("*.log", "private.pem", KeyId);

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

    /// <summary>
    /// Runs one command line on a fresh app over the shared mock file system. Each run needs its own
    /// tester: a second run on the same one gets the options of the first.
    /// </summary>
    private async Task<CommandAppResult> DecryptStrictAsync(
        string logs,
        string keyFile,
        string keyId
    )
    {
        using TestConsole console = new();
        CommandAppTester tester = new(
            CommandAppConfiguration.CreateRegistrar(_fileSystem),
            new CommandAppTesterSettings(),
            console
        );
        tester.Configure(CommandAppConfiguration.GetConfiguration());
        return await tester.RunAsync(
            [
                "decrypt",
                Path.Join("logs", logs),
                "-k",
                keyFile,
                "--id",
                keyId,
                "--strict",
                "--json",
            ],
            TestContext.Current.CancellationToken
        );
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

    /// <summary>
    /// The mock file system, which can also refuse to delete files, as a folder without delete
    /// permission does.
    /// </summary>
    private sealed class LogFileSystem : MockFileSystem
    {
        public bool RefusesDeletes { get; set; }

        public override IFile File => new LogFile(this);

        private sealed class LogFile(LogFileSystem fileSystem) : MockFile(fileSystem)
        {
            public override void Delete(string path)
            {
                if (fileSystem.RefusesDeletes)
                {
                    throw new UnauthorizedAccessException(
                        $"Access to the path '{path}' is denied."
                    );
                }

                base.Delete(path);
            }
        }
    }
}
