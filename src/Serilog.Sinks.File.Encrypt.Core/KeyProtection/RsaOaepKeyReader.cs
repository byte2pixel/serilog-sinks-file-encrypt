using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Reads and unwraps the RSA-OAEP (SHA-256) header written by <see cref="RsaOaepKeyWriter"/>:
/// a zero-padded 32-byte key id, then a body as long as the RSA key whose plaintext is the AES key
/// followed by the nonce.
/// </summary>
internal sealed class RsaOaepKeyReader : IKeyProtectionReader
{
    /// <summary>
    /// The shared reader. It holds no state, so one instance serves every session.
    /// </summary>
    internal static RsaOaepKeyReader Instance { get; } = new();

    private RsaOaepKeyReader() { }

    /// <inheritdoc />
    public async Task<OpenedSession> ReadSessionAsync(
        Stream input,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    )
    {
        // The key id selects the key, and its length is the RSA key's size, so both are read in turn.
        byte[] keyIdBytes = new byte[HeaderMetadata.KeyIdLength];
        await input.ReadExactlyAsync(keyIdBytes, cancellationToken);
        string keyId = System.Text.Encoding.UTF8.GetString(keyIdBytes).TrimEnd('\0');

        int bodyLength = await keys.GetKeySizeAsync(keyId, cancellationToken) / 8;
        byte[] headerBody = new byte[HeaderMetadata.KeyIdLength + bodyLength];
        keyIdBytes.CopyTo(headerBody, 0);
        await input.ReadExactlyAsync(
            headerBody.AsMemory(HeaderMetadata.KeyIdLength),
            cancellationToken
        );

        (byte[] aesKey, byte[] nonce) = await UnwrapAsync(
            keyId,
            headerBody.AsMemory(HeaderMetadata.KeyIdLength),
            keys,
            cancellationToken
        );
        return new OpenedSession(keyId, headerBody, aesKey, nonce, KeyAlgorithm.Rsa);
    }

    private static async Task<(byte[] AesKey, byte[] Nonce)> UnwrapAsync(
        string keyId,
        ReadOnlyMemory<byte> wrappedKey,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken
    )
    {
        byte[] decryptedPayload;
        try
        {
            decryptedPayload = await keys.DecryptAsync(keyId, wrappedKey, cancellationToken);
        }
        // This catch is needed because of Interop+Crypto+OpenSslCryptographicException on GitHub Actions
        // Ubuntu runners. The OpenSSL implementation throws a different exception type that derives from
        // CryptographicException, so both are caught.
        catch (Exception ex)
            when (ex is CryptographicException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException("RSA decryption of header failed.", ex);
        }

        try
        {
            if (decryptedPayload.Length < HeaderMetadata.AesKeyLength)
            {
                throw new InvalidDataException("Decrypted payload is too short to read AES key");
            }

            byte[] aesKey = decryptedPayload[..HeaderMetadata.AesKeyLength];

            int nonceStart = HeaderMetadata.AesKeyLength;
            if (decryptedPayload.Length < nonceStart + HeaderMetadata.NonceLength)
            {
                throw new InvalidDataException("Decrypted payload is too short to read the nonce.");
            }

            byte[] nonce = decryptedPayload[nonceStart..(nonceStart + HeaderMetadata.NonceLength)];
            return (aesKey, nonce);
        }
        finally
        {
            // The decrypted payload holds the AES key and nonce; wipe it once they are copied out,
            // or on any failure, so it does not linger in managed memory.
            CryptographicOperations.ZeroMemory(decryptedPayload);
        }
    }
}
