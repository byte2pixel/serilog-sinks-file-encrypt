using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.KeyProtection;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt;

/// <summary>
/// Presents the public key providers to a key-protection reader through the Core-side
/// <see cref="IHeaderKeyProvider"/> shape. It only forwards calls, and fails with a clear message
/// when the provider a session needs was not configured.
/// </summary>
internal sealed class KeyProviderAdapter(IKeyProvider? keyProvider, IKemKeyProvider? kemKeyProvider)
    : IHeaderKeyProvider
{
    /// <inheritdoc />
    public Task<int> GetKeySizeAsync(string keyId, CancellationToken cancellationToken = default) =>
        RequireRsa().GetKeySizeAsync(keyId, cancellationToken);

    /// <inheritdoc />
    public Task<byte[]> DecryptAsync(
        string keyId,
        ReadOnlyMemory<byte> cipherText,
        CancellationToken cancellationToken = default
    ) => RequireRsa().DecryptAsync(keyId, cipherText, cancellationToken);

    /// <inheritdoc />
    public Task<byte[]> DecapsulateAsync(
        string keyId,
        KeyAlgorithm algorithm,
        ReadOnlyMemory<byte> encapsulation,
        CancellationToken cancellationToken = default
    ) =>
        (
            kemKeyProvider
            ?? throw new InvalidOperationException(
                "This log has an ML-KEM session, but DecryptionOptions.KemKeyProvider is not set."
            )
        ).DecapsulateAsync(
            new KemDecapsulationRequest(keyId, algorithm, encapsulation),
            cancellationToken
        );

    private IKeyProvider RequireRsa() =>
        keyProvider
        ?? throw new InvalidOperationException(
            "This log has an RSA session, but DecryptionOptions.KeyProvider is not set."
        );
}
