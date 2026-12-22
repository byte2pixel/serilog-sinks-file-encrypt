using Serilog.Sinks.File.Encrypt.Interfaces;

namespace Serilog.Sinks.File.Encrypt;

/// <inheritdoc />
internal class FrameWriter : IFrameWriter
{
    /// <inheritdoc />
    public int WriteHeader(Span<byte> destination, byte version, ReadOnlySpan<byte> body)
    {
        int offset = 0;

        // Write the magic bytes
        CryptographicUtils.MagicBytes.CopyTo(destination);
        offset += CryptographicUtils.MagicBytes.Length;

        // Write the encrypted log format version
        destination[offset++] = version;

        // Write the suite's header body: everything after the version byte, key id included
        body.CopyTo(destination[offset..]);
        offset += body.Length;

        return offset;
    }
}
