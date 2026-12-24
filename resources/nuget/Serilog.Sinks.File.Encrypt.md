# Serilog.Sinks.File.Encrypt

[![Build Status](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml/badge.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml)
[![codecov](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt/graph/badge.svg?component=encrypt-lib&token=HCDP3VVZ5B)](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt)
[![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Serilog.Sinks.File.Encrypt.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/LICENSE.md)

A [Serilog.File.Sink](https://github.com/serilog/serilog-sinks-file) hook that encrypts log files with AES-256-GCM, using RSA or post-quantum ML-KEM keys to protect each session's key. This package provides secure logging by encrypting log data before writing to disk, ensuring sensitive information remains protected.

> [!WARNING]
> **v7.0.0 Breaking Changes**
> - **.NET 8 is no longer supported.** The package targets `net10.0` only; applications on .NET 8 stay on a `6.*` version.
> - **New v3 on-disk format** for ML-KEM and hybrid ML-KEM-768 + P-256 keys. RSA keys keep writing v2, exactly as 6.x does.
> - **Upgrade every reader first.** Readers older than 7.0.0 cannot read v3. Move all readers to 7.0.0 before a writer switches to a post-quantum key, and start a new log file at the switch.
> - `serilog-encrypt generate` now writes a hybrid key pair unless told otherwise; pass `--algorithm rsa` for an RSA key.
>
> See the [CHANGELOG](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md) for every change.

> [!WARNING]
> **v6.0.0 Breaking Changes**
> The writer now emits the **v2 on-disk format**: every frame binds its session and position into the AES-GCM authenticated data, and a cleanly closed log ends with an authenticated **end-of-log seal**, making truncation, reordering, and splicing detectable ([#83](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/83)).
>   - v6 readers still decrypt v1-format files produced by v3.x–v5.x; **v5.x and earlier cannot read v6 files**.
>   - The ignored `version` parameter was removed from `EncryptHooks` and `EncryptionOptions`.
>   - See the [CHANGELOG](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md) for the full migration guide.

## Features

- **Hybrid Encryption**: Uses RSA or ML-KEM for key exchange and AES-256-GCM for efficient, authenticated data encryption
- **Post-Quantum Keys (v3)**: ML-KEM-768, ML-KEM-1024 and a hybrid ML-KEM-768 + P-256 key protect each session's key against a future quantum attacker; see the [post-quantum guide](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/docs/post-quantum.md)
- **Tamper-Evident Framing (v2)**: Frame order, session identity, and header metadata are bound into the AES-GCM authenticated data; a sealed log's truncation is cryptographically detectable
- **Key Rotation**: Assign a key ID to `EncryptHooks`; the decryption layer selects the correct private key automatically
- **Seamless Integration**: Plugs directly into [Serilog.File.Sink](https://github.com/serilog/serilog-sinks-file) using file lifecycle hooks
- **Optimal Performance**: Optimized encryption performance using hybrid encryption

## Use Cases

- Secure logging of sensitive application data, especially in desktop applications
- Compliance with data protection regulations by encrypting log files
- Protection against unauthorized access to log files in shared or cloud environments

## Performance

Production-ready performance with minimal overhead (7.0.0 benchmark run on .NET 10, with an RSA-3072
key and an ML-KEM-768 key):

- ✅ **Up to ~14% time overhead** in unbuffered scenarios (well under typical targets)
- ✅ **~1.00x memory from 1,000 events per file** — 1.00-1.04x allocations at that size; a short file shows the header's fixed per-file allocation (about 1.4 KB with RSA-3072, 3.3 KB with ML-KEM-768), up to 1.23x at 100 small events
- ✅ **Post-quantum keys add no per-event cost** — an ML-KEM-768 key only changes the once-per-file header
- 🚀 **ML-KEM opens sessions faster** — a reader opens an ML-KEM-768 session 49x faster than an RSA-3072 one; the hybrid key (the CLI default) costs about 1.7 ms to write and 1.0 ms to read each file's header
- ✅ **Integrity effectively free** — the v2 tamper-evidence features add no measurable cost over plain AES-GCM
- 🚀 **Buffered mode is dramatically faster than non-encrypted unbuffered** — up to ~6x at high volume
- ✅ **Zero lock contentions** — safe for multithreaded applications handled by Serilog.File.Sink

**Buffering Trade-off:** While buffered writes provide excellent performance, they carry a risk of data loss if the application crashes before flushing. **Always call `Log.CloseAndFlush()` on application shutdown.**

For detailed benchmarks and analysis, see the [Benchmark Documentation](https://github.com/byte2pixel/serilog-sinks-file-encrypt/tree/main/examples/Example.Benchmarks#readme).

## Installation

Install the package via NuGet:

```bash
dotnet add package Serilog.Sinks.File.Encrypt
```

For decryption in your application, install the Decrypt package:

```bash
dotnet add package Serilog.Sinks.File.Decrypt
```

For key generation and ad-hoc log decryption, install the CLI tool:

```bash
dotnet tool install --global Serilog.Sinks.File.Encrypt.Cli
```

## Quick Start

### 1. Generate a Key Pair

Generate a key pair using the CLI tool. With no `--algorithm` it writes a hybrid ML-KEM-768 + P-256
key, which needs Linux with OpenSSL 3.5 or later, Windows 11 24H2 or Windows Server 2025; pass
`--algorithm rsa` for an RSA key on any platform:

```bash
serilog-encrypt generate --output ./keys
```

You are prompted for a passphrase (or supply one via `--passphrase-file`, `--passphrase-env`,
or the `SERILOG_ENCRYPT_PASSPHRASE` environment variable), and two files are created:

- `public_key.pem`: Used for encryption (safe to include with your application)
- `private_key.pem`: Passphrase-encrypted PKCS#8 private key used for decryption (keep secure, do not distribute)

Pass `--plaintext` for an unencrypted private key, or `--format Xml --plaintext` for legacy
XML keys. **There is no recovery if the passphrase is lost.**

### 2. Configure Serilog with Encryption

```csharp
using Serilog;
using Serilog.Sinks.File.Encrypt;

// Load your public key (RSA in XML or PEM, ML-KEM or hybrid in PEM; the type is detected)
string publicKey = File.ReadAllText("./keys/public_key.pem");

// Configure Serilog with encryption.
// Assign a key ID to support future key rotation (recommended).
Log.Logger = new LoggerConfiguration()
    .WriteTo.File(
        path: "logs/app.log",
        hooks: new EncryptHooks(publicKey, keyId: "my-app-key-2026"))
    .CreateLogger();

// Log as usual
Log.Information("This message will be encrypted!");

// Always flush on shutdown
Log.CloseAndFlush();
```

> **💡 Performance Tip:** For high-volume scenarios where you can tolerate potential data loss on crashes, use `buffered: true`. See the [Advanced Usage](#advanced-usage) section below.

### 3. Decrypt Logs

To decrypt log files, see the [Serilog.Sinks.File.Decrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt) package for programmatic decryption, or the [Serilog.Sinks.File.Encrypt.Cli](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli) tool for ad-hoc decryption.

## Advanced Usage

### High-Performance Configuration (Buffered Mode)

For high-volume logging scenarios where you can tolerate potential data loss on crashes:

```csharp
using Serilog;
using Serilog.Sinks.File.Encrypt;

string publicKey = File.ReadAllText("./keys/public_key.pem");

Log.Logger = new LoggerConfiguration()
    .WriteTo.File(
        path: "logs/app.log",
        buffered: true, // buffered writes
        flushToDiskInterval: TimeSpan.FromSeconds(5), // flush every X seconds (adjust as needed)
        hooks: new EncryptHooks(publicKey, keyId: "my-app-key-2026"))
    .CreateLogger();

// CRITICAL: Always flush on shutdown
Log.CloseAndFlush();
```

⚠️ **Warning:** Buffered writes risk data loss on crashes. Only use when:
- Application has reliable shutdown handling
- You can tolerate loss of recent logs (up to `flushToDiskInterval`)
- Performance is critical (background workers, high-volume systems)

⚠️ **Minor Risks**
- On a crash, buffered (unflushed) entries are lost and the file may end with a partially written session or frame, and without the end-of-log seal. This is a completeness/data-loss concern rather than a confidentiality one: because each session generates a fresh random AES key and nonce, and the decryptor skips incomplete trailing data, a crash does not cause key or nonce reuse. The decryptor reports such sessions as **unsealed** (see `SealStatus` in the Decrypt package) rather than silently treating them as complete.
- Nonce-counter wrapping within a single session is not explicitly handled. Each session uses a 96-bit AES-GCM nonce — a 32-bit random prefix plus a 64-bit counter — so wrapping would require 2^64 encryptions in one continuous session before the counter cycles.
  - At 1 million logs/second, that is roughly 585,000 years.

### Key Rotation

Assign a unique `keyId` to each key generation cycle. The ID is embedded in every session header
so the decryption layer knows which private key to use without any manual lookup.

```csharp
// Old deployment — key from 2025
hooks: new EncryptHooks(oldPublicKey, keyId: "my-app-key-2025")

// New deployment — key from 2026
hooks: new EncryptHooks(newPublicKey, keyId: "my-app-key-2026")
```

For the decryption side of key rotation, see the [Serilog.Sinks.File.Decrypt documentation](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt#readme-body-tab).

### Programmatic Key Generation

```csharp
using Serilog.Sinks.File.Encrypt;

// Generate a new RSA key pair (PEM by default in v6.0.0+)
var (publicKey, privateKey) = CryptographicUtils.GenerateRsaKeyPair();

// Save keys to files
File.WriteAllText("public_key.pem", publicKey);
File.WriteAllText("private_key.pem", privateKey);

// Or generate a passphrase-protected private key (encrypted PKCS#8 PEM)
var (pub, encryptedPriv) = CryptographicUtils.GenerateRsaKeyPair(3072, KeyFormat.Pem, "my passphrase");
```

### Web Application Example

```csharp
var builder = WebApplication.CreateBuilder(args);

// Load public key from configuration
string publicKeyXml = builder.Configuration["Logging:PublicKeyXml"]
    ?? throw new InvalidOperationException("Logging:PublicKeyXml is required");

builder.Host.UseSerilog((context, configuration) =>
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .WriteTo.File(
            path: "logs/webapp-.log",
            rollingInterval: RollingInterval.Day,
            hooks: new EncryptHooks(publicKeyXml, keyId: "webapp-key-2026")));

var app = builder.Build();
app.Run();
```

## API Reference

### Key Management
```csharp
// Generates a new RSA key pair with the specified key size and format (PEM or XML).
(string publicKey, string privateKey) CryptographicUtils.GenerateRsaKeyPair(int keySize = 2048, KeyFormat format = KeyFormat.Pem)

// Generates a key pair whose private key is a passphrase-encrypted PKCS#8 PEM
// (PBKDF2-SHA256, 600,000 iterations, AES-256-CBC). PEM format only.
(string publicKey, string privateKey) CryptographicUtils.GenerateRsaKeyPair(int keySize, KeyFormat format, ReadOnlySpan<char> passphrase)

// Generates PEM keys for the named algorithm (RSA-3072, ML-KEM-768, ML-KEM-1024 or the recommended
// hybrid MLKem768WithECDiffieHellmanP256); the algorithm has no default. With a passphrase the
// private key is encrypted as above.
(string publicKey, string privateKey) CryptographicUtils.GenerateKeyPair(KeyAlgorithm algorithm, ReadOnlySpan<char> passphrase = default)
```

### Encryption Hook
```csharp
// publicKey — RSA public key in XML or PEM format, or an ML-KEM or hybrid public key PEM
// keyId     — optional identifier embedded in every session header (max 32 bytes UTF-8); default ""
new EncryptHooks(string publicKey, string keyId = "")

// key   — EncryptionKey.FromPem / FromRsa / FromMLKem / FromMLKemWithECDiffieHellman;
//         an ML-KEM or hybrid key writes the v3 format
new EncryptHooks(EncryptionKey key, string keyId = "")
```

`EncryptHooks(string)` detects an ML-KEM or hybrid PEM and switches to the v3 format on its own. Generate a quantum-resistant pair with `CryptographicUtils.GenerateKeyPair(KeyAlgorithm.MLKem768WithECDiffieHellmanP256)`, the recommended hybrid key described below (pure `MLKem768` and `MLKem1024` keys are also available), and check `CryptographicUtils.IsAlgorithmSupported` for the algorithm first: on a platform without ML-KEM, construction throws `PlatformNotSupportedException`. A v3 key id may be up to 255 bytes; RSA keys keep the 32-byte limit.

`KeyAlgorithm.MLKem768WithECDiffieHellmanP256` is a hybrid key and the recommended choice for new keys: ML-KEM-768 and an elliptic-curve P-256 key together, so a session stays confidential while either algorithm holds. It is the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256. `GenerateKeyPair` writes it as two standard PEM blocks per file, the ML-KEM-768 key first and the P-256 key second, and `EncryptHooks(string)` recognizes that text. Any other mix of ML-KEM and elliptic-curve blocks is rejected at construction with `NotSupportedException`.

### On-disk format (v2 and v3)

RSA keys write v2, described below. ML-KEM and hybrid keys write v3: the header is `magic(8) + version(1) + suite(2) + keyId(1 + up to 255) + extensions(2 + TLVs) + encapsulation(2 + fixed length) + keyCheck(16)`, the session key comes from HKDF-SHA256 over the KEM shared secret, and frames and the seal are exactly as v2. A hybrid encapsulation is the ML-KEM-768 ciphertext followed by an ephemeral P-256 public key (1,153 bytes), and its shared secret is the composite KEM's SHA3-256 combination of both halves. A wrong key fails at the header through the key check.


Each file open starts a **session**: a header (`magic(8) + version(1) + keyId(32) + RSA-OAEP-SHA256(AES key ‖ nonce)`), followed by self-framing AES-256-GCM frames (`length(4, big-endian) + ciphertext + tag(16)`). In v2, every frame authenticates 41 bytes of associated data — the SHA-256 hash of the session header, the frame's sequence number, and a frame-type byte — so dropped, reordered, duplicated, or cross-session-spliced frames fail authentication. On clean close (`Dispose`/`Log.CloseAndFlush()`) the writer appends a 28-byte authenticated **seal record** carrying the final frame count, encrypted under a reserved nonce so it stays verifiable even if trailing frames are missing.

## Security Considerations

- Keep private keys secure and never include them in your application deployment
- Store private keys in secure key management systems in production (Azure Key Vault, AWS Secrets Manager, etc.)
- Prefer a post-quantum key: the CLI's default is a hybrid ML-KEM-768 + P-256 key. For RSA keys use 3072-bit or larger (2048-bit is the enforced minimum; the CLI's RSA default is 3072-bit)
- Restrict filesystem access to encrypted log files and private keys
- Rotate keys periodically and use the `keyId` parameter to track which key encrypted which files

### Threat model & known limitations

This package protects the **confidentiality and integrity** of your log data, and — as of the v2 format — makes tampering *within* a session cryptographically detectable. Understand what it does and does not defend against before relying on it for security/audit purposes.

**What is protected (v2 and v3 formats, v6.0.0+)**

- ✅ **Confidentiality** — log contents are encrypted with AES-256-GCM. The per-session key is wrapped with RSA-OAEP-SHA256 (v2), or protected by ML-KEM or the hybrid ML-KEM-768 + P-256 suite (v3). Reading the logs requires the private key.
- ✅ **Harvest-now, decrypt-later resistance (v3 keys)** — a copied v3 log does not expose its session keys to a future quantum computer that breaks RSA or elliptic-curve cryptography alone. RSA logs do not have this property; see the [post-quantum guide](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/docs/post-quantum.md).
- ✅ **Per-frame integrity** — every encrypted frame carries a 128-bit GCM authentication tag, so modifying the bytes of an existing frame is detected during decryption.
- ✅ **Frame ordering and completeness within a session** — each frame's associated data binds the session header (version, keyId, wrapped key) and the frame's sequence number. Dropping, reordering, duplicating, or splicing frames between sessions fails authentication.
- ✅ **Truncation of a cleanly closed log** — a sealed session's authenticated frame count exposes removed trailing frames (`SealCountMismatch`). A session with no seal is reported as **unsealed**: either the application crashed or the tail was truncated — the two are byte-for-byte indistinguishable *by design*, so the decryptor reports the ambiguity instead of silently claiming completeness.

**What is *not* protected**

- ❌ **Fabricated sessions.** Encryption only requires the **public** key, which ships with your application. Anyone who has that public key and can write to the log file can generate their own AES session key, wrap it with the public key, and append entirely fabricated *sessions* (they cannot inject frames into your existing sessions — the AAD binding prevents that). They **cannot** read or alter the contents of your existing sessions (that requires the private key). Preventing whole-session fabrication requires a secret the attacker does not have — for example a symmetric MAC or a producer-side signing key kept off the public distribution — which this package does not currently provide.
- ❌ **Deletion of entire sessions.** Sessions are independently keyed; nothing chains one session to the next, so removing a whole session (e.g. one rolled file's worth) from the middle of a multi-session file is not detectable by the format itself.

> [!IMPORTANT]
> If your use case needs full tamper-evidence against a writer with the public key (for example security or audit logs), pair the encrypted file with an external integrity mechanism such as append-only/WORM storage, remote log shipping, or signing.

## Migration

For step-by-step migration guides, see the [CHANGELOG.md](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md):

- [v4.x → v5.0.0](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md#migration-guide-v4--v5)
- [v3.x → v4.0.0](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md#400---2026-04-05)
- [v2.x → v3.0.0](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md#migration-guide-v2--v3)

## Versioning

All packages in this repository (`Serilog.Sinks.File.Encrypt`, `Serilog.Sinks.File.Decrypt`, `Serilog.Sinks.File.Encrypt.Cli`, `Serilog.Sinks.File.Encrypt.Core`) are released in lockstep. Every package is versioned and published together on every release, even when a change only affects one of them. Always use the same version across all packages you reference.

## Requirements

- **.NET 10.0** (LTS), or a compatible higher runtime
- A project using [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file)
- An RSA, ML-KEM or hybrid key pair (generated via the CLI tool or programmatically)
- For ML-KEM and hybrid keys: Windows 11 24H2 or later, Windows Server 2025, or Linux with OpenSSL 3.5 or later. Not macOS on .NET 10. Check `CryptographicUtils.IsAlgorithmSupported` first.
- Format details: [on-disk format specification](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/docs/format.md)

> **Support policy:** This library targets .NET Long-Term Support (LTS) releases only. A new LTS TFM is added when it ships; the oldest LTS TFM is dropped when Microsoft ends support for it. Users on STS or EOL runtimes can pin an older package version that targets a compatible LTS TFM.

## Related Packages

| Package                                                                                             | Purpose                                                 |
|-----------------------------------------------------------------------------------------------------|---------------------------------------------------------|
| [`Serilog.Sinks.File.Decrypt`](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt)           | Programmatic decryption of encrypted log files          |
| [`Serilog.Sinks.File.Encrypt.Cli`](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli)   | CLI tool for key generation and ad-hoc log decryption   |
| [`Serilog.Sinks.File.Encrypt.Core`](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Core) | Shared cryptographic primitives (transitive dependency) |

