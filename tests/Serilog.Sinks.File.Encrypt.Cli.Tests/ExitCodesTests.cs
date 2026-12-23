namespace Serilog.Sinks.File.Encrypt.Cli.Tests;

public class ExitCodesTests
{
    [Theory]
    [InlineData(-1, ExitCodes.UsageError)]
    [InlineData(-99, ExitCodes.UsageError)]
    [InlineData(ExitCodes.Success, ExitCodes.Success)]
    [InlineData(ExitCodes.RuntimeFailure, ExitCodes.RuntimeFailure)]
    [InlineData(ExitCodes.NoFilesMatched, ExitCodes.NoFilesMatched)]
    public void Normalize_MapsSpectreResultsToContract(int raw, int expected)
    {
        ExitCodes.Normalize(raw).ShouldBe(expected);
    }

    // The numbers are typed as literals, not read from ExitCodes, so a changed value fails here.
    // Scripts branch on these codes; the table in resources/nuget/Serilog.Sinks.File.Encrypt.Cli.md
    // documents them.
    [Fact]
    public void ExitCodes_HaveDocumentedValues()
    {
        ExitCodes.Success.ShouldBe(0);
        ExitCodes.RuntimeFailure.ShouldBe(1);
        ExitCodes.UsageError.ShouldBe(2);
        ExitCodes.NoFilesMatched.ShouldBe(3);
        ExitCodes.NothingDecrypted.ShouldBe(4);
        ExitCodes.NotSealed.ShouldBe(5);
        ExitCodes.Damaged.ShouldBe(6);
    }
}
