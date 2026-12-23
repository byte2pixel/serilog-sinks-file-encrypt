using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

namespace Example.Benchmarks.Keys;

/// <summary>The key types the suites measure. Each RSA size is its own entry because RSA cost grows with the modulus.</summary>
public enum BenchmarkKey
{
    Rsa2048,
    Rsa3072,
    Rsa4096,
    MLKem768,
    MLKem1024,
    Hybrid,
}

/// <summary>A key pair generated during setup: the public key for writing, the private PEM for reading.</summary>
public sealed record GeneratedKey(EncryptionKey PublicKey, string PrivateKeyPem);

/// <summary>
/// Generates throwaway key pairs in memory during benchmark setup. Nothing is written to disk, so no
/// key material lives in the repository and each run measures freshly generated keys.
/// </summary>
public static class BenchmarkKeys
{
    public static GeneratedKey Generate(BenchmarkKey key)
    {
        (string publicPem, string privatePem) = key switch
        {
            BenchmarkKey.Rsa2048 => CryptographicUtils.GenerateRsaKeyPair(2048, KeyFormat.Pem),
            BenchmarkKey.Rsa3072 => CryptographicUtils.GenerateRsaKeyPair(3072, KeyFormat.Pem),
            BenchmarkKey.Rsa4096 => CryptographicUtils.GenerateRsaKeyPair(4096, KeyFormat.Pem),
            BenchmarkKey.MLKem768 => CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768),
            BenchmarkKey.MLKem1024 => CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem1024),
            BenchmarkKey.Hybrid => CryptographicUtils.GenerateKeyPair(
                KeyAlgorithm.MLKem768WithECDiffieHellmanP256
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
        };

        return new GeneratedKey(EncryptionKey.FromPem(publicPem), privatePem);
    }
}
