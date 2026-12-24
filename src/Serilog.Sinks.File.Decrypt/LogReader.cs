using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Decrypt.Sinks;
using Serilog.Sinks.File.Encrypt;

namespace Serilog.Sinks.File.Decrypt;

/// <summary>
/// Reads an encrypted log stream, decrypting messages on-the-fly using the provided decryption keys and options.
/// This class is not thread-safe and is designed to be used for a single decryption operation on a given input stream.
/// It maintains internal state to handle the streaming nature of the log file, allowing it to recover from errors
/// and continue processing subsequent messages or sessions as needed.
/// </summary>
public sealed class LogReader : IDisposable
{
    private enum ReaderState
    {
        ReadingHeader,
        ReadingMessages,
        Completed,
    }

    private ReaderState _state = ReaderState.ReadingHeader;
    private readonly Stream _input;
    private readonly DecryptionOptions _options;
    private DecryptionContext _context = DecryptionContext.Empty;
    private readonly ILogger? _logger;
    private int _decryptedSessions;
    private int _decryptedMessages;
    private int _failedHeaders;
    private int _failedMessages;
    private int _resyncAttempts;
    private long _nextSyncPosition;
    private readonly List<SessionResult> _sessions = [];
    private IDecryptedRecordSink _sink = NullRecordSink.Instance;

    /// <summary>
    /// Initializes a new instance of the EncryptedLogReader class with the specified input stream and decryption options.
    /// </summary>
    /// <param name="input">The input stream</param>
    /// <param name="options">The decryption options</param>
    /// <param name="logger">Optional logger for auditing decryption operations and errors. If not provided, no audit logging will occur.</param>
    /// <exception cref="ArgumentNullException">Thrown if input or options is null</exception>
    /// <exception cref="InvalidOperationException">Thrown if neither <see cref="DecryptionOptions.KeyProvider"/> nor <see cref="DecryptionOptions.KemKeyProvider"/> is set</exception>
    /// <remarks>
    /// This class is not thread-safe and should be used for a single decryption operation on a given input stream.
    /// The caller retains ownership of the input stream, <see cref="DecryptionOptions.KeyProvider"/> and <see cref="DecryptionOptions.KemKeyProvider"/>
    /// </remarks>
    public LogReader(Stream input, DecryptionOptions options, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);

        if (options.KeyProvider is null && options.KemKeyProvider is null)
        {
            throw new InvalidOperationException(
                "A KeyProvider or a KemKeyProvider must be supplied in DecryptionOptions."
            );
        }

        _input = input;
        _options = options;
        _logger = logger;

        if (!Enum.IsDefined(options.ErrorHandlingMode))
        {
            throw new InvalidOperationException(
                $"Invalid error handling mode: {options.ErrorHandlingMode}"
            );
        }

