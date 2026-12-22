namespace Serilog.Sinks.File.Tests.Shared;

/// <summary>
/// Gate for tests that need ML-KEM from the operating system. A machine without it skips them;
/// CI sets <c>REQUIRE_PQC=true</c> so a missing ML-KEM turns every such test into a failure instead
/// of a quiet skip, which would let the post-quantum format go untested.
/// </summary>
public static class Pqc
{
    /// <summary>
    /// Environment variable that makes an unsupported platform fail PQC tests instead of skipping them.
    /// </summary>
    public const string RequireVariable = "REQUIRE_PQC";

    /// <summary>
    /// Returns when ML-KEM is available; otherwise skips the test, or fails it when
    /// <see cref="RequireVariable"/> is <c>true</c>.
    /// </summary>
    public static void RequireOrSkip() => RequireOrSkip(KeyAlgorithm.MLKem768);

    /// <summary>
    /// Returns when this platform supports <paramref name="algorithm"/>; otherwise skips the test, or
    /// fails it when <see cref="RequireVariable"/> is <c>true</c>. The hybrid key also needs SHA-3.
    /// </summary>
    public static void RequireOrSkip(KeyAlgorithm algorithm)
    {
        if (CryptographicUtils.IsAlgorithmSupported(algorithm))
        {
            return;
        }

        string message = $"{algorithm} is not supported by this platform's crypto library.";
        if (
            string.Equals(
                Environment.GetEnvironmentVariable(RequireVariable),
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new InvalidOperationException(
                $"{message} {RequireVariable}=true forbids skipping PQC tests."
            );
        }

        Assert.Skip(message);
    }
}
