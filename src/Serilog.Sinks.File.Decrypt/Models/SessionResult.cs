using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Models;

/// <summary>
/// Per-session outcome of a decryption run. A log file contains one session per file open
/// (rolling files and application restarts append new sessions), and each session is
/// independently keyed and independently sealed.
/// </summary>
public sealed record SessionResult
{
    /// <summary>
    /// Zero-based order in which the session was encountered in the input stream.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>
    /// The on-disk format version of the session header: 1 or 2 for RSA sessions, and 3 for
    /// ML-KEM and hybrid sessions.
    /// </summary>
    public required byte FormatVersion { get; init; }

    /// <summary>
    /// The key ID from the session header identifying which key protected the session: an RSA key
    /// for v1 and v2 sessions (up to 32 bytes), or an ML-KEM or hybrid key for v3 sessions (up to
    /// 255 bytes). Empty when no key ID was configured.
    /// </summary>
    public string KeyId { get; init; } = "";

    /// <summary>
    /// The algorithm that protected the session's AES key: <see cref="KeyAlgorithm.Rsa"/> for v1 and v2
    /// sessions, an ML-KEM or hybrid algorithm for v3 sessions.
    /// </summary>
    public KeyAlgorithm KeyAlgorithm { get; init; }

    /// <summary>
    /// The end-of-log seal verification status. See <see cref="Models.SealStatus"/> for the
    /// meaning of each value.
    /// </summary>
    public required SealStatus SealStatus { get; init; }

    /// <summary>
    /// The frame count declared by the session's seal record. Only present when the seal was
    /// found and authenticated (<see cref="SealStatus.Sealed"/> or
    /// <see cref="SealStatus.SealCountMismatch"/>).
    /// </summary>
    public ulong? DeclaredFrameCount { get; init; }

    /// <summary>
    /// Number of messages successfully decrypted from this session.
    /// </summary>
    public int DecryptedMessages { get; init; }

    /// <summary>
    /// Number of message decryption failures attributed to this session.
    /// </summary>
    public int FailedMessages { get; init; }
}
