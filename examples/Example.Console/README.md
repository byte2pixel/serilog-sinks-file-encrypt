# Example .NET Console Application

This example demonstrates encrypted logging in a .NET Console application using the Serilog.Sinks.File.Encrypt package. Follow this walkthrough to see encryption and decryption in action.

## Prerequisites

- .NET 10.0 SDK or higher
- Basic familiarity with .NET Console applications and logging

## Setup and Walkthrough

### 1. Install the CLI Tool

First, install the CLI tool globally to manage keys and decrypt logs:

```bash
dotnet tool install --global Serilog.Sinks.File.Encrypt.Cli
```

### 2. Generate RSA Key Pair

Generate fresh encryption keys for this example:

```bash
# Navigate to the example directory
cd examples/Example.Console

# Generate new RSA keys
serilog-encrypt generate --output . --algorithm rsa --format Xml --plaintext
```

This creates two files:
- `public_key.xml` - Used by the application for encryption
- `private_key.xml` - Used for decryption (keep secure!)

> [!NOTE]
> XML format is required here because the example project embeds `public_key.xml` as a
> resource, and `--plaintext` is required for XML keys (only PEM keys support passphrase
> encryption). For real applications, prefer the CLI's default: a passphrase-protected
> PEM key pair.

### 3. Build and Run the Example

Build and run the console application:

```bash
dotnet run
```

The application will:
- Create encrypted log files in the `bin/Debug/<framework>/Logs` directory
- Show the path where encrypted logs are stored

### 4. Run Multiple Times

Run the application several times to generate more log data:

```bash
dotnet run
dotnet run
dotnet run
```

Each run will append to the daily log file with encrypted content.

### 5. Examine the Encrypted Log Files

Navigate to the logs directory and examine the files and take note of the file names (e.g., `log20251123.txt`):

```bash
# Go to the logs directory
cd bin/Debug/<framework>/Logs

# List the log files
ls

# Try to view the encrypted content (you'll see binary data)
# replace log20251123.txt with the actual log file name generated
cat log20251123.txt
```

The log files contain encrypted binary data that cannot be read without decryption.

### 6. Decrypt the Log Files

Use the CLI tool to decrypt and view the log contents:

```bash
# Decrypt a specific log file (replace the date portion with your actual filename)
# --id must match the keyId used in EncryptHooks — see Program.cs
serilog-encrypt decrypt log20251123.txt -k ../../../../private_key.xml --id console-key-2026

# Or decrypt all log files in the Logs directory using a glob pattern
serilog-encrypt decrypt *.txt -k ../../../../private_key.xml --id console-key-2026

# Decrypt to a custom output name
serilog-encrypt decrypt log20251123.txt -k ../../../../private_key.xml --id console-key-2026 -o decrypted-log.txt

# View the decrypted content
cat log20251123.decrypted.txt
```

You should now see the original log messages in plain text format.

## What This Example Demonstrates

- **Transparent Encryption**: The application logs normally while encryption happens automatically
- **Key Management**: Using the CLI tool to generate and manage RSA key pairs
- **File Security**: Log files are unreadable without the private key
- **Decryption Workflow**: How to decrypt logs for analysis or troubleshooting

## Security Notes

- Generate unique keys for each environment
- Store private keys securely (Azure Key Vault, AWS Secrets Manager, etc.)
- Never commit private keys to source control
- Implement proper key rotation strategies

## Application Code

The example uses a `KeyService` class to load the public key and configures Serilog with `EncryptHooks`:

```csharp
Logger logger = new LoggerConfiguration()
    .WriteTo.File(
        path: Path.Join(logDirectory, "log.txt"),
        rollingInterval: RollingInterval.Day,
        hooks: new EncryptHooks(keyService.PublicKey, keyId: "console-key-2026")
    )
    .CreateLogger();
```

This setup ensures all log messages are encrypted before being written to disk.
The `keyId` is embedded in the session header and must be passed to the CLI `--id` option when decrypting.
