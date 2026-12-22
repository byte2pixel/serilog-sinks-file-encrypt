using System.Security.Cryptography;
using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.KeyProtection;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt;

/// <inheritdoc />
internal class SessionReader : ISessionReader
{
    /// <inheritdoc />
    public async Task<DecryptionContext> ReadSessionAsync(
        Stream input,
        IKeyProvider keyProvider,
        byte version,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keyProvider);

        // The version's profile decides the header's rules; an unknown version is rejected here.
        FormatProfile profile = FormatProfile.For(version);

        // Read the key ID; it selects the key that protects the session's key material.
        Memory<byte> keyId = new byte[HeaderMetadata.KeyIdLength];
        await input.ReadExactlyAsync(keyId, cancellationToken);
        string keyIdStr = System.Text.Encoding.UTF8.GetString(keyId.Span).TrimEnd('\0');

        IHeaderKeyProvider keys = new KeyProviderAdapter(keyProvider);
        ReadOnlyMemory<byte> headerBody = await profile.KeyProtection.ReadHeaderBodyAsync(
            input,
            keyIdStr,
            keys,
            cancellationToken
        );

        // For versions that bind associated data, hash the exact header bytes as they appear on disk
        // (magic + version + keyId + header body); every frame's associated data is bound to it.
        byte[]? headerHash = null;
        if (profile.BindsAssociatedData)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(CryptographicUtils.MagicBytes);
            hash.AppendData([version]);
            hash.AppendData(keyId.Span);
            hash.AppendData(headerBody.Span);
            headerHash = hash.GetHashAndReset();
        }

        (byte[] aesKey, byte[] nonce) = await profile.KeyProtection.UnwrapAsync(
            keyIdStr,
            headerBody,
            keys,
            cancellationToken
        );

        // For versions with a seal, derive the reserved seal nonce (initial counter − 1) before the
        // rolling nonce is advanced, so the end-of-log seal can be authenticated no matter how many
        // data frames are actually present.
        byte[]? sealNonce = null;
        if (profile.HasSeal)
        {
            sealNonce = (byte[])nonce.Clone();
            sealNonce.DecreaseNonce();
        }

        return new DecryptionContext(nonce, aesKey, version, headerHash, sealNonce, keyIdStr);
    }
}
