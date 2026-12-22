using System.Security.Cryptography;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Imports one block of v3 key text, public or private, as the platform key object it holds.
/// The writer imports public keys and the reader private keys through the same helpers.
/// </summary>
internal static class KemKeyImport
{
    /// <summary>
    /// Imports an ML-KEM SubjectPublicKeyInfo or unencrypted PKCS#8 block.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when the block is not a valid ML-KEM key.</exception>
    public static MLKem ImportMLKem(PqcKeyText.PemBlock block)
    {
#pragma warning disable SYSLIB5006 // The SPKI and PKCS#8 imports are experimental in .NET 10; key bytes are pinned by tests.
        return block.IsPublic
            ? MLKem.ImportSubjectPublicKeyInfo(block.Der)
            : MLKem.ImportPkcs8PrivateKey(block.Der);
#pragma warning restore SYSLIB5006
    }

    /// <summary>
    /// Imports an elliptic-curve SubjectPublicKeyInfo or unencrypted PKCS#8 block for ECDH.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when the block is not a valid elliptic-curve key or has trailing data.</exception>
    public static ECDiffieHellman ImportEcdh(PqcKeyText.PemBlock block)
    {
        ECDiffieHellman ecdh = ECDiffieHellman.Create();
        try
        {
            int read;
            if (block.IsPublic)
            {
                ecdh.ImportSubjectPublicKeyInfo(block.Der, out read);
            }
            else
            {
                ecdh.ImportPkcs8PrivateKey(block.Der, out read);
            }

            return read == block.Der.Length
                ? ecdh
                : throw new CryptographicException(
                    "The elliptic-curve key block has trailing data."
                );
        }
        catch
        {
            ecdh.Dispose();
            throw;
        }
    }
}
