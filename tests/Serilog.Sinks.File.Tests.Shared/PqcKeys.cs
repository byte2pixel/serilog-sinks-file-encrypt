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

    /// <summary>Exports the key's SubjectPublicKeyInfo as PEM.</summary>
    public static string ExportPublicPem(MLKem key)
    {
#pragma warning disable SYSLIB5006
        return key.ExportSubjectPublicKeyInfoPem();
#pragma warning restore SYSLIB5006
    }

    /// <summary>The key algorithm as the library names it.</summary>
    public static KeyAlgorithm AlgorithmOf(MLKem key) =>
        key.Algorithm == MLKemAlgorithm.MLKem768 ? KeyAlgorithm.MLKem768 : KeyAlgorithm.MLKem1024;
}
