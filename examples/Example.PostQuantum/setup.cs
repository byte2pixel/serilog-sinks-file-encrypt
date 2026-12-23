#:project ../../src/Serilog.Sinks.File.Encrypt/Serilog.Sinks.File.Encrypt.csproj

using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

// Generates an RSA-3072 key pair and, where the platform supports it, an ML-KEM-768 key pair
// into keys/. Existing key files are kept. Set PQ_KEY_PASSPHRASE to encrypt the private keys;
// decrypt.cs reads the same variable to open them.
string passphrase = Environment.GetEnvironmentVariable("PQ_KEY_PASSPHRASE") ?? "";
Directory.CreateDirectory("keys");

GenerateIfMissing(KeyAlgorithm.Rsa, "rsa");

if (CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768))
{
    GenerateIfMissing(KeyAlgorithm.MLKem768, "mlkem");
}
else
{
    Console.WriteLine("ML-KEM-768 is not supported on this machine; skipped its key pair.");
}

return 0;

void GenerateIfMissing(KeyAlgorithm algorithm, string name)
{
    if (File.Exists($"keys/{name}-public.pem"))
    {
        Console.WriteLine($"keys/{name}-*.pem already exists; keeping it.");
        return;
    }

    (string publicKey, string privateKey) = CryptographicUtils.GenerateKeyPair(
        algorithm,
        passphrase
    );
    File.WriteAllText($"keys/{name}-public.pem", publicKey);
    File.WriteAllText($"keys/{name}-private.pem", privateKey);
    Console.WriteLine(
        $"Wrote keys/{name}-public.pem and keys/{name}-private.pem ({algorithm}, "
            + (
                passphrase.Length == 0
                    ? "unencrypted private key)"
                    : "passphrase-encrypted private key)"
            )
    );
}
