using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The public key of a v3 suite: the ML-KEM encapsulation key and, for a composite suite, the
/// recipient's uncompressed ECDH point. It holds only bytes, so one instance serves every session of
/// every logger that shares it.
/// </summary>
internal sealed class KemPublicKey
{
    private readonly byte[] _encapsulationKey;
    private readonly byte[]? _ecdhPoint;

    private KemPublicKey(MLKemSuite suite, byte[] encapsulationKey, byte[]? ecdhPoint)
    {
        Suite = suite;
        _encapsulationKey = encapsulationKey;
        _ecdhPoint = ecdhPoint;
    }

    /// <summary>The suite this key writes.</summary>
    public MLKemSuite Suite { get; }

    /// <summary>
    /// Uses the public part of an ML-KEM-768 or ML-KEM-1024 key.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown for another parameter set, such as ML-KEM-512.</exception>
    public static KemPublicKey FromMLKem(MLKem key)
    {
        MLKemSuite suite =
            key.Algorithm == MLKemAlgorithm.MLKem768 ? MLKemSuite.MLKem768
            : key.Algorithm == MLKemAlgorithm.MLKem1024 ? MLKemSuite.MLKem1024
            : throw new NotSupportedException(
                $"{key.Algorithm.Name} is not supported; use ML-KEM-768 or ML-KEM-1024."
            );
        return new KemPublicKey(suite, key.ExportEncapsulationKey(), ecdhPoint: null);
    }

    /// <summary>
    /// Uses the public parts of an ML-KEM-768 key and a P-256 key as one hybrid key.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when the keys are not ML-KEM-768 and P-256.</exception>
    public static KemPublicKey FromComposite(MLKem mlKem, ECDiffieHellman ecdh)
    {
        MLKemSuite suite = MLKemSuite.MLKem768WithECDiffieHellmanP256;
        if (mlKem.Algorithm != suite.ParameterSet || !PqcKeyText.IsP256(ecdh))
        {
            throw new NotSupportedException(
                "A hybrid key needs an ML-KEM-768 key and a P-256 elliptic-curve key."
            );
        }

        return new KemPublicKey(
            suite,
            mlKem.ExportEncapsulationKey(),
            suite.Composite!.ExportPoint(ecdh)
        );
    }

    /// <summary>
    /// Reads key text that <see cref="PqcKeyText.TryGetMLKemAlgorithm"/> recognized as
    /// <paramref name="algorithm"/>: public keys, or unencrypted private keys whose public parts are used.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when a block cannot be imported.</exception>
    public static KemPublicKey FromPem(string keyText, KeyAlgorithm algorithm)
    {
        IReadOnlyList<PqcKeyText.PemBlock> blocks = PqcKeyText.ReadBlocks(keyText);

        using MLKem mlKem = KemKeyImport.ImportMLKem(blocks[0]);
        if (algorithm != KeyAlgorithm.MLKem768WithECDiffieHellmanP256)
        {
            return FromMLKem(mlKem);
        }

        using ECDiffieHellman ecdh = KemKeyImport.ImportEcdh(blocks[1]);
        return FromComposite(mlKem, ecdh);
    }

    /// <summary>
    /// Encapsulates a fresh shared secret to this key. A composite suite also runs ECDH with a fresh
    /// ephemeral key and joins both secrets with the suite's combiner.
    /// </summary>
    /// <param name="encapsulation">Receives the ML-KEM ciphertext, followed for a composite suite by the ephemeral point.</param>
    /// <param name="sharedSecret">Receives the 32-byte shared secret. The caller zeroes it after use.</param>
    public void Encapsulate(out byte[] encapsulation, out byte[] sharedSecret)
    {
        // A key instance is imported per session instead of shared: the BCL does not promise that one
        // instance is safe for concurrent use, and importing a public key is cheap next to a file open.
        byte[] mlKemCiphertext;
        byte[] mlKemSecret;
        using (MLKem key = MLKem.ImportEncapsulationKey(Suite.ParameterSet, _encapsulationKey))
        {
            key.Encapsulate(out mlKemCiphertext, out mlKemSecret);
        }

        CompositeKem? composite = Suite.Composite;
        if (composite is null)
        {
            encapsulation = mlKemCiphertext;
            sharedSecret = mlKemSecret;
            return;
        }

        try
        {
            using ECDiffieHellman ephemeral = ECDiffieHellman.Create(composite.Curve);
            using ECDiffieHellman recipient = composite.ImportPoint(_ecdhPoint!);
            using ECDiffieHellmanPublicKey recipientPublic = recipient.PublicKey;
            byte[] ephemeralPoint = composite.ExportPoint(ephemeral);
            byte[] ecdhSecret = ephemeral.DeriveRawSecretAgreement(recipientPublic);
            try
            {
                sharedSecret = new byte[SHA3_256.HashSizeInBytes];
                composite.Combine(
                    mlKemSecret,
                    ecdhSecret,
                    ephemeralPoint,
                    _ecdhPoint!,
                    sharedSecret
                );
                encapsulation = [.. mlKemCiphertext, .. ephemeralPoint];
            }
            finally
            {
                CryptographicOperations.ZeroMemory(ecdhSecret);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(mlKemSecret);
        }
    }
}
