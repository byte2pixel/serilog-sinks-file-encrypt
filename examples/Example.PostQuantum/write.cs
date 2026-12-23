#:project ../../src/Serilog.Sinks.File.Encrypt/Serilog.Sinks.File.Encrypt.csproj

using Serilog;
using Serilog.Core;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

// Appends one RSA session and one ML-KEM-768 session to post-quantum.log. Each run adds two more
// sessions to the same file. Run setup.cs first.
const string LogPath = "post-quantum.log";

if (!File.Exists("keys/rsa-public.pem"))
{
    Console.WriteLine("No keys found. Run `dotnet run setup.cs` first.");
    return 1;
}

WriteSession("rsa-key", "keys/rsa-public.pem", "RSA-3072");

// The capability check: ML-KEM needs Windows 11 24H2 or Windows Server 2025, or Linux with
// OpenSSL 3.5 or later. On any other platform the RSA session is still written.
if (CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768))
{
    WriteSession("mlkem-key", "keys/mlkem-public.pem", "ML-KEM-768");
}
else
{
    Console.WriteLine("ML-KEM-768 is not supported on this machine; wrote the RSA session only.");
}

return 0;

void WriteSession(string keyId, string publicKeyPath, string label)
{
    EncryptionKey key = EncryptionKey.FromPem(File.ReadAllText(publicKeyPath));

    Logger logger = new LoggerConfiguration()
        .MinimumLevel.Debug()
        .WriteTo.File(path: LogPath, hooks: new EncryptHooks(key, keyId))
        .CreateLogger();

    logger.Information("[{Label}] Session started with key {KeyId}.", label, keyId);
    logger.Information("[{Label}] Payment of {Amount} accepted.", label, 42.50m);
    logger.Warning("[{Label}] Retry scheduled after {Seconds} seconds.", label, 30);

    // Disposing the logger writes the end-of-log seal, so the decrypt step reports the session as Sealed.
    logger.Dispose();
    Console.WriteLine($"[{label}] Appended a {key.Algorithm} session to {LogPath}.");
}
