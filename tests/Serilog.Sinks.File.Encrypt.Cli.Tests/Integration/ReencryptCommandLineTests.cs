using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console.Cli.Testing;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests.Integration;

/// <summary>
/// Runs <c>reencrypt</c> through the configured command app over a mock file system. Source: issue
/// #141's re-encryption part: rewrite a log session by session under a new key; a session gets a seal
/// only if its source verified Sealed; unsealed sources are written unsealed; seal count mismatches,
/// invalid seals and undecryptable spans are refused unless an explicit flag writes them unsealed; the
/// output goes beside the input, never in place, with decrypt's --force rule and a --json report.
/// </summary>
public class ReencryptCommandLineTests
{
    // The seal record that ends a sealed v2 or v3 session: marker (4) + encrypted frame count (8) +
    // tag (16). Each data frame is length prefix (4) + ciphertext (plaintext length) + tag (16).
    private const int SealLength = 28;
    private const int FrameOverhead = 20;

    private static readonly string[] _lines =
    [
        "2026-12-22 10:00:00 [INF] first\n",
        "2026-12-22 10:00:01 [INF] second\n",
        "2026-12-22 10:00:02 [INF] third\n",
    ];

    private readonly MockFileSystem _fileSystem = new();
    private readonly (string Public, string Private) _rsa = CryptographicUtils.GenerateKeyPair(
        KeyAlgorithm.Rsa
    );

    public ReencryptCommandLineTests()
    {
        _fileSystem.AddFile("rsa_private.pem", new MockFileData(_rsa.Private));
    }