        _logger?.Information("LogReader initialized, ready to process input stream.");
    }

    /// <summary>
    /// Decrypts the log stream and writes the decrypted content to the provided output stream.
    /// This method processes the input stream in a streaming manner, allowing for efficient decryption of large log
    /// files without loading the entire content into memory.
    /// </summary>
    /// <param name="output">The output stream.</param>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <exception cref="CryptographicException">Thrown if decryption fails and the error handling mode is set to ThrowException, or if no messages were decrypted from the input stream.</exception>
    public Task<DecryptionResult> DecryptToStreamAsync(
        Stream output,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        return DecryptToSinkAsync(new StreamRecordSink(output), cancellationToken);
    }

    /// <summary>
    /// Decrypts the log stream like <see cref="DecryptToStreamAsync"/>, handing each decrypted frame,
    /// each finished session and each failed header to <paramref name="sink"/> instead of writing
    /// one plaintext stream, so the caller keeps the frame and session boundaries.
    /// </summary>
    /// <param name="sink">Receives the decrypted records in file order.</param>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <exception cref="CryptographicException">As <see cref="DecryptToStreamAsync"/>.</exception>
    internal async Task<DecryptionResult> DecryptToSinkAsync(
        IDecryptedRecordSink sink,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sink);
        _sink = sink;
        while (_state != ReaderState.Completed)
        {
            await ProcessStreamAsync(cancellationToken);
        }

        _logger?.Information(
            "Decryption completed. Sessions decrypted: {DecryptedSessions}, Messages decrypted: {DecryptedMessages}",
            _decryptedSessions,
            _decryptedMessages
        );

        if (_options.ErrorHandlingMode == ErrorHandlingMode.Skip)
        {
            return new DecryptionResult
            {
                DecryptedSessions = _decryptedSessions,
                DecryptedMessages = _decryptedMessages,
                FailedMessages = _failedMessages,
                FailedHeaders = _failedHeaders,
                ResyncAttempts = _resyncAttempts,
                Sessions = _sessions,
            };
        }

        if (_decryptedSessions == 0)
        {
            throw new CryptographicException("No valid sessions found in the file.");
        }

        if (_decryptedMessages == 0)
        {
            throw new CryptographicException("No messages were decrypted from the input stream.");
        }

        if (_failedMessages > 0 || _failedHeaders > 0)
        {
            throw new CryptographicException(
                $"Decryption completed with errors. Failed headers: {_failedHeaders}, Failed messages: {_failedMessages}."
            );
        }

        return new DecryptionResult
        {
            DecryptedSessions = _decryptedSessions,
            DecryptedMessages = _decryptedMessages,
            FailedMessages = _failedMessages,
            FailedHeaders = _failedHeaders,
            ResyncAttempts = _resyncAttempts,
            Sessions = _sessions,
        };
    }

    private async Task ProcessStreamAsync(CancellationToken cancellationToken)
    {
        switch (_state)
        {
            case ReaderState.ReadingHeader:
                // Process header and prepare for entries
                _input.Position = _nextSyncPosition;
                await ProcessHeaderAsync(cancellationToken);
                break;
            case ReaderState.ReadingMessages:
                // Read and decrypt entries, write to output
                // If end of stream is reached, set state to Completed
                if (IsEndOfStream())
                {
                    FinalizeSession();
                    _state = ReaderState.Completed;
                    break;
                }
                await ProcessMessagesAsync(cancellationToken);
                break;
            case ReaderState.Completed:
                break;
            default:
                // This should never happen, but just in case...
                throw new InvalidOperationException("Invalid reader state");
        }
    }

    private async Task ProcessMessagesAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Process messages from _input, decrypt using keys from _rsaKeyCache, and write to _output
            // Continue to process messages until end of stream or an error occurs which means we might have
            // hit a new session or a corrupted message, in which case we should try to recover by going back to reading the header
            if (!_context.HasKeys)
            {
                throw new InvalidOperationException("No active session for message decryption");
            }

            if (_context.SealSeen && _input.Length - _input.Position < sizeof(int))
            {
                await ProcessShortTailAfterSealAsync(cancellationToken);
                return;
            }

            // Read 4-byte length prefix (big-endian)
            byte[] lengthBuffer = new byte[sizeof(int)];
            await _input.ReadExactlyAsync(lengthBuffer, cancellationToken);

            int messageLength = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);

            // MagicByteDetection is a special negative value that indicates we've likely encountered
            // a new session header marker instead of a valid message length.
            if (messageLength == EncryptionConstants.MagicByteDetection)
            {
                _logger?.Information(
                    "Session header marker likely encountered while reading messages."
                );
                FinalizeSession();
                ReplaceContext(DecryptionContext.Empty);
                _state = ReaderState.ReadingHeader;
                _nextSyncPosition = _input.Position - sizeof(int); // Rewind to start of potential header
                return;
            }

            // SealMarkerDetection introduces the v2 end-of-log seal record where a length
            // prefix would otherwise be. Only meaningful within a v2 session; in a v1 session
            // the value falls through to the length validation below and is treated as corruption.
            if (
                _context.Profile is { HasSeal: true }
                && messageLength == EncryptionConstants.SealMarkerDetection
            )
            {
                await ProcessSealAsync(cancellationToken);
                return;
            }

            // Nothing but a new session header (handled above) may legitimately follow the seal.
            if (_context.SealSeen)
            {
                throw DataAfterSeal();
            }

            // Validate the length prefix before allocating. A corrupt or malicious value
            // (negative, zero, too small to hold the authentication tag, or larger than the
            // bytes remaining in the stream) must not crash decryption or trigger an
            // unbounded allocation. Treat it as corruption so Skip mode can resync instead
            // of throwing an unhandled ArgumentOutOfRangeException/OutOfMemoryException.
            long remainingBytes = _input.Length - _input.Position;
            if (messageLength < EncryptionConstants.TagLength || messageLength > remainingBytes)
            {
                throw new InvalidDataException(
                    $"Invalid message length {messageLength} at position {_input.Position - sizeof(int)}."
                );
            }

            // Read the encrypted message (ciphertext + tag)
            byte[] encryptedMessage = ArrayPool<byte>.Shared.Rent(messageLength);
            try
            {
                await ReadAndDecryptMessage(encryptedMessage, messageLength, cancellationToken);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(encryptedMessage);
            }
        }
        catch (Exception ex)
            when (_options.ErrorHandlingMode != ErrorHandlingMode.ThrowException
                && ex is not OperationCanceledException
                && ex
                    is CryptographicException
                        or FormatException
                        or InvalidDataException
                        or EndOfStreamException
            )
        {
            // Handle message processing errors, try to recover if possible. The failed session is
            // poisoned: after one authentication failure neither the nonce lockstep nor the frame
            // sequence can be trusted, so the reader only re-establishes decryption at the next
            // session header. The remainder of the failed session is never
            // re-entered, which is what guarantees a frame can never be silently accepted with
            // the wrong sequence after an error.
            _logger?.Error(ex, "Message processing error at position: {Position}", _input.Position);
            _resyncAttempts++;
            _failedMessages++;
            _context.FailedMessages++;
            // _nextSyncPosition only advances past an accepted record, so it still holds the failed
            // one's first byte.
            FinalizeSession(failedAtPosition: _nextSyncPosition);
            ReplaceContext(DecryptionContext.Empty);
            // The search starts here, not in ProcessHeaderAsync, which counts bytes that are not a
            // header as a lost session. These bytes belong to the session counted just above.
            ResyncAtNextHeader();
        }
    }

    /// <summary>
    /// Handles a file that ends one to three bytes after the seal, too few for a length prefix.
    /// The rule is the one for longer data: the beginning of a session start marker is a session
    /// cut off by the end of the file, and anything else makes the seal invalid.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="CryptographicException">Thrown for bytes that do not start a session.</exception>
    private async Task ProcessShortTailAfterSealAsync(CancellationToken cancellationToken)
    {
        byte[] tail = new byte[_input.Length - _input.Position];
        await _input.ReadExactlyAsync(tail, cancellationToken);
        if (!CryptographicUtils.MagicBytes.AsSpan().StartsWith(tail))
        {
            throw DataAfterSeal();
        }

        FinalizeSession();
        ReplaceContext(DecryptionContext.Empty);
        ReportCutOffMarker();
        _state = ReaderState.Completed;
    }

    /// <summary>
    /// Marks the session's seal invalid and returns the error for data that follows it.
    /// </summary>
    private CryptographicException DataAfterSeal()
    {
        _context.SealStatus = SealStatus.SealInvalid;
        return new CryptographicException(
            $"Unexpected data after the end-of-log seal record at position {_nextSyncPosition}."
        );
    }

    private async Task ReadAndDecryptMessage(
        byte[] encryptedMessage,
        int messageLength,
        CancellationToken cancellationToken
    )
    {
        await _input.ReadExactlyAsync(encryptedMessage, 0, messageLength, cancellationToken);

        // Decrypt the message
        int ciphertextLength = messageLength - EncryptionConstants.TagLength;
        if (ciphertextLength < 0)
        {
            throw new InvalidDataException("Message too short to contain authentication tag");
        }

        byte[] plaintext = ArrayPool<byte>.Shared.Rent(ciphertextLength);
        try
        {
            DecryptFrame(encryptedMessage, ciphertextLength, plaintext);

            // Increment nonce for next message
            _context.Nonce.IncreaseNonce();
            _context.FrameSequence++;
            _context.DecryptedMessages++;

            await _sink.WriteFrameAsync(plaintext.AsMemory(0, ciphertextLength), cancellationToken);
            _decryptedMessages++;
            _nextSyncPosition = _input.Position;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(plaintext);
        }
    }

    /// <summary>
    /// Decrypts a single data frame. For v2 sessions the frame's associated data
    /// (header hash + frame sequence + frame type) is reconstructed from the reader's own state,
    /// so any dropped, reordered, duplicated, or cross-session-spliced frame fails authentication.
    /// v1 frames carry no associated data.
    /// </summary>
    /// <param name="encryptedMessage">the encrypted message</param>
    /// <param name="ciphertextLength">the length of the encrypted text</param>
    /// <param name="plaintext">the buffer that the decrypted text goes into</param>
    private void DecryptFrame(byte[] encryptedMessage, int ciphertextLength, byte[] plaintext)
    {
        using var aes = new AesGcm(_context.SessionKey, EncryptionConstants.TagLength);
        if (_context.Profile is { BindsAssociatedData: true })
        {
            Span<byte> aad = stackalloc byte[EncryptionConstants.AadLength];
            BuildAad(aad, _context.FrameSequence, EncryptionConstants.FrameTypeData);
            aes.Decrypt(
                _context.Nonce,
                encryptedMessage.AsSpan(0, ciphertextLength),
                encryptedMessage.AsSpan(ciphertextLength, EncryptionConstants.TagLength),
                plaintext.AsSpan(0, ciphertextLength),
                aad
            );
        }
        else
        {
            aes.Decrypt(
                _context.Nonce,
                encryptedMessage.AsSpan(0, ciphertextLength),
                encryptedMessage.AsSpan(ciphertextLength, EncryptionConstants.TagLength),
                plaintext.AsSpan(0, ciphertextLength)
            );
        }
    }

    /// <summary>
    /// Composes the associated data for a v2 record from the active session's header hash,
    /// the given frame sequence, and the record type.
    /// </summary>
    /// <param name="aad">the aad buffer</param>
    /// <param name="frameSequence">the frame sequence</param>
    /// <param name="frameType">the frame type</param>
    private void BuildAad(Span<byte> aad, ulong frameSequence, byte frameType)
    {
        _context.HeaderHash.CopyTo(aad);
        BinaryPrimitives.WriteUInt64BigEndian(
            aad[EncryptionConstants.HeaderHashLength..],
            frameSequence
        );
        aad[EncryptionConstants.AadLength - 1] = frameType;
    }

    /// <summary>
    /// Processes the v2 end-of-log seal record whose 4-byte marker has just been consumed.
    /// A fully present, authenticated seal resolves the session to <see cref="SealStatus.Sealed"/>
    /// (or <see cref="SealStatus.SealCountMismatch"/> when its declared frame count differs from
    /// the frames actually decrypted — the fingerprint of tail truncation of a cleanly closed log).
    /// A partially written seal is an unclean close, not tampering: the session stays unsealed and
    /// no error is raised. A seal that fails authentication, or a second seal, is tampering.
    /// </summary>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <exception cref="CryptographicException">Thrown when the seal has already been seen or </exception>
    private async Task ProcessSealAsync(CancellationToken cancellationToken)
    {
        if (_context.SealSeen)
        {
            _context.SealStatus = SealStatus.SealInvalid;
            throw new CryptographicException("Duplicate end-of-log seal record encountered.");
        }

        long remainingBytes = _input.Length - _input.Position;

        // A marker immediately followed by a new session header means the writer crashed after
        // persisting only the 4-byte marker and the file was appended to on restart: a partially
        // written seal, not tampering. Leave the stream positioned at the header so the next
        // read finds the magic bytes and the appended session processes normally; this session
        // finalizes as unsealed. The end of the file may cut that header off inside its own marker.
        if (remainingBytes >= sizeof(int))
        {
            byte[] peek = new byte[Math.Min(remainingBytes, CryptographicUtils.MagicBytes.Length)];
            await _input.ReadExactlyAsync(peek, cancellationToken);
            _input.Position -= peek.Length;
            if (CryptographicUtils.MagicBytes.AsSpan().StartsWith(peek))
            {
                _logger?.Information(
                    "Seal marker followed by a new session header at position {Position}; treating as a partially written seal, session remains unsealed.",
                    _input.Position
                );
                return;
            }
        }

        if (remainingBytes < EncryptionConstants.SealRecordRemainderLength)
        {
            // Partially written seal: the writer was interrupted mid-close. Indistinguishable
            // from a crash, so report the session as unsealed rather than tampered.
            _logger?.Information(
                "Partially written seal record at position {Position}; session remains unsealed.",
                _input.Position
            );
            _input.Position = _input.Length;
            return;
        }

        byte[] sealRecord = new byte[EncryptionConstants.SealRecordRemainderLength];
        await _input.ReadExactlyAsync(sealRecord, cancellationToken);

        ulong declaredFrameCount;
        try
        {
            declaredFrameCount = DecryptSeal(sealRecord);
        }
        catch (CryptographicException)
        {
            _context.SealSeen = true;
            _context.SealStatus = SealStatus.SealInvalid;
            throw;
        }

        _context.SealSeen = true;
        _context.DeclaredFrameCount = declaredFrameCount;
        _context.SealStatus =
            declaredFrameCount == _context.FrameSequence
                ? SealStatus.Sealed
                : SealStatus.SealCountMismatch;
        _nextSyncPosition = _input.Position;

        if (_context.SealStatus == SealStatus.SealCountMismatch)
        {
            _logger?.Error(
                "Seal record declares {Declared} frames but {Decrypted} were decrypted — the session tail was truncated.",
                declaredFrameCount,
                _context.FrameSequence
            );
        }
    }

    /// <summary>
    /// Authenticates and decrypts the seal record's payload using the session's reserved seal
    /// nonce (initial nonce counter − 1), which keeps the seal verifiable regardless of how many
    /// data frames survived. Returns the declared final frame count.
    /// </summary>
    /// <param name="sealRecord">The seal record that will be decrypted.</param>
    private ulong DecryptSeal(byte[] sealRecord)
    {
        Span<byte> aad = stackalloc byte[EncryptionConstants.AadLength];
        BuildAad(aad, 0, EncryptionConstants.FrameTypeSeal);

        Span<byte> plaintext = stackalloc byte[EncryptionConstants.SealPlaintextLength];
        using var aes = new AesGcm(_context.SessionKey, EncryptionConstants.TagLength);
        aes.Decrypt(
            _context.SealNonce,
            sealRecord.AsSpan(0, EncryptionConstants.SealPlaintextLength),
            sealRecord.AsSpan(
                EncryptionConstants.SealPlaintextLength,
                EncryptionConstants.TagLength
            ),
            plaintext,
            aad
        );

        return BinaryPrimitives.ReadUInt64BigEndian(plaintext);
    }

    /// <summary>
    /// Records the outcome of the active session (if any) as a <see cref="SessionResult"/>.
    /// Called when a session ends: a new session header is found, the end of the stream is
    /// reached, or the session is abandoned after an error. In
    /// <see cref="ErrorHandlingMode.ThrowException"/> mode this is also where a positively
    /// detected truncation (seal count mismatch) and — when
    /// <see cref="DecryptionOptions.RequireSealed"/> is set — any non-sealed session fail the run.
    /// </summary>
    /// <param name="failedAtPosition">The offset of the record the session was abandoned at, if one did not decrypt.</param>
    /// <exception cref="CryptographicException">Thrown when there is a seal count mismatch or when the RequireSealed option is set and the session was not sealed.</exception>
    private void FinalizeSession(long? failedAtPosition = null)
    {
        if (!_context.HasKeys)
        {
            return;
        }

        SealStatus status = SealStatus.NotApplicable;
        if (_context.Profile is { HasSeal: true })
        {
            status = _context.SealSeen ? _context.SealStatus : SealStatus.Unsealed;
        }

        var session = new SessionResult
        {
            Index = _sessions.Count,
            FormatVersion = _context.Version,
            KeyId = _context.KeyId,
            KeyAlgorithm = _context.KeyAlgorithm,
            SealStatus = status,
            DeclaredFrameCount = _context.DeclaredFrameCount,
            DecryptedMessages = _context.DecryptedMessages,
            FailedMessages = _context.FailedMessages,
        };
        _sessions.Add(session);
        _sink.EndSession(session, failedAtPosition);

        if (status is not SealStatus.Sealed and not SealStatus.NotApplicable)
        {
            _logger?.Warning(
                "Session {Index} completed with seal status {SealStatus}.",
                session.Index,
                status
            );
        }

        if (_options.ErrorHandlingMode != ErrorHandlingMode.ThrowException)
        {
            return;
        }

        if (status == SealStatus.SealCountMismatch)
        {
            throw new CryptographicException(
                $"Session {session.Index}: seal record declares {session.DeclaredFrameCount} frames "
                    + $"but {session.DecryptedMessages} were decrypted — the log tail was truncated."
            );
        }

        if (_options.RequireSealed && status != SealStatus.Sealed)
        {
            throw new CryptographicException(
                $"Session {session.Index} is not verified as sealed (status: {status}) and RequireSealed is enabled."
            );
        }
    }

    private async Task ProcessHeaderAsync(CancellationToken cancellationToken)
    {
        while (_state == ReaderState.ReadingHeader)
        {
            if (!IsRoomForMagicBytes())
            {
                await ProcessCutOffMarkerAsync(cancellationToken);
                _state = ReaderState.Completed;
                return;
            }

            long headerPosition = _nextSyncPosition;
            try
            {
                await ReadMarkerAndHeaderAsync(cancellationToken);
                _state = ReaderState.ReadingMessages;
            }
            catch (InvalidDataException ex)
                when (_options.ErrorHandlingMode != ErrorHandlingMode.ThrowException)
            {
                // Only a wrong marker arrives here: ProcessSessionHeaderAsync wraps its own failures.
                _logger?.Error(ex, "Invalid data encountered while reading header");
                bool foundHeader = ResyncAtNextHeader();

                // In a log that holds a session, these bytes are taken for a session whose marker is
                // damaged: nothing else can say that its messages are missing. An input without any
                // session keeps zero failures, which is how callers tell a foreign file.
                if (foundHeader || _decryptedSessions > 0)
                {
                    _failedHeaders++;
                    _sink.HeaderFailed(headerPosition, ex.Message);
                }
            }
            catch (CryptographicException ex)
                when (_options.ErrorHandlingMode != ErrorHandlingMode.ThrowException)
            {
                _logger?.Error(
                    ex,
                    "Cryptographic error encountered while processing header, likely due to invalid session key or corrupted header data."
                );
                ResyncAtNextHeader();
            }
        }
    }

    /// <summary>
    /// Reports a session whose start marker the end of the file cuts off, which is what a writer
    /// stopped while starting the session leaves. Any other bytes too few for a marker are ignored.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="CryptographicException">Thrown for such a session in <see cref="ErrorHandlingMode.ThrowException"/> mode.</exception>
    private async Task ProcessCutOffMarkerAsync(CancellationToken cancellationToken)
    {
        // The first four bytes decide, as they do for the end of a session in ProcessMessagesAsync.
        byte[] start = new byte[sizeof(int)];
        int bytesRead = await _input.ReadAtLeastAsync(
            start,
            start.Length,
            throwOnEndOfStream: false,
            cancellationToken
        );
        if (
            bytesRead < start.Length
            || BinaryPrimitives.ReadInt32BigEndian(start) != EncryptionConstants.MagicByteDetection
        )
        {
            return;
        }

        ReportCutOffMarker();
    }

    /// <summary>
    /// Counts the session at the sync position, whose start marker is cut off, as a failed header.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown instead in <see cref="ErrorHandlingMode.ThrowException"/> mode.</exception>
    private void ReportCutOffMarker()
    {
        string reason =
            $"The session start marker at position {_nextSyncPosition} is cut off by the end of the file.";
        if (_options.ErrorHandlingMode == ErrorHandlingMode.ThrowException)
        {
            throw new CryptographicException(reason);
        }

        _logger?.Error("Header processing error: {Reason}", reason);
        _failedHeaders++;
        _sink.HeaderFailed(_nextSyncPosition, reason);
    }

    /// <summary>
    /// Moves to the next session header at or after the sync position, or completes the run when
    /// there is none.
    /// </summary>
    /// <returns>Whether a header was found.</returns>
    private bool ResyncAtNextHeader()
    {
        _state = ReaderState.ReadingHeader;

        _logger?.Information(
            "Unreadable data at position {InputPosition}, attempting to resync at the next header.",
            _input.Position
        );

        long foundPos = FindNextHeader();

        if (foundPos >= 0)
        {
            _nextSyncPosition = foundPos;
            _resyncAttempts++;
            _input.Position = _nextSyncPosition;
            return true;
        }

        _state = ReaderState.Completed;
        return false;
    }

    private async Task ReadMarkerAndHeaderAsync(CancellationToken cancellationToken)
    {
        var markerBuffer = new Memory<byte>(new byte[CryptographicUtils.MagicBytes.Length]);
        await _input.ReadExactlyAsync(markerBuffer, cancellationToken);
        if (IsHeaderMarker(markerBuffer))
        {
            await ProcessSessionHeaderAsync(cancellationToken);
        }
        else
        {
            _nextSyncPosition++;
            throw new InvalidDataException(
                $"Invalid header marker at position {_input.Position - CryptographicUtils.MagicBytes.Length}"
            );
        }
    }

    private async Task ProcessSessionHeaderAsync(CancellationToken cancellationToken)
    {
        _logger?.Information(
            "Possible header marker found at position attempting to read session header."
        );
        try
        {
            byte[] version = new byte[1];
            await _input.ReadExactlyAsync(version, cancellationToken);
            // An unknown version has no format profile, so SessionReader rejects it before reading the key.
            var sessionReader = new SessionReader();
            ReplaceContext(
                await sessionReader.ReadSessionAsync(
                    _input,
                    _options.KeyProvider,
                    version[0],
                    cancellationToken,
                    _options.KemKeyProvider
                )
            );
            _decryptedSessions++;
            _nextSyncPosition = _input.Position;
        }
        catch (Exception ex)
            when (_options.ErrorHandlingMode != ErrorHandlingMode.ThrowException
                && (
                    ex
                    is CryptographicException
                        or InvalidDataException
                        or NotSupportedException
                        or InvalidOperationException
                        // A header cut off by the end of the stream is damage, not a clean end.
                        or EndOfStreamException
                )
            )
        {
            _failedHeaders++;
            _sink.HeaderFailed(_nextSyncPosition, ex.Message);
            _nextSyncPosition++;
            throw new CryptographicException(
                $"Failed to process session at position {_input.Position}: {ex.Message}",
                ex
            );
        }
        catch (EndOfStreamException ex)
        {
            // ThrowException mode: fail the file as for any other bad header, rather than letting
            // a cut-off header pass as the end of a complete file.
            throw new CryptographicException(
                $"The session header at position {_nextSyncPosition} is cut off by the end of the file.",
                ex
            );
        }
    }

    private static bool IsHeaderMarker(Memory<byte> markerBuffer) =>
        markerBuffer.Span.SequenceEqual(CryptographicUtils.MagicBytes);

    private bool IsEndOfStream() => _input.Position >= _input.Length;

    private bool IsRoomForMagicBytes() =>
        _input.Length - _input.Position >= CryptographicUtils.MagicBytes.Length;

    /// <summary>
    /// Replaces the active decryption context, zeroing the previous session's key material first
    /// so it does not linger in managed memory.
    /// </summary>
    /// <param name="next">The next context.</param>
    private void ReplaceContext(DecryptionContext next)
    {
        _context.Clear();
        _context = next;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Wipe any remaining session key material.
        _context.Clear();
    }

    private long FindNextHeader()
    {
        _input.Position = _nextSyncPosition;
        byte[] buffer = new byte[8192];
        // Bytes kept from the end of the previous piece, so a header split across two reads is
        // seen whole.
        int carried = 0;
        int bytesRead;

        while ((bytesRead = _input.Read(buffer, carried, buffer.Length - carried)) > 0)
        {
            int length = carried + bytesRead;
            int found = buffer.AsSpan(0, length).IndexOf(CryptographicUtils.MagicBytes);
            if (found >= 0)
            {
                return _input.Position - length + found;
            }

            // A stream may return fewer bytes than asked, even fewer than a header is long.
            carried = Math.Min(length, CryptographicUtils.MagicBytes.Length - 1);
            Array.Copy(buffer, length - carried, buffer, 0, carried);
        }

        return -1; // Not found
    }
}
