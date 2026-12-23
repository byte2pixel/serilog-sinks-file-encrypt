using System.Diagnostics.CodeAnalysis;
using System.Text;
using BenchmarkDotNet.Attributes;
using Example.Benchmarks.Keys;
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

namespace Example.Benchmarks.Encryption;

/// <summary>
/// The cost of starting a session. Each session makes one public-key operation for its header, which
/// is where RSA and ML-KEM differ; the frames after it cost the same for either key.
/// </summary>
[MemoryDiagnoser]
public class SessionEstablishmentBenchmarks
{
    private const string KeyId = "benchmark-key";
    private static readonly byte[] _firstEvent = Encoding.UTF8.GetBytes(
        "{\"Level\":\"Information\",\"Message\":\"Session started\"}\n"
    );

    private EncryptionKey _publicKey = null!;
    private LocalKeyProvider _keyProvider = null!;
    private DecryptionOptions _decryptionOptions = null!;
    private byte[] _oneEventSession = [];

    [Params(
        BenchmarkKey.Rsa2048,
        BenchmarkKey.Rsa3072,
        BenchmarkKey.Rsa4096,
        BenchmarkKey.MLKem768,
        BenchmarkKey.MLKem1024,
        BenchmarkKey.Hybrid
    )]
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Global")]
    public BenchmarkKey Key { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        GeneratedKey generated = BenchmarkKeys.Generate(Key);
        _publicKey = generated.PublicKey;
        _keyProvider = new LocalKeyProvider(KeyId, generated.PrivateKeyPem);
        _decryptionOptions = new DecryptionOptions
        {
            KeyProvider = _keyProvider,
            KemKeyProvider = _keyProvider,
        };

        // The header-read benchmark reads a complete one-event session, sealed on clean close.
        using MemoryStream session = new();
        using (LogWriter writer = new(session, _publicKey, KeyId))
        {
            writer.Write(_firstEvent);
        }

        _oneEventSession = session.ToArray();
    }

    /// <summary>Creates a session, writes its header and the first event, and closes it cleanly (seal included).</summary>
    [Benchmark]
    public void FirstEventWrite()
    {
        using MemoryStream output = new();
        using LogWriter writer = new(output, _publicKey, KeyId);
        writer.Write(_firstEvent);
    }

    /// <summary>Reads a one-event session: the header (which unwraps the session key), then the event and the seal.</summary>
    [Benchmark]
    public async Task<DecryptionResult> HeaderRead()
    {
        using MemoryStream input = new(_oneEventSession);
        using MemoryStream output = new();
        using LogReader reader = new(input, _decryptionOptions);
        return await reader.DecryptToStreamAsync(output);
    }

    [GlobalCleanup]
    public void Cleanup() => _keyProvider.Dispose();
}
