using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Decrypt;

/// <summary>
/// Presents the public <see cref="IKeyProvider"/> to a key-protection reader through the Core-side
/// <see cref="IHeaderKeyProvider"/> shape. It only forwards calls; it adds no behavior.
/// </summary>
internal sealed class KeyProviderAdapter(IKeyProvider keyProvider) : IHeaderKeyProvider
{
    private readonly IKeyProvider _keyProvider = keyProvider;

    /// <inheritdoc />
    public Task<int> GetKeySizeAsync(string keyId, CancellationToken cancellationToken = default) =>
        _keyProvider.GetKeySizeAsync(keyId, cancellationToken);

    /// <inheritdoc />
    public Task<byte[]> DecryptAsync(
        string keyId,
        ReadOnlyMemory<byte> cipherText,
        CancellationToken cancellationToken = default
    ) => _keyProvider.DecryptAsync(keyId, cipherText, cancellationToken);
}
