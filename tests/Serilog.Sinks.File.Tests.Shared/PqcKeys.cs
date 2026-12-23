namespace Serilog.Sinks.File.Tests.Shared;

/// <summary>
/// ML-KEM key helpers for tests. The PEM import and export methods are experimental in .NET 10
/// (SYSLIB5006), so each use is suppressed here once, at the call site.
/// </summary>
public static class PqcKeys
{
    /// <summary>Imports a PEM public or private key.</summary>
    public static MLKem Import(string pem)
    {
#pragma warning disable SYSLIB5006
        return MLKem.ImportFromPem(pem);
#pragma warning restore SYSLIB5006
    }

    /// <summary>Exports the key's PKCS#8 private key as PEM.</summary>
    public static string ExportPrivatePem(MLKem key)
    {
#pragma warning disable SYSLIB5006
        return key.ExportPkcs8PrivateKeyPem();
#pragma warning restore SYSLIB5006
    }

    /// <summary>
    /// Passphrase encryption for test keys: the library's AES-256-CBC and SHA-256 with few iterations,
    /// so tests stay fast.
    /// </summary>
    public static readonly PbeParameters FastPbe = new(
        PbeEncryptionAlgorithm.Aes256Cbc,
        HashAlgorithmName.SHA256,
        iterationCount: 1000
    );

    /// <summary>Exports the key's PKCS#8 private key as PEM encrypted with <see cref="FastPbe"/>.</summary>
    public static string ExportEncryptedPrivatePem(MLKem key, string passphrase)
    {
#pragma warning disable SYSLIB5006
        return key.ExportEncryptedPkcs8PrivateKeyPem(passphrase, FastPbe);
#pragma warning restore SYSLIB5006
    }

    /// <summary>Exports the key's SubjectPublicKeyInfo as PEM.</summary>
    public static string ExportPublicPem(MLKem key)
    {
#pragma warning disable SYSLIB5006
        return key.ExportSubjectPublicKeyInfoPem();
#pragma warning restore SYSLIB5006
    }

    /// <summary>
    /// Hybrid public key text: the ML-KEM-768 SubjectPublicKeyInfo block, then the P-256 one.
    /// </summary>
    public static string HybridPublicPem(MLKem mlKem, ECDiffieHellman ecdh) =>
        ExportPublicPem(mlKem) + "\n" + ecdh.ExportSubjectPublicKeyInfoPem();

    /// <summary>
    /// Hybrid private key text: the ML-KEM-768 PKCS#8 block, then the P-256 one.
    /// </summary>
    public static string HybridPrivatePem(MLKem mlKem, ECDiffieHellman ecdh) =>
        ExportPrivatePem(mlKem) + "\n" + ecdh.ExportPkcs8PrivateKeyPem();

    /// <summary>The key algorithm as the library names it.</summary>
    public static KeyAlgorithm AlgorithmOf(MLKem key) =>
        key.Algorithm == MLKemAlgorithm.MLKem768 ? KeyAlgorithm.MLKem768 : KeyAlgorithm.MLKem1024;
}
