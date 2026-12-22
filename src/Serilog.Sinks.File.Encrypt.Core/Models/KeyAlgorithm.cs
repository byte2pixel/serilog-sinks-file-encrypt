namespace Serilog.Sinks.File.Encrypt.Models;

/// <summary>
/// The public-key algorithm that protects each session's AES key in an encrypted log.
/// </summary>
public enum KeyAlgorithm
{
    /// <summary>
    /// RSA with OAEP (SHA-256) key transport. Written in the v2 format; readable from v1 and v2.
    /// Quantum computers can break RSA at any key size.
    /// </summary>
    Rsa = 0,

    /// <summary>
    /// ML-KEM-768 (FIPS 203, NIST category 3) key encapsulation, written in the v3 format.
    /// Use it where a policy asks for ML-KEM alone; otherwise prefer
    /// <see cref="MLKem768WithECDiffieHellmanP256"/>.
    /// </summary>
    MLKem768 = 1,

    /// <summary>
    /// ML-KEM-1024 (FIPS 203, NIST category 5) key encapsulation, written in the v3 format.
    /// Larger keys and encapsulations than <see cref="MLKem768"/>, for CNSA 2.0 policies.
    /// </summary>
    MLKem1024 = 2,

    /// <summary>
    /// Hybrid ML-KEM-768 and ECDH on P-256, joined as the IETF composite ML-KEM algorithm
    /// MLKEM768-ECDH-P256-SHA3-256, written in the v3 format. A session stays confidential while
    /// either algorithm holds, so a flaw found later in ML-KEM alone does not expose the logs.
    /// This is the recommended algorithm for new keys. Key files hold two PEM blocks: the
    /// ML-KEM-768 key, then the P-256 key.
    /// </summary>
    MLKem768WithECDiffieHellmanP256 = 3,
}
