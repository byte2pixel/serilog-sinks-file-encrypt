using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Reads and unwraps the RSA-OAEP (SHA-256) header body written by <see cref="RsaOaepKeyWriter"/>.
/// The body is as long as the RSA key, and its plaintext is the AES key followed by the nonce.
/// </summary>
internal sealed class RsaOaepKeyReader : IKeyProtectionReader
{
    /// <summary>
    /// The shared reader. It holds no state, so one instance serves every session.
    /// </summary>
    internal static RsaOaepKeyReader Instance { get; } = new();

    private RsaOaepKeyReader() { }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> ReadHeaderBodyAsync(
        Stream input,
        string keyId,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    )
    {
        int bodyLength = await keys.GetKeySizeAsync(keyId, cancellationToken) / 8;
        Memory<byte> headerBody = new byte[bodyLength];
        await input.ReadExactlyAsync(headerBody, cancellationToken);
        return headerBody;
    }

    /// <inheritdoc />
    public async Task<(byte[] AesKey, byte[] Nonce)> UnwrapAsync(
        string keyId,
        ReadOnlyMemory<byte> headerBody,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    )
    {
        byte[] decryptedPayload;
        try
        {
            decryptedPayload = await keys.DecryptAsync(keyId, headerBody, cancellationToken);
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
