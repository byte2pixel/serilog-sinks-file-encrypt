using System.Buffers.Binary;

namespace Serilog.Sinks.File.Decrypt.Tests;

/// <summary>
/// Byte-exact compatibility gate for the frozen hybrid-suite fixtures in <c>Fixtures/v3-hybrid</c>.
/// They pin the v3 format with the hybrid ML-KEM-768 + P-256 suite (0x0201). The fixture bytes must
/// never change; see the README in that folder.
/// </summary>
public sealed class V3HybridFixtureTests
{
    private const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;

    [Theory]
    [InlineData("single-session", "", 1)]
    [InlineData("multi-session-with-keyid", "fixture-hybrid-key", 3)]
    public async Task HybridFixtures_DecryptByteExact_AllSessionsSealed(
        string fixtureName,
        string keyId,
        int expectedSessions
    )
    {
        Pqc.RequireOrSkip(Hybrid);
        string privateKey = await System.IO.File.ReadAllTextAsync(
            FixturePath("fixture-hybrid-private-key.pem"),
            TestContext.Current.CancellationToken
        );
        using LocalKeyProvider keys = new(keyId, privateKey);
        await using FileStream input = System.IO.File.OpenRead(FixturePath($"{fixtureName}.log"));
        using MemoryStream output = new();

        DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
            input,
            output,
            new DecryptionOptions
            {
                KemKeyProvider = keys,
                ErrorHandlingMode = ErrorHandlingMode.ThrowException,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Encoding
            .UTF8.GetString(output.ToArray())
            .ShouldBe(
                await System.IO.File.ReadAllTextAsync(
                    FixturePath($"{fixtureName}.expected.txt"),
                    TestContext.Current.CancellationToken
                )
            );
        result.FailedMessages.ShouldBe(0);
        result.Sessions.Count.ShouldBe(expectedSessions);
        result.Sessions.ShouldAllBe(s =>
            s.FormatVersion == EncryptionConstants.FormatVersionV3
            && s.KeyAlgorithm == Hybrid
            && s.KeyId == keyId
            && s.SealStatus == SealStatus.Sealed
        );
    }

    [Fact]
    public void HybridFixture_Header_MatchesTheSpecification_ByteForByte()
    {
        // Typed from the specification, not read back through the library: version, suite 0x0201,
        // key id, no extensions, the 1153-byte encapsulation (1088-byte ML-KEM-768 ciphertext, then
        // an uncompressed P-256 point), the 16-byte key check, then frame one.
        byte[] log = System.IO.File.ReadAllBytes(FixturePath("single-session.log"));

        log.AsSpan(0, 8).ToArray().ShouldBe([0xFF, 0x42, 0x32, 0x50, 0xFF, 0xDA, 0x7E, 0x00]);
        log[8].ShouldBe((byte)0x03);
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(9)).ShouldBe((ushort)0x0201);
        log[11].ShouldBe((byte)0); // empty key id
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(12)).ShouldBe((ushort)0); // no extensions
        BinaryPrimitives.ReadUInt16BigEndian(log.AsSpan(14)).ShouldBe((ushort)1153);
        log[16 + 1088].ShouldBe((byte)0x04);
        const int HeaderLength = 8 + 1 + 2 + 1 + 2 + 2 + 1153 + 16;
        int firstFrame = BinaryPrimitives.ReadInt32BigEndian(log.AsSpan(HeaderLength));
        firstFrame.ShouldBe("v3 hybrid message 1\n".Length + 16);
    }

    [Fact]
    public void HybridFixture_PublicKeyFile_StillLoadsAsAHybridKey()
    {
        Pqc.RequireOrSkip(Hybrid);
        string publicKey = System.IO.File.ReadAllText(FixturePath("fixture-hybrid-public-key.pem"));

        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(Hybrid);
    }

    private static string FixturePath(string fileName) =>
        Path.Join(AppContext.BaseDirectory, "Fixtures", "v3-hybrid", fileName);
}