    [Fact]
    public async Task SealedRsaLog_ToHybridKey_RoundTripsThroughDecryptAsSealedV3()
    {
        Pqc.RequireOrSkip(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        (_, string targetPrivate) = AddTargetKey(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        byte[] source = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        _fileSystem.AddFile(Path.Join("logs", "app.log"), new MockFileData(source));

        CommandAppResult reencrypted = await RunAsync(
            "reencrypt",
            Path.Join("logs", "app.log"),
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--to-id",
            "2027"
        );

        reencrypted.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem.File.ReadAllBytes(Path.Join("logs", "app.log")).ShouldBe(source);
        _fileSystem.AddFile("target_private.pem", new MockFileData(targetPrivate));

        CommandAppResult decrypted = await RunAsync(
            "decrypt",
            Path.Join("logs", "app.reencrypted.log"),
            "-k",
            "target_private.pem",
            "--id",
            "2027",
            "--json"
        );

        decrypted.ExitCode.ShouldBe(ExitCodes.Success);
        _fileSystem
            .File.ReadAllText(Path.Join("logs", "app.reencrypted.decrypted.log"))
            .ShouldBe(string.Concat(_lines));
        using JsonDocument report = JsonDocument.Parse(decrypted.Output);
        JsonElement session = report.RootElement.GetProperty("files")[0].GetProperty("sessions")[0];
        session.GetProperty("formatVersion").GetInt32().ShouldBe(3);
        session.GetProperty("keyAlgorithm").GetString().ShouldBe("ml-kem-768-p256");
        session.GetProperty("sealStatus").GetString().ShouldBe("Sealed");
        session.GetProperty("decryptedMessages").GetInt32().ShouldBe(_lines.Length);
    }

    [Fact]
    public async Task MixedV1V2V3Log_SealOnlyWhereTheSourceWasVerifiedSealed()
    {
        Pqc.RequireOrSkip(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        (_, string targetPrivate) = AddTargetKey(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        (string mlKemPublic, string mlKemPrivate) = CryptographicUtils.GenerateKeyPair(
            KeyAlgorithm.MLKem768
        );
        _fileSystem.AddFile("mlkem_private.pem", new MockFileData(mlKemPrivate));
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);

        using MemoryStream v1 = new();
        using (RSA publicRsa = RSA.Create())
        {
            publicRsa.ImportFromPem(_rsa.Public);
            V1TestStreamBuilder.WriteSession(v1, publicRsa, "A", ["v1 line\n"]);
        }

        byte[] source =
        [
            .. v1.ToArray(),
            .. Session(rsa, "A", ["sealed v2 line 1\n", "sealed v2 line 2\n"], seal: true),
            .. Session(rsa, "A", ["crashed v2 line\n"], seal: false),
            .. Session(EncryptionKey.FromPem(mlKemPublic), "B", ["sealed v3 line\n"], seal: true),
        ];
        _fileSystem.AddFile("app.log", new MockFileData(source));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--id",
            "A",
            "-k",
            "mlkem_private.pem",
            "--id",
            "B",
            "--to",
            "target_public.pem",
            "--json"
        );

        result.ExitCode.ShouldBe(ExitCodes.Success);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement[] sessions =
        [
            .. report.RootElement.GetProperty("files")[0].GetProperty("sessions").EnumerateArray(),
        ];
        sessions
            .Select(s => s.GetProperty("sourceSealStatus").GetString())
            .ShouldBe(["NotApplicable", "Sealed", "Unsealed", "Sealed"]);
        sessions
            .Select(s => s.GetProperty("action").GetString())
            .ShouldBe(["Unsealed", "Sealed", "Unsealed", "Sealed"]);

        DecryptionResult output = DecryptOutput(
            "app.reencrypted.log",
            targetPrivate,
            out string text
        );
        text.ShouldBe(
            "v1 line\nsealed v2 line 1\nsealed v2 line 2\ncrashed v2 line\nsealed v3 line\n"
        );
        output
            .Sessions.Select(s => s.SealStatus)
            .ShouldBe([
                SealStatus.Unsealed,
                SealStatus.Sealed,
                SealStatus.Unsealed,
                SealStatus.Sealed,
            ]);
        output.Sessions.Select(s => s.DecryptedMessages).ShouldBe([1, 2, 1, 1]);
        output.Sessions.ShouldAllBe(s =>
            s.FormatVersion == 3 && s.KeyAlgorithm == KeyAlgorithm.MLKem768WithECDiffieHellmanP256
        );
    }

    [Theory]
    [InlineData("tail-frame-removed", "SealCountMismatch")]
    [InlineData("duplicate-seal", "SealInvalid")]
    [InlineData("partial-last-frame", "Unsealed")]
    [InlineData("first-frame-corrupted", "Unsealed")]
    public async Task DamagedSession_IsRefusedAndNothingIsWritten(string damage, string status)
    {
        AddRsaTargetKey();
        _fileSystem.AddFile("app.log", new MockFileData(DamagedLog(damage)));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--json"
        );

        result.ExitCode.ShouldBe(ExitCodes.Damaged);
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted."));
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement file = report.RootElement.GetProperty("files")[0];
        file.GetProperty("outcome").GetString().ShouldBe("Damaged");
        file.TryGetProperty("output", out _).ShouldBeFalse();
        JsonElement session = file.GetProperty("sessions")[0];
        session.GetProperty("sourceSealStatus").GetString().ShouldBe(status);
        session.GetProperty("damaged").GetBoolean().ShouldBeTrue();
        session.GetProperty("action").GetString().ShouldBe("Refused");
    }

    [Theory]
    [InlineData("tail-frame-removed", 2)]
    [InlineData("duplicate-seal", 3)]
    [InlineData("partial-last-frame", 2)]
    public async Task DamagedSession_WithAllowDamaged_IsWrittenUnsealed(string damage, int messages)
    {
        string targetPrivate = AddRsaTargetKey();
        _fileSystem.AddFile("app.log", new MockFileData(DamagedLog(damage)));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--allow-damaged"
        );

        result.ExitCode.ShouldBe(ExitCodes.Success);
        DecryptionResult output = DecryptOutput(
            "app.reencrypted.log",
            targetPrivate,
            out string text
        );
        text.ShouldBe(string.Concat(_lines[..messages]));
        output.Sessions.Count.ShouldBe(1);
        output.Sessions[0].SealStatus.ShouldBe(SealStatus.Unsealed);
    }

    // Exit 4, not 6: a file whose every header fails is the wrong key, which the documented exit
    // codes keep apart from damage even though the reader counts the failed headers.
    [Fact]
    public async Task LogUnderAnotherKey_ExitsNothingDecryptedAndWritesNothing()
    {
        AddRsaTargetKey();
        (string otherPublic, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(otherPublic), "", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--json"
        );

        result.ExitCode.ShouldBe(ExitCodes.NothingDecrypted);
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted."));
        using JsonDocument report = JsonDocument.Parse(result.Output);
        report
            .RootElement.GetProperty("files")[0]
            .GetProperty("outcome")
            .GetString()
            .ShouldBe("NothingDecrypted");
    }

