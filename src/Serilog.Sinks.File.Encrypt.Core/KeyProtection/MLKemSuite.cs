using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// One v3 key-protection suite as the header names it: the suite id on the wire, the public
/// algorithm it maps to, its ML-KEM parameter set, the ECDH half of a composite suite, and the
/// encapsulation length the header must declare.
/// </summary>
internal sealed class MLKemSuite
{
    public static readonly MLKemSuite MLKem768 = new(
        V3Layout.SuiteMLKem768,
        KeyAlgorithm.MLKem768,
        MLKemAlgorithm.MLKem768,
        composite: null
    );

    public static readonly MLKemSuite MLKem1024 = new(
        V3Layout.SuiteMLKem1024,
        KeyAlgorithm.MLKem1024,
        MLKemAlgorithm.MLKem1024,
        composite: null
    );

    public static readonly MLKemSuite MLKem768WithECDiffieHellmanP256 = new(
        V3Layout.SuiteMLKem768WithECDiffieHellmanP256,
        KeyAlgorithm.MLKem768WithECDiffieHellmanP256,
        MLKemAlgorithm.MLKem768,
        CompositeKem.MLKem768P256
    );

    private MLKemSuite(
        ushort id,
        KeyAlgorithm algorithm,
        MLKemAlgorithm parameterSet,
        CompositeKem? composite
    )
    {
        Id = id;
        Algorithm = algorithm;
        ParameterSet = parameterSet;
        Composite = composite;
    }

    /// <summary>The suite id written in the v3 header.</summary>
    public ushort Id { get; }

    /// <summary>The public algorithm this suite implements.</summary>
    public KeyAlgorithm Algorithm { get; }

    /// <summary>The BCL parameter set of the ML-KEM half.</summary>
    public MLKemAlgorithm ParameterSet { get; }

    /// <summary>The ECDH half and combiner of a composite suite, or <c>null</c> for a pure ML-KEM suite.</summary>
    public CompositeKem? Composite { get; }

    /// <summary>
    /// The exact encapsulation length this suite's header must declare: the ML-KEM ciphertext,
    /// followed for a composite suite by the ephemeral ECDH point.
    /// </summary>
    public int EncapsulationLength =>
        ParameterSet.CiphertextSizeInBytes + (Composite?.PointLength ?? 0);

    /// <summary>
    /// Returns the suite for a wire id, or <c>null</c> when the id is not a known v3 suite.
    /// </summary>
    public static MLKemSuite? TryFromId(ushort id) =>
        id switch
        {
            V3Layout.SuiteMLKem768 => MLKem768,
            V3Layout.SuiteMLKem1024 => MLKem1024,
            V3Layout.SuiteMLKem768WithECDiffieHellmanP256 => MLKem768WithECDiffieHellmanP256,
            _ => null,
        };
}
