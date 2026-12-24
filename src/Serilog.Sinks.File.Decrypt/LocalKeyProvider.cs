using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.KeyProtection;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt;

/// <summary>
/// The <see cref="LocalKeyProvider"/> class implements <see cref="IKeyProvider"/> and
/// <see cref="IKemKeyProvider"/> over a local in-memory cache of private keys: RSA keys unwrap the
/// session keys of v1 and v2 logs, and ML-KEM and hybrid ML-KEM-768 + P-256 keys decapsulate those of
/// v3 logs. One key id can hold an RSA key and one ML-KEM or hybrid key at once, so a key rotated from
/// RSA to a post-quantum key keeps its id.
/// </summary>
/// <remarks>
/// A hybrid private key is two PKCS#8 PEM blocks in one text, the ML-KEM-768 key first and the P-256
/// key second, as <see cref="CryptographicUtils.GenerateKeyPair"/> writes it; with a passphrase both
/// blocks are <c>ENCRYPTED PRIVATE KEY</c> blocks under that passphrase.
/// </remarks>
public sealed class LocalKeyProvider : IKeyProvider, IKemKeyProvider, IDisposable
{
    private readonly Dictionary<string, RSA> _rsaKeyCache = [];
    private readonly Dictionary<string, KemPrivateKey> _kemKeyCache = [];
    private readonly Func<RSA> _createRsa = RSA.Create;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a dictionary of key IDs
    /// and their corresponding RSA or ML-KEM private keys in string format. A dictionary holds one key per key ID; use the
    /// <see cref="LocalKeyProvider(IEnumerable{KeyValuePair{string, string}}, string)"/> overload to hold an RSA and an ML-KEM key under the same key ID.
    /// </summary>
    /// <param name="keyMap">A dictionary mapping key IDs to their corresponding private keys in string format.
    /// The keys in the dictionary represent the key IDs that will be used to look up the keys for decryption,
    /// and the values are RSA private keys (XML or PEM), ML-KEM private keys (PKCS#8 PEM) or hybrid
    /// ML-KEM-768 + P-256 private keys (two PKCS#8 PEM blocks).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown if the provided keyMap is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the provided keyMap is empty</exception>
    /// <exception cref="CryptographicException">Thrown if any of the keys in the keyMap are invalid or cannot be parsed.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM or hybrid and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(Dictionary<string, string> keyMap)
        : this(keyMap, passphrase: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a dictionary of key IDs
    /// and their corresponding RSA, ML-KEM or hybrid private keys, where keys may be passphrase-encrypted PKCS#8 PEM
    /// (<c>ENCRYPTED PRIVATE KEY</c> blocks). The same passphrase is applied to every encrypted key
    /// in the map; unencrypted keys ignore it.
    /// </summary>
    /// <param name="keyMap">A dictionary mapping key IDs to their corresponding private keys in string format.</param>
    /// <param name="passphrase">The passphrase for encrypted keys, or null when no key is encrypted.</param>
    /// <exception cref="ArgumentNullException">Thrown if the provided keyMap is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the provided keyMap is empty</exception>
    /// <exception cref="CryptographicException">Thrown if any key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM or hybrid and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(Dictionary<string, string> keyMap, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(keyMap);
        if (keyMap.Count == 0)
        {
            throw new ArgumentException("No private key found.");
        }

        AddKeys(keyMap, passphrase);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class from private keys of any
    /// supported algorithm. Unlike the dictionary overloads, the same key id may appear twice, once with
    /// an RSA key and once with an ML-KEM or hybrid key. Keys are PEM text; ML-KEM and hybrid keys are
    /// PKCS#8 and may be passphrase-encrypted like RSA keys.
    /// </summary>
    /// <param name="keys">Pairs of key ID and private key text.</param>
    /// <param name="passphrase">The passphrase for encrypted keys, or null when no key is encrypted.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="keys"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown if <paramref name="keys"/> is empty, or holds two RSA keys, or two ML-KEM or hybrid keys, under one key ID.</exception>
    /// <exception cref="CryptographicException">Thrown if a key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM or hybrid and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(IEnumerable<KeyValuePair<string, string>> keys, string? passphrase)
        : this(keys, passphrase, RSA.Create) { }

    /// <summary>
    /// <see cref="LocalKeyProvider(IEnumerable{KeyValuePair{string, string}}, string)"/> with the RSA
    /// key objects made by <paramref name="createRsa"/>. A constructor that throws hands out no
    /// provider, so this is how a test sees that the keys it had loaded were disposed.
    /// </summary>
    internal LocalKeyProvider(
        IEnumerable<KeyValuePair<string, string>> keys,
        string? passphrase,
        Func<RSA> createRsa
    )
    {
        ArgumentNullException.ThrowIfNull(keys);
        _createRsa = createRsa;
        AddKeys(keys, passphrase);

        if (_rsaKeyCache.Count == 0 && _kemKeyCache.Count == 0)
        {
            throw new ArgumentException("No private key found.", nameof(keys));
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a single RSA, ML-KEM or hybrid key.
    /// </summary>
    /// <param name="keyId">The key id associated with the private key.</param>
    /// <param name="privateKey">The private key: RSA in XML or PEM format, ML-KEM as PKCS#8 PEM, or a hybrid key as two PKCS#8 PEM blocks.</param>
    /// <exception cref="CryptographicException">Thrown if the key is invalid or cannot be parsed.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if the key is ML-KEM or hybrid and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(string keyId, string privateKey)
        : this(keyId, privateKey, passphrase: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a single RSA, ML-KEM or hybrid key
    /// that may be passphrase-encrypted PKCS#8 PEM (<c>ENCRYPTED PRIVATE KEY</c> blocks).
    /// An unencrypted key ignores the passphrase.
    /// </summary>
    /// <param name="keyId">The key id associated with the private key.</param>
    /// <param name="privateKey">The private key: RSA in XML or PEM format, ML-KEM as PKCS#8 PEM, or a hybrid key as two PKCS#8 PEM blocks, optionally encrypted.</param>
    /// <param name="passphrase">The passphrase for an encrypted key, or null when the key is unencrypted.</param>
    /// <exception cref="CryptographicException">Thrown if the key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if the key is ML-KEM or hybrid and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(string keyId, string privateKey, string? passphrase)
    {
        AddKey(keyId, privateKey, passphrase);
    }

    /// <summary>
    /// Adds every key, disposing the ones already loaded if a later one fails: the constructor throws,
    /// so no caller ever holds a provider to dispose.
    /// </summary>
    private void AddKeys(IEnumerable<KeyValuePair<string, string>> keys, string? passphrase)
    {
        try
        {
            foreach ((string keyId, string privateKey) in keys)
            {
                AddKey(keyId, privateKey, passphrase);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Imports a private key into the cache that matches its algorithm. An ML-KEM or hybrid PKCS#8 key
    /// is recognized by its OIDs. An encrypted key hides its OID: two encrypted blocks are a hybrid key,
    /// and for one block RSA is tried first and ML-KEM second.
    /// </summary>
    private void AddKey(string keyId, string privateKey, string? passphrase)
    {
        bool isMLKem = false;
        KeyAlgorithm algorithm = KeyAlgorithm.Rsa;
        try
        {
            isMLKem = PqcKeyText.TryGetMLKemAlgorithm(privateKey, out algorithm);
        }
        catch (Exception ex) when (ex is NotSupportedException or CryptographicException)
        {
            throw new CryptographicException($"Invalid key for key ID '{keyId}': {ex.Message}", ex);
        }

        if (isMLKem)
        {
            AddKemKey(keyId, ImportKem(keyId, privateKey, algorithm));
            return;
        }

        if (passphrase is not null && PqcKeyText.IsEncryptedKeyPair(privateKey))
        {
            AddKemKey(keyId, ImportEncryptedHybrid(keyId, privateKey, passphrase));
            return;
        }

        if (!CryptographicUtils.IsEncryptedPem(privateKey) || passphrase is null)
        {
            AddRsaKey(keyId, ImportKey(keyId, privateKey, passphrase));
            return;
        }

        // An encrypted PKCS#8 key hides its algorithm, and each import attempt runs the full key
        // derivation. RSA goes first so existing RSA keys pay no extra derivation.
        CryptographicException rsaFailure;
        try
        {
            AddRsaKey(keyId, ImportKey(keyId, privateKey, passphrase));
            return;
        }
        catch (CryptographicException ex)
        {
            rsaFailure = ex;
        }

        KemPrivateKey? kem;
        try
        {
            kem = MLKem.IsSupported
                ? KemPrivateKey.TryFromEncryptedPem(privateKey, passphrase)
                : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or CryptographicException)
        {
            throw new CryptographicException($"Invalid key for key ID '{keyId}': {ex.Message}", ex);
        }

        if (kem is null)
        {
            string platform = MLKem.IsSupported
                ? ""
                : " ML-KEM is not supported on this platform (it needs Windows 11 24H2 / Windows Server 2025 or Linux with OpenSSL 3.5+).";
            throw new CryptographicException(
                $"Invalid key for key ID '{keyId}': it is neither a valid RSA key ({rsaFailure.Message}) nor a valid ML-KEM key; check the passphrase.{platform}",
                rsaFailure
            );
        }

        AddKemKey(keyId, kem);
    }

    private void AddRsaKey(string keyId, RSA key)
    {
        if (!_rsaKeyCache.TryAdd(keyId, key))
        {
            key.Dispose();
            throw new ArgumentException($"An RSA key for key ID '{keyId}' was already added.");
        }
    }

    private void AddKemKey(string keyId, KemPrivateKey key)
    {
        if (!_kemKeyCache.TryAdd(keyId, key))
        {
            key.Dispose();
            throw new ArgumentException(
                $"An ML-KEM or hybrid key for key ID '{keyId}' was already added."
            );
        }
    }

    private static KemPrivateKey ImportKem(string keyId, string privateKey, KeyAlgorithm algorithm)
    {
        string kind = Describe(algorithm);
        if (!PqcKeyText.ReadBlocks(privateKey).All(block => block.IsPrivate))
        {
            throw new CryptographicException(
                $"Invalid {kind} key for key ID '{keyId}': a private key (PKCS#8) is required, not a public key."
            );
        }

        RequireSupport(algorithm, kind);
        try
        {
            return KemPrivateKey.FromPem(privateKey, algorithm);
        }
        catch (Exception ex)
            when (ex is CryptographicException or ArgumentException or NotSupportedException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException(
                $"Invalid {kind} key for key ID '{keyId}': {ex.Message}",
                ex
            );
        }
    }

    private static KemPrivateKey ImportEncryptedHybrid(
        string keyId,
        string privateKey,
        string passphrase
    )
    {
        const KeyAlgorithm Hybrid = KeyAlgorithm.MLKem768WithECDiffieHellmanP256;
        string kind = Describe(Hybrid);
        RequireSupport(Hybrid, kind);
        KemPrivateKey? key;
        try
        {
            key = KemPrivateKey.TryFromEncryptedPem(privateKey, passphrase);
        }
        catch (Exception ex) when (ex is NotSupportedException or CryptographicException)
        {
            throw new CryptographicException(
                $"Invalid {kind} key for key ID '{keyId}': {ex.Message}",
                ex
            );
        }

        return key
            ?? throw new CryptographicException(
                $"Invalid {kind} key for key ID '{keyId}': its two encrypted blocks did not decrypt to an ML-KEM-768 key and a P-256 key; check the passphrase."
            );
    }

    private static string Describe(KeyAlgorithm algorithm) =>
        algorithm == KeyAlgorithm.MLKem768WithECDiffieHellmanP256
            ? "hybrid ML-KEM-768 + P-256"
            : "ML-KEM";

    private static void RequireSupport(KeyAlgorithm algorithm, string kind)
    {
        if (!CryptographicUtils.IsAlgorithmSupported(algorithm))
        {
            throw new PlatformNotSupportedException(
                $"{kind} keys are not supported on this platform. ML-KEM needs Windows 11 24H2 / Windows Server 2025 or Linux with OpenSSL 3.5+; macOS is not supported."
            );
        }
    }

    private RSA ImportKey(string keyId, string privateKey, string? passphrase)
    {
        RSA rsa = _createRsa();
        try
        {
            if (passphrase is null)
            {
                rsa.FromString(privateKey);
            }
            else
            {
                rsa.FromString(privateKey, passphrase);
            }

            return rsa;
        }
        catch (Exception ex)
            when (ex is CryptographicException or ArgumentNullException or ArgumentException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            rsa.Dispose();
            throw new CryptographicException(
                $"Invalid RSA key for key ID '{keyId}': {ex.Message}",
                ex
            );
        }
    }

    /// <summary>
    /// Decrypts the given cipher text using the decryption key associated with the provided key ID.
    /// The cipher text is expected to contain the AES-GCM encrypted session key and nonce, which are necessary for
    /// decrypting the log entries. Implementations of this method should handle the logic for decrypting
    /// the cipher text and returning the decrypted session key and nonce as a byte array.
    /// </summary>
    /// <param name="keyId">The key id that was used to encrypt the AES-GCM session key and nonce</param>
    /// <param name="cipherText">The AES-GCM encrypted session key and nonce that needs to be decrypted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The decrypted AES-GCM session key and nonce as a byte array.
    /// </returns>
    /// <exception cref="InvalidOperationException">Thrown if there is no RSA private key found for the provided key ID.</exception>
    /// <exception cref="CryptographicException">Thrown when RSA decryption of the header fails.</exception>
    /// <remarks>
    /// This class implementation of DecryptAsync is not thread safe.
    /// </remarks>
    public Task<byte[]> DecryptAsync(
        string keyId,
        ReadOnlyMemory<byte> cipherText,
        CancellationToken cancellationToken = default
    )
    {
        _rsaKeyCache.TryGetValue(keyId, out RSA? rsa);
        if (rsa == null)
        {
            throw new InvalidOperationException($"No RSA private key found for KeyId: '{keyId}'.");
        }
        // Decrypt the RSA payload
        byte[] decryptedPayload;
        try
        {
            decryptedPayload = rsa.Decrypt(cipherText.Span, RSAEncryptionPadding.OaepSHA256);
        }
        // this catch is needed because of Interop+Crypto+OpenSslCryptographicException on GitHub Actions Ubuntu runners.
        // The OpenSSL implementation throws a different exception type that derives from CryptographicException, so we catch both.
        catch (Exception ex)
            when (ex is CryptographicException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException("RSA decryption of header failed.", ex);
        }
        return Task.FromResult(decryptedPayload);
    }

    /// <summary>
    /// Returns the key size in bits for the RSA key associated with the provided key ID.
    /// </summary>
    /// <param name="keyId">The key id that was used to encrypt the AES-GCM session key and nonce</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// An integer representing the key size in bits for the RSA key associated with the provided key ID.
    /// </returns>
    /// <exception cref="InvalidOperationException">Thrown if there is no RSA private key found for the provided key ID.</exception>
    /// <remarks>
    /// This implementation does not need to cache the key sizes since it is all in memory, but any implementations
    /// that require an external call to retrieve the key size should consider caching the key sizes to avoid unnecessary calls.
    /// </remarks>
    public Task<int> GetKeySizeAsync(string keyId, CancellationToken cancellationToken = default)
    {
        _rsaKeyCache.TryGetValue(keyId, out RSA? rsa);
        return rsa == null
            ? throw new InvalidOperationException("No private key found.")
            : Task.FromResult(rsa.KeySize);
    }

    /// <summary>
    /// Decapsulates the encapsulation of a v3 session with the ML-KEM or hybrid private key for the request's key ID.
    /// </summary>
    /// <param name="request">The key id, algorithm and encapsulation from the session header.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The 32-byte shared secret; for a hybrid key, the combined secret of both halves. A key that does not belong to the log yields an unrelated secret, not an error.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="request"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown if there is no ML-KEM or hybrid private key for the key ID.</exception>
    /// <exception cref="CryptographicException">Thrown if the key's algorithm differs from the request's, the encapsulation has the wrong length, or its elliptic-curve point is invalid.</exception>
    public Task<byte[]> DecapsulateAsync(
        KemDecapsulationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_kemKeyCache.TryGetValue(request.KeyId, out KemPrivateKey? key))
        {
            throw new InvalidOperationException(
                $"No ML-KEM private key found for KeyId: '{request.KeyId}'."
            );
        }

        if (key.Suite.Algorithm != request.Algorithm)
        {
            throw new CryptographicException(
                $"The ML-KEM key for KeyId '{request.KeyId}' is {key.Suite.Algorithm}, but the log was written with {request.Algorithm}."
            );
        }

        return Task.FromResult(key.Decapsulate(request.Encapsulation.Span));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeRsaKeys();
        foreach (KemPrivateKey key in _kemKeyCache.Values)
        {
            key.Dispose();
        }
    }

    private void DisposeRsaKeys()
    {
        foreach (RSA value in _rsaKeyCache.Values)
        {
            value.Dispose();
        }
    }
}