    [Fact]
    public async Task SessionUnderAMissingKey_IsRefusedUnlessAllowedAndThenListedAsDropped()
    {
        string targetPrivate = AddRsaTargetKey();
        (string otherPublic, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        byte[] source =
        [
            .. Session(EncryptionKey.FromPem(_rsa.Public), "A", ["kept\n"], seal: true),
            .. Session(EncryptionKey.FromPem(otherPublic), "B", ["no key\n"], seal: true),
        ];
        _fileSystem.AddFile("app.log", new MockFileData(source));
        string[] args =
        [
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--id",
            "A",
            "--to",
            "target_public.pem",
            "--json",
        ];

        CommandAppResult refused = await RunAsync(args);

        refused.ExitCode.ShouldBe(ExitCodes.Damaged);
        _fileSystem.File.Exists("app.reencrypted.log").ShouldBeFalse();

        CommandAppResult allowed = await RunAsync([.. args, "--allow-damaged"]);

        allowed.ExitCode.ShouldBe(ExitCodes.Success);
        using JsonDocument report = JsonDocument.Parse(allowed.Output);
        JsonElement failedHeaders = report
            .RootElement.GetProperty("files")[0]
            .GetProperty("failedHeaders");
        failedHeaders.GetArrayLength().ShouldBe(1);
        failedHeaders[0].GetProperty("position").GetInt64().ShouldBeGreaterThan(0);
        DecryptOutput("app.reencrypted.log", targetPrivate, out string text);
        text.ShouldBe("kept\n");
    }

    // A refused file writes nothing, so its table must not say an intact session was written.
    [Fact]
    public async Task RefusedFile_MarksItsIntactSessionAsNotWritten()
    {
        AddRsaTargetKey();
        (string otherPublic, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        byte[] source =
        [
            .. Session(EncryptionKey.FromPem(_rsa.Public), "", ["kept\n"], seal: true),
            .. Session(EncryptionKey.FromPem(otherPublic), "", ["no key\n"], seal: true),
        ];
        _fileSystem.AddFile("app.log", new MockFileData(source));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem"
        );

        result.ExitCode.ShouldBe(ExitCodes.Damaged);
        // The test console is 80 columns wide, so the cell wraps; drop the borders and join it.
        string cells = Regex.Replace(result.Output.Replace("│", " "), @"\s+", " ");
        cells.ShouldContain("Sealed sealed, not written");
    }

    [Fact]
    public async Task ExistingOutput_IsRefusedWithoutForceAndReplacedWithForce()
    {
        string targetPrivate = AddRsaTargetKey();
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true))
        );
        _fileSystem.AddFile("app.reencrypted.log", new MockFileData("earlier output"));
        string[] args =
        [
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
        ];

        CommandAppResult refused = await RunAsync(args);

        refused.ExitCode.ShouldBe(ExitCodes.UsageError);
        _fileSystem.File.ReadAllText("app.reencrypted.log").ShouldBe("earlier output");

        CommandAppResult forced = await RunAsync([.. args, "--force"]);

        forced.ExitCode.ShouldBe(ExitCodes.Success);
        DecryptOutput("app.reencrypted.log", targetPrivate, out string text);
        text.ShouldBe(string.Concat(_lines));
    }

    [Fact]
    public async Task OutputNamingTheInput_IsRefusedAndTheInputIsUnchanged()
    {
        AddRsaTargetKey();
        byte[] source = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        _fileSystem.AddFile("app.log", new MockFileData(source));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "-o",
            "app.log",
            "--force"
        );

        result.ExitCode.ShouldBe(ExitCodes.UsageError);
        _fileSystem.File.ReadAllBytes("app.log").ShouldBe(source);
    }

    [Fact]
    public async Task GlobInput_LeavesOutEarlierReencryptedOutputs()
    {
        AddRsaTargetKey();
        byte[] source = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        _fileSystem.AddFile(Path.Join("logs", "app.log"), new MockFileData(source));
        _fileSystem.AddFile(Path.Join("logs", "old.reencrypted.log"), new MockFileData(source));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            Path.Join("logs", "*.log"),
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--json"
        );

        result.ExitCode.ShouldBe(ExitCodes.Success);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement files = report.RootElement.GetProperty("files");
        files.GetArrayLength().ShouldBe(1);
        files[0].GetProperty("input").GetString().ShouldEndWith("app.log");
    }

    [Fact]
    public async Task TargetKeyThisPlatformCannotUse_ExitsWithThePlatformRequirement()
    {
        IAlgorithmSupport rsaOnly = Substitute.For<IAlgorithmSupport>();
        rsaOnly
            .IsSupported(Arg.Any<KeyAlgorithm>())
            .Returns(c => c.Arg<KeyAlgorithm>() == KeyAlgorithm.Rsa);
        _fileSystem.AddFile(
            "target_public.pem",
            new MockFileData(PqcPublicKeyFixtures.MLKem768Public)
        );
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            rsaOnly,
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem"
        );

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        result.Output.ShouldContain("OpenSSL 3.5");
        _fileSystem.File.Exists("app.reencrypted.log").ShouldBeFalse();
    }

    private Task<CommandAppResult> RunAsync(params string[] args) => RunAsync(null, args);

    /// <summary>
    /// Runs one command line on a fresh app over the shared mock file system. Each run needs its own
    /// tester: the app's service provider disposes the test console when the run ends.
    /// </summary>
    private async Task<CommandAppResult> RunAsync(
        IAlgorithmSupport? algorithmSupport,
        params string[] args
    )
    {
        ServiceCollection services = new();
        if (algorithmSupport is not null)
        {
            services.AddSingleton(algorithmSupport);
        }

        services.AddCliServices(_fileSystem);
        using TestConsole console = new();
        CommandAppTester tester = new(
            new TypeRegistrar(services),
            new CommandAppTesterSettings(),
            console
        );
        tester.Configure(CommandAppConfiguration.GetConfiguration());
        return await tester.RunAsync(args, TestContext.Current.CancellationToken);
    }

    private (string Public, string Private) AddTargetKey(KeyAlgorithm algorithm)
    {
        (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);
        _fileSystem.AddFile("target_public.pem", new MockFileData(publicKey));
        return (publicKey, privateKey);
    }

    /// <summary>
    /// The damage cases run on every platform, so their target is a second RSA key.
    /// </summary>
    private string AddRsaTargetKey() => AddTargetKey(KeyAlgorithm.Rsa).Private;

    /// <summary>
    /// One session of <paramref name="lines"/>, one frame per line. An unsealed session is a writer
    /// that was never disposed: every frame is on disk, the seal is not, as after a crash.
    /// </summary>
    private static byte[] Session(EncryptionKey key, string keyId, string[] lines, bool seal)
    {
        MemoryStream stream = new();
        LogWriter writer = new(stream, key, keyId);
        foreach (string line in lines)
        {
            writer.Write(Encoding.UTF8.GetBytes(line));
        }

        if (seal)
        {
            writer.Dispose();
        }

        return stream.ToArray();
    }

    /// <summary>
    /// A sealed RSA session of <see cref="_lines"/> with its last frame cut out (the seal then counts
    /// one frame too many), with its seal written twice (the reader rejects the second seal), cut
    /// inside its last frame as a crash mid-write leaves it, or with one byte of its first frame's
    /// authentication tag flipped, so its header decrypts and no frame does.
    /// </summary>
    private byte[] DamagedLog(string damage)
    {
        byte[] sealedLog = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        int sealOffset = sealedLog.Length - SealLength;
        return damage switch
        {
            "tail-frame-removed" =>
            [
                .. sealedLog[
                    ..(sealOffset - FrameOverhead - Encoding.UTF8.GetByteCount(_lines[^1]))
                ],
                .. sealedLog[sealOffset..],
            ],
            "duplicate-seal" => [.. sealedLog, .. sealedLog[sealOffset..]],
            "partial-last-frame" => sealedLog[..(sealOffset - 5)],
            "first-frame-corrupted" => FlipByte(
                sealedLog,
                sealOffset
                    - _lines.Sum(line => FrameOverhead + Encoding.UTF8.GetByteCount(line))
                    + FrameOverhead
                    + Encoding.UTF8.GetByteCount(_lines[0])
                    - 1
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(damage)),
        };
    }

    private static byte[] FlipByte(byte[] bytes, int offset)
    {
        byte[] copy = [.. bytes];
        copy[offset] ^= 0x01;
        return copy;
    }

    private DecryptionResult DecryptOutput(string path, string privateKey, out string text)
    {
        using LocalKeyProvider provider = new([new("", privateKey), new("2027", privateKey)], null);
        using Stream input = _fileSystem.File.OpenRead(path);
        using MemoryStream output = new();
        DecryptionResult result = DecryptionUtils
            .DecryptLogFileAsync(
                input,
                output,
                new DecryptionOptions { KeyProvider = provider, KemKeyProvider = provider },
                cancellationToken: TestContext.Current.CancellationToken
            )
            .GetAwaiter()
            .GetResult();
        text = Encoding.UTF8.GetString(output.ToArray());
        return result;
    }
}
