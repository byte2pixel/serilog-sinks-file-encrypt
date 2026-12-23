using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Example.Benchmarks.Keys;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

namespace Example.Benchmarks.Encryption;

[MemoryDiagnoser]
public class EncryptedLogStreamBenchmarks
{
    private byte[] _buffer = [];
    private EncryptionKey _publicKey = null!;
    private readonly string _keyId = Guid.NewGuid().ToString("N");

    [Params(512, 1024, 2048)]
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Global")]
    public int BufferSize { get; set; }

    [Params(BenchmarkKey.Rsa3072, BenchmarkKey.MLKem768)]
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Global")]
    public BenchmarkKey Key { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _publicKey = BenchmarkKeys.Generate(Key).PublicKey;

        // Create realistic log entry data instead of random bytes
        var logEntry = new
        {
            Timestamp = DateTimeOffset.Now,
            Level = "Information",
            Message = "User action completed successfully",
            Properties = new
            {
                UserId = 12345,
                Action = "UpdateProfile",
                Duration = 156,
                IpAddress = "203.0.113.100",
            },
        };

        string json = JsonSerializer.Serialize(logEntry);
        byte[] jsonBytes = Encoding.UTF8.GetBytes(json);

        // Repeat to reach desired buffer size
        int repetitions = Math.Max(1, BufferSize / jsonBytes.Length);
        using MemoryStream tempStream = new();
        for (int i = 0; i < repetitions; i++)
        {
            tempStream.Write(jsonBytes, 0, jsonBytes.Length);
            tempStream.WriteByte((byte)'\n');
        }
        _buffer = tempStream.ToArray();
    }

    [Benchmark(Baseline = true)]
    public void PlainMemoryStreamWrite()
    {
        using MemoryStream ms = new();
        ms.Write(_buffer, 0, _buffer.Length);
        ms.Flush();
    }

    [Benchmark]
    public void EncryptedLogStreamWrite()
    {
        using MemoryStream ms = new();
        using LogWriter els = new(ms, _publicKey, _keyId);
        els.Write(_buffer, 0, _buffer.Length);
        els.Flush();
    }
}
