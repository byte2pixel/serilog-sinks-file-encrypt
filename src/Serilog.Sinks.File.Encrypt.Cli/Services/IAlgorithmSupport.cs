using Serilog.Sinks.File.Encrypt.Models;

namespace Serilog.Sinks.File.Encrypt.Cli;

/// <summary>
/// Answers whether this platform can use a key algorithm. Commands ask it instead of the
/// library directly so tests can play a platform without ML-KEM on one that has it.
/// </summary>
public interface IAlgorithmSupport
{
    /// <summary>
    /// Returns whether keys of <paramref name="algorithm"/> can be generated and used here.
    /// </summary>
    /// <param name="algorithm">The algorithm to check.</param>
    bool IsSupported(KeyAlgorithm algorithm);
}

/// <inheritdoc />
public sealed class AlgorithmSupport : IAlgorithmSupport
{
    /// <inheritdoc />
    public bool IsSupported(KeyAlgorithm algorithm) =>
        CryptographicUtils.IsAlgorithmSupported(algorithm);
}
