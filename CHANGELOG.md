# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

### Changed

- The `serilog-encrypt` tool now ships `Microsoft.Extensions.DependencyInjection` 10.0.16 instead of 9.0.9, because the .NET 9 line stopped getting fixes on November 10, 2026. Commands, options, output and exit codes are unchanged. The libraries do not use this package.

---

## [7.0.0] - 2026-12-24

### Added

#### v3 on-disk format with ML-KEM session-key protection ([#141](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/141))

ML-KEM-768 and ML-KEM-1024 public keys now protect the session key, so logs written today
resist a future quantum attacker who recorded the files. Requires a platform with ML-KEM
(.NET 10 with Windows 11 or OpenSSL 3.5+); elsewhere construction throws `PlatformNotSupportedException`.

- New `EncryptionKey` (`FromPem`, `FromRsa`, `FromMLKem`) with `EncryptHooks` and `LogWriter` overloads. `EncryptHooks(string)` detects an ML-KEM PEM on its own.
- New `KeyAlgorithm` enum, `CryptographicUtils.GenerateKeyPair` (the algorithm has no default, so every caller names one; the passphrase is optional) and `CryptographicUtils.IsAlgorithmSupported`.
- New `IKemKeyProvider` and `KemDecapsulationRequest`; `LocalKeyProvider` implements it, loads plain and encrypted PKCS#8 ML-KEM keys, and can hold an RSA and an ML-KEM key under one key id. `DecryptionOptions.KemKeyProvider` is new, `SessionResult.KeyAlgorithm` reports the algorithm.
- The v3 header carries a key check, so a wrong key fails at the header, not on the first frame. Frames and the seal are exactly as v2.
- RSA keys keep writing v2, byte-identical to 6.x. A reader reads v1, v2 and v3 files, including one file holding all three.
- The 0x0001 RSA-OAEP suite id is reserved in v3 and never emitted; unknown suites and unknown critical header extensions are rejected.

#### Hybrid ML-KEM-768 + P-256 keys ([#141](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/141))

A hybrid key pairs ML-KEM-768 with an elliptic-curve P-256 key, so a session stays confidential while either algorithm holds. It is the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256 (draft-ietf-lamps-pq-composite-kem), built from .NET 10 primitives and checked against the draft's test vectors and .NET 11's `CompositeMLKem`, and it writes v3 sessions with suite `0x0201`. It needs ML-KEM and SHA-3, which the same platforms provide. It is the recommended key type for new logs; pure ML-KEM-768 and ML-KEM-1024 keys remain available where a policy asks for ML-KEM alone.

- New `KeyAlgorithm.MLKem768WithECDiffieHellmanP256`. `CryptographicUtils.GenerateKeyPair` writes a hybrid key as two standard PEM blocks per file, the ML-KEM-768 key first and the P-256 key second, each passphrase-encrypted when a passphrase is given.
- `EncryptionKey.FromPem` and `EncryptHooks(string)` recognize the two-block key text, and the new `EncryptionKey.FromMLKemWithECDiffieHellman` takes the two keys directly. Any other mix of ML-KEM and elliptic-curve blocks (another curve, ML-KEM-1024, the other order, a third block) is rejected at construction with `NotSupportedException`.
- `LocalKeyProvider` loads plain and passphrase-encrypted hybrid private keys. A key with either half wrong fails at the session header.
- A hybrid key whose second block is damaged, for example by a missing character or END line, is rejected with `CryptographicException` for public and private keys, so it is never used as an ML-KEM-768 key alone. A file cut cleanly after the first block is a valid ML-KEM-768 key and is accepted.

#### CLI: post-quantum keys and multi-key decryption ([#141](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/141))

