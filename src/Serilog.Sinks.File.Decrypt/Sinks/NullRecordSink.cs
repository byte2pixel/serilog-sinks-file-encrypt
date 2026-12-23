using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Sinks;

/// <summary>
/// Discards every record. Holds the reader's sink slot until a decryption run sets the real one.
/// </summary>
internal sealed class NullRecordSink : IDecryptedRecordSink
{
    public static readonly NullRecordSink Instance = new();

    private NullRecordSink() { }

    /// <inheritdoc />
    public ValueTask WriteFrameAsync(
        ReadOnlyMemory<byte> plaintext,
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public void EndSession(SessionResult session) { }

    /// <inheritdoc />
    public void RecordFailed(long position) { }

    /// <inheritdoc />
    public void HeaderFailed(long position, string reason) { }
}
