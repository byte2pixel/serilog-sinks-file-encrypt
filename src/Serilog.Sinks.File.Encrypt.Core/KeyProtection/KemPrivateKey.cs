using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The private key of a v3 suite: an ML-KEM key and, for a composite suite, the ECDH key and its
/// public point, which the combiner needs. It owns and disposes the platform key objects.
/// </summary>
internal sealed class KemPrivateKey : IDisposable
{
    private readonly MLKem _mlKem;
    private readonly ECDiffieHellman? _ecdh;
    private readonly byte[]? _ecdhPoint;

    private KemPrivateKey(MLKemSuite suite, MLKem mlKem, ECDiffieHellman? ecdh, byte[]? ecdhPoint)
    {
        Suite = suite;
        _mlKem = mlKem;
        _ecdh = ecdh;
        _ecdhPoint = ecdhPoint;
    }

    /// <summary>The suite this key reads.</summary>
    public MLKemSuite Suite { get; }

    /// <summary>
    /// Imports unencrypted PKCS#8 key text that <see cref="PqcKeyText.TryGetMLKemAlgorithm"/> recognized as
    /// <paramref name="algorithm"/>.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when a block is a public key or cannot be imported.</exception>
    public static KemPrivateKey FromPem(string keyText, KeyAlgorithm algorithm)
    {
        IReadOnlyList<PqcKeyText.PemBlock> blocks = PqcKeyText.ReadBlocks(keyText);
        if (!blocks.All(block => block.IsPrivate))
        {
            throw new CryptographicException(
                "a private key (PKCS#8) is required, not a public key."
            );
        }

        MLKem mlKem = KemKeyImport.ImportMLKem(blocks[0]);
        if (algorithm != KeyAlgorithm.MLKem768WithECDiffieHellmanP256)
        {
            return Own(mlKem, ecdh: null);
        }

        ECDiffieHellman ecdh;
        try
        {
            ecdh = KemKeyImport.ImportEcdh(blocks[1]);
        }
        catch
        {
            mlKem.Dispose();
            throw;
        }

        return Own(mlKem, ecdh);
    }

    /// <summary>
    /// Imports passphrase-encrypted PKCS#8 key text: one block for an ML-KEM key, or two blocks, the
    /// ML-KEM-768 key then the P-256 key, for a hybrid key.
    /// </summary>
    /// <returns>The key, or <c>null</c> when a block does not decrypt to the expected key type, which includes a wrong passphrase.</returns>
    /// <exception cref="NotSupportedException">Thrown when the blocks decrypt to keys no suite uses, such as ML-KEM-512.</exception>
    /// <exception cref="CryptographicException">Thrown when the blocks decrypt but the text around them is damaged.</exception>
    public static KemPrivateKey? TryFromEncryptedPem(string keyText, string passphrase)
    {
        IReadOnlyList<PqcKeyText.PemBlock> blocks = PqcKeyText.ReadBlocks(keyText);
        if (
            blocks
            is not ([{ IsEncrypted: true }] or [{ IsEncrypted: true }, { IsEncrypted: true }])
        )
        {
            return null;
        }

        MLKem? mlKem = null;
        ECDiffieHellman? ecdh = null;
        try
        {
#pragma warning disable SYSLIB5006 // The encrypted PKCS#8 import is experimental in .NET 10; key bytes are pinned by tests.
            mlKem = MLKem.ImportEncryptedPkcs8PrivateKey(passphrase, blocks[0].Der);
#pragma warning restore SYSLIB5006
            if (blocks.Count == 2)
            {
                ecdh = ECDiffieHellman.Create();
                ecdh.ImportEncryptedPkcs8PrivateKey(passphrase, blocks[1].Der, out _);
            }
        }
        catch (Exception ex)
            when (ex is CryptographicException or ArgumentException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            // A wrong passphrase and a block of another algorithm look the same here; the caller
            // reports both possibilities.
            mlKem?.Dispose();
            ecdh?.Dispose();
            return null;
        }

        // The text is checked for damage only now that a block has proved to be ML-KEM: one encrypted
        // block may also be an RSA key, and RSA key text is free to carry other content.
        return Own(mlKem, ecdh, encryptedKeyText: keyText);
    }

