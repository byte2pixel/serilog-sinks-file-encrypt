using System.Text.Json;
using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Tests;

/// <summary>
/// Known-answer tests for the hybrid ML-KEM-768 + P-256 suite. The suite is the IETF composite KEM
/// MLKEM768-ECDH-P256-SHA3-256 (draft-ietf-lamps-pq-composite-kem-24) built from .NET 10 primitives,
/// so other implementations of the draft can read its sessions only if its bytes match theirs
/// exactly. The vectors come from the draft itself and from .NET 11's CompositeMLKem, an
/// independent implementation of the same draft.
/// </summary>
public sealed class CompositeKemTests
{
    private const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;

    [Fact]
    public void Combiner_MatchesTheDraftsWorkedExample()
    {
        // draft-ietf-lamps-pq-composite-kem-24, Appendix F: the combiner example for this composite.
        byte[] secret = new byte[32];

        CompositeKem.MLKem768P256.Combine(
            Convert.FromHexString(
                "6d3276357ad978c1bd5e29a8685485054050f9e1053d7069c5f4835268a6c491"
            ),
            Convert.FromHexString(
                "ceafe405ce8f90f9c63f46bd8d1a1957198a30158086d6fef9c79ed5554f71da"
            ),
            Convert.FromHexString(
                "049eac6c0971e46b8f372467a80888796fc2d73e7c3791c883e7faacf22a238ee6"
                    + "f30e25fb794f857bb922190b53451e1870768894482ae1947c3b598df79035a8"
            ),
            Convert.FromHexString(
                "049fff7dd66e18dc54735c554d3c8d224e21a4356836e9cb09037a305649c99532"
                    + "b741da10e1e954e67a9177513019f7d805943bcc8accf41b36345120243c79b7"
            ),
            secret
        );

        Convert
            .ToHexStringLower(secret)
            .ShouldBe("16e8fab0756916e3ca976caf5ac4c64503e3f16ad616e2a8454c4377774454f4");
    }

    [Theory]
    [InlineData("draft-24")]
    [InlineData("dotnet11-1")]
    [InlineData("dotnet11-2")]
    [InlineData("dotnet11-3")]
    public void Vector_Decapsulates_ToItsSharedSecret(string vectorId)
    {
        Pqc.RequireOrSkip(Hybrid);
        CompositeVector vector = CompositeVector.Get(vectorId);
        using KemPrivateKey key = KemPrivateKey.FromPem(vector.PrivateKeyPem(), Hybrid);

        key.Decapsulate(vector.Ciphertext).ShouldBe(vector.SharedSecret);
    }

    [Theory]
    [InlineData("draft-24")]
    [InlineData("dotnet11-1")]
    [InlineData("dotnet11-2")]
    [InlineData("dotnet11-3")]
    public void Encapsulating_ToAVectorKey_FollowsTheDraft(string vectorId)
    {
        Pqc.RequireOrSkip(Hybrid);
        CompositeVector vector = CompositeVector.Get(vectorId);
        KemPublicKey publicKey = KemPublicKey.FromPem(vector.PublicKeyPem(), Hybrid);

        publicKey.Encapsulate(out byte[] encapsulation, out byte[] sharedSecret);

        // Checked twice: by the draft's construction typed in the test helper, and by the library's
        // own decapsulation with the vector's private key.
        encapsulation.Length.ShouldBe(1088 + 65);
        using MLKem mlKem = vector.MLKemPrivateKey();
        using ECDiffieHellman ecdh = vector.EcdhPrivateKey();
        V3TestSessionBuilder.DecapsulateHybrid(mlKem, ecdh, encapsulation).ShouldBe(sharedSecret);
        using KemPrivateKey privateKey = KemPrivateKey.FromPem(vector.PrivateKeyPem(), Hybrid);
        privateKey.Decapsulate(encapsulation).ShouldBe(sharedSecret);
    }

    [Theory]
    [InlineData(1152)]
    [InlineData(1154)]
    [InlineData(1088)]
    public void Decapsulate_RejectsAnEncapsulationOfAnotherLength(int length)
    {
        Pqc.RequireOrSkip(Hybrid);
        using KemPrivateKey key = KemPrivateKey.FromPem(
            CompositeVector.Draft.PrivateKeyPem(),
            Hybrid
        );
        byte[] encapsulation = new byte[length];
        CompositeVector.Draft.Ciphertext.AsSpan(0, Math.Min(length, 1153)).CopyTo(encapsulation);

        Should
            .Throw<CryptographicException>(() => key.Decapsulate(encapsulation))
            .Message.ShouldContain("needs 1153");
    }

