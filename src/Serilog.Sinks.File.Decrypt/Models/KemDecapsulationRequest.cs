using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Decrypt.Models;

/// <summary>
/// What a session header asks an <see cref="Interfaces.IKemKeyProvider"/> to decapsulate.
/// </summary>
/// <param name="KeyId">The key id from the header; selects the private key.</param>
/// <param name="Algorithm">The ML-KEM or hybrid algorithm the header names; the key must be of this algorithm.</param>
/// <param name="Encapsulation">
/// The KEM ciphertext from the header, already checked to be the length the algorithm requires. For the
/// hybrid algorithm it is the ML-KEM-768 ciphertext followed by the sender's ephemeral P-256 point.
/// </param>
public sealed record KemDecapsulationRequest(
    string KeyId,
    KeyAlgorithm Algorithm,
    ReadOnlyMemory<byte> Encapsulation
);
