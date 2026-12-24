using System.Formats.Asn1;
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

    // What the command runs over: the mock file system, or a wrapper of it that fails a write.
    private IFileSystem _commandFileSystem;
    private readonly (string Public, string Private) _rsa = CryptographicUtils.GenerateKeyPair(
        KeyAlgorithm.Rsa
    );

    public ReencryptCommandLineTests()
    {
        _fileSystem.AddFile("rsa_private.pem", new MockFileData(_rsa.Private));
        _commandFileSystem = _fileSystem;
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

    // Source: the 7.0.0 release review: with one damaged byte in an early session over 8 KiB, the
    // intact sessions after it were dropped from the output without being named.
    [Fact]
    public async Task DamagedEarlySession_WithAllowDamaged_KeepsEveryLaterSession()
    {
        string targetPrivate = AddRsaTargetKey();
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);
        string[][] sessions =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(s =>
                    Enumerable
                        .Range(0, 200)
                        .Select(i => $"2026-12-22 [INF] run {s} order {i:D3} shipped\n")
                        .ToArray()
                ),
        ];
        byte[][] written = [.. sessions.Select(lines => Session(rsa, "", lines, seal: true))];
        written[0].Length.ShouldBeGreaterThan(8_192);

        // The first byte of the eleventh frame's ciphertext, past its 4-byte length prefix.
        int frame = FrameOverhead + Encoding.UTF8.GetByteCount(sessions[0][0]);
        int firstFrame = written[0].Length - SealLength - (sessions[0].Length * frame);
        written[0] = FlipByte(written[0], firstFrame + (10 * frame) + sizeof(int));
        _fileSystem.AddFile("app.log", new MockFileData([.. written.SelectMany(bytes => bytes)]));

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
        text.ShouldBe(
            string.Concat([.. sessions[0][..10], .. sessions[1], .. sessions[2], .. sessions[3]])
        );
        output
            .Sessions.Select(s => s.SealStatus)
            .ShouldBe([
                SealStatus.Unsealed,
                SealStatus.Sealed,
                SealStatus.Sealed,
                SealStatus.Sealed,
            ]);
    }

    // Source: the 7.0.0 release review: the report said a session was damaged without saying where.
    // Each offset follows from the layout: the sessions before, the header, then one frame per line.
    [Theory]
    [InlineData("first-frame-corrupted", 0, false)]
    [InlineData("partial-last-frame", 2, false)]
    [InlineData("duplicate-seal", 3, true)]
    public async Task FailedRecord_IsReportedAtItsBytePositionInTheSource(
        string damage,
        int framesBefore,
        bool afterSeal
    )
    {
        AddRsaTargetKey();
        byte[] intact = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        int header =
            intact.Length
            - SealLength
            - _lines.Sum(line => FrameOverhead + Encoding.UTF8.GetByteCount(line));
        long expected =
            intact.Length
            + header
            + _lines
                .Take(framesBefore)
                .Sum(line => FrameOverhead + Encoding.UTF8.GetByteCount(line))
            + (afterSeal ? SealLength : 0);
        _fileSystem.AddFile("app.log", new MockFileData([.. intact, .. DamagedLog(damage)]));
        string[] args =
        [
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
        ];

        CommandAppResult json = await RunAsync([.. args, "--json"]);
        CommandAppResult table = await RunAsync(args);

        using JsonDocument report = JsonDocument.Parse(json.Output);
        JsonElement sessions = report.RootElement.GetProperty("files")[0].GetProperty("sessions");
        sessions[0].TryGetProperty("failedAtPosition", out _).ShouldBeFalse();
        sessions[1].GetProperty("failedAtPosition").GetInt64().ShouldBe(expected);
        Flatten(table.Output)
            .ShouldContain($"Session 1 could not be decrypted from byte {expected} on.");
    }

    // Source: the 7.0.0 release review: --to took an unencrypted private key, and called an
    // encrypted one an RSA key whatever it was. A null name is one the file does not show.
    [Theory]
    [InlineData(KeyAlgorithm.Rsa, null, "rsa")]
    [InlineData(KeyAlgorithm.MLKem768, null, "ml-kem-768")]
    [InlineData(KeyAlgorithm.MLKem1024, null, "ml-kem-1024")]
    [InlineData(KeyAlgorithm.MLKem768WithECDiffieHellmanP256, null, "ml-kem-768-p256")]
    [InlineData(KeyAlgorithm.Rsa, "secret", null)]
    [InlineData(KeyAlgorithm.MLKem768, "secret", null)]
    [InlineData(KeyAlgorithm.MLKem768WithECDiffieHellmanP256, "secret", "ml-kem-768-p256")]
    public async Task PrivateKeyAsTheNewKey_IsRefusedByItsType(
        KeyAlgorithm algorithm,
        string? passphrase,
        string? name
    )
    {
        Pqc.RequireOrSkip(algorithm);
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm, passphrase);

        await AssertRefusedAsPrivateKey(privateKey, name);
    }

    // Source: the same review. The file's OIDs name an ML-KEM or hybrid key, so its type is named
    // where the key cannot be imported: a damaged one here, any on a platform without ML-KEM.
    [Theory]
    [InlineData(KeyAlgorithm.MLKem768, "ml-kem-768")]
    [InlineData(KeyAlgorithm.MLKem768WithECDiffieHellmanP256, "ml-kem-768-p256")]
    public async Task UnimportablePrivateKeyAsTheNewKey_IsStillRefusedByItsType(
        KeyAlgorithm algorithm,
        string name
    )
    {
        Pqc.RequireOrSkip(algorithm);
        (_, string privateKey) = CryptographicUtils.GenerateKeyPair(algorithm);

        await AssertRefusedAsPrivateKey(WithHalfTheKeyBytes(privateKey), name);
    }

    [Fact]
    public async Task XmlPrivateKeyAsTheNewKey_IsRefusedAsRsa()
    {
        (_, string privateKey) = CryptographicUtils.GenerateRsaKeyPair(format: KeyFormat.Xml);

        await AssertRefusedAsPrivateKey(privateKey, "rsa");
    }

    // Keeps the first block's version and algorithm OID and drops half of its key bytes, so the
    // file still says what it is but no platform can import it.
    private static string WithHalfTheKeyBytes(string privateKey)
    {
        PemFields fields = PemEncoding.Find(privateKey);
        AsnReader source = new AsnReader(
            Convert.FromBase64String(privateKey[fields.Base64Data]),
            AsnEncodingRules.DER
        ).ReadSequence();
        AsnWriter cut = new(AsnEncodingRules.DER);
        using (cut.PushSequence())
        {
            cut.WriteEncodedValue(source.ReadEncodedValue().Span);
            cut.WriteEncodedValue(source.ReadEncodedValue().Span);
            byte[] key = source.ReadOctetString();
            cut.WriteOctetString(key.AsSpan(0, key.Length / 2));
        }

        return new string(PemEncoding.Write("PRIVATE KEY", cut.Encode()))
            + privateKey[fields.Location.End..];
    }

    private async Task AssertRefusedAsPrivateKey(string privateKey, string? name)
    {
        _fileSystem.AddFile("new_private.pem", new MockFileData(privateKey));
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "new_private.pem"
        );

        result.ExitCode.ShouldBe(ExitCodes.UsageError);
        string type = name is null ? "" : $" ({name})";
        Flatten(result.Output)
            .ShouldContain($"'new_private.pem' is a private key{type}, not a public key.");
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted"));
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
        Flatten(result.Output).ShouldContain("Sealed sealed, not written");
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

    // The second row is Copilot's review: an input with no extension gets an output ending in the
    // suffix, which a later glob must leave out too.
    [Theory]
    [InlineData("app.log", "old.reencrypted.log", "*.log")]
    [InlineData("app", "old.reencrypted", "*")]
    public async Task GlobInput_LeavesOutEarlierReencryptedOutputs(
        string input,
        string earlierOutput,
        string pattern
    )
    {
        AddRsaTargetKey();
        byte[] source = Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true);
        _fileSystem.AddFile(Path.Join("logs", input), new MockFileData(source));
        _fileSystem.AddFile(Path.Join("logs", earlierOutput), new MockFileData(source));

        CommandAppResult result = await RunAsync(
            "reencrypt",
            Path.Join("logs", pattern),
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
        files[0].GetProperty("input").GetString().ShouldEndWith(Path.Join("logs", input));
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

    // Copilot's review: a malformed old key or a wrong passphrase ended in an unhandled exception
    // instead of the documented runtime-failure exit code.
    [Fact]
    public async Task UnreadableOldPrivateKey_ExitsRuntimeFailureAndWritesNothing()
    {
        AddRsaTargetKey();
        _fileSystem.AddFile(
            "broken_private.pem",
            new MockFileData("-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----\n")
        );
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "broken_private.pem",
            "--id",
            "[prod]",
            "--to",
            "target_public.pem"
        );

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        // The console writer escapes interpolated values itself, so the bracketed id prints once.
        Flatten(result.Output).ShouldContain("key ID '[prod]'");
        Flatten(result.Output).ShouldContain("the passphrase is right");
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted"));
    }

    // Copilot's review: a session header cut off by the end of the file passed as a clean end, so
    // the file was written as a success.
    [Fact]
    public async Task HeaderCutOffAtTheEnd_IsRefusedAndListedUnlessAllowed()
    {
        string targetPrivate = AddRsaTargetKey();
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);
        byte[] intact = Session(rsa, "", _lines, seal: true);
        // The marker (8 bytes), the version byte and part of the key id: a writer stopped mid-header.
        byte[] cutOff = Session(rsa, "", ["never finished\n"], seal: true)[..20];
        _fileSystem.AddFile("app.log", new MockFileData([.. intact, .. cutOff]));
        string[] args =
        [
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--json",
        ];

        CommandAppResult refused = await RunAsync(args);

        refused.ExitCode.ShouldBe(ExitCodes.Damaged);
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted."));
        using (JsonDocument report = JsonDocument.Parse(refused.Output))
        {
            JsonElement failedHeaders = report
                .RootElement.GetProperty("files")[0]
                .GetProperty("failedHeaders");
            failedHeaders.GetArrayLength().ShouldBe(1);
            failedHeaders[0].GetProperty("position").GetInt64().ShouldBe(intact.Length);
        }

        CommandAppResult allowed = await RunAsync([.. args, "--allow-damaged"]);

        allowed.ExitCode.ShouldBe(ExitCodes.Success);
        DecryptionResult output = DecryptOutput(
            "app.reencrypted.log",
            targetPrivate,
            out string text
        );
        text.ShouldBe(string.Concat(_lines));
        output.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Sealed]);
    }

    // Source: a defect found while fixing damaged start markers for 7.0.0: with the last four of the
    // marker's eight bytes damaged, the file's last session was dropped and the run exited 0.
    [Fact]
    public async Task LastSessionWithADamagedMarker_IsRefusedAndListed()
    {
        AddRsaTargetKey();
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);
        byte[] intact = Session(rsa, "", _lines, seal: true);
        byte[] damaged = Session(rsa, "", ["lost\n"], seal: true);
        damaged.AsSpan(4, 4).Clear();
        _fileSystem.AddFile("app.log", new MockFileData([.. intact, .. damaged]));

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
        report
            .RootElement.GetProperty("files")[0]
            .GetProperty("failedHeaders")
            .EnumerateArray()
            .Select(h => h.GetProperty("position").GetInt64())
            .ShouldBe([intact.Length]);
    }

    [Fact]
    public async Task WriteFailingPartwayThroughAFile_ExitsRuntimeFailureAndLeavesNoOutput()
    {
        AddRsaTargetKey();
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);
        _fileSystem.AddFile(
            "app.log",
            new MockFileData([
                .. Session(rsa, "", ["first session\n"], seal: true),
                .. Session(rsa, "", ["second session\n"], seal: true),
            ])
        );
        _commandFileSystem = new DiskFullOnSecondSession(_fileSystem);

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--json"
        );

        result.ExitCode.ShouldBe(ExitCodes.RuntimeFailure);
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted"));
        using JsonDocument report = JsonDocument.Parse(result.Output);
        JsonElement file = report.RootElement.GetProperty("files")[0];
        file.GetProperty("outcome").GetString().ShouldBe("Failed");
        file.GetProperty("error").GetString().ShouldBe(DiskFullOnSecondSession.Message);
    }

    // Each row adds a file whose outcome outranks the ones before it, in the documented order
    // 1 (failed) > 2 (refused) > 6 (damaged) > 4 (nothing decrypted) > 0.
    [Theory]
    [InlineData("ok,wrong-key", ExitCodes.NothingDecrypted)]
    [InlineData("ok,wrong-key,damaged", ExitCodes.Damaged)]
    [InlineData("ok,wrong-key,damaged,refused", ExitCodes.UsageError)]
    [InlineData("ok,wrong-key,damaged,refused,failed", ExitCodes.RuntimeFailure)]
    public async Task GlobOverMixedOutcomes_ExitsWithTheHighestRankingOutcome(
        string outcomes,
        int exitCode
    )
    {
        AddRsaTargetKey();
        EncryptionKey rsa = EncryptionKey.FromPem(_rsa.Public);
        (string otherPublic, _) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        byte[] intact = Session(rsa, "", _lines, seal: true);
        foreach (string outcome in outcomes.Split(','))
        {
            byte[] source = outcome switch
            {
                "wrong-key" => Session(EncryptionKey.FromPem(otherPublic), "", _lines, seal: true),
                "damaged" => DamagedLog("duplicate-seal"),
                "failed" => [.. intact, .. intact],
                _ => intact,
            };
            _fileSystem.AddFile(Path.Join("logs", $"{outcome}.log"), new MockFileData(source));
        }

        if (outcomes.Contains("refused"))
        {
            _fileSystem.AddFile(
                Path.Join("logs", "refused.reencrypted.log"),
                new MockFileData("earlier output")
            );
        }

        // Only the two-session file opens its output a second time, so only it fails.
        _commandFileSystem = new DiskFullOnSecondSession(_fileSystem);

        CommandAppResult result = await RunAsync(
            "reencrypt",
            Path.Join("logs", "*.log"),
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem"
        );

        result.ExitCode.ShouldBe(exitCode);
    }

    [Fact]
    public async Task NewKeyIdTooLongForTheHeader_ExitsUsageErrorAndWritesNothing()
    {
        AddRsaTargetKey();
        int maxKeyIdLength = EncryptionKey
            .FromPem(_fileSystem.File.ReadAllText("target_public.pem"))
            .MaxKeyIdLength;
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--to",
            "target_public.pem",
            "--to-id",
            new string('k', maxKeyIdLength + 1)
        );

        result.ExitCode.ShouldBe(ExitCodes.UsageError);
        Flatten(result.Output).ShouldContain($"--to-id is longer than the {maxKeyIdLength}");
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted"));
    }

    [Fact]
    public async Task TwoRsaKeysUnderOneId_ExitsUsageErrorWithThePairingHint()
    {
        AddRsaTargetKey();
        (_, string secondPrivate) = CryptographicUtils.GenerateKeyPair(KeyAlgorithm.Rsa);
        _fileSystem.AddFile("second_private.pem", new MockFileData(secondPrivate));
        _fileSystem.AddFile(
            "app.log",
            new MockFileData(Session(EncryptionKey.FromPem(_rsa.Public), "A", _lines, seal: true))
        );

        CommandAppResult result = await RunAsync(
            "reencrypt",
            "app.log",
            "-k",
            "rsa_private.pem",
            "--id",
            "A",
            "-k",
            "second_private.pem",
            "--id",
            "A",
            "--to",
            "target_public.pem"
        );

        result.ExitCode.ShouldBe(ExitCodes.UsageError);
        Flatten(result.Output).ShouldContain("check the --id values");
        _fileSystem.AllFiles.ShouldNotContain(f => f.Contains(".reencrypted"));
    }

    // LogWriter writes nothing for an empty message, so a source session of only an empty frame
    // must not open an output session that never gets a header.
    [Fact]
    public async Task SourceSessionOfOnlyAnEmptyFrame_IsSkippedAndTheRestRoundTrips()
    {
        string targetPrivate = AddRsaTargetKey();
        using MemoryStream v1 = new();
        using (RSA publicRsa = RSA.Create())
        {
            publicRsa.ImportFromPem(_rsa.Public);
            V1TestStreamBuilder.WriteSession(v1, publicRsa, "", [""]);
        }

        _fileSystem.AddFile(
            "app.log",
            new MockFileData([
                .. v1.ToArray(),
                .. Session(EncryptionKey.FromPem(_rsa.Public), "", _lines, seal: true),
            ])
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

        result.ExitCode.ShouldBe(ExitCodes.Success);
        using JsonDocument report = JsonDocument.Parse(result.Output);
        report
            .RootElement.GetProperty("files")[0]
            .GetProperty("sessions")
            .EnumerateArray()
            .Select(s => s.GetProperty("action").GetString())
            .ShouldBe(["Empty", "Sealed"]);
        DecryptionResult output = DecryptOutput(
            "app.reencrypted.log",
            targetPrivate,
            out string text
        );
        text.ShouldBe(string.Concat(_lines));
        output.Sessions.Select(s => s.SealStatus).ShouldBe([SealStatus.Sealed]);
        output.FailedHeaders.ShouldBe(0);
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

        services.AddCliServices(_commandFileSystem);
        using TestConsole console = new();
        CommandAppTester tester = new(
            new TypeRegistrar(services),
            new CommandAppTesterSettings(),
            console
        );
        tester.Configure(CommandAppConfiguration.GetConfiguration());
        return await tester.RunAsync(args, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The test console is 80 columns wide, so table cells and long lines wrap; this drops the
    /// table borders and joins the words back into one line.
    /// </summary>
    private static string Flatten(string output) =>
        Regex.Replace(output.Replace("│", " "), @"\s+", " ");

    /// <summary>
    /// The mock file system, except that the second time one temporary output is opened to append a
    /// session, the open fails as a full disk would.
    /// </summary>
    private sealed class DiskFullOnSecondSession(MockFileSystem inner) : IFileSystem
    {
        public const string Message = "There is not enough space on the disk.";

        public IFile File { get; } = new DiskFullFile(inner);
        public IDirectory Directory => inner.Directory;
        public IFileInfoFactory FileInfo => inner.FileInfo;
        public IFileStreamFactory FileStream => inner.FileStream;
        public IPath Path => inner.Path;
        public IDirectoryInfoFactory DirectoryInfo => inner.DirectoryInfo;
        public IDriveInfoFactory DriveInfo => inner.DriveInfo;
        public IFileSystemWatcherFactory FileSystemWatcher => inner.FileSystemWatcher;
        public IFileVersionInfoFactory FileVersionInfo => inner.FileVersionInfo;

        private sealed class DiskFullFile(MockFileSystem fileSystem) : MockFile(fileSystem)
        {
            private readonly Dictionary<string, int> _appends = [];

            public override FileSystemStream Open(
                string path,
                FileMode mode,
                FileAccess access,
                FileShare share
            )
            {
                if (mode == FileMode.Append && path.EndsWith(".tmp", StringComparison.Ordinal))
                {
                    int appends = _appends.GetValueOrDefault(path) + 1;
                    _appends[path] = appends;
                    if (appends == 2)
                    {
                        throw new IOException(Message);
                    }
                }

                return base.Open(path, mode, access, share);
            }
        }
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
