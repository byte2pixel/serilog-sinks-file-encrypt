using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt;

/// <summary>
/// The <see cref="LocalKeyProvider"/> class implements <see cref="IKeyProvider"/> and
/// <see cref="IKemKeyProvider"/> over a local in-memory cache of private keys: RSA keys unwrap the
/// session keys of v1 and v2 logs, and ML-KEM keys decapsulate those of v3 logs. One key id can hold
/// an RSA key and an ML-KEM key at once, so a key rotated from RSA to ML-KEM keeps its id.
/// </summary>
public sealed class LocalKeyProvider : IKeyProvider, IKemKeyProvider, IDisposable
{
    private readonly Dictionary<string, RSA> _rsaKeyCache = [];
    private readonly Dictionary<string, (KeyAlgorithm Algorithm, MLKem Key)> _kemKeyCache = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a dictionary of key IDs
    /// and their corresponding RSA or ML-KEM private keys in string format. A dictionary holds one key per key ID; use the
    /// <see cref="LocalKeyProvider(IEnumerable{KeyValuePair{string, string}}, string)"/> overload to hold an RSA and an ML-KEM key under the same key ID.
    /// </summary>
    /// <param name="keyMap">A dictionary mapping key IDs to their corresponding private keys in string format.
    /// The keys in the dictionary represent the key IDs that will be used to look up the keys for decryption,
    /// and the values are RSA private keys (XML or PEM) or ML-KEM private keys (PKCS#8 PEM).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown if the provided keyMap is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the provided keyMap is empty</exception>
    /// <exception cref="CryptographicException">Thrown if any of the keys in the keyMap are invalid or cannot be parsed.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(Dictionary<string, string> keyMap)
        : this(keyMap, passphrase: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a dictionary of key IDs
    /// and their corresponding RSA or ML-KEM private keys, where keys may be passphrase-encrypted PKCS#8 PEM
    /// (<c>ENCRYPTED PRIVATE KEY</c> blocks). The same passphrase is applied to every encrypted key
    /// in the map; unencrypted keys ignore it.
    /// </summary>
    /// <param name="keyMap">A dictionary mapping key IDs to their corresponding private keys in string format.</param>
    /// <param name="passphrase">The passphrase for encrypted keys, or null when no key is encrypted.</param>
    /// <exception cref="ArgumentNullException">Thrown if the provided keyMap is null.</exception>
    /// <exception cref="ArgumentException">Thrown if the provided keyMap is empty</exception>
    /// <exception cref="CryptographicException">Thrown if any key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(Dictionary<string, string> keyMap, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(keyMap);
        if (keyMap.Count == 0)
        {
            throw new ArgumentException("No private key found.");
        }

        foreach ((string key, string privateKey) in keyMap)
        {
            AddKey(key, privateKey, passphrase);
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class from private keys of any
    /// supported algorithm. Unlike the dictionary overloads, the same key id may appear twice, once with
    /// an RSA key and once with an ML-KEM key. Keys are PEM text; ML-KEM keys are PKCS#8 and may be
    /// passphrase-encrypted like RSA keys.
    /// </summary>
    /// <param name="keys">Pairs of key ID and private key text.</param>
    /// <param name="passphrase">The passphrase for encrypted keys, or null when no key is encrypted.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="keys"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown if <paramref name="keys"/> is empty, or holds two keys of the same algorithm under one key ID.</exception>
    /// <exception cref="CryptographicException">Thrown if a key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if a key is ML-KEM and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(IEnumerable<KeyValuePair<string, string>> keys, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach ((string keyId, string privateKey) in keys)
        {
            AddKey(keyId, privateKey, passphrase);
        }

        if (_rsaKeyCache.Count == 0 && _kemKeyCache.Count == 0)
        {
            throw new ArgumentException("No private key found.", nameof(keys));
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a single RSA or ML-KEM key.
    /// </summary>
    /// <param name="keyId">The key id associated with the private key.</param>
    /// <param name="privateKey">The private key: RSA in XML or PEM format, or ML-KEM as PKCS#8 PEM.</param>
    /// <exception cref="CryptographicException">Thrown if the key is invalid or cannot be parsed.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if the key is ML-KEM and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(string keyId, string privateKey)
        : this(keyId, privateKey, passphrase: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalKeyProvider"/> class with a single RSA or ML-KEM key
    /// that may be a passphrase-encrypted PKCS#8 PEM (<c>ENCRYPTED PRIVATE KEY</c> block).
    /// An unencrypted key ignores the passphrase.
    /// </summary>
    /// <param name="keyId">The key id associated with the private key.</param>
    /// <param name="privateKey">The private key: RSA in XML or PEM format, or ML-KEM as PKCS#8 PEM, optionally encrypted.</param>
    /// <param name="passphrase">The passphrase for an encrypted key, or null when the key is unencrypted.</param>
    /// <exception cref="CryptographicException">Thrown if the key is invalid, encrypted without a passphrase, or the passphrase is wrong.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if the key is ML-KEM and this platform has no ML-KEM support.</exception>
    public LocalKeyProvider(string keyId, string privateKey, string? passphrase)
    {
        AddKey(keyId, privateKey, passphrase);
    }

    /// <summary>
    /// Imports a private key into the cache that matches its algorithm. An ML-KEM PKCS#8 key is
    /// recognized by its OID; an encrypted key hides its OID, so RSA is tried first and ML-KEM second.
    /// </summary>
    private void AddKey(string keyId, string privateKey, string? passphrase)
    {
        bool isMLKem = false;
        KeyAlgorithm algorithm = KeyAlgorithm.Rsa;
        try
        {
            isMLKem = PqcKeyText.TryGetMLKemAlgorithm(privateKey, out algorithm);
        }
        catch (NotSupportedException ex)
        {
            throw new CryptographicException($"Invalid key for key ID '{keyId}': {ex.Message}", ex);
        }

        if (isMLKem)
        {
            AddKemKey(keyId, algorithm, ImportMLKem(keyId, privateKey));
            return;
        }

        if (!CryptographicUtils.IsEncryptedPem(privateKey) || passphrase is null)
        {
            _rsaKeyCache.Add(keyId, ImportKey(keyId, privateKey, passphrase));
            return;
        }

        // An encrypted PKCS#8 key hides its algorithm, and each import attempt runs the full key
        // derivation. RSA goes first so existing RSA keys pay no extra derivation.
        CryptographicException rsaFailure;
        try
        {
            _rsaKeyCache.Add(keyId, ImportKey(keyId, privateKey, passphrase));
            return;
        }
        catch (CryptographicException ex)
        {
            rsaFailure = ex;
        }

        MLKem? kem = MLKem.IsSupported ? TryImportEncryptedMLKem(privateKey, passphrase) : null;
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

        AddKemKey(
            keyId,
            kem.Algorithm == MLKemAlgorithm.MLKem768
                ? KeyAlgorithm.MLKem768
                : KeyAlgorithm.MLKem1024,
            kem
        );
    }

    private void AddKemKey(string keyId, KeyAlgorithm algorithm, MLKem key)
    {
        if (!_kemKeyCache.TryAdd(keyId, (algorithm, key)))
        {
            key.Dispose();
            throw new ArgumentException($"An ML-KEM key for key ID '{keyId}' was already added.");
        }
    }

    private static MLKem ImportMLKem(string keyId, string privateKey)
    {
        if (!privateKey.Contains("-----BEGIN PRIVATE KEY-----", StringComparison.Ordinal))
        {
            throw new CryptographicException(
                $"Invalid ML-KEM key for key ID '{keyId}': a private key (PKCS#8) is required, not a public key."
            );
        }

        if (!MLKem.IsSupported)
        {
            throw new PlatformNotSupportedException(
                "ML-KEM keys are not supported on this platform. ML-KEM needs Windows 11 24H2 / Windows Server 2025 or Linux with OpenSSL 3.5+; macOS is not supported."
            );
        }

        try
        {
#pragma warning disable SYSLIB5006 // PEM import is experimental in .NET 10; the key bytes are pinned by tests.
            return MLKem.ImportFromPem(privateKey);
#pragma warning restore SYSLIB5006
        }
        catch (Exception ex)
            when (ex is CryptographicException or ArgumentException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException(
                $"Invalid ML-KEM key for key ID '{keyId}': {ex.Message}",
                ex
            );
        }
    }

    private static MLKem? TryImportEncryptedMLKem(string privateKey, string passphrase)
    {
        try
        {
#pragma warning disable SYSLIB5006 // PEM import is experimental in .NET 10; the key bytes are pinned by tests.
            MLKem key = MLKem.ImportFromEncryptedPem(privateKey, passphrase);
#pragma warning restore SYSLIB5006
            return
                key.Algorithm == MLKemAlgorithm.MLKem768
                || key.Algorithm == MLKemAlgorithm.MLKem1024
                ? key
                : throw new CryptographicException("ML-KEM-512 keys are not supported.");
        }
        catch (Exception ex)
            when (ex is CryptographicException or ArgumentException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            // Not an ML-KEM key, or a wrong passphrase: the caller reports it together with the RSA failure.
            return null;
        }
    }

    private static RSA ImportKey(string keyId, string privateKey, string? passphrase)
    {
        try
        {
            var rsa = RSA.Create();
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
    /// Decapsulates the encapsulation of a v3 session with the ML-KEM private key for the request's key ID.
    /// </summary>
    /// <param name="request">The key id, algorithm and encapsulation from the session header.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The 32-byte shared secret. A key that does not belong to the log yields an unrelated secret, not an error.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="request"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown if there is no ML-KEM private key for the key ID.</exception>
    /// <exception cref="CryptographicException">Thrown if the key's algorithm differs from the request's, or decapsulation fails.</exception>
    public Task<byte[]> DecapsulateAsync(
        KemDecapsulationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_kemKeyCache.TryGetValue(request.KeyId, out (KeyAlgorithm Algorithm, MLKem Key) entry))
        {
            throw new InvalidOperationException(
                $"No ML-KEM private key found for KeyId: '{request.KeyId}'."
            );
        }

        if (entry.Algorithm != request.Algorithm)
        {
            throw new CryptographicException(
                $"The ML-KEM key for KeyId '{request.KeyId}' is {entry.Algorithm}, but the log was written with {request.Algorithm}."
            );
        }

        byte[] sharedSecret = new byte[EncryptionConstants.SessionKeyLength];
        entry.Key.Decapsulate(request.Encapsulation.Span, sharedSecret);
        return Task.FromResult(sharedSecret);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeRsaKeys();
        foreach ((KeyAlgorithm _, MLKem key) in _kemKeyCache.Values)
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
