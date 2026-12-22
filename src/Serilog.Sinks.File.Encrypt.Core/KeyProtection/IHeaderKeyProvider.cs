namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The decryption-side view of a key provider that a key-protection reader needs. Core cannot
/// reference the public <c>IKeyProvider</c>, which lives in the decrypt library, so the decrypt
/// library adapts that interface to this one.
/// </summary>
internal interface IHeaderKeyProvider
{
    /// <summary>
    /// Returns the size in bits of the key material associated with <paramref name="keyId"/>.
    /// </summary>
    Task<int> GetKeySizeAsync(string keyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unwraps <paramref name="cipherText"/> with the key associated with <paramref name="keyId"/>.
    /// </summary>
    Task<byte[]> DecryptAsync(
        string keyId,
        ReadOnlyMemory<byte> cipherText,
        CancellationToken cancellationToken = default
    );
}
