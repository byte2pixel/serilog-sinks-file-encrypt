using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Serilog.Sinks.File.Encrypt.Interfaces;
using Serilog.Sinks.File.Encrypt.KeyProtection;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt;

/// <summary>
/// Session writer for the encrypted log format. Creates each session's key material through its
/// key-protection suite, writes the framed session header once, and hands back the key and nonce
/// together with the SHA-256 hash of the written header bytes.
/// </summary>
internal sealed class SessionWriter : ISessionWriter
{
    private readonly IFrameWriter _frameWriter;
    private readonly IKeyProtectionWriter _keyProtection;
    private readonly string _keyId;

    /// <summary>
    /// Initializes a new instance of the <see cref="SessionWriter"/> class.
    /// </summary>
    /// <param name="keyProtection">The key-protection suite that creates and protects each session's key material.</param>
    /// <param name="keyId">The key ID for the key used to protect the session data.</param>
    /// <param name="frameWriter">Optional frame writer for composing the framed header. Defaults to <see cref="FrameWriter"/>.</param>
    internal SessionWriter(
        IKeyProtectionWriter keyProtection,
        string keyId = "",
        IFrameWriter? frameWriter = null
    )
    {
        _keyId = keyId;
        _frameWriter = frameWriter ?? new FrameWriter();
        _keyProtection = keyProtection;
    }

    /// <inheritdoc />
    public (byte[] AesKey, byte[] Nonce) WriteHeader(Stream output, Span<byte> headerHash)
    {
        if (headerHash.Length != EncryptionConstants.HeaderHashLength)
        {
            throw new ArgumentException(
                $"headerHash must be exactly {EncryptionConstants.HeaderHashLength} bytes, but was {headerHash.Length} bytes.",
                nameof(headerHash)
            );
        }

        Span<byte> keyIdBytes = Encoding.UTF8.GetBytes(_keyId);
        if (keyIdBytes.Length > HeaderMetadata.KeyIdLength)
        {
            throw new InvalidOperationException(
                $"KeyId is too long for the header format. Maximum length is 32 bytes, but was {keyIdBytes.Length} bytes."
            );
        }

        SessionKeyMaterial session = _keyProtection.CreateSession();
        try
        {
            // Compose the framing header (magic bytes + version + keyId + protected key material) into
            // one contiguous buffer so it can be written and hashed as the exact same bytes.
            Span<byte> paddedKeyIdBytes = stackalloc byte[HeaderMetadata.KeyIdLength];
            keyIdBytes.CopyTo(paddedKeyIdBytes);

            int headerLength =
                CryptographicUtils.MagicBytes.Length
                + 1
                + HeaderMetadata.KeyIdLength
                + session.HeaderBody.Length;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(headerLength);
            try
            {
                int written = _frameWriter.WriteHeader(
                    buffer.AsSpan(0, headerLength),
                    EncryptionConstants.CurrentFormatVersion,
                    paddedKeyIdBytes,
                    session.HeaderBody
                );
                output.Write(buffer, 0, written);
                SHA256.HashData(buffer.AsSpan(0, written), headerHash);
            }
            finally
            {
                Array.Clear(buffer, 0, headerLength);
                ArrayPool<byte>.Shared.Return(buffer);
            }

            return (session.AesKey, session.Nonce);
        }
        catch
        {
            // The session never starts, so its key and nonce are discarded here rather than returned.
            CryptographicOperations.ZeroMemory(session.AesKey);
            CryptographicOperations.ZeroMemory(session.Nonce);
            throw;
        }
    }
}
