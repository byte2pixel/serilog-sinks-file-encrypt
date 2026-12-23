using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Sinks;

/// <summary>
/// Writes every decrypted frame to one plaintext stream, flushing after each frame so a reader of
/// the output sees each message as soon as it is decrypted.
/// </summary>
/// <param name="output">The plaintext stream; the caller keeps ownership.</param>
internal sealed class StreamRecordSink(Stream output) : IDecryptedRecordSink
{
    /// <inheritdoc />
    public async ValueTask WriteFrameAsync(
        ReadOnlyMemory<byte> plaintext,
        CancellationToken cancellationToken
    )
    {
        await output.WriteAsync(plaintext, cancellationToken);
        await output.FlushAsync(cancellationToken);
    }

    /// <inheritdoc />
    public void EndSession(SessionResult session) { }

    /// <inheritdoc />
    public void RecordFailed(long position) { }

    /// <inheritdoc />
    public void HeaderFailed(long position, string reason) { }
}
