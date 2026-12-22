using System.Security.Cryptography;
using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// One ML-KEM parameter set as the v3 header names it: the suite id on the wire, the public
/// algorithm it maps to, and the encapsulation length the header must declare.
/// </summary>
internal sealed class MLKemSuite
{
    public static readonly MLKemSuite MLKem768 = new(
        V3Layout.SuiteMLKem768,
        KeyAlgorithm.MLKem768,
        MLKemAlgorithm.MLKem768
    );

    public static readonly MLKemSuite MLKem1024 = new(
        V3Layout.SuiteMLKem1024,
        KeyAlgorithm.MLKem1024,
        MLKemAlgorithm.MLKem1024
    );

    private MLKemSuite(ushort id, KeyAlgorithm algorithm, MLKemAlgorithm parameterSet)
    {
        Id = id;
        Algorithm = algorithm;
        ParameterSet = parameterSet;
    }

    /// <summary>The suite id written in the v3 header.</summary>
    public ushort Id { get; }

    /// <summary>The public algorithm this suite implements.</summary>
    public KeyAlgorithm Algorithm { get; }

    /// <summary>The BCL parameter set.</summary>
    public MLKemAlgorithm ParameterSet { get; }

    /// <summary>The exact encapsulation length this suite's header must declare.</summary>
    public int EncapsulationLength => ParameterSet.CiphertextSizeInBytes;

    /// <summary>
    /// Returns the suite for a wire id, or <c>null</c> when the id is not an ML-KEM suite.
    /// </summary>
    public static MLKemSuite? TryFromId(ushort id) =>
        id switch
        {
            V3Layout.SuiteMLKem768 => MLKem768,
            V3Layout.SuiteMLKem1024 => MLKem1024,
            _ => null,
        };

    /// <summary>
    /// Returns the suite for a public algorithm.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="algorithm"/> is not an ML-KEM algorithm.</exception>
    public static MLKemSuite For(KeyAlgorithm algorithm) =>
        algorithm switch
        {
            KeyAlgorithm.MLKem768 => MLKem768,
            KeyAlgorithm.MLKem1024 => MLKem1024,
            _ => throw new ArgumentOutOfRangeException(
                nameof(algorithm),
                algorithm,
                "Not an ML-KEM algorithm."
            ),
        };
}