- `serilog-encrypt generate --algorithm rsa | ml-kem-768 | ml-kem-1024 | ml-kem-768-p256`. Post-quantum keys are PEM only, passphrase-encrypted by default and written owner-only, like RSA keys. `--key-size` and `--format Xml` apply to RSA only and are a usage error (exit 2) with a post-quantum algorithm.
- On a platform without ML-KEM, `generate` with a post-quantum algorithm exits `1`, names the requirement (Linux with OpenSSL 3.5+, Windows 11 24H2 or Windows Server 2025; not macOS on .NET 10) and writes nothing.
- `serilog-encrypt decrypt` reads the key type from each key file and accepts `-k` more than once. `--id` pairs with the keys in order, or one `--id` applies to every key, so a log holding an RSA session and an ML-KEM session decrypts in one run. Existing single `-k`/`--id` command lines are unchanged.
- The session table gains an `Algorithm` column and each `--json` session gains `keyAlgorithm` (`rsa`, `ml-kem-768`, `ml-kem-1024` or `ml-kem-768-p256`). The addition is backward compatible, so `schemaVersion` stays `1`.
- A v3 session on a platform without ML-KEM is reported with its key id, algorithm and the platform requirement, instead of only counting as a failed header. The file's other sessions still decrypt.

#### CLI: re-encrypt old logs under a new key ([#141](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/141))

- New `serilog-encrypt reencrypt <PATH> --key <old private key> --to <new public key>` rewrites a log session by session under the new key, for example RSA logs under a hybrid key. `--to-id` sets the new key id. The output goes beside the input as `*.reencrypted.*` (or `-o`); the input is never changed, an output naming the input is refused, and an existing output needs `--force`.
- `--to` takes a public key only. A private key file is refused with exit code `2`, naming its key type where the file shows it.
- A new session is sealed only when its source session verified `Sealed`. `Unsealed` and v1 sessions are written unsealed. A file with a `SealCountMismatch`, `SealInvalid` or undecryptable session is not written unless `--allow-damaged` is given, which writes such sessions unsealed. `--json` reports every session's source seal status and how it was written. Where a frame or seal did not decrypt, the report gives its byte position in the source file (`failedAtPosition`), as it does for a session header.
- New exit code `6`: a file held damaged sessions or undecryptable bytes and was not written.
- Re-encryption cannot protect copies of old logs that were already taken; the [post-quantum guide](docs/post-quantum.md) says so and covers the switch.

### Changed

- The package descriptions and tags name post-quantum keys, and the CLI's also name `reencrypt`. The `Serilog.Sinks.File.Encrypt` package page opens with the 7.0.0 breaking changes, and the security policy lists 7.x as supported and ends 5.x security updates on January 25, 2027.

### Fixed

- The reader finds the next session header however far past unreadable data it is. Before, it searched only the first 8 KiB, so one damaged session, or a session under a key you did not pass, could hide every session after it: `decrypt` reported fewer messages or none, sometimes with exit code `0`. Every release since 3.0.0 had this defect; decrypt such logs again with 7.0.0.
- `LocalKeyProvider` disposes the private keys it had already loaded when a later key fails to load.
- A session header cut off by the end of the file is no longer taken for a clean end of the file. With `ErrorHandlingMode.Skip` it counts in `FailedHeaders`: `serilog-encrypt decrypt` warns about it, and `reencrypt` refuses the file as damaged unless `--allow-damaged` is given. With `ErrorHandlingMode.ThrowException` the reader throws a `CryptographicException`, so `decrypt --strict` exits `1`. This includes a file that ends one to seven bytes into the header's 8-byte start marker after a sealed session, which `decrypt` reported as sealed and complete before.
- One to three stray bytes after a session's end-of-log seal at the end of the file, such as a line break added by another tool, make the seal invalid (`SealInvalid`), as four or more already did. Before, `decrypt` reported such a file as sealed and complete, and `--require-sealed` exited `0`; it now exits `5`.
- A session whose 8-byte start marker is damaged now counts in `FailedHeaders`. Before, the reader skipped the first session of a file, or a later one with only the marker's last four bytes damaged, without counting it: `decrypt` reported the file as decrypted, and `reencrypt` could write it without its last session and exit `0`. `reencrypt` now refuses such a file as damaged and gives the marker's position.
- CLI: `decrypt --strict` fails only the file it cannot read, exits `1`, and goes on to the other files, the summary and the `--json` report. Before, a damaged start marker, an invalid frame length or an unknown format version ended the run without a summary and with the usage-error code `2`, and a session whose key was not passed ended it without a summary and with code `1`.
- CLI: `decrypt` removes the empty output file of a file that fails before anything was decrypted, for example under `--strict` with a wrong key. Before, the empty file stayed, so a second run with the right key refused that file unless `--force` was given. In the `--json` report such a file no longer has an `output`. An output that already holds decrypted messages is kept.
- CLI: a `decrypt` glob such as `logs/*` now also skips names ending in `.decrypted`, the output of an input with no extension (`app` → `app.decrypted`). A second run over the same glob tried to decrypt that plaintext and exited `4` (nothing decrypted). A `reencrypt` glob skips these names too.

