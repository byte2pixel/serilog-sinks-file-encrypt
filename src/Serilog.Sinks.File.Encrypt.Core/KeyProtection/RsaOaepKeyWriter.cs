using System.Security.Cryptography;
using System.Text;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Protects a session's AES-GCM key and nonce by RSA-OAEP (SHA-256) encryption to the log's public key.
/// This is the only suite for the v1 and v2 formats. The header body is the zero-padded 32-byte key
/// id followed by the RSA payload, so the bytes match what v6 wrote.
/// </summary>
internal sealed class RsaOaepKeyWriter : IKeyProtectionWriter
{
    private readonly RSA _publicKey;

    /// <summary>
    /// Initializes the writer with the public key that protects each session's key material.
    /// </summary>
    /// <param name="publicKey">The RSA public key from the encryption options.</param>
    internal RsaOaepKeyWriter(RSA publicKey)
    {
        _publicKey = publicKey;
    }

    /// <inheritdoc />
    public byte FormatVersion => EncryptionConstants.CurrentFormatVersion;

    /// <inheritdoc />
    public int MaxKeyIdLength => HeaderMetadata.KeyIdLength;

    /// <inheritdoc />
    public SessionKeyMaterial CreateSession(string keyId)
    {
        byte[] keyIdBytes = Encoding.UTF8.GetBytes(keyId);
        if (keyIdBytes.Length > HeaderMetadata.KeyIdLength)
        {
            throw new InvalidOperationException(
                $"KeyId is too long for the header format. Maximum length is {HeaderMetadata.KeyIdLength} bytes, but was {keyIdBytes.Length} bytes."
            );
        }

        byte[] aesKey = new byte[EncryptionConstants.SessionKeyLength];
        byte[] nonce = new byte[EncryptionConstants.NonceLength];
        RandomNumberGenerator.Fill(aesKey);
        RandomNumberGenerator.Fill(nonce);

        byte[] payload = new byte[HeaderMetadata.RsaPayloadLength];
        try
        {
            aesKey.CopyTo(payload, 0);
            nonce.CopyTo(payload, HeaderMetadata.AesKeyLength);
            byte[] wrapped = _publicKey.Encrypt(payload, HeaderMetadata.Padding);

            byte[] headerBody = new byte[HeaderMetadata.KeyIdLength + wrapped.Length];
            keyIdBytes.CopyTo(headerBody, 0);
            wrapped.CopyTo(headerBody, HeaderMetadata.KeyIdLength);
            return new SessionKeyMaterial(aesKey, nonce, headerBody);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(aesKey);
            CryptographicOperations.ZeroMemory(nonce);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }
}