    /// <summary>
    /// Recovers the shared secret of <paramref name="encapsulation"/>. A key that does not belong to
    /// the session yields an unrelated secret, not an error, because ML-KEM rejects implicitly; the
    /// header's key check catches it.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when the encapsulation has the wrong length, or its ECDH point is invalid.</exception>
    public byte[] Decapsulate(ReadOnlySpan<byte> encapsulation)
    {
        if (encapsulation.Length != Suite.EncapsulationLength)
        {
            throw new CryptographicException(
                $"The encapsulation is {encapsulation.Length} bytes, but {Suite.Algorithm} needs {Suite.EncapsulationLength}."
            );
        }

        int mlKemLength = Suite.ParameterSet.CiphertextSizeInBytes;
        byte[] mlKemSecret = new byte[Suite.ParameterSet.SharedSecretSizeInBytes];
        _mlKem.Decapsulate(encapsulation[..mlKemLength], mlKemSecret);

        CompositeKem? composite = Suite.Composite;
        if (composite is null)
        {
            return mlKemSecret;
        }

        try
        {
            ReadOnlySpan<byte> ephemeralPoint = encapsulation[mlKemLength..];
            using ECDiffieHellman ephemeral = composite.ImportPoint(ephemeralPoint);
            using ECDiffieHellmanPublicKey ephemeralPublic = ephemeral.PublicKey;
            byte[] ecdhSecret = _ecdh!.DeriveRawSecretAgreement(ephemeralPublic);
            try
            {
                byte[] sharedSecret = new byte[SHA3_256.HashSizeInBytes];
                composite.Combine(
                    mlKemSecret,
                    ecdhSecret,
                    ephemeralPoint,
                    _ecdhPoint!,
                    sharedSecret
                );
                return sharedSecret;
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

    /// <inheritdoc />
    public void Dispose()
    {
        _mlKem.Dispose();
        _ecdh?.Dispose();
    }

    /// <summary>
    /// Takes ownership of the imported keys and picks their suite, disposing both when no suite fits
    /// or the text they were decrypted from is damaged. Unencrypted text passes no
    /// <paramref name="encryptedKeyText"/>: <see cref="PqcKeyText.TryGetMLKemAlgorithm"/> checked it.
    /// </summary>
    private static KemPrivateKey Own(
        MLKem mlKem,
        ECDiffieHellman? ecdh,
        string? encryptedKeyText = null
    )
    {
        try
        {
            if (encryptedKeyText is not null && PqcKeyText.IsDamaged(encryptedKeyText))
            {
                throw new CryptographicException(PqcKeyText.DamagedKeyTextMessage);
            }

            if (ecdh is null)
            {
                MLKemSuite suite =
                    mlKem.Algorithm == MLKemAlgorithm.MLKem768 ? MLKemSuite.MLKem768
                    : mlKem.Algorithm == MLKemAlgorithm.MLKem1024 ? MLKemSuite.MLKem1024
                    : throw new NotSupportedException(
                        $"{mlKem.Algorithm.Name} keys are not supported; use ML-KEM-768 or ML-KEM-1024."
                    );
                return new KemPrivateKey(suite, mlKem, ecdh: null, ecdhPoint: null);
            }

            MLKemSuite composite = MLKemSuite.MLKem768WithECDiffieHellmanP256;
            if (mlKem.Algorithm != composite.ParameterSet || !PqcKeyText.IsP256(ecdh))
            {
                throw new NotSupportedException(
                    "A hybrid key needs an ML-KEM-768 key followed by a P-256 elliptic-curve key."
                );
            }

            return new KemPrivateKey(
                composite,
                mlKem,
                ecdh,
                composite.Composite!.ExportPoint(ecdh)
            );
        }
        catch
        {
            mlKem.Dispose();
            ecdh?.Dispose();
            throw;
        }
    }
}
