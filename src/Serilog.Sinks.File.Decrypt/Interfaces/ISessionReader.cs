using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Interfaces;

/// <summary>
/// The ISessionReader interface defines the contract for reading and decrypting the session header from an encrypted log file. Implementations of this interface are responsible for extracting the AES session key and nonce from the encrypted header using the key provider that matches the session's format version: an RSA private key for v1 and v2, an ML-KEM private key for v3.
/// This allows subsequent log entries to be decrypted using the obtained session key and nonce.
/// </summary>
internal interface ISessionReader
{
    /// <summary>
    /// Reads the session header from the input stream and decrypts it to obtain the AES session key and nonce.
    /// The session header protects the session key with RSA (v1, v2) or ML-KEM (v3) and is opened with the provided <see cref="IKeyProvider"/> or <see cref="IKemKeyProvider"/>
    /// </summary>
    /// <param name="input">The input to decrypt.</param>
    /// <param name="keyProvider">The key provider for RSA sessions (v1, v2); may be null when the log has none.</param>
    /// <param name="kemKeyProvider">The key provider for ML-KEM sessions (v3); may be null when the log has none.</param>
    /// <param name="version">The format version byte already read from the header, which determines whether v2 or v3 verification state (header hash, seal nonce) is computed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="DecryptionContext"/> containing the AES key, nonce for decrypting subsequent messages.</returns>
    /// <exception cref="EndOfStreamException">The end of the stream is reached before the full session info is read.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the provider needed for this session's version is not set or has no key for it.</exception>
    /// <exception cref="CryptographicException">Thrown when decryption of the header failed.</exception>
    /// <exception cref="InvalidDataException">Thrown when then header is not valid.</exception>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="version"/> has no format profile. The check runs before the key ID is read.</exception>
    internal Task<DecryptionContext> ReadSessionAsync(
        Stream input,
        IKeyProvider? keyProvider,
        byte version,
        CancellationToken cancellationToken,
        IKemKeyProvider? kemKeyProvider = null
    );
}
