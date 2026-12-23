#:project ../../src/Serilog.Sinks.File.Decrypt/Serilog.Sinks.File.Decrypt.csproj

using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

// Decrypts post-quantum.log with both private keys and prints each session's algorithm and seal.
const string LogPath = "post-quantum.log";
const string OutputPath = "post-quantum-decrypted.log";

string passphrase = Environment.GetEnvironmentVariable("PQ_KEY_PASSPHRASE") ?? "";

var keys = new List<KeyValuePair<string, string>>
{
    new("rsa-key", File.ReadAllText("keys/rsa-private.pem")),
};

// ML-KEM sessions can only be decrypted where ML-KEM is supported, which is the same platform
// requirement as writing them. The ML-KEM key is only loaded there.
if (CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768))
{
    keys.Add(new("mlkem-key", File.ReadAllText("keys/mlkem-private.pem")));
}
else
{
    Console.WriteLine("ML-KEM-768 is not supported here; ML-KEM sessions will not decrypt.");
}

using var keyProvider = new LocalKeyProvider(keys, passphrase.Length == 0 ? null : passphrase);
var options = new DecryptionOptions { KeyProvider = keyProvider, KemKeyProvider = keyProvider };

DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(LogPath, OutputPath, options);

if (result.NothingDecrypted)
{
    Console.WriteLine("Nothing was decrypted: wrong key, wrong key ID, or not an encrypted log.");
    return 1;
}

Console.WriteLine(
    $"Decrypted {result.DecryptedMessages} message(s) from {result.DecryptedSessions} session(s):"
);
foreach (SessionResult session in result.Sessions)
{
    Console.WriteLine(
        $"  Session {session.Index}: {session.KeyAlgorithm} (format v{session.FormatVersion}, key {session.KeyId}), "
            + $"{session.DecryptedMessages} message(s), seal: {session.SealStatus}"
    );
}

if (result.FailedHeaders > 0 || result.FailedMessages > 0)
{
    Console.WriteLine(
        $"Failures: {result.FailedHeaders} header(s), {result.FailedMessages} message(s)."
    );
}

Console.WriteLine($"Decrypted log written to {OutputPath}");
return 0;
