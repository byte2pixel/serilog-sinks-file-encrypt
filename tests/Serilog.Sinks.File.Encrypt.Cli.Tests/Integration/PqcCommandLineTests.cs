using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs generate and decrypt through the configured command app, so option parsing, validation
/// and the commands meet as they do for a user. Source: issue #141 CLI support for the
/// post-quantum algorithms, keeping every existing command line working.
/// </summary>
public class PqcCommandLineTests
{
    private const string Line = "2026-12-22 10:00:00 [INF] Round trip through the command line\n";

    private readonly MockFileSystem _fileSystem = new();

    /// <summary>
    /// Runs one command line on a fresh app over the shared mock file system. Each run needs its own
    /// tester: the app's service provider disposes the test console when the run ends.
    /// </summary>
    private async Task<CommandAppResult> RunAsync(params string[] args)
    {
        using TestConsole console = new();
        CommandAppTester tester = new(
            CommandAppConfiguration.CreateRegistrar(_fileSystem),
            new CommandAppTesterSettings(),
            console
        );
        tester.Configure(CommandAppConfiguration.GetConfiguration());
        return await tester.RunAsync(args, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("rsa", KeyAlgorithm.Rsa)]
    [InlineData("ml-kem-768", KeyAlgorithm.MLKem768)]
    [InlineData("ml-kem-1024", KeyAlgorithm.MLKem1024)]
    [InlineData("ml-kem-768-p256", KeyAlgorithm.MLKem768WithECDiffieHellmanP256)]
    public async Task GenerateThenDecrypt_EachAlgorithm_RoundTrips(
        string name,
        KeyAlgorithm algorithm
    )
    {
        Pqc.RequireOrSkip(algorithm);

        CommandAppResult generated = await RunAsync(
            "generate",
            "-o",
            "keys",
            "--algorithm",
            name,
            "--plaintext"
        );
        generated.ExitCode.ShouldBe(ExitCodes.Success);

        string publicKey = _fileSystem.File.ReadAllText(Path.Join("keys", "public_key.pem"));
        EncryptionKey key = EncryptionKey.FromPem(publicKey);
        key.Algorithm.ShouldBe(algorithm);
        _fileSystem.AddFile("app.log", new MockFileData(WriteLog(key, keyId: "")));

        CommandAppResult decrypted = await RunAsync(
            "decrypt",
            "app.log",
            "-k",
            Path.Join("keys", "private_key.pem"),
            "-o",
            "app.decrypted.log"
        );

        decrypted.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem.File.ReadAllText("app.decrypted.log").ShouldBe(Line);
        decrypted.Output.ShouldContain(name);
    }

    [Fact]
    public async Task Decrypt_RepeatedKeyAndId_DecryptsRsaAndMLKemSessionsInOneRun()
    {
        Pqc.RequireOrSkip(KeyAlgorithm.MLKem768);
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        (string pqcPublic, string pqcPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768
        );
        _fileSystem.AddFile("rsa.pem", new MockFileData(rsaPrivate));
        _fileSystem.AddFile("pqc.pem", new MockFileData(pqcPrivate));
        byte[] log =
        [
            .. WriteLog(EncryptionKey.FromPem(rsaPublic), "A"),
            .. WriteLog(EncryptionKey.FromPem(pqcPublic), "B"),
        ];
        _fileSystem.AddFile("mixed.log", new MockFileData(log));

        CommandAppResult result = await RunAsync(
            "decrypt",
            "mixed.log",
            "-k",
            "rsa.pem",
            "--id",
            "A",
            "-k",
            "pqc.pem",
            "--id",
            "B",
            "-o",
            "mixed.decrypted.log"
        );

        result.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem.File.ReadAllText("mixed.decrypted.log").ShouldBe(Line + Line);
    }

    [Fact]
    public async Task Decrypt_ExistingSingleKeyWithEmptyId_StillDecrypts()
    {
        // The documented example `decrypt logs/*.txt -k private_key.pem --id ""` keeps working now
        // that --id may repeat.
        (string rsaPublic, string rsaPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.Rsa
        );
        _fileSystem.AddFile("private_key.pem", new MockFileData(rsaPrivate));
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(WriteLog(EncryptionKey.FromPem(rsaPublic), ""))
        );

        CommandAppResult result = await RunAsync(
            "decrypt",
            "app.log",
            "-k",
            "private_key.pem",
            "--id",
            "",
            "-o",
            "out.log"
        );

        result.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem.File.ReadAllText("out.log").ShouldBe(Line);
    }

    [Fact]
    public async Task Generate_KeySizeWithMLKem_IsAUsageError()
    {
        CommandAppResult result = await RunAsync(
            "generate",
            "-o",
            "keys",
            "--algorithm",
            "ml-kem-768",
            "--key-size",
            "4096"
        );

        ExitCodes.Normalize(result.ExitCode).ShouldBe(ExitCodes.UsageError);
        result.Output.ShouldContain("--key-size applies to RSA keys only");
        _fileSystem.AllFiles.ShouldBeEmpty();
    }

    private static byte[] WriteLog(EncryptionKey key, string keyId)
    {
        using MemoryStream stream = new();
        using (LogWriter writer = new(stream, key, keyId))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Line);
            writer.Write(bytes, 0, bytes.Length);
            writer.Flush();
        }

        return stream.ToArray();
    }
}
