using Serilog.Sinks.File.Decrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Interfaces;

/// <summary>
/// Receives what <see cref="LogReader"/> decrypts, one record at a time and in file order, so a
/// caller keeps the frame and session boundaries that a single plaintext stream loses. The CLI's
/// reencrypt command uses it to write each source frame and session again under a new key.
/// </summary>
internal interface IDecryptedRecordSink
{
    /// <summary>
    /// Receives one authenticated data frame of the current session.
    /// </summary>
    /// <param name="plaintext">
    /// The frame's plaintext. The buffer is pooled and reused after the call returns, so copy what
    /// must outlive the call.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask WriteFrameAsync(ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken);

    /// <summary>
    /// Receives the outcome of the session whose frames were just delivered. Called once per
    /// session whose header decrypted, before the next session's first frame.
    /// </summary>
    /// <param name="session">The session's seal status and counts.</param>
    void EndSession(SessionResult session);

    /// <summary>
    /// Receives a record of the current session, a frame or its seal, that did not decrypt. The reader
    /// abandons the session there, so <see cref="EndSession"/> follows. Only called in
    /// <see cref="ErrorHandlingMode.Skip"/>.
    /// </summary>
    /// <param name="position">The stream offset of the record's first byte.</param>
    void RecordFailed(long position);

    /// <summary>
    /// Receives a session header that started with the magic bytes but could not be decrypted;
    /// the reader skips to the next header. Only called in <see cref="ErrorHandlingMode.Skip"/>.
    /// </summary>
    /// <param name="position">The stream offset of the header's magic bytes.</param>
    /// <param name="reason">Why the header failed.</param>
    void HeaderFailed(long position, string reason);
}
