namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Creates the secrets for a new session and protects them for the reader. A key-protection suite
/// owns the whole step: how the AES key and nonce come into being and how they are wrapped into
/// the header. The session writer frames the result and never inspects it.
/// </summary>
internal interface IKeyProtectionWriter
{
    /// <summary>
    /// The on-disk format version this suite writes.
    /// </summary>
    byte FormatVersion { get; }

    /// <summary>
    /// The longest key id, in UTF-8 bytes, the suite's header can carry.
    /// </summary>
    int MaxKeyIdLength { get; }

    /// <summary>
    /// Creates a fresh AES-GCM key and nonce for one session and the header body that protects them
    /// and names <paramref name="keyId"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the key id is longer than <see cref="MaxKeyIdLength"/> bytes.</exception>
    SessionKeyMaterial CreateSession(string keyId);
}
