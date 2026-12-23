using Serilog.Sinks.File.Decrypt.Interfaces;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// Stands between the log reader and the real ML-KEM key provider and refuses, before any key is
/// touched, a v3 session whose algorithm this platform lacks. The reader only counts a failed
/// header, so the refused sessions are kept here for the command to name the missing platform
/// support instead of reporting a generic header failure.
/// </summary>
/// <param name="inner">The provider holding the ML-KEM and hybrid keys.</param>
/// <param name="support">The platform check.</param>
internal sealed class PlatformCheckingKemKeyProvider(
    IKemKeyProvider inner,
    IAlgorithmSupport support
) : IKemKeyProvider
{
    private readonly List<(string KeyId, KeyAlgorithm Algorithm)> _unsupported = [];

    /// <inheritdoc />
    public Task<byte[]> DecapsulateAsync(
        KemDecapsulationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!support.IsSupported(request.Algorithm))
        {
            _unsupported.Add((request.KeyId, request.Algorithm));
            throw new PlatformNotSupportedException(
                $"The session uses {KeyAlgorithmNames.ToName(request.Algorithm)}, which this platform cannot decrypt. {KeyAlgorithmNames.PlatformRequirement}"
            );
        }

        return inner.DecapsulateAsync(request, cancellationToken);
    }

    /// <summary>
    /// Returns the sessions refused since the last call, as key id and algorithm, and forgets them,
    /// so each file reports only its own.
    /// </summary>
    public IReadOnlyList<(string KeyId, KeyAlgorithm Algorithm)> TakeUnsupported()
    {
        (string, KeyAlgorithm)[] taken = [.. _unsupported];
        _unsupported.Clear();
        return taken;
    }
}
