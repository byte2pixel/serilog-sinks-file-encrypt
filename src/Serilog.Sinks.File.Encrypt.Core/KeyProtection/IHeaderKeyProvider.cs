using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The decryption-side view of the key providers that a key-protection reader needs. Core cannot
/// reference the public provider interfaces, which live in the decrypt library, so the decrypt
/// library adapts them to this one.
/// </summary>
internal interface IHeaderKeyProvider
{
    /// <summary>
    /// Returns the size in bits of the RSA key associated with <paramref name="keyId"/>.
    /// </summary>
    Task<int> GetKeySizeAsync(string keyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unwraps <paramref name="cipherText"/> with the RSA key associated with <paramref name="keyId"/>.
    /// </summary>
    Task<byte[]> DecryptAsync(
        string keyId,
        ReadOnlyMemory<byte> cipherText,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Decapsulates <paramref name="encapsulation"/> with the KEM key associated with
    /// <paramref name="keyId"/> and returns the shared secret.
    /// </summary>
    Task<byte[]> DecapsulateAsync(
        string keyId,
        KeyAlgorithm algorithm,
        ReadOnlyMemory<byte> encapsulation,
        CancellationToken cancellationToken = default
    );
}
