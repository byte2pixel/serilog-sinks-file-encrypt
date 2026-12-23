using Serilog.Sinks.File.Decrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Interfaces;

/// <summary>
/// Recovers the shared secret of a post-quantum (v3) session from the key encapsulation in its header.
/// Implementations hold or reach the private key, for example in a local file or a key management service.
/// </summary>
/// <remarks>
/// A request object keeps the contract stable when the next suite needs more inputs.
/// Implementations should not fail when the key does not match the log: ML-KEM decapsulation
/// returns an unrelated secret for the wrong key (implicit rejection), and the reader detects the
/// mismatch with its key check. For <see cref="Encrypt.Models.KeyAlgorithm.MLKem768WithECDiffieHellmanP256"/>
/// the provider decapsulates both halves and returns their combined secret, as the IETF composite
/// KEM MLKEM768-ECDH-P256-SHA3-256 defines it; an elliptic-curve point that is not on the curve may
/// throw <see cref="System.Security.Cryptography.CryptographicException"/>, which the reader reports
/// as a failed header.
/// </remarks>
public interface IKemKeyProvider
{
    /// <summary>
    /// Decapsulates <see cref="KemDecapsulationRequest.Encapsulation"/> with the private key for
    /// <see cref="KemDecapsulationRequest.KeyId"/>.
    /// </summary>
    /// <param name="request">The key id, algorithm and encapsulation read from the session header.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The 32-byte shared secret; for the hybrid algorithm, the combined secret of both halves.</returns>
    Task<byte[]> DecapsulateAsync(
        KemDecapsulationRequest request,
        CancellationToken cancellationToken = default
    );
}
