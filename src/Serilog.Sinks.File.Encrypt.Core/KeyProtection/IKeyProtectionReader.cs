using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Reads a session's header after the version byte and recovers the AES-GCM key and nonce from it.
/// The format profile for a version selects the suite; the suite owns the layout of everything
/// after the version byte, key id included.
/// </summary>
internal interface IKeyProtectionReader
{
    /// <summary>
    /// Reads the header that follows the version byte from <paramref name="input"/> and unwraps the
    /// session key material through <paramref name="keys"/>.
    /// </summary>
    Task<OpenedSession> ReadSessionAsync(
        Stream input,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// A session header read and unwrapped by a key-protection suite.
/// </summary>
/// <param name="KeyId">The key id the header names.</param>
/// <param name="HeaderBody">Every header byte after the version byte, exactly as read from disk.</param>
/// <param name="AesKey">The AES-GCM session key.</param>
/// <param name="Nonce">The initial AES-GCM nonce.</param>
/// <param name="Algorithm">The algorithm that protected the key material.</param>
internal sealed record OpenedSession(
    string KeyId,
    byte[] HeaderBody,
    byte[] AesKey,
    byte[] Nonce,
    KeyAlgorithm Algorithm
);
