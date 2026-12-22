using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Models;

/// <summary>
/// The public key that protects each session's AES key, with the algorithm it implies. RSA keys write
/// the v2 format and ML-KEM keys write the v3 format, so a log's format follows its key.
/// </summary>
/// <remarks>
/// An <see cref="EncryptionKey"/> holds only public material and is safe to share between loggers.
/// </remarks>
public sealed class EncryptionKey
{
    private readonly RSA? _rsa;
    private readonly byte[]? _encapsulationKey;

    private EncryptionKey(RSA rsa)
    {
        _rsa = rsa;
        Algorithm = KeyAlgorithm.Rsa;
    }

    private EncryptionKey(KeyAlgorithm algorithm, byte[] encapsulationKey)
    {
        _encapsulationKey = encapsulationKey;
        Algorithm = algorithm;
    }

    /// <summary>
    /// The key's algorithm.
    /// </summary>
    public KeyAlgorithm Algorithm { get; }

    /// <summary>
    /// The longest key id, in UTF-8 bytes, that logs written with this key can carry: 32 for RSA (v2)
    /// and 255 for ML-KEM (v3).
    /// </summary>
    public int MaxKeyIdLength =>
        Algorithm == KeyAlgorithm.Rsa ? HeaderMetadata.KeyIdLength : V3Layout.MaxKeyIdLength;

    /// <summary>
    /// Reads a public key from text: RSA in XML or PEM, or an ML-KEM-768 or ML-KEM-1024 PEM
    /// (SubjectPublicKeyInfo, or an unencrypted PKCS#8 private key whose public part is used).
    /// </summary>
    /// <param name="key">The key text.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown for an ML-KEM key on a platform without ML-KEM.</exception>
    /// <exception cref="CryptographicException">Thrown when the key cannot be parsed, is encrypted, or is too small.</exception>
    /// <exception cref="NotSupportedException">Thrown for an ML-KEM-512 key.</exception>
    public static EncryptionKey FromPem(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (!PqcKeyText.TryGetMLKemAlgorithm(key, out KeyAlgorithm algorithm))
        {
            RSA rsa = RSA.Create();
            try
            {
                rsa.FromString(key);
                return FromRsa(rsa);
            }
            catch
            {
                rsa.Dispose();
                throw;
            }
        }

        RequireSupport(algorithm);
        try
        {
#pragma warning disable SYSLIB5006 // PEM import is experimental in .NET 10; the key bytes are pinned by tests.
            using MLKem mlkem = MLKem.ImportFromPem(key);
#pragma warning restore SYSLIB5006
            return FromMLKem(mlkem);
        }
        catch (ArgumentException ex)
        {
            throw new CryptographicException("Failed to import ML-KEM key.", ex);
        }
    }

    /// <summary>
    /// Uses an RSA public key. The key is not copied: the caller keeps it alive while the logger uses it.
    /// </summary>
    /// <param name="rsa">The RSA key, at least 2048 bits.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="rsa"/> is null.</exception>
    /// <exception cref="CryptographicException">Thrown when the key is smaller than 2048 bits.</exception>
    public static EncryptionKey FromRsa(RSA rsa)
    {
        ArgumentNullException.ThrowIfNull(rsa);
        if (rsa.KeySize < EncryptionConstants.MinimumRsaKeySize)
        {
            throw new CryptographicException("RSA key size is too small");
        }

        return new EncryptionKey(rsa);
    }

    /// <summary>
    /// Uses an ML-KEM public key. Only its encapsulation key is read, so a private key instance
    /// works too and the caller may dispose it afterwards.
    /// </summary>
    /// <param name="key">An ML-KEM-768 or ML-KEM-1024 key.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is null.</exception>
    /// <exception cref="NotSupportedException">Thrown for an ML-KEM-512 key.</exception>
    public static EncryptionKey FromMLKem(MLKem key)
    {
        ArgumentNullException.ThrowIfNull(key);

        KeyAlgorithm algorithm;
        if (key.Algorithm == MLKemAlgorithm.MLKem768)
        {
            algorithm = KeyAlgorithm.MLKem768;
        }
        else if (key.Algorithm == MLKemAlgorithm.MLKem1024)
        {
            algorithm = KeyAlgorithm.MLKem1024;
        }
        else
        {
            throw new NotSupportedException(
                $"{key.Algorithm.Name} is not supported; use ML-KEM-768 or ML-KEM-1024."
            );
        }

        return new EncryptionKey(algorithm, key.ExportEncapsulationKey());
    }

    internal IKeyProtectionWriter CreateWriter() =>
        Algorithm == KeyAlgorithm.Rsa
            ? new RsaOaepKeyWriter(_rsa!)
            : new MLKemKeyWriter(Algorithm, _encapsulationKey!);

    internal static void RequireSupport(KeyAlgorithm algorithm)
    {
        if (!CryptographicUtils.IsAlgorithmSupported(algorithm))
        {
            throw new PlatformNotSupportedException(
                $"{algorithm} keys are not supported on this platform. ML-KEM needs Windows 11 24H2 / Windows Server 2025 or Linux with OpenSSL 3.5+; macOS is not supported."
            );
        }
    }
}
