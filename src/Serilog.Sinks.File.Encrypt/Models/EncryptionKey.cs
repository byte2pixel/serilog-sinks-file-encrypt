using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Models;

/// <summary>
/// The public key that protects each session's AES key, with the algorithm it implies. RSA keys write
/// the v2 format, and ML-KEM and hybrid ML-KEM + P-256 keys write the v3 format, so a log's format
/// follows its key.
/// </summary>
/// <remarks>
/// An <see cref="EncryptionKey"/> holds only public material and is safe to share between loggers.
/// </remarks>
public sealed class EncryptionKey
{
    private readonly RSA? _rsa;
    private readonly KemPublicKey? _kem;

    private EncryptionKey(RSA rsa)
    {
        _rsa = rsa;
        Algorithm = KeyAlgorithm.Rsa;
    }

    private EncryptionKey(KemPublicKey kem)
    {
        _kem = kem;
        Algorithm = kem.Suite.Algorithm;
    }

    /// <summary>
    /// The key's algorithm.
    /// </summary>
    public KeyAlgorithm Algorithm { get; }

    /// <summary>
    /// The longest key id, in UTF-8 bytes, that logs written with this key can carry: 32 for RSA (v2)
    /// and 255 for ML-KEM and hybrid keys (v3).
    /// </summary>
    public int MaxKeyIdLength =>
        Algorithm == KeyAlgorithm.Rsa ? HeaderMetadata.KeyIdLength : V3Layout.MaxKeyIdLength;

    /// <summary>
    /// Reads a public key from text: RSA in XML or PEM, an ML-KEM-768 or ML-KEM-1024 PEM, or a hybrid
    /// ML-KEM-768 + P-256 key as two PEM blocks (the ML-KEM-768 key, then the P-256 key). ML-KEM and
    /// hybrid blocks are SubjectPublicKeyInfo, or unencrypted PKCS#8 private keys whose public parts are used.
    /// </summary>
    /// <param name="key">The key text.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown for an ML-KEM or hybrid key on a platform without ML-KEM.</exception>
    /// <exception cref="CryptographicException">Thrown when the key cannot be parsed, is encrypted, or is too small.</exception>
    /// <exception cref="NotSupportedException">Thrown for an ML-KEM-512 key, or ML-KEM or elliptic-curve blocks in any layout other than the two above, such as another curve or the blocks in the other order.</exception>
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
            return new EncryptionKey(KemPublicKey.FromPem(key, algorithm));
        }
        catch (ArgumentException ex)
        {
            throw new CryptographicException($"Failed to import the {algorithm} key.", ex);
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
        return new EncryptionKey(KemPublicKey.FromMLKem(key));
    }

    /// <summary>
    /// Uses a hybrid public key (<see cref="KeyAlgorithm.MLKem768WithECDiffieHellmanP256"/>) made of an
    /// ML-KEM-768 key and a P-256 elliptic-curve key. Only the public parts are read, so private key
    /// instances work too and the caller may dispose both afterwards.
    /// </summary>
    /// <remarks>
    /// Use both keys for this hybrid key only. The composite construction is analyzed for halves that
    /// are never also used on their own or inside another hybrid key.
    /// </remarks>
    /// <param name="mlKem">An ML-KEM-768 key.</param>
    /// <param name="ecdh">A P-256 key.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="mlKem"/> or <paramref name="ecdh"/> is null.</exception>
    /// <exception cref="NotSupportedException">Thrown when the keys are not ML-KEM-768 and P-256.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown when this platform lacks the hybrid's SHA-3.</exception>
    public static EncryptionKey FromMLKemWithECDiffieHellman(MLKem mlKem, ECDiffieHellman ecdh)
    {
        ArgumentNullException.ThrowIfNull(mlKem);
        ArgumentNullException.ThrowIfNull(ecdh);
        RequireSupport(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        return new EncryptionKey(KemPublicKey.FromComposite(mlKem, ecdh));
    }

    internal IKeyProtectionWriter CreateWriter() =>
        Algorithm == KeyAlgorithm.Rsa ? new RsaOaepKeyWriter(_rsa!) : new MLKemKeyWriter(_kem!);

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