### Format versions

Which library versions write and read each on-disk format. The byte layout of each version is in
[docs/format.md](docs/format.md).

| Format | Written by | Read by 3.0.0 to 5.x | Read by 6.x | Read by 7.0.0 |
|---|---|---|---|---|
| v1 (RSA-OAEP, no seal) | 3.0.0 to 5.x | Yes | Yes | Yes |
| v2 (RSA-OAEP, sealed) | 6.0.0 onward, RSA keys | No | Yes | Yes |
| v3 (ML-KEM and hybrid, sealed) | 7.0.0, ML-KEM and hybrid keys | No | No | Yes |

- A 7.0.0 reader opens a file that mixes v1, v2 and v3 sessions in one pass.
- The 6.x line reads v1 and v2 and cannot read v3. Upgrade every reader to 7.0.0 before writers switch
  to a post-quantum key.
- Library versions before 3.0.0 wrote a different header that this table does not cover. The 3.0.0
  notes state that files from those versions are not compatible.

### ⚠️ Breaking Changes

#### `serilog-encrypt generate` writes a hybrid key by default

With no `--algorithm`, `generate` now writes a hybrid ML-KEM-768 + P-256 key pair instead of RSA-3072. Logs written with it use format v3, which 6.x cannot read, and it needs a platform with ML-KEM. Command lines that pass `--key-size` or `--format` keep generating RSA keys. Pass `--algorithm rsa` to keep RSA keys elsewhere, for example on macOS or in a fleet that still runs 6.x readers.

#### `DecryptionOptions.KeyProvider` is no longer required

`KeyProvider` is now nullable so ML-KEM-only readers can omit it. Supply at least one of `KeyProvider` or `KemKeyProvider`. An RSA session read without a `KeyProvider` does not decrypt: the default `ErrorHandlingMode.Skip` counts it in `FailedHeaders`, and `ErrorHandlingMode.ThrowException` throws `InvalidOperationException`. Code that dereferences `options.KeyProvider` needs a null check, and `new EncryptHooks(null)` is now ambiguous between the two constructors (cast the argument).

#### `--require-sealed` and `AllSessionsSealed` count a session that could not be decrypted

A session whose header cannot be decrypted (no matching key, a damaged header, or a platform without ML-KEM) is missing from the output, yet `decrypt --require-sealed` exited `0` and `AllSessionsSealed` was `true` as long as every other session was sealed. Such a session now counts as not verified.

- `serilog-encrypt decrypt --require-sealed` exits `5` for such a file, and `✓ All N session(s) sealed and complete` is no longer printed for it. Without `--require-sealed` the exit code is unchanged, and `--strict` still exits `1`.
- `DecryptionResult.AllSessionsSealed` is `false` when `FailedHeaders` is above zero. In the `--json` report the file's `allSessionsSealed` follows it, and the summary's is `false` when any file of the run has a failed header.
- Data at the start of a file that is not a session header counts as one failed header when the file holds a session further on: it can be a session whose start marker is damaged. A log that began as plain text before encryption was turned on cannot be told apart from that, so it exits `5` as well.
- A script that relied on exit `0` for a file holding sessions of another key needs that key as well (`-k` may repeat), or has to drop `--require-sealed`.

#### .NET 8.0 target removed

The `net8.0` target is dropped because .NET 8 reached end of support on November 10, 2026. The package targets `net10.0` only, following the LTS policy in the README.

- Applications on .NET 8 stay on the 6.x line: pin a `6.*` package version. Version 6.x keeps its `net8.0` and `net10.0` targets.
- Applications on .NET 10 need no change.

---

## [6.0.0] - 2026-07-25

