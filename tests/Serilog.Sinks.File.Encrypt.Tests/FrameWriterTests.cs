namespace Serilog.Sinks.File.Encrypt.Tests;

public class FrameWriterTests
{
    [Fact]
    public void FrameWriter_Composes_Header_Correctly()
    {
        // Arrange
        var frameWriter = new FrameWriter();
        const byte Version = 2;
        byte[] header = [1, 2, 3, 4];

        // Act
        Span<byte> destination =
            stackalloc byte[CryptographicUtils.MagicBytes.Length + 1 + header.Length];
        int written = frameWriter.WriteHeader(destination, Version, header);

        // Assert
        byte[] expectedOutput = CryptographicUtils
            .MagicBytes.Concat([Version])
            .Concat(header)
            .ToArray();

        written.ShouldBe(expectedOutput.Length);
        destination[..written].ToArray().ShouldBe(expectedOutput);
    }
}
