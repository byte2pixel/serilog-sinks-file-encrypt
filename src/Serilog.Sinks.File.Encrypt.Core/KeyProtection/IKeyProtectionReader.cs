namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Reads a session's protected header body and recovers the AES-GCM key and nonce from it. The
/// format profile for a version selects the suite; the suite never sees the version byte itself.
/// </summary>
internal interface IKeyProtectionReader
{
    /// <summary>
    /// Reads the header body that follows the key ID from <paramref name="input"/>. Its length is
    /// fixed by the suite and the key associated with <paramref name="keyId"/>.
    /// </summary>
    Task<ReadOnlyMemory<byte>> ReadHeaderBodyAsync(
        Stream input,
        string keyId,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Unwraps <paramref name="headerBody"/> through <paramref name="keys"/> and returns the AES-GCM
    /// key and nonce it protects.
    /// </summary>
    Task<(byte[] AesKey, byte[] Nonce)> UnwrapAsync(
        string keyId,
        ReadOnlyMemory<byte> headerBody,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    );
}
