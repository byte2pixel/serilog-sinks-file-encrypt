namespace Serilog.Sinks.File.Encrypt.Interfaces;

/// <summary>
/// Interface for starting a session: creating its key material, writing its framed header, and
/// reporting the secrets the frames are encrypted with.
/// The session header contains the magic bytes, version, key ID, and the protected key material.
/// This is written once per session, followed by multiple messages encrypted with the session's AES key.
/// </summary>
internal interface ISessionWriter
{
    /// <summary>
    /// Creates the session's AES key and nonce through its key-protection suite and writes the session
    /// header to the output stream: magic bytes, version, key ID, and the protected key material.
    /// </summary>
    /// <param name="output">The stream to write the header to.</param>
    /// <param name="headerHash">
    /// Receives the SHA-256 hash of the exact header bytes written to <paramref name="output"/>.
    /// The hash is bound into every frame's AES-GCM associated data to tie frames to their session.
    /// Must be exactly <see cref="EncryptionConstants.HeaderHashLength"/> bytes.
    /// </param>
    /// <returns>The session's AES-GCM key and initial nonce.</returns>
    internal (byte[] AesKey, byte[] Nonce) WriteHeader(Stream output, Span<byte> headerHash);
}
