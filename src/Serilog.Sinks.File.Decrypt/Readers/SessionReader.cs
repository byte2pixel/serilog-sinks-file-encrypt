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
        IKeyProvider? keyProvider,
        byte version,
        CancellationToken cancellationToken,
        IKemKeyProvider? kemKeyProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        // The version's profile decides the header's rules; an unknown version is rejected here.
        FormatProfile profile = FormatProfile.For(version);

        // The suite reads everything after the version byte (key id included) and unwraps the key
        // material; the key id it finds selects the private key.
        IHeaderKeyProvider keys = new KeyProviderAdapter(keyProvider, kemKeyProvider);
        OpenedSession session = await profile.KeyProtection.ReadSessionAsync(
            input,
            keys,
            cancellationToken
        );

        // For versions that bind associated data, hash the exact header bytes as they appear on disk
        // (magic + version + header body); every frame's associated data is bound to it.
        byte[]? headerHash = null;
        if (profile.BindsAssociatedData)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(CryptographicUtils.MagicBytes);
            hash.AppendData([version]);
            hash.AppendData(session.HeaderBody);
            headerHash = hash.GetHashAndReset();
        }

        // For versions with a seal, derive the reserved seal nonce (initial counter − 1) before the
        // rolling nonce is advanced, so the end-of-log seal can be authenticated no matter how many
        // data frames are actually present.
        byte[]? sealNonce = null;
        if (profile.HasSeal)
        {
            sealNonce = (byte[])session.Nonce.Clone();
            sealNonce.DecreaseNonce();
        }

        return new DecryptionContext(
            session.Nonce,
            session.AesKey,
            version,
            headerHash,
            sealNonce,
            session.KeyId
        )
        {
            KeyAlgorithm = session.Algorithm,
        };
    }
}