    [Theory]
    [InlineData(1088, 0x04 ^ 0x02)] // the point's format byte becomes 0x02 (compressed)
    [InlineData(1088 + 1, 0x01)] // a bit of the x-coordinate
    [InlineData(1088 + 33, 0x80)] // a bit of the y-coordinate
    public void Decapsulate_RejectsAnEphemeralPointThatIsNotOnTheCurve(int offset, int flip)
    {
        Pqc.RequireOrSkip(Hybrid);
        using KemPrivateKey key = KemPrivateKey.FromPem(
            CompositeVector.Draft.PrivateKeyPem(),
            Hybrid
        );
        byte[] encapsulation = [.. CompositeVector.Draft.Ciphertext];
        encapsulation[offset] ^= (byte)flip;

        Should
            .Throw<CryptographicException>(() => key.Decapsulate(encapsulation))
            .Message.ShouldContain("point");
    }

    /// <summary>
    /// A known-answer vector for MLKEM768-ECDH-P256-SHA3-256 in the shape of the draft's
    /// testvectors.json: the raw composite public key (ML-KEM-768 encapsulation key then the
    /// uncompressed P-256 point), the raw private key (64-byte ML-KEM seed then the RFC 5915
    /// ECPrivateKey), a ciphertext and its shared secret.
    /// </summary>
    private sealed class CompositeVector(
        byte[] publicKey,
        byte[] privateKey,
        byte[] ciphertext,
        byte[] sharedSecret
    )
    {
        /// <summary>
        /// The draft's test vector for id-MLKEM768-ECDH-P256-SHA3-256 (testvectors.json published
        /// with draft-ietf-lamps-pq-composite-kem-24).
        /// </summary>
        public static readonly CompositeVector Draft = new(
            Convert.FromBase64String(
                """
                V3k0G9Q4zByBIdlxmqUpGIUaupIpOntacLiZDBF5EuSj99xNHhav3kiAONafgpVXhkdhHKwYyEKp
                8LCfooN4XsaCJIVv0OEdrPMDxsE0dQsCJtOvM4SOGxckruAAyUArKLt3FYdkJMQRZTJmMHRtYcEF
                gzZ2sMMIidM31TapevaVLmQXwXVGiLYRO4xLdMGUSwddITYYhGdnz4YXvbA5RVqZqSun6wdOfubK
                BJCTWvwqw+es02MF+ydjrBIgdJYiP2AN+jhIw8m111IvoLbMP5bNr5IOzaS3m9VILOU49nqPOyB+
                DWSwo0QocTybs+gtCWuKJ+A9nuUp7uCx/8NO06fIdUiiljGbzJK8FFsIGVG4rZAAeVEy93c2hVLM
                8ymmQ6eAvosrcNqsPzy4YVEuQEMLfYZt/Pc82SQK8AuXUOllZyeoRCgvEsxdoASWD2tilVCBHelD
                E2WZlonNr1WoZSRgS7s00wrCmMKmYTCL+9d1XiEsPeOCwhBb+vLGA4nDh4K9n/gc/SxMMuwpXiOV
                BnxO2RZd72OxPLSTMHoLAyR4RZtPy/ovRrx3M9sSg/ZJyrp3hueeEUOThaitEOZOXAt1skKG46A0
                nIWwrbybgRc+4imwyus5ntiQLLcznjN9vqLGYEZ0l1dJ4nIID0ewllYHVZTASJPNZNRnhYthZVQ8
                vKRVfzGzFDJO5udjdyyfgPwEiKhfZ3k3KETDQ7WDYNR2WeoapsOqVDEij5aGYlaAroCmq8QRRvyS
                kTwcnrQhSKdiTxqWGVy77ZQLBxa75rqav2hGucV1cDQBf3RXb/oIl5hyAbFbIBqSa4S+qaRanbtc
                ZRaPspCHuZYjUSl8jroBOnUU/5VbgCsw0KhRj6C/t3YfDyIJdONt/YJxV2fJfdVZgpAqnUVJJsQO
                uCBPPaUUmsk61HZO/ggWSJU/XKNNtwEDvQkB3Es0QJyKe2ZvKIgzclkZ9PFBkXUy17hvXPo0fLyI
                D5HLI9bDtyZW8FyK/DKQSYQo4vk5NflwoqVYSapRrTatmVyYyGtgKjs4kvmrN5pZQ0UCR5FM/BQy
                XFNe+iKv/DG0mEw7ikWOxogvpeI3wvsMhwEO6vJHLkmiPmalxXLBVnSmGeWVa1RJZcNI5KERDiae
                oMXIGOi27NIi/aovpkpAe7cU3CPNSim/TVIJNNE9yHgCS8SD+JZz8csRcQm6TlkubLikv+AVVaeG
                F7Z/TqG3phsTLFoO3AKfClm9nDFZ9nO2AQigVckqm2tP35h6NSwtwAgVRDYJGzMfHcw0+3gZhXjA
                EfUzvbHIl5wRG7zPNABYquCTHIRX6jmgaRbMNRi73OPF8Xgi1ME02DNSuUrP6IKepUIfP6ZQ7Poj
                3yUPyCJ3z4ddzuLHJnnKdoiyPQA8JhxWFVgwINI0vZO+faslquCKPmkRVmWTihqyL3NfMekIXxYG
                iuONBQiwrbSLecBSpOYcBqmpBqUq71Exe4Cj8ENtagGJzdauPiV7AQaZmvWxNfsqmuxR8Pl1Nyh9
                tOWN1eGKf3YwKYajOTDoFYSSzeDbbxabHsBpSGBghyb8Rwt4c8PGLyrObGsEVMGnTPl/k3iPLwGt
                BbzfMOepTKIVD1iuvt6JsLVdDhkmZ/TVtOiv6OHC6+qKRcE1fv+sfyez8s7+XIKmuqRMMg==
                """
            ),
            Convert.FromBase64String(
                """
                DrfpFnh41DS7cs053bub5c5BjsGLPbDmC8ZzQwfzXSMvfegClXVSoSF6lU66s09Le2hZjgnd5oFI
                746Eox6pMjAxAgEBBCCxycX+GtIToqcWXxZk77NGUVnvrUwp6qgSOPHkCCGdPqAKBggqhkjOPQMB
                Bw==
                """
            ),
            Convert.FromBase64String(
                """
                GbdMhwmgy3+/3fLb2t6+iG/gfoYxOtmJ3WDwvmxQJ6MVYkAwdW9ZD/ynae58tAFCuAPvo7gsN86a
                MJEImCKLqtSTx5h7U3xuiWIhdG8qjdIixNyKZLog3RpoJvJ5o6L6zwY6f4nxE/v1Z4/gUkc0WmCJ
                txlrFYgsEyoo2oPMIeJA8MwwJ4PqHTukwT0tFQPzOJwjBr05vKxA/JfR9sQXTaFPgAADIrVnuJ5r
                4B5j16hgQTKN7JZeWCzWxW1zn/HVhp0RsonG1EPgT5YbNlhtHYPk+XKsW30CqZovoElB6v5iFGir
                0rvo4Vyn8PWwDoauB2joXlGnyDEN4y4Ej698d21tSVCYXFyvBogysIy5ir2AP4RbEemPwkDsBRms
                AMej8RmRsW+4XozZpAKAnyOU5Faj69nWOJ8GUjdR7M0kouOVGOcfPyungq4oe17rdx/yz3q10nYw
                GK8BiaHzD3O4H79smOpbd1K1Rmz/JjVOL45vs4yf2sQh5wq1P/lIHbr6O1Fr//LrGXOiOY2b7aXH
                ZcQX0sXTt7v6tsPUwtg3em7dyRiHduhHmXuyIurJa+yIvbkWHuQPgTULS1w9ZTmIydDHuL2nr6GJ
                /qfF0LdS2lm54Bj4ntEItEdSnwJJMTxsgxLq1MZo/MpQuBOitkorOpaiMaVFTEqIB+EtKp7NwyMV
                srnq+O2Hazw3v1zvV8BKjnSSj6+1BuKTTY8K9Y1mh7FtlD1mAWK03v2Z3UQpk+mavKH+KfPJcG7D
                4IO81CQfU28qtFpoNWu+LmbL06xVo5myy/oGoUDmpIzRrgPWggNkra/Ww+/pjFQiQEHjjBK/btKu
                gAs/bVMSwT7hQn/AF4dm8WM2VpJHXePYZx3aosGslXQ+1ZCqeEWUQLE78hqYaLlxSqkIOb4R+VRB
                MVSln/oYWHaHIHgIEkZF0YWr/CR/bPRDLGIcOAm3wl4Y7qXfS6kboXspuzEUHFx2PFMkiChtksTc
                MpRZhKtHXPgSiaRDjCAPH11xWeKnNDhim2cGCuUn9obwKnytvf9QCif+htBC04IRK4YhyyyP7vON
                U/zPUA8eFf2fSy2C7mIBsy+QwwrQ0NEchHafoIMyjVaAuT8FuGE3aNS/ApLZCVgtYb64AMBRxX/K
                dTdn7rLFSJyqxhthIyHzHTQabF6TAXa7BuNKwRhMCNSIl+EPp+QvNPLL+gB3lneDK+Z7CdVujy7m
                r8gdnN9ONPpKxFnri5a7Xtt6M0NT6KfNViR9Mcn7Y2ssq8ddCBYUKxrZqHjJ3xtDkz540rmVlNN+
                4HUZ/MiUuKZpeLxSSSvGlNUW1tT9KHSZKtYdfl//HT5wUtaZ1vS+HNGDmORGWTeV3r+OdK55oZwG
                ID3fFn9SckZbY22TuGzx7TlUvRQjJPUq6LvI/3SKs4aKIgPRbs+1VZZqvcKsogB23PtkV7aU+Wn/
                b/2G4UsEpfCt6sy5uo+OWBnhtYZncPVsSbE8+qk4Rm3ebXh8F67CcjqH+rH5IG++A8JXfl5Nt53X
                5MHmLZZG66I/IuMPIw==
                """
            ),
            Convert.FromBase64String("5pTtXjyM3EMv644Sj2GYfpySSUsIYy+HEA1Z2ksOSHc=")
        );

        /// <summary>
        /// Vectors made by .NET 11's CompositeMLKem, frozen in Vectors/mlkem768-p256-dotnet11.json
        /// (see the README beside it).
        /// </summary>
        private static readonly Dictionary<string, CompositeVector> _dotNet11 = Load(
            "mlkem768-p256-dotnet11.json"
        );

        public byte[] Ciphertext { get; } = ciphertext;

        public byte[] SharedSecret { get; } = sharedSecret;

        public static CompositeVector Get(string id) => id == "draft-24" ? Draft : _dotNet11[id];

        public MLKem MLKemPrivateKey() =>
            MLKem.ImportPrivateSeed(MLKemAlgorithm.MLKem768, privateKey.AsSpan(0, 64));

        public ECDiffieHellman EcdhPrivateKey()
        {
            ECDiffieHellman ecdh = ECDiffieHellman.Create();
            ecdh.ImportECPrivateKey(privateKey.AsSpan(64), out int read);
            read.ShouldBe(privateKey.Length - 64);
            return ecdh;
        }

        public string PrivateKeyPem()
        {
            using MLKem mlKem = MLKemPrivateKey();
            using ECDiffieHellman ecdh = EcdhPrivateKey();
            return PqcKeys.HybridPrivatePem(mlKem, ecdh);
        }

        public string PublicKeyPem()
        {
            using MLKem mlKem = MLKem.ImportEncapsulationKey(
                MLKemAlgorithm.MLKem768,
                publicKey.AsSpan(0, 1184)
            );
            using ECDiffieHellman ecdh = ECDiffieHellman.Create(
                new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    Q = new ECPoint
                    {
                        X = publicKey[(1184 + 1)..(1184 + 33)],
                        Y = publicKey[(1184 + 33)..],
                    },
                }
            );
            return PqcKeys.HybridPublicPem(mlKem, ecdh);
        }

        private static Dictionary<string, CompositeVector> Load(string fileName)
        {
            using FileStream file = System.IO.File.OpenRead(
                Path.Combine(AppContext.BaseDirectory, "Vectors", fileName)
            );
            using JsonDocument json = JsonDocument.Parse(file);
            return json
                .RootElement.GetProperty("tests")
                .EnumerateArray()
                .ToDictionary(
                    test => test.GetProperty("tcId").GetString()!,
                    test => new CompositeVector(
                        test.GetProperty("ek").GetBytesFromBase64(),
                        test.GetProperty("dk").GetBytesFromBase64(),
                        test.GetProperty("c").GetBytesFromBase64(),
                        test.GetProperty("k").GetBytesFromBase64()
                    )
                );
        }
    }
}
