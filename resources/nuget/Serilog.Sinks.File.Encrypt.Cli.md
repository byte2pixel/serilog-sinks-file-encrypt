# Serilog.Sinks.File.Encrypt CLI Tool

[![Build Status](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml/badge.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml)
[![codecov](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt/graph/badge.svg?component=encrypt-cli&token=HCDP3VVZ5B)](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt)
[![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.Cli.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Serilog.Sinks.File.Encrypt.Cli.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/LICENSE.md)

A command-line tool for generating key pairs (post-quantum hybrid, ML-KEM or RSA), decrypting log files and re-encrypting them under a new key, for logs created by the [Serilog.Sinks.File.Encrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt#readme-body-tab) package.

> [!WARNING]
> **v7.0.0 Changes**
> - `generate` writes a **hybrid ML-KEM-768 + P-256** key pair when no algorithm is named. Pass `--algorithm rsa` for an RSA key; a command line that already passes `--key-size` or `--format` keeps generating RSA keys.
> - Post-quantum keys need a platform with ML-KEM: Linux with OpenSSL 3.5 or later, Windows 11 24H2 or Windows Server 2025. .NET 10 has no ML-KEM on macOS. Logs written with these keys use format v3, which only v7.0.0 and later can read.
> - `decrypt` accepts `-k` and `--id` more than once, so one run decrypts a log written under several keys.
> - New `reencrypt` command rewrites old logs under a new key, for example RSA logs under a post-quantum key. It adds exit code `6`. See *Re-encrypt Log Files* below.
> - `decrypt --require-sealed` exits `5` when a session could not be decrypted, for example because its key was not given or its start marker is damaged. Earlier versions exited `0` when every other session was sealed.

> [!WARNING]
> **v6.0.0 Breaking Changes**
> - The CLI returns **distinct exit codes** `0`–`5`: usage errors exit `2` (previously `-1`), no files matched exits `3` (previously `0`), and a decryption that produces nothing exits `4` (previously a silent success). See *Exit codes* below.
> - `generate` writes a **passphrase-encrypted PEM** private key by default (3072-bit). An unencrypted key requires `--plaintext`; legacy XML output requires `--format Xml --plaintext`.
> - The `decrypt --key` default changed from `private_key.xml` to **`private_key.pem`**.
> - Existing output and key files are **never overwritten** without `--force`.
> - Unknown options are rejected with exit code `2` instead of being silently ignored.
>
> See the [CHANGELOG](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/CHANGELOG.md) for details. The v6 CLI still decrypts log files written by v3.0.0 and later.

> [!NOTE]
> The CLI is designed for simplicity and ease of use, with a focus mainly on testing and development scenarios.

For production use, especially with complex key management needs, implement `IKeyProvider` from the [`Serilog.Sinks.File.Decrypt`](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt#readme-body-tab) package and integrate it with your secure key management system.

The CLI can still be used for ad-hoc decryption tasks, but for ongoing operations, the Decrypt package's API provides more flexibility and security. See the [Decrypt package documentation](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt#readme-body-tab) for details on `IKeyProvider` and programmatic decryption.

## Installation

Install the tool globally using the .NET CLI:

```bash
dotnet tool install --global Serilog.Sinks.File.Encrypt.Cli
```

## Usage

### Generate a Key Pair

Generate a new public/private key pair for encrypting log files:

```bash
# Hybrid ML-KEM-768 + P-256 (the default and the recommended key for new logs)
serilog-encrypt generate --output ./keys

# Pure ML-KEM, where a policy asks for ML-KEM alone
serilog-encrypt generate --output ./keys --algorithm ml-kem-768
serilog-encrypt generate --output ./keys --algorithm ml-kem-1024

# RSA (3072-bit unless --key-size says otherwise); logs stay readable by 6.x
serilog-encrypt generate --output ./keys --algorithm rsa
```

**Options:**
- `-o|--output <OUTPUT>` (required): The directory where the key files will be saved
- `--algorithm <ALGORITHM>` (optional): `ml-kem-768-p256` (hybrid, recommended), `ml-kem-768`, `ml-kem-1024` or `rsa`. Default: `ml-kem-768-p256`, or `rsa` when `--key-size` or `--format` is given, so command lines written for 6.x keep generating RSA keys.
- `--key-size <KEY_SIZE>` (optional, RSA only): The size of the RSA key in bits (default: 3072). With a post-quantum algorithm it is a usage error (exit 2): those keys have a fixed size.
- `-f|--format <FORMAT>` (optional): The encoding format (Pem or Xml) for RSA keys (default: Pem). Xml is legacy and RSA only — it has no encrypted representation and requires `--plaintext`. Post-quantum keys are always PEM.
- `--passphrase-env <NAME>`: Read the private-key passphrase from the named environment variable
- `--passphrase-file <PATH>`: Read the private-key passphrase from the first line of the given file
- `--plaintext`: Write the private key unencrypted (required for Xml format)
- `--force`: Overwrite existing key files. Without it, generation is refused when a key file already exists — overwriting a private key permanently loses access to all logs encrypted with it.
- `-q|--quiet`: Suppress informational output (warnings and errors are still shown)
- `-v|--verbose`: Show additional diagnostic detail

This creates two files:
- `private_key.pem`: The private key used for decryption (keep secure)
- `public_key.pem`: The public key used for encryption

ML-KEM keys are a standard SubjectPublicKeyInfo public key and a PKCS#8 private key in seed form. A hybrid key file holds two PEM blocks, the ML-KEM-768 key first and the P-256 key second, so standard tools can read either half. `EncryptHooks` and `decrypt` recognize every key type from the file itself.

**Platform support** (the [post-quantum guide](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/docs/post-quantum.md) has the full matrix and the [format specification](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/docs/format.md) has the bytes): RSA works everywhere. ML-KEM and hybrid keys need Linux with OpenSSL 3.5 or later (for example Ubuntu 26.04), Windows 11 24H2 or Windows Server 2025; .NET 10 has no ML-KEM on macOS. Elsewhere, `generate` with a post-quantum algorithm (including the default) exits `1`, names these requirements and writes nothing; pass `--algorithm rsa` there.

**Passphrase protection (v6.0.0+):** by default the private key is written as a
passphrase-encrypted PKCS#8 PEM (`ENCRYPTED PRIVATE KEY`, PBKDF2-SHA256 with 600,000
iterations, AES-256-CBC). The passphrase is resolved in order from `--passphrase-file`,
`--passphrase-env`, the `SERILOG_ENCRYPT_PASSPHRASE` environment variable, and finally an
interactive hidden prompt (with confirmation). There is deliberately **no** `--passphrase`
command-line option — secrets on the command line leak via shell history and process
listings. In a non-interactive session with no passphrase source, generation fails (exit 2)
unless `--plaintext` is passed. **There is no recovery if the passphrase is lost.**

**File permissions (v6.0.0+):** the private key file is restricted to the current user —
mode 600 on Unix (applied at creation, no permissive window) and an owner-only ACL on
Windows. If the restriction fails, a warning is printed and generation still succeeds.

### Decrypt Log Files

Decrypt encrypted log files using your private key (RSA, ML-KEM or hybrid; the type is read from the key file):

```bash
# Decrypt a single file (uses ./private_key.pem by default; output: app.decrypted.log)
serilog-encrypt decrypt app.log

# Decrypt with an explicit key file and key ID (--id must match the keyId used during encryption)
serilog-encrypt decrypt app.log -k private_key.pem --id my-app-key-2026

# Decrypt a single file with custom output
serilog-encrypt decrypt app.log -k private_key.pem -o decrypted.log

# Decrypt all .log files using a glob pattern
serilog-encrypt decrypt "*.log" -k private_key.pem --id my-app-key-2026

# Decrypt all .log files under a directory using a glob pattern
serilog-encrypt decrypt "logs/*.log" -k private_key.pem --id my-app-key-2026

# Decrypt to a specific output directory
serilog-encrypt decrypt "logs/*.log" -k private_key.pem -o ./decrypted

# Decrypt a log written under an RSA key (key id A) and then a post-quantum key (key id B)
serilog-encrypt decrypt app.log -k rsa_private_key.pem --id A -k pq_private_key.pem --id B
```

**Arguments:**
- `<PATH>`: Path to an encrypted log file, or a glob pattern (e.g., `*.log`, `logs/*.txt`). Directories are not accepted directly — append a pattern such as `logs/*.log`.

**Options:**
- `-k|--key <KEY>`: Path to a private key file (default: `private_key.pem`): RSA in PEM or legacy XML, ML-KEM or hybrid in PEM. Passphrase-encrypted PKCS#8 PEM keys are supported. Repeat `-k` to load several keys in one run.
- `--passphrase-env <NAME>` / `--passphrase-file <PATH>`: Passphrase source for an encrypted private key; `SERILOG_ENCRYPT_PASSPHRASE` is checked as a fallback, then an interactive hidden prompt. Only consulted when a key file is actually encrypted. One passphrase serves every encrypted key in the run.
- `--id <KEY_ID>`: The key ID that was supplied to `EncryptHooks` during encryption (default: `""` — matches files encrypted without a key ID). With several keys, give one `--id` to use it for every key, or one `--id` per `-k` in the same order; any other count is a usage error (exit 2). One key ID can hold one RSA key and one post-quantum key, so a key rotated from RSA to ML-KEM may keep its ID.
- `-o|--output <OUTPUT>`: Output directory or file path (default: adds `.decrypted` to original filename)
- `-f|--force`: Overwrite existing output files. Without it, a file whose output already exists is refused (skipped) and the run exits with code 2.
- `-s|--strict`: Fail a file at its first decryption error (default: skip what cannot be decrypted). The run goes on to the other files and the summary, and exits with code 1. The output file of a failed file keeps what was decrypted before the error; when nothing was, the empty output file is removed.
- `--require-sealed`: Treat sessions without a verified end-of-log seal (crashed, truncated, undecryptable, or v1-format) as errors: the run exits with code 5, or fails the file immediately when combined with `--strict`.
- `--json`: Write a machine-readable JSON report to stdout (`schemaVersion: 1` — per-file outcomes, per-session seal status and key algorithm, run summary, exit code); all human-facing text goes to stderr so stdout stays parseable. Each session's `keyAlgorithm` (v7.0.0+) uses the `--algorithm` names: `rsa`, `ml-kem-768`, `ml-kem-1024` or `ml-kem-768-p256`.
- `--audit-log <PATH>`: Write detailed audit information to a rolling log file (max 10 MB, 7 retained files). If omitted, a randomly-named file is created in the temp directory.
- `-q|--quiet`: Suppress informational output (warnings and errors are still shown)
- `-v|--verbose`: Show additional diagnostic detail (per-file session/message/resync counts)

**Exit codes (v6.0.0+):**

Scripts can rely on the exit code to distinguish failure modes without parsing output:

| Code | Meaning |
|------|---------|
| 0 | Success — all matched files were processed |
| 1 | Runtime failure — at least one file failed (IO, cryptography, access denied) |
| 2 | Usage error — invalid arguments, missing key file, or an existing output file refused without `--force` |
| 3 | No input files matched the path or glob pattern |
| 4 | Nothing decrypted — a file produced no sessions and no messages (wrong key, wrong `--id`, or not an encrypted log); the empty output file is removed |
| 5 | `--require-sealed` was set and at least one session is not cryptographically verified as sealed (v1 sessions and, since v7.0.0, sessions that could not be decrypted count as unverified) |

When several conditions apply across a multi-file run, the highest-priority code wins: 1 > 2 > 4 > 5 > 3.

**Features:**
- Memory-optimized for large log files
- Simple error handling: skips what it cannot decrypt by default, or use `--strict` to fail a file at its first error
- Per-session **seal verification** (v6.0.0+ logs): reports whether each session was cleanly closed and complete, warns on unsealed (crashed or truncated) sessions, and flags detected truncation or tampering
- Batch processing with glob patterns
- Automatically skips files whose name contains `.decrypted.` or ends in `.decrypted` (the output of an input with no extension) to prevent re-decryption
- Per-session key algorithm in the session table and `--json` report
- A v3 (post-quantum) session on a platform without ML-KEM is reported by name with the platform requirement; the file's other sessions still decrypt

### Re-encrypt Log Files (v7.0.0+)

Rewrite existing logs under a new key, for example RSA-protected logs under a post-quantum key. Each session is decrypted with the old private key and written again under the new public key, in the same order and with the same messages. The output goes beside the input; the input is never changed.

```bash
# Re-encrypt one RSA log under a hybrid public key (output: app.reencrypted.log)
serilog-encrypt reencrypt app.log --key rsa_private_key.pem --to pq_public_key.pem

# Re-encrypt every log in a folder and give the new sessions a key id
serilog-encrypt reencrypt "logs/*.log" -k rsa_private_key.pem --to pq_public_key.pem --to-id my-app-key-2027

# A log written under two old keys (key id A and key id B)
serilog-encrypt reencrypt app.log -k old_a.pem --id A -k old_b.pem --id B --to pq_public_key.pem

# Write a machine-readable report and replace an earlier output
serilog-encrypt reencrypt app.log -k rsa_private_key.pem --to pq_public_key.pem --force --json
```

> [!IMPORTANT]
> Re-encryption cannot protect copies of old logs that were already taken. A copied or backed-up RSA-protected file stays RSA-protected. Once the new file decrypts, delete the old file and its backups yourself.

The seal on each new session reflects what the old session proved, never more:

| Source session | Re-encrypted session |
|----------------|----------------------|
| `Sealed` (verified complete) | Sealed |
| `Unsealed` (crashed or truncated tail), or v1 (no seal) | Written unsealed |
| `SealCountMismatch`, `SealInvalid`, or a span that did not decrypt | Refused: no output for the file, exit code `6` |

A process that crashed while writing a frame leaves a partial frame, which counts as damage too. `--allow-damaged` writes what decrypted from such a file, each affected session unsealed. The report gives a byte position in the source file for three kinds of loss: the header of a session that did not open, bytes where a header belongs that are not one, such as before the first session (both in `failedHeaders[].position`), and the first frame or seal of a session that did not decrypt (`sessions[].failedAtPosition`). Nothing of that session from that position on is in the output. One other kind has no position: frames missing before an intact seal (`SealCountMismatch`) show only in the frame count the seal declares (`declaredFrameCount`).

**Arguments:**
- `<PATH>`: Path to an encrypted log file, or a glob pattern. A glob skips files whose name contains `.reencrypted.` or ends in `.reencrypted` (the output of an input with no extension).

**Options:**
- `-k|--key`, `--id`, `--passphrase-env`, `--passphrase-file`: The old private key or keys, exactly as for `decrypt`.
- `--to <PUBLIC_KEY>` (required): The new public key in PEM: RSA, ML-KEM or hybrid. ML-KEM and hybrid keys need a platform with ML-KEM; elsewhere the run exits `1` and names the requirement. A private key file is refused with exit code `2`.
- `--to-id <ID>`: Key id written into the new sessions (default: `""`). Decrypt the output with `--id` set to it.
- `-o|--output <OUTPUT>`: Output directory or file path (default: adds `.reencrypted` to the original file name). An output that names the input is refused.
- `-f|--force`: Replace an existing output file. Without it the file is refused and the run exits with code `2`.
- `--allow-damaged`: Write files with damaged sessions or undecryptable spans, each affected session unsealed.
- `--json`: Write a JSON report to stdout (`schemaVersion: 1` — per-file outcome, per-session source seal status and how it was written, run summary, exit code); human-facing text goes to stderr.

**Exit codes:** `0` success, `1` runtime failure or unsupported target key, `2` usage error or a refused output, `3` no files matched, `4` nothing decrypted, `6` a file held damaged sessions or undecryptable bytes and was not written (rerun with `--allow-damaged` to write it). When several apply, the highest-priority code wins: 1 > 2 > 6 > 4 > 3.

## Examples

### Basic Key Generation
```bash
# Generate keys in the current directory (prompts for a passphrase)
serilog-encrypt generate --output .

# Generate keys in a specific directory
serilog-encrypt generate --output ./keys

# Generate an unencrypted private key (not recommended outside development)
serilog-encrypt generate --output ./keys --plaintext

# Generate legacy plaintext XML keys (readable by every version of these packages)
serilog-encrypt generate --output ./keys --format Xml --plaintext
```

### Single File Decryption
```bash
# Decrypt a single file (creates app.decrypted.log)
serilog-encrypt decrypt app.log -k ./keys/private_key.pem

# Decrypt with key ID (recommended when keyId was set during encryption)
serilog-encrypt decrypt app.log -k ./keys/private_key.pem --id my-app-key-2026

# Decrypt with custom output name
serilog-encrypt decrypt app.log -k ./keys/private_key.pem -o readable.log

# Decrypt with strict error checking
serilog-encrypt decrypt app.log -k ./keys/private_key.pem --strict
```

### Batch Decryption
```bash
# Decrypt all .log files in the current directory
serilog-encrypt decrypt "*.log" -k ./keys/private_key.pem --id my-app-key-2026

# Decrypt all .log files under a subdirectory using a glob pattern
serilog-encrypt decrypt "logs/*.log" -k ./keys/private_key.pem --id my-app-key-2026

# Decrypt with a custom glob pattern (e.g., only specific file names)
serilog-encrypt decrypt "logs/app*.txt" -k ./keys/private_key.pem

# Decrypt to a different output directory
serilog-encrypt decrypt "logs/*.log" -k ./keys/private_key.pem -o ./decrypted-logs
```

### Key Rotation

When your application uses different keys for different time periods, decrypt each batch with the
corresponding key and `--id`, or pass every key in one run:

```bash
# Files encrypted with the 2025 key
serilog-encrypt decrypt "logs/2025/*.log" -k ./keys/private_key_2025.pem --id my-app-key-2025

# Files encrypted with the 2026 key
serilog-encrypt decrypt "logs/2026/*.log" -k ./keys/private_key_2026.pem --id my-app-key-2026

# Every file in one folder, whichever of the two keys wrote it (a file may hold sessions of both)
serilog-encrypt decrypt "logs/*.log" -k ./keys/private_key_2025.pem --id my-app-key-2025 -k ./keys/private_key_2026.pem --id my-app-key-2026
```

> [!NOTE]
> For key management beyond local key files, implement `IKeyProvider` (RSA) and `IKemKeyProvider` (ML-KEM and hybrid) from [`Serilog.Sinks.File.Decrypt`](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt#readme-body-tab); the included `LocalKeyProvider` implements both.

### Error Handling

**Default Behavior (Recommended):**
By default, the tool continues processing all files even if some fail to decrypt:
```bash
serilog-encrypt decrypt "logs/*.log" -k private_key.pem --id my-app-key-2026
```

**Strict Mode:**
Fail a file at its first error (useful for validation), whether it is damaged, uses a format version this tool does not know, or needs a key you did not pass:
```bash
serilog-encrypt decrypt "logs/*.log" -k private_key.pem --strict
```
The run still goes on to the other files, prints the summary (and the `--json` report), and exits with code 1.

**Seal Verification (v2-format logs, v6.0.0+):**
Each decrypted session's end-of-log seal status is reported: `✓ All N session(s) sealed and complete` for verified logs, a warning for unsealed sessions (the application crashed or the tail was truncated — indistinguishable), and an error when a sealed log's tail was provably truncated or the seal was tampered with. A session that could not be decrypted is counted as a failed header, and the `✓ All N session(s)` line is not printed for that file. The same holds for data at the start of the file that is not a session header, because it can be a session whose start marker is damaged. To fail on anything that is not verified complete:
```bash
serilog-encrypt decrypt app.log -k private_key.pem --strict --require-sealed
```

**Audit Logging:**
Write detailed diagnostic information to a separate rolling log file. If `--audit-log` is not specified, one is always created in the temp directory:
```bash
# If not specified, a randomly-named audit log will be created in the temporary directory
serilog-encrypt decrypt "logs/*.log" -k private_key.pem --audit-log decryption-audit.log
```

## Security Notes

- Keep your private key secure and never share it
- The private key is required to decrypt log files
- Store keys separately from your application code
- Consider using secure key management systems in production

## Usage Notes

### Re-decryption Safety
When the input is a glob pattern, the tool automatically skips files whose name contains `.decrypted.` or ends in `.decrypted` (the output of an input with no extension, such as `app` → `app.decrypted`) to prevent accidental re-decryption. This means you can safely:
- Run decrypt multiple times on the same directory as new encrypted logs are added
- Keep decrypted files alongside encrypted files in the same directory

**Example:**
```bash
# First run: decrypts app.log → app.decrypted.log
serilog-encrypt decrypt "logs/*.log" -k key.pem --id my-app-key-2026

# Later, after new logs are added
# Second run: only processes app.log; skips trying to decrypt app.decrypted.log.
# --force is required to overwrite the existing app.decrypted.log (without it the
# file is refused and the run exits with code 2)
serilog-encrypt decrypt "logs/*.log" -k key.pem --id my-app-key-2026 --force
```

## Integration with Serilog

This tool works with log files encrypted by the [Serilog.Sinks.File.Encrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt#readme-body-tab) package. For detailed information on how to configure Serilog with encryption, see the [Encrypt package documentation](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt#readme-body-tab). For programmatic decryption in your application, see the [Decrypt package documentation](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt#readme-body-tab).

## Versioning

All packages in this repository (`Serilog.Sinks.File.Encrypt`, `Serilog.Sinks.File.Decrypt`, `Serilog.Sinks.File.Encrypt.Cli`, `Serilog.Sinks.File.Encrypt.Core`) are released in lockstep. Every package is versioned and published together on every release, even when a change only affects one of them. Always use the same version across all packages you reference.

## Requirements

- **.NET 10.0** (LTS), or a compatible higher runtime — see the [support policy](https://github.com/byte2pixel/serilog-sinks-file-encrypt#-net-support-policy)
- Logs created with Serilog.Sinks.File.Encrypt v3.0.0 or later