### ⚠️ Breaking Changes

#### New v2 on-disk format ([#83](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/83))

The writer now emits **format version 2**, which closes the truncation/reordering/splicing
integrity gap documented in [#82](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/82):

- Every AES-GCM record binds 41 bytes of **associated data**: the SHA-256 hash of the session
  header (covering version, keyId, and the RSA-wrapped key), the frame's sequence number
  (big-endian, starting at 0), and a record-type byte. Dropped, reordered, duplicated, or
  cross-session-spliced frames now fail authentication.
- On clean close (`Dispose` / `Log.CloseAndFlush()`) the writer appends a 28-byte authenticated
  **end-of-log seal** (marker `FF 42 32 53` + encrypted final frame count). The seal uses a
  reserved nonce (initial session nonce counter − 1) so it verifies regardless of how many
  trailing frames survive, which lets the reader distinguish *truncation of a cleanly closed
  log* (`SealCountMismatch`) from generic corruption.
- The header layout is byte-identical to v1 except the version byte (`0x02`).

**Compatibility: v6.x reads v1-format files produced by v3.x–v5.x. v5.x and earlier cannot
read v6 (v2-format) files.**

#### `version` parameter removed

The ignored `version` parameter is gone from `EncryptHooks` and `EncryptionOptions`:

```csharp
// v5
new EncryptHooks(publicKey, keyId: "my-key", version: 1);
new EncryptionOptions(rsa, KeyId: "my-key", Version: 1);

// v6 — drop the argument
new EncryptHooks(publicKey, keyId: "my-key");
new EncryptionOptions(rsa, KeyId: "my-key");
```

#### Decryption result and context shape

- `DecryptionResult` is now `sealed` and gains `Sessions` (`IReadOnlyList<SessionResult>`),
  `UnsealedSessions`, and `AllSessionsSealed`. The existing flat counters are unchanged.
  `AllSessionsSealed` requires at least one session — an empty result (nothing decrypted)
  reports `false`, never a vacuous `true`; the `--json` report applies the same rule to its
  per-file and summary `allSessionsSealed` fields.
- `DecryptionContext` gains `Version`, `HeaderHash`, `SealNonce`, and `KeyId`; its constructor
  signature changed.
- Internal writer/reader interfaces (`IFrameWriter`, `ISessionWriter`, `ISessionReader`) changed
  signatures.

#### CLI exit-code contract ([#96](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/96))

The `serilog-encrypt` CLI now returns distinct exit codes so scripts can react without parsing
output: `0` success, `1` runtime failure, `2` usage error (parse/validation failures previously
surfaced as `-1`), `3` no input files matched (previously `0`), `4` nothing decrypted (previously
`0` — see below), `5` `--require-sealed` not met. When several apply across a multi-file run, the
highest-priority code wins (`1` > `2` > `4` > `5` > `3`).

#### CLI `decrypt`: rich report, `--json`, and `--require-sealed` exit code ([#100](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/100))

- Human output now includes a per-file **session table** (Session | Version | KeyId |
  Messages | Failed | Seal) and a run **summary table** (files, succeeded/failed/refused/
  nothing-decrypted, total messages, resync attempts).
- New **`--json`**: a machine-readable report on stdout (`schemaVersion: 1` with per-file
  outcomes, per-session seal detail, summary, and the process exit code); all human text is
  redirected to stderr so stdout stays parseable.
- **Breaking:** `--require-sealed` now has teeth without `--strict` — when any session is not
  cryptographically verified as sealed (v1 sessions count as unverified, matching the
  library's `RequireSealed` semantics), the run exits `5` after reporting normally.
  Exit-code precedence: `1` > `2` > `4` > `5` > `3`.

#### CLI `decrypt`: encrypted private keys supported; `--key` default is now `private_key.pem` ([#98](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/98))

- `decrypt` accepts passphrase-encrypted PKCS#8 PEM private keys. The passphrase is resolved
  from `--passphrase-file` → `--passphrase-env` → `SERILOG_ENCRYPT_PASSPHRASE` → interactive
  prompt, and is only requested when the key file is actually encrypted.
- **Breaking:** the `--key` default changed from `private_key.xml` to `private_key.pem`. When
  the default is used and only `private_key.xml` exists, the error message points at it.
- Library (additive, non-breaking): `LocalKeyProvider` gains passphrase constructor overloads,
  and `CryptographicUtils` gains `FromString(key, passphrase)` plus `IsEncryptedPem(key)`.
  The parameterless `FromString` now reports a clear "passphrase required" error for
  encrypted keys.

#### CLI `generate`: passphrase-encrypted keys by default, PEM + 3072-bit defaults ([#97](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/97))

- The private key is now written as a **passphrase-encrypted PKCS#8 PEM** by default
  (PBKDF2-SHA256, 600,000 iterations, AES-256-CBC). The passphrase is resolved from
  `--passphrase-file` → `--passphrase-env` → the `SERILOG_ENCRYPT_PASSPHRASE` environment
  variable → an interactive hidden prompt with confirmation. There is deliberately no
  `--passphrase` argv option (shell-history/process-list leakage). An unencrypted key now
  requires the explicit `--plaintext` flag.
- Default format is **Pem** (was Xml); Xml remains readable forever but is legacy on the
  write side and requires `--plaintext`. Default key size is **3072** bits (was 2048).
- The `-k` short option now belongs exclusively to `decrypt --key`; use `--key-size` on
  `generate` (was `-k|--key-size`).
- Library: `CryptographicUtils.GenerateRsaKeyPair` default `format` changed Xml → Pem, and a
  new passphrase overload `GenerateRsaKeyPair(int, KeyFormat, ReadOnlySpan<char>)` produces
  encrypted PKCS#8 private keys (PEM only).

#### CLI: overwriting output requires `--force`; output paths are containment-checked ([#85](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/85))

- `decrypt` no longer silently overwrites existing output files: without the new `-f|--force`
  flag, a file whose output already exists is refused (the rest of the batch still processes)
  and the run exits `2`.
- `generate` refuses to overwrite existing `private_key.*`/`public_key.*` without the new
  `--force` flag — silently clobbering a private key permanently loses access to all logs
  encrypted with it.
- Output paths computed from input file names are canonicalized and verified to stay inside
  the requested output directory (defense-in-depth for automation-driven invocations); an
  explicit absolute file path for a single-file `-o` remains allowed.

#### CLI: zero-output decryption is no longer silent success ([#84](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/84))

In the default (non-strict) mode, a file that decrypts to zero sessions and zero messages —
typically a wrong key, a wrong `--id`, or a file that is not an encrypted log — previously
produced an empty `.decrypted` output, a green success message, and exit code `0`. The CLI now
warns, removes the empty output file, and exits `4`. Library callers get the same signal via the
new `DecryptionResult.NothingDecrypted` property (additive, non-breaking).

### New Features

- **CLI `generate` restricts private key file permissions** ([#99](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/99)) —
  the private key file is now owner-only: mode 600 on Unix (applied at creation time, so
  there is no permissive window) and an owner-only DACL on Windows. The public key keeps
  default permissions. If restriction fails, a warning is shown and generation still
  succeeds.
- **CLI `--quiet` / `--verbose`** — both commands accept `-q|--quiet` (suppress informational
  output; warnings and errors still shown) and `-v|--verbose` (adds per-file
  session/message/resync diagnostic detail).
- **Per-session seal verification** — `DecryptionResult.Sessions` reports each session's
  `SealStatus`: `Sealed`, `Unsealed` (crash *or* truncation — indistinguishable by design),
  `SealCountMismatch` (tail truncation of a sealed log), `SealInvalid` (tampering), or
  `NotApplicable` (v1 session).
- **`DecryptionOptions.RequireSealed`** — with `ErrorHandlingMode.ThrowException`, any session
  that is not cryptographically verified as sealed (including v1 sessions) throws. A positively
  detected `SealCountMismatch` always throws in `ThrowException` mode, even without the flag.
- **CLI `--require-sealed`** — the `decrypt` command reports per-session seal status and, combined
  with `--strict`, fails on unsealed/legacy sessions.
- **CLI `--version`** — `serilog-encrypt --version` (or `-v` at the root) prints the tool version,
  sourced from the MinVer-stamped assembly informational version. Inside a command, `-v` remains
  `--verbose`.

### Fixed

- **CLI now rejects unknown options** instead of silently ignoring them. Spectre.Console.Cli
  does not reject unrecognized options by default, so an invocation like
  `generate -o keys -k 4096` dropped the unknown `-k` and ran with the default key size,
  exiting `0`. Strict parsing is now enabled, so any unknown option fails with an "Unknown
  option" diagnostic and exit code `2` (usage error).

### Notes

- Crash tolerance is preserved: an unsealed log still decrypts fully by default and is *reported*
  as unsealed rather than failing. Buffered mode retains its documented data-loss caveat.
- Fabrication of whole *sessions* by an attacker holding the public key remains out of scope
  (requires a producer-side secret); see the threat model in the package README.
- Write-path performance is unchanged in structure: the AAD adds ~41 hashed bytes per frame with
  zero additional allocations, plus one 28-byte seal per session at close.
- Mixed-version compatibility is demonstrated end-to-end in
  [`examples/Example.FileBasedApp`](examples/Example.FileBasedApp): v4.0.0 (v1 format) and
  v6.0.0 (v2 format) sessions written to the same file decrypt in one pass.

## [5.0.0] - 2026-06-29

### ⚠️ Breaking Changes

#### Package split — decryption types moved to `Serilog.Sinks.File.Decrypt`

The single `Serilog.Sinks.File.Encrypt` package has been split into three packages:

| Package | Purpose |
|---------|---------|
| `Serilog.Sinks.File.Encrypt` | File sink hook — encrypts log entries as they are written (unchanged API) |
| `Serilog.Sinks.File.Decrypt` | **New** — programmatic decryption library |
| `Serilog.Sinks.File.Encrypt.Core` | **New** — shared cryptographic primitives; transitive dependency, no direct reference needed |

All decryption types have moved from `Serilog.Sinks.File.Encrypt` to `Serilog.Sinks.File.Decrypt`:

| v4 namespace | v5 namespace |
|---|---|
| `Serilog.Sinks.File.Encrypt.LogReader` | `Serilog.Sinks.File.Decrypt.LogReader` |
| `Serilog.Sinks.File.Encrypt.LocalKeyProvider` | `Serilog.Sinks.File.Decrypt.LocalKeyProvider` |
| `Serilog.Sinks.File.Encrypt.Interfaces.IKeyProvider` | `Serilog.Sinks.File.Decrypt.Interfaces.IKeyProvider` |
| `Serilog.Sinks.File.Encrypt.Models.DecryptionOptions` | `Serilog.Sinks.File.Decrypt.Models.DecryptionOptions` |
| `Serilog.Sinks.File.Encrypt.Models.DecryptionResult` | `Serilog.Sinks.File.Decrypt.Models.DecryptionResult` |
| `Serilog.Sinks.File.Encrypt.Models.ErrorHandlingMode` | `Serilog.Sinks.File.Decrypt.Models.ErrorHandlingMode` |

#### `CryptographicUtils.DecryptLogFileAsync` replaced by `DecryptionUtils.DecryptLogFileAsync`

`CryptographicUtils` no longer contains decryption methods. Use `DecryptionUtils` from the `Serilog.Sinks.File.Decrypt` package instead. The method signatures are identical.

```csharp
// v4
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

await CryptographicUtils.DecryptLogFileAsync(input, output, options);

// v5
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;

await DecryptionUtils.DecryptLogFileAsync(input, output, options);
```

`CryptographicUtils.GenerateRsaKeyPair` and `KeyFormat` remain accessible from `Serilog.Sinks.File.Encrypt` via the transitive `Serilog.Sinks.File.Encrypt.Core` dependency.

#### `HeaderMetadata` made internal

`HeaderMetadataV1` (accidentally public in v4) has been renamed to `HeaderMetadata` and made `internal`. This type was never intended to be part of the public API.

> **v5.x can still decrypt v4.x and v3.x log files.** No file format changes; this is a code-only restructuring.

### New Features

#### `Serilog.Sinks.File.Decrypt` package

The new decryption package exposes a clean, focused API for reading encrypted log files. Install it independently when you only need decryption capabilities (e.g. a separate log-processing service):

```bash
dotnet add package Serilog.Sinks.File.Decrypt
```

```csharp
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;

var keyMap = new Dictionary<string, string>
{
    { "my-app-key-2026", File.ReadAllText("private_key.xml") },
};
using LocalKeyProvider keyProvider = new LocalKeyProvider(keyMap);

var options = new DecryptionOptions { KeyProvider = keyProvider };

DecryptionResult result = await DecryptionUtils.DecryptLogFileAsync(
    "logs/app.log",
    "logs/app-decrypted.log",
    options);
```

---

## [4.0.0] - 2026-04-05

### ⚠️ Breaking Changes

#### `DecryptionOptions.DecryptionKeys` replaced by `DecryptionOptions.KeyProvider`

`DecryptionOptions` no longer holds a `Dictionary<string, string>` of key ID → private key pairs.
Instead, you must supply an `IKeyProvider` implementation that performs the actual RSA decryption of
the AES-GCM session key. The built-in `LocalKeyProvider` provides the same dictionary-based
behaviour as before; implement `IKeyProvider` directly when integrating with an external key
management system such as Azure Key Vault or AWS KMS.

| v3                                                                                          | v4                                                              |
|---------------------------------------------------------------------------------------------|-----------------------------------------------------------------|
| `DecryptionOptions { DecryptionKeys = new Dictionary<string, string> { { "id", key } } }`  | `DecryptionOptions { KeyProvider = new LocalKeyProvider(map) }` |

```csharp
// v3
var options = new DecryptionOptions
{
    DecryptionKeys = new Dictionary<string, string>
    {
        { "logs-key-2025", oldPrivateKey },
        { "logs-key-2026", newPrivateKey },
    }
};

// v4
var keyMap = new Dictionary<string, string>
{
    { "logs-key-2025", oldPrivateKey },
    { "logs-key-2026", newPrivateKey },
};
using LocalKeyProvider keyProvider = new LocalKeyProvider(keyMap);
var options = new DecryptionOptions
{
    KeyProvider = keyProvider,
};
```

> **v4.x can still decrypt v3.x log files.** No need to archive or re-encrypt existing files before upgrading.

The `CryptographicUtils.MagicBytes` has been made public to allow custom decryption implementations to identify compatible log files.

---

## [3.0.0] - 2026-03-22

### ⚠️ Breaking Changes

> **Log files written by v2.x are not compatible with v3.0.0.**
> Do not append v3.0.0 output to existing v2.x log files. Roll or archive your log files before upgrading.

#### Encryption header format

The per-session binary header written at the start of each encryption session has been redesigned.
The v3 header embeds a fixed-length key ID field (32 bytes) and an explicit version byte, enabling
the decryption layer to select the correct key automatically. Files written by v2 do not contain
these fields and cannot be parsed by the v3 reader.

#### Decryption API

| v2                                                                                            | v3                                                                                      |
|-----------------------------------------------------------------------------------------------|-----------------------------------------------------------------------------------------|
| `EncryptionUtils.DecryptLogFileAsync(stream, output, string privateKey, StreamingOptions?)`   | `CryptographicUtils.DecryptLogFileAsync(stream, output, DecryptionOptions, ILogger?)`   |
| `EncryptionUtils.DecryptLogFileAsync(path, outputPath, string privateKey, StreamingOptions?)` | `CryptographicUtils.DecryptLogFileAsync(path, outputPath, DecryptionOptions, ILogger?)` |
| `StreamingOptions`                                                                            | `DecryptionOptions`                                                                     |

`StreamingOptions` has been replaced by `DecryptionOptions`. The new type carries a
`Dictionary<string, string> DecryptionKeys` (key ID → private key XML/PEM) instead of a single
private key string, enabling decryption of files encrypted under different keys in one pass.

#### `EncryptHooks` constructor

The constructor now accepts an optional `keyId` (string, max 32 bytes UTF-8) and `version` (int).

```csharp
// v2
new EncryptHooks(publicKey)

// v3
new EncryptHooks(publicKey)              // keyId defaults to "" — still valid
new EncryptHooks(publicKey, "key-2026") // recommended: supply a key ID
```

### New Features

#### Key rotation support

Assign a `keyId` when constructing `EncryptHooks`. The key ID is written into every session header.
When decrypting, supply all relevant private keys in `DecryptionOptions.DecryptionKeys`; the reader
picks the right one automatically.

```csharp
// Encryption – new key from 2026
new EncryptHooks(publicKey, "logs-key-2026")

// Decryption – supply both the old and new private keys
var options = new DecryptionOptions
{
    DecryptionKeys = new Dictionary<string, string>
    {
        { "logs-key-2025", oldPrivateKey },
        { "logs-key-2026", newPrivateKey },
    }
};
```

#### CLI `--id` option

The `decrypt` command now accepts `--id <KEY_ID>` to specify which registered key ID corresponds
to the supplied private key file.

```bash
serilog-encrypt decrypt app.log -k private_key_2026.xml --id logs-key-2026
```

#### Audit log (`--audit-log`)

The new `--audit-log <PATH>` option writes a rolling diagnostic log (max 10 MB, 7 retained files)
capturing details of every decryption error encountered. When omitted, a randomly-named file is
created in the system temp directory. Pass an `ILogger?` to `CryptographicUtils.DecryptLogFileAsync`
for the same capability in programmatic use.

---

## [2.0.0] - 2025-12-02

Initial public release with hybrid RSA+AES-GCM encryption.

---

## Migration Guide: v4 → v5

### Step 1 — Install the Decrypt package

If your application decrypts log files programmatically, add the new package:

```bash
dotnet add package Serilog.Sinks.File.Decrypt
```

Applications that only write encrypted logs (i.e. only use `EncryptHooks`) require no changes.

### Step 2 — Update using directives

```csharp
// Before (v4)
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

// After (v5)
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;
```

### Step 3 — Replace `CryptographicUtils.DecryptLogFileAsync`

```csharp
// Before (v4)
await CryptographicUtils.DecryptLogFileAsync(input, output, options);

// After (v5)
await DecryptionUtils.DecryptLogFileAsync(input, output, options);
```

### Step 4 — Update custom `IKeyProvider` implementations

Change the implemented interface from `Serilog.Sinks.File.Encrypt.Interfaces.IKeyProvider` to
`Serilog.Sinks.File.Decrypt.Interfaces.IKeyProvider`. The interface contract is identical.

---

## Migration Guide: v2 → v3

### Step 1 – Archive existing logs

Before upgrading, make sure current log files are closed and archived (or decrypted) with the
**v2 CLI tool**. The v3 reader cannot process v2 log files.

### Step 2 – Update `EncryptHooks`

No changes are required to start working, but assigning a `keyId` is strongly recommended so that
future key rotations are handled cleanly:

```csharp
// Before
hooks: new EncryptHooks(publicKey)

// After (recommended)
hooks: new EncryptHooks(publicKey, "my-app-key-2026")
```

### Step 3 – Update decryption code

Replace `StreamingOptions` with `DecryptionOptions` and pass a key dictionary instead of a plain
private key string:

```csharp
// Before (v2)
await CryptographicUtils.DecryptLogFileAsync(inputStream, outputStream, privateKey);

// After (v3)
var options = new DecryptionOptions
{
    DecryptionKeys = new Dictionary<string, string> { { "my-app-key-2026", privateKey } },
    ErrorHandlingMode = ErrorHandlingMode.Skip
};
await CryptographicUtils.DecryptLogFileAsync(inputStream, outputStream, options);
```

### Step 4 – Update the CLI decrypt command

```bash
# Before (v2)
serilog-encrypt decrypt app.log -k private_key.xml

# After (v3) — pass the key ID that matches what was used during encryption.
# Note: directories are not accepted; use a glob pattern for batch decryption.
serilog-encrypt decrypt app.log -k private_key.xml --id my-app-key-2026

# Batch decryption with a glob pattern
serilog-encrypt decrypt "logs/*.log" -k private_key.xml --id my-app-key-2026

# Key ID defaults to "" when omitted, so the --id flag is optional
# if you did not assign a key ID (i.e. used the default).
serilog-encrypt decrypt app.log -k private_key.xml
```