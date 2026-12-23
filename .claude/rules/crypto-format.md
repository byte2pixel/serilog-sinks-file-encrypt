---
paths:
  - "src/Serilog.Sinks.File.Encrypt.Core/**"
  - "src/Serilog.Sinks.File.Encrypt/**"
  - "src/Serilog.Sinks.File.Decrypt/**"
---

# Encrypted log format rules

`src/Serilog.Sinks.File.Encrypt.Core/EncryptionConstants.cs` is the single source of truth
for all wire-format constants. Read it before reasoning about the format; do not restate its
values from memory.

## Format versions

- **v1** — AES-GCM frames with no associated data and no seal. Read-only since v6.0.0; the
  writer never emits it again. The reader must decrypt v1 files byte-for-byte forever.
- **v2** (RSA keys) — every AES-GCM record binds 41 bytes of associated data:
  `SHA-256(full session header)` (32) + frame sequence (8, big-endian, starts at 0) +
  frame type (1). A clean close writes an authenticated end-of-log **seal record**
  (marker `0xFF 0x42 0x32 0x53`, encrypted payload = final frame count as big-endian ulong).
- **v3** (ML-KEM and hybrid keys) — frames, seal and associated data exactly as v2; only the header differs.
  Layout after magic(8) and version `0x03`: suite id (u16 BE) | key id length (u8) + UTF-8 key id
  (up to 255 bytes) | extensions length (u16) + TLVs (type u16 BE, length u16 BE; type high bit
  `0x8000` = critical) | encapsulation length (u16, must equal the suite's fixed length) |
  encapsulation | key check (16). Suites: `0x0101` ML-KEM-768, `0x0102` ML-KEM-1024, `0x0201`
  hybrid ML-KEM-768 + P-256; `0x0001` RSA-OAEP is reserved and never emitted. `prefixHash = SHA-256(header through the encapsulation)`;
  `HKDF-SHA256(KEM secret, empty salt, "serilog-sinks-file-encrypt/v3" + prefixHash, 60 bytes)` yields
  the AES-256 key (32), the 12-byte starting nonce and the key check (16). The AAD hash is the
  SHA-256 of the full header. RSA keys keep writing v2 byte-identically; the writer picks the
  version from the key's algorithm, so `CurrentFormatVersion` stays the RSA version.
- **Suite `0x0201`** is the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256
  (draft-ietf-lamps-pq-composite-kem): encapsulation = ML-KEM-768 ciphertext (1088) | ephemeral
  P-256 point, uncompressed `0x04 | X | Y` (65); KEM secret =
  `SHA3-256(ML-KEM secret | ECDH x-coordinate | ephemeral point | recipient point | "MLKEM768-P256")`.
  `CompositeKem` (Core `KeyProtection/`) holds the combiner; the draft's combiner example and test
  vector pin it. Key files hold two PEM blocks, the ML-KEM-768 key first and the P-256 key second;
  any other layout is rejected.

## Invariants that are easy to break

- **The seal nonce is reserved**: initial session nonce counter − 1, NOT the writer's rolling
  nonce. The reader's nonce only advances per successfully decrypted frame, so a
  tail-truncated file would otherwise desync and report generic tamper instead of the precise
  `SealCountMismatch` (declared N vs decrypted K) diagnostic.
- **The seal's frame count lives in the encrypted payload, not the AAD** — a count divergence
  must decrypt and be reportable, not surface as an opaque `CryptographicException`.
- **Frame sequence starts at 0** and is independent of the nonce counter (which starts random).
- **The header hash binds version + keyId + RSA payload**; the v2 header layout is
  byte-identical to v1 except the version byte. No separate session-id field exists.
- **Session poisoning**: any frame auth failure abandons the whole session; the reader resyncs
  only at the next session header.
- Seal semantics: `SealCountMismatch` always throws in `ThrowException` mode (positively
  detected truncation); `Unsealed` throws only with `DecryptionOptions.RequireSealed`
  (crash-tolerance trade-off). v1 sessions report `NotApplicable` and count as non-sealed
  under `RequireSealed`.

- **v3 invariants**: the reader checks the encapsulation length against the suite before
  allocating; the key check is compared with `CryptographicOperations.FixedTimeEquals` because
  ML-KEM decapsulation never fails on a wrong key (implicit rejection), so the check is the only
  header-time wrong-key signal; unknown critical extensions are rejected, unknown non-critical
  ones skipped, and writers emit none. Pin key bytes with tests, not just round trips.

## Rules for changing the format

- Any change to bytes on disk requires a **new format version** (v4 next): add a new constant,
  point the writer at it, keep readers for every old version, and add frozen fixtures
  for the outgoing version before the old writer disappears. Never mutate the meaning of an
  existing version.
- Threat-model limits are documented (v1: issue #82 / PR #92; v2: issue #83 / PR #93). An
  attacker holding only the public key can still fabricate whole sessions — do not claim
  origin authentication anywhere in docs or XML comments.

## Project conventions

- **Core stays dependency-free** (pure BCL crypto). If a change to Core needs a package,
  the change belongs elsewhere.
- Encrypt and Decrypt both depend only on Core; never reference one from the other.
- Writers (`src/Serilog.Sinks.File.Encrypt/Writers/`) and readers
  (`src/Serilog.Sinks.File.Decrypt/Readers/`) mirror each other (session/frame). The header
  layer lives in Core `KeyProtection/`: `IKeyProtectionWriter` and `IKeyProtectionReader`, with
  `RsaOaepKeyWriter` and `RsaOaepKeyReader` as the v1/v2 suite and `MLKemKeyWriter` and `MLKemKeyReader` as the v3 suite. Per-version rules (associated
  data, seal, key-protection suite) live in `FormatProfile` (Core `Models/`), looked up from the
  version byte. A change on one side almost always needs a symmetric change and tests on the other.
