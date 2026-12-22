namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Creates the secrets for a new session and protects them for the reader. A key-protection suite
/// owns the whole step: how the AES key and nonce come into being and how they are wrapped into
/// the header body. The session writer frames the body and never inspects it.
/// </summary>
internal interface IKeyProtectionWriter
{
    /// <summary>
    /// Creates a fresh AES-GCM key and nonce for one session and the header body that protects them.
    /// </summary>
    SessionKeyMaterial CreateSession();
}
