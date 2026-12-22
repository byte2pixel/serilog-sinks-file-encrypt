using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Protects a session's AES-GCM key and nonce by RSA-OAEP (SHA-256) encryption to the log's public key.
/// This is the only suite for the v1 and v2 formats.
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
        ArgumentNullException.ThrowIfNull(publicKey);
        _publicKey = publicKey;
    }

    /// <inheritdoc />
    public SessionKeyMaterial CreateSession()
    {
        byte[] aesKey = new byte[EncryptionConstants.SessionKeyLength];
        byte[] nonce = new byte[EncryptionConstants.NonceLength];
        RandomNumberGenerator.Fill(aesKey);
        RandomNumberGenerator.Fill(nonce);

        byte[] payload = new byte[HeaderMetadata.RsaPayloadLength];
        try
        {
            aesKey.CopyTo(payload, 0);
            nonce.CopyTo(payload, HeaderMetadata.AesKeyLength);
            byte[] headerBody = _publicKey.Encrypt(payload, HeaderMetadata.Padding);
            return new SessionKeyMaterial(aesKey, nonce, headerBody);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }
}
