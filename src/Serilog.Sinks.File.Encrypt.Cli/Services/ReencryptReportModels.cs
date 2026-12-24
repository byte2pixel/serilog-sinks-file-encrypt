using System.Text.Json.Serialization;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// The outcome of one input file in a reencrypt run. Serialized by member name, such as "Damaged", in --json output.
/// </summary>
public enum ReencryptOutcome
{
    /// <summary>The re-encrypted file was written.</summary>
    Success,

    /// <summary>A runtime error (IO or cryptography) failed the file; nothing was written.</summary>
    Failed,

    /// <summary>
    /// The file was refused before reading: its output exists without --force, would replace the
    /// input, or escapes the output directory.
    /// </summary>
    Refused,

    /// <summary>
    /// The file holds a damaged session or bytes that could not be decrypted, and --allow-damaged
    /// was not given; nothing was written.
    /// </summary>
    Damaged,

    /// <summary>No session could be decrypted (wrong key, wrong --id, or not an encrypted log).</summary>
    NothingDecrypted,
}

/// <summary>
/// What reencrypt wrote for one source session. In a file refused as damaged, an intact session's
/// Sealed or Unsealed is what a run with --allow-damaged would write, and nothing was written.
/// Serialized by member name, such as "Sealed", in --json output.
/// </summary>
public enum SessionAction
{
    /// <summary>The source was verified sealed, so the new session is sealed.</summary>
    Sealed,

    /// <summary>
    /// The new session is written without a seal: the source was unsealed, a v1 session, or damaged
    /// and allowed by --allow-damaged.
    /// </summary>
    Unsealed,

    /// <summary>The source session had no frames, so nothing was written for it.</summary>
    Empty,

    /// <summary>The source session is damaged and --allow-damaged was not given.</summary>
    Refused,
}

/// <summary>
/// One source session of a reencrypt run and what was written for it. In a file that was not
/// written, an intact session's action is what a run with --allow-damaged would write.
/// </summary>
/// <param name="Index">Zero-based order of the session in the source file.</param>
/// <param name="FormatVersion">The source session's format version (1, 2 or 3).</param>
/// <param name="KeyId">The source session's key id.</param>
/// <param name="KeyAlgorithm">The algorithm that protected the source session, as <c>generate --algorithm</c> names it.</param>
/// <param name="SourceSealStatus">The source session's seal status, as <c>decrypt</c> reports it.</param>
/// <param name="DeclaredFrameCount">The frame count the source seal declared, when it authenticated.</param>
/// <param name="Messages">Frames decrypted from the source, which a written file holds again.</param>
/// <param name="FailedMessages">Frames of the source that failed to decrypt.</param>
/// <param name="Damaged">Whether the source failed verification: seal count mismatch, invalid seal or a failed frame.</param>
/// <param name="Action">What was written for the session; in a file with no output, see <see cref="SessionAction"/>.</param>
/// <param name="FailedAtPosition">The byte offset in the source file of the frame or seal that did not decrypt. Nothing of the session from there on was read. Null when every record decrypted.</param>
public sealed record ReencryptSessionReport(
    int Index,
    int FormatVersion,
    string KeyId,
    string KeyAlgorithm,
    string SourceSealStatus,
    ulong? DeclaredFrameCount,
    int Messages,
    int FailedMessages,
    bool Damaged,
    SessionAction Action,
    long? FailedAtPosition
);

/// <summary>
/// A source session header that could not be decrypted, so its session is not in the output.
/// </summary>
/// <param name="Position">The byte offset of the header in the source file.</param>
/// <param name="Reason">Why the header failed.</param>
public sealed record FailedHeaderReport(long Position, string Reason);

/// <summary>
/// The result of one input file in a reencrypt run.
/// </summary>
/// <param name="Input">The source file.</param>
/// <param name="Output">The re-encrypted file, present only when it was written.</param>
/// <param name="Outcome">The file's outcome.</param>
/// <param name="Sessions">Every decrypted source session, in file order.</param>
/// <param name="FailedHeaders">Every source session header that could not be decrypted.</param>
/// <param name="ResyncAttempts">How often the reader skipped undecryptable bytes to find the next session.</param>
/// <param name="Error">Why the file failed or was refused.</param>
public sealed record ReencryptFileReport(
    string Input,
    string? Output,
    ReencryptOutcome Outcome,
    IReadOnlyList<ReencryptSessionReport> Sessions,
    IReadOnlyList<FailedHeaderReport> FailedHeaders,
    int ResyncAttempts,
    string? Error
);

/// <summary>
/// Counts for a reencrypt run. The session counts cover the files that were written.
/// </summary>
public sealed record ReencryptSummary(
    int Files,
    int Succeeded,
    int Failed,
    int Refused,
    int Damaged,
    int NothingDecrypted,
    int SealedSessions,
    int UnsealedSessions
);

/// <summary>
/// The complete machine-readable report emitted by <c>reencrypt --json</c>.
/// <see cref="SchemaVersion"/> is incremented on breaking schema changes.
/// </summary>
/// <param name="SchemaVersion">The report schema version.</param>
/// <param name="TargetAlgorithm">The new key's algorithm, as <c>generate --algorithm</c> names it.</param>
/// <param name="TargetKeyId">The key id written to every new session.</param>
/// <param name="Files">One entry per input file.</param>
/// <param name="Summary">The run's counts.</param>
/// <param name="ExitCode">The process exit code.</param>
public sealed record ReencryptRunReport(
    int SchemaVersion,
    string TargetAlgorithm,
    string TargetKeyId,
    IReadOnlyList<ReencryptFileReport> Files,
    ReencryptSummary Summary,
    int ExitCode
)
{
    /// <summary>
    /// The current --json schema version.
    /// </summary>
    public const int CurrentSchemaVersion = 1;
}

/// <summary>
/// Source-generated JSON context for the reencrypt --json report, with the decrypt report's
/// conventions: camelCase property names, indented, enums as their member names, nulls omitted.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(ReencryptRunReport))]
internal sealed partial class ReencryptReportJsonContext : JsonSerializerContext;
