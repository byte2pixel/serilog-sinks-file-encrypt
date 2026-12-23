#:project ../../src/Serilog.Sinks.File.Encrypt/Serilog.Sinks.File.Encrypt.csproj

using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

// Generates an RSA-3072 key pair and, where the platform supports it, an ML-KEM-768 key pair
// into keys/. A complete existing pair is kept. Set PQ_KEY_PASSPHRASE to encrypt the private
// keys; decrypt.cs reads the same variable to open them.
string passphrase = Environment.GetEnvironmentVariable("PQ_KEY_PASSPHRASE") ?? "";
Directory.CreateDirectory("keys");

if (!GenerateIfMissing(KeyAlgorithm.Rsa, "rsa"))
{
    return 1;
}

if (CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768))
{
    if (!GenerateIfMissing(KeyAlgorithm.MLKem768, "mlkem"))
    {
        return 1;
    }
}
else
{
    Console.WriteLine("ML-KEM-768 is not supported on this machine; skipped its key pair.");
}

return 0;

bool GenerateIfMissing(KeyAlgorithm algorithm, string name)
{
    string publicPath = $"keys/{name}-public.pem";
    string privatePath = $"keys/{name}-private.pem";
    bool hasPublic = File.Exists(publicPath);
    bool hasPrivate = File.Exists(privatePath);

    if (hasPublic && hasPrivate)
    {
        Console.WriteLine($"keys/{name}-*.pem already exists; keeping it.");
        return true;
    }

    // A lone file is left by an interrupted run. Replacing a lone private key would lose the only
    // key for logs already written with it, so a half pair stops setup instead.
    if (hasPublic || hasPrivate)
    {
        (string present, string missing) = hasPublic
            ? (publicPath, privatePath)
            : (privatePath, publicPath);
        Console.Error.WriteLine(
            $"{present} exists but {missing} does not. Restore {missing}, or delete {present} "
                + $"to generate a new {name} key pair."
        );
        return false;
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
    return true;
}
