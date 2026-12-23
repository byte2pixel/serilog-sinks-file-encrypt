using System.IO.Abstractions;
using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// Writes each decrypted session of a source log again as its own session under a new key, one
/// source frame per new frame, and decides per session whether the new session gets a seal.
/// </summary>
/// <remarks>
/// A new session is sealed only when the reader verified its source as
/// <see cref="SealStatus.Sealed"/>; an unsealed or v1 source is written unsealed, because a seal on
/// the copy would claim a completeness the source never proved. A damaged source (seal count
/// mismatch, invalid seal or a frame that failed to decrypt) is marked
/// <see cref="SessionAction.Refused"/> unless damaged sessions are allowed, in which case it is
/// written unsealed.
/// </remarks>
/// <param name="fileSystem">The file system the output is written to.</param>
/// <param name="outputPath">The file each session is appended to.</param>
/// <param name="key">The new public key.</param>
/// <param name="keyId">The key id written to each new session header.</param>
/// <param name="allowDamaged">Whether damaged sessions are written unsealed instead of refused.</param>
internal sealed class ReencryptingSink(
    IFileSystem fileSystem,
    string outputPath,
    EncryptionKey key,
    string keyId,
    bool allowDamaged
) : IDecryptedRecordSink, IDisposable
{
    private readonly List<(
        SessionResult Session,
        bool Damaged,
        SessionAction Action,
        long? FailedAt
    )> _sessions = [];
    private readonly List<(long Position, string Reason)> _failedHeaders = [];
    private LogWriter? _writer;
    private long? _failedAt;

    /// <summary>
    /// Every finished source session, whether it was damaged, what was written for it and, when a
    /// record of it did not decrypt, where that record starts.
    /// </summary>
    public IReadOnlyList<(
        SessionResult Session,
        bool Damaged,
        SessionAction Action,
        long? FailedAt
    )> Sessions => _sessions;

    /// <summary>
    /// The source session headers that could not be decrypted; their sessions are not in the output.
    /// </summary>
    public IReadOnlyList<(long Position, string Reason)> FailedHeaders => _failedHeaders;

    /// <summary>
    /// Whether at least one new session was written to <c>outputPath</c>.
    /// </summary>
    public bool WroteAnySession { get; private set; }

    /// <inheritdoc />
    public ValueTask WriteFrameAsync(
        ReadOnlyMemory<byte> plaintext,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // LogWriter writes no frame for an empty write, so an empty source frame would otherwise
        // open a session that never gets a header.
        if (plaintext.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        // One file open per session, as the sink itself writes: LogWriter disposes the stream it
        // was given when the session ends.
        _writer ??= new LogWriter(
            fileSystem.File.Open(outputPath, FileMode.Append, FileAccess.Write, FileShare.None),
            key,
            keyId
        );
        _writer.Write(plaintext.Span);
        WroteAnySession = true;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void EndSession(SessionResult session)
    {
        bool damaged =
            session.FailedMessages > 0
            || session.SealStatus is SealStatus.SealCountMismatch or SealStatus.SealInvalid;

        SessionAction action;
        if (damaged && !allowDamaged)
        {
            action = SessionAction.Refused;
            _writer?.CloseUnsealed();
        }
        else if (_writer is null)
        {
            action = SessionAction.Empty;
        }
        else if (!damaged && session.SealStatus == SealStatus.Sealed)
        {
            action = SessionAction.Sealed;
            _writer.Dispose();
        }
        else
        {
            action = SessionAction.Unsealed;
            _writer.CloseUnsealed();
        }

        _writer = null;
        _sessions.Add((session, damaged, action, _failedAt));
        _failedAt = null;
    }

    /// <inheritdoc />
    public void RecordFailed(long position) => _failedAt = position;

    /// <inheritdoc />
    public void HeaderFailed(long position, string reason) =>
        _failedHeaders.Add((position, reason));

    /// <summary>
    /// Ends a session left open by a failed run without a seal, so no copy claims completeness.
    /// </summary>
    public void Dispose()
    {
        _writer?.CloseUnsealed();
        _writer = null;
    }
}
