namespace Serilog.Sinks.File.Encrypt.Interfaces;

/// <summary>
/// Interface for composing the framed session header according to the on-disk format.
/// The framing is the magic bytes, the version byte, then a body whose layout the key-protection
/// suite owns (v1 and v2: padded key ID + RSA payload; v3: see the suite's header layout). From v2 on the
/// composed header bytes are additionally hashed (SHA-256) and bound into every frame's AES-GCM associated data,
/// which is why the header is composed into a contiguous buffer instead of being written
/// piecewise to the stream.
/// </summary>
internal interface IFrameWriter
{
    /// <summary>
    /// Composes the session header into <paramref name="destination"/> according to the format:
    /// 1. Magic bytes (8 bytes)
    /// 2. Version (1 byte)
    /// 3. Body (key ID and protected key material, as the suite wrote it)
    /// Messages following the header are self-framing with length prefixes.
    /// </summary>
    /// <param name="destination">The buffer to compose the session header into. Must be large enough to hold the full header.</param>
    /// <param name="version">The version of the encrypted log format being used.</param>
    /// <param name="body">The suite's header body, written after the version byte.</param>
    /// <returns>The number of bytes written to <paramref name="destination"/>.</returns>
    internal int WriteHeader(Span<byte> destination, byte version, ReadOnlySpan<byte> body);
}
