# On-disk format specification

This document is the normative byte-level description of the encrypted log format in its three
versions: **v1**, **v2** and **v3**. It is written from the reader and writer source in this
repository. Where this document and the code disagree, the code is the reference and this
document needs a fix.

The format version is the single byte that follows the magic bytes at the start of every
session. The current writer emits v2 for RSA keys and v3 for ML-KEM and hybrid keys. Readers
for v1 and v2 are kept forever and are never changed.

Version numbers of this document refer to on-disk format versions. They are not the NuGet
package versions. The package versions that wrote each format are listed in
[CHANGELOG.md](../CHANGELOG.md).

## 1. Conventions

- All multi-byte integers are **big-endian** unless a field says otherwise.
- All lengths are in bytes.
- The words **MUST**, **MUST NOT** and **MAY** have their usual meanings.
- Byte strings are written in hexadecimal where a literal value matters.
- A session is a **header**, followed by zero or more **frames**, optionally followed by one
  **seal** record. A file is one or more sessions written back to back. Sessions are
  self-contained, so v1, v2 and v3 sessions can share one file.

## 2. Constants

These values are the source of truth in `src/Serilog.Sinks.File.Encrypt.Core/EncryptionConstants.cs`
and `CryptographicUtils.cs`.

| Name | Value | Meaning |
|---|---|---|
| Magic bytes | `FF 42 32 50 FF DA 7E 00` (8 bytes) | Starts every session header |
| Magic detection value | `-12438960` | The first four magic bytes read as a big-endian int32 |
| Format version 1 | `0x01` | Legacy format, read only |
| Format version 2 | `0x02` | RSA keys, the current writer for RSA |
| Format version 3 | `0x03` | ML-KEM and hybrid keys |
| AES-256 key length | 32 | Session key |
| GCM nonce length | 12 | Per session |
| GCM tag length | 16 | Per record |
| Header hash length | 32 | SHA-256 of the full header (v2 and v3) |
| Associated data length | 41 | Header hash (32) + frame sequence (8) + frame type (1) (v2 and v3) |
| Seal marker | `FF 42 32 53` (4 bytes) | Introduces the seal record (v2 and v3) |
| Seal marker value | `-12438957` | The seal marker read as a big-endian int32 |
| Seal record length | 28 | Marker (4) + ciphertext (8) + tag (16) |

The magic detection value is negative. A frame length prefix is never negative, so a reader
that sees the magic detection value in a length position knows a new session header starts
there. The seal marker value is negative for the same reason and cannot be mistaken for a
length.

## 3. Frame record

Every frame has the same outer shape in every version:

```
length       4   int32, big-endian: ciphertext length + 16
ciphertext   n   AES-256-GCM ciphertext of one log message, n = length - 16
tag         16   AES-GCM authentication tag
```

- `length` MUST be at least 16 and MUST not exceed the bytes left in the file. A reader rejects
  a smaller or larger value before it allocates.
- The writer writes one frame per `Write` call on the log stream. A zero-length write writes no
  frame.
- Each frame is encrypted with the session's AES-256 key and the session nonce. The nonce is
  12 bytes. Its first four bytes are random and fixed for the session. Its last eight bytes are a
  little-endian signed 64-bit counter. The counter starts at a random value and increases by one
  for each frame. Writers and readers both advance it by one per successful frame.

### 3.1 Frame sequence

In v2 and v3, every data frame's associated data includes a **frame sequence** number. The first
data frame has sequence `0`, and each following data frame adds one. The frame sequence counts
data frames only. It is independent of the nonce counter.

## 4. Seal record (v2 and v3)

A clean close of a session writes one seal record after the last data frame. The seal lets a
reader check that the session was not truncated.

```
marker       4   FF 42 32 53
ciphertext   8   AES-256-GCM ciphertext of the frame count, big-endian uint64
tag         16   AES-GCM tag
```

- The seal is encrypted with the session key and a **reserved nonce**. The reserved nonce is the
  session's initial nonce with its counter reduced by one. Data frames count upward from the
  initial nonce, so the reserved nonce is never used for a data frame.
- The seal's associated data is the header hash (32), eight zero bytes for the sequence field,
  and the frame type `0x01`.
- The plaintext is the number of data frames written, as a big-endian uint64. The count lives in
  the encrypted payload, not in the associated data, so a count that disagrees with the frames a
  reader decrypted can be reported as a specific truncation (`SealCountMismatch`) rather than as
  an opaque authentication failure.
- A seal that is cut short, or a marker followed by a new session header, is a partially written
  seal. The session is then reported as unsealed.

A reader that sees the seal marker where a length would be, in a version without a seal (v1),
treats it as a corrupt length.

## 5. Associated data (v2 and v3)

Every data frame's AES-GCM associated data is 41 bytes:

```
header hash      32   SHA-256 over the session's full header bytes, magic bytes included
frame sequence    8   big-endian uint64, starts at 0
frame type        1   0x00 for a data frame
```

The seal's associated data uses the same header hash, a zero frame-sequence field and frame type
`0x01`.

Because the header hash covers every header byte, a change to any header field, including the
key id, the version byte, an extension or the encapsulation, breaks authentication of every
frame and of the seal. The header itself is therefore authenticated without a separate MAC.

## 6. Version 1

v1 is the format written by library versions 3.0.0 through 5.x. Readers from 3.0.0 onward read it,
and the writer has not emitted it since 6.0.0.

### 6.1 Header

```
magic        8   FF 42 32 50 FF DA 7E 00
version      1   0x01
key id      32   UTF-8, zero-padded to 32 bytes
wrapped key  n   RSA-OAEP ciphertext of the 44-byte payload, n = RSA modulus size in bytes
```

- The key id is trimmed of trailing zero bytes when read. A key id longer than 32 bytes UTF-8 is
  rejected at write time.
- The payload under RSA-OAEP with SHA-256 is the 32-byte AES key followed by the 12-byte nonce.
- The wrapped key length is not stored. The reader takes it from the RSA key's size, which the
  reader looks up from the key id.

### 6.2 Frames

Frames follow section 3 exactly. v1 frames use AES-256-GCM with **no associated data**. A v1
session has **no seal record**. Its frames are the whole of the session.

## 7. Version 2

v2 is the format written for RSA keys from 6.0.0 onward. Its session header is byte-identical to
v1's except for the version byte, which is `0x02`. Unlike v1, its frames carry associated data
(section 5), and a clean close adds a seal record (section 4).

### 7.1 Header

```
magic        8   FF 42 32 50 FF DA 7E 00
version      1   0x02
key id      32   UTF-8, zero-padded to 32 bytes
wrapped key  n   RSA-OAEP ciphertext of the 44-byte payload (as v1)
```

### 7.2 Header hash

`header hash = SHA-256(magic || version || key id || wrapped key)`. The hash covers the header
exactly as it appears on disk. It is the first 32 bytes of every frame's associated data (section 5).

### 7.3 Frames and seal

Frames follow section 3, with the associated data of section 5. A clean close writes the seal of
section 4. A session that ends without a seal is reported as unsealed, which is valid for crash
tolerance.

## 8. Version 3

v3 is the format for ML-KEM and hybrid keys. Frames and the seal are exactly as in v2, with the
same associated data. Only the header differs. The header contains a KEM encapsulation in place
of the RSA-wrapped key, and a key check.

### 8.1 Header layout

Every field after the magic bytes is part of the header body. All integers are big-endian.

| Field | Size | Content |
|---|---|---|
| magic | 8 | `FF 42 32 50 FF DA 7E 00` |
| version | 1 | `0x03` |
| suite id | 2 | Key-protection suite, section 8.3 |
| key id length | 1 | Length of the key id, 0 to 255 |
| key id | 0 to 255 | UTF-8 key id, not padded |
| extensions length | 2 | Total bytes of the extension list, may be 0 |
| extensions | variable | Type-length-value entries, section 8.5 |
| encapsulation length | 2 | Must equal the suite's fixed encapsulation length |
| encapsulation | fixed by suite | The KEM ciphertext, section 8.3 |
| key check | 16 | Proof that the reader derived the writer's key, section 8.4 |

The writer currently emits an extensions length of `0`. The reader accepts the extension list
as defined in section 8.5.

The key id is not padded, unlike v1 and v2. A v3 header therefore has no fixed 32-byte key id
field.

### 8.2 Header hash and prefix hash

Two hashes are computed over the header:

- **Prefix hash** `= SHA-256(magic || version || suite id || key id length || key id || extensions length || extensions || encapsulation length || encapsulation)`. It is every byte before the key check.
- **Header hash** `= SHA-256(the whole header, key check included)`. It is the first 32 bytes of each frame's associated data.

The prefix hash feeds the key schedule (section 8.4). The key check is therefore derived from
every byte before it, so a change to any earlier field fails at the header.

### 8.3 Suite registry

| Suite id | Name | Encapsulation length | Public key |
|---|---|---|---|
| `0x0001` | RSA-OAEP | reserved | never written in v3 |
| `0x0101` | ML-KEM-768 | 1088 | FIPS 203 ML-KEM-768 |
| `0x0102` | ML-KEM-1024 | 1568 | FIPS 203 ML-KEM-1024 |
| `0x0201` | MLKEM768-ECDH-P256-SHA3-256 (hybrid) | 1153 | ML-KEM-768 and P-256 |

- The encapsulation length of an ML-KEM suite is the FIPS 203 ciphertext size for that parameter set.
- Suite `0x0001` is reserved for RSA-OAEP. RSA keys keep writing v2, so a v3 header never carries
  it. A reader rejects it as an unsupported suite rather than as an unknown one.
- Any other suite id is rejected as unsupported.
- The reader checks the encapsulation length against the suite's fixed length before it allocates
  the buffer. A mismatch is rejected.

**Hybrid suite `0x0201`** is the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256
(draft-ietf-lamps-pq-composite-kem). Its encapsulation is:

```
ML-KEM-768 ciphertext   1088   from the ML-KEM half
ephemeral P-256 point     65   uncompressed: 0x04 || X (32) || Y (32)
```

The KEM shared secret is:

```
ss = SHA3-256( mlkemSS || ECDH x-coordinate || ephemeral point || recipient point || "MLKEM768-P256" )
```

- `mlkemSS` is the 32-byte ML-KEM shared secret.
- The ECDH x-coordinate is the 32-byte x-coordinate of the shared point.
- The ephemeral point is the sender's uncompressed ephemeral public point (65 bytes).
- The recipient point is the recipient's uncompressed public point (65 bytes).
- The label is the ASCII string `MLKEM768-P256` (13 bytes), with no terminator.

The composite draft's combiner example and the vectors in `tests/Serilog.Sinks.File.Encrypt.Tests/Vectors/`
pin this construction. Key files for this suite hold two PEM blocks, the ML-KEM-768 key first and
the P-256 key second. Other key layouts are rejected.

### 8.4 Key schedule and key check

The KEM shared secret is expanded with HKDF-SHA256:

```
info    = ASCII("serilog-sinks-file-encrypt/v3") || prefix hash          (29 + 32 bytes)
salt    = empty
derived = HKDF-SHA256(ikm = shared secret, salt, info, length = 60)
```

The 60 derived bytes are split in order:

| Bytes | Length | Use |
|---|---|---|
| 0 to 31 | 32 | AES-256-GCM session key |
| 32 to 43 | 12 | Starting session nonce |
| 44 to 59 | 16 | Expected key check |

The writer stores the last 16 derived bytes as the key check in the header. The reader derives the
same 60 bytes and compares its expected key check with the stored one using a **constant-time**
comparison (`CryptographicOperations.FixedTimeEquals`). A mismatch fails the session at the header.

ML-KEM decapsulation never fails on a wrong key. It returns a value derived from the secret
instead of raising an error (implicit rejection). The key check is therefore the only signal that
the reader has the right private key. It is what makes a wrong key fail at the header, before any
frame is decrypted.
### 8.5 Extensions

The extensions field is a list of entries. Each entry is:

```
type     2   big-endian; high bit 0x8000 = critical
length   2   big-endian; length of the value
value    n
```

- A reader parses the list in order. A truncated entry is rejected.
- An entry whose type has the critical bit set and is unknown to the reader **MUST** be rejected.
  The reader does not know what it would be ignoring.
- An entry whose type has no critical bit and is unknown is **skipped**.
- The current writer emits no extensions. No extension type is defined in this version of the
  format. A new extension type needs a new format version if a reader could not safely ignore it.

### 8.6 Frames and seal

Frames follow section 3, and the seal section 4. The associated data is section 5, with the header
hash taken over the complete v3 header, key check included.

## 9. Reader rules

A reader follows these rules, in order, for each session.

1. Find the magic bytes. A length prefix equal to the magic detection value starts a new session
   at that point.
2. Read the version byte. An unknown version is rejected with an unsupported-version error. A
   version with no profile is never guessed.
3. Parse the header for that version. v1 and v2 read a 32-byte key id and an RSA-wrapped payload.
   v3 reads the layout of section 8.1.
4. Unwrap the key material. For v3, check the key check in constant time before using the key.
5. For v2 and v3, compute the header hash over the header bytes as read.
6. Read frames. For each frame, validate the length prefix before allocating, then decrypt with
   the frame's associated data for v2 and v3, or with none for v1.
7. A seal marker where a frame length belongs ends the data frames. The reader verifies the seal
   and reports `Sealed`, `SealCountMismatch`, `SealInvalid` or `Unsealed`.

A frame authentication failure abandons the whole session. The reader then resynchronizes at the
next session header, found by the magic bytes. A reader never continues a session past a failed
frame, because each frame's nonce and sequence depend on every frame before it.

## 10. Security properties and limits

What the format provides:

- **Confidentiality** of each message against anyone without the private key.
- **Integrity** of every frame and of the header, by AES-GCM with the header hash in the associated
  data.
- **Truncation detection** for sessions that closed cleanly, by the seal.
- **Quantum resistance of the frames.** The frames use AES-256-GCM, which keeps roughly 128-bit
  strength against Grover's algorithm. Only the session header is protected by public-key
  cryptography, and v3 protects it with ML-KEM.

What the format does **not** provide:

- **Origin authentication.** Anyone with the public key can write a session that the reader will
  accept. The format carries no signature from the writer. Do not treat a decrypted log as proof of
  who wrote it.
- **Protection against a copy of the private key.** Every session wrapped to that key is exposed.
- **Protection of the key id or of the number of sessions.** Key ids are plaintext in every version.

For the threat model and algorithm table, see [SECURITY.md](../SECURITY.md).

## 11. Test vectors and fixtures

The frozen fixtures pin the bytes of each version as written by the release that introduced it.
They are never regenerated.

| Version | Fixtures | Test |
|---|---|---|
| v1 | `tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v1/` | v1 fixture tests |
| v2 | `tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v2/` | `V2FixtureTests.cs` |
| v3 (ML-KEM) | `tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v3/` | `V3FixtureTests.cs` |
| v3 (hybrid) | `tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v3-hybrid/` | `V3HybridFixtureTests.cs` |
| Hybrid KEM | `tests/Serilog.Sinks.File.Encrypt.Tests/Vectors/` | `CompositeKemTests.cs` |

Each fixture folder has a README that names the writer commit it came from.

## 12. Compatibility

| Format | Written by | Read by |
|---|---|---|
| v1 | Library versions 3.0.0 through 5.x | Library versions 3.0.0 and later, including 7.0.0 |
| v2 | Library version 6.0.0 onward, for RSA keys | 6.0.0 and later, including 7.0.0 |
| v3 | The 7.0.0 release, for ML-KEM and hybrid keys | 7.0.0 and later |

A library version older than 3.0.0 wrote a different header that this specification does not
describe. The changelog states that files from those versions are not compatible with 3.0.0. The
full matrix is in [CHANGELOG.md](../CHANGELOG.md).

Choosing a key type, platform requirements and rotation guidance are in
[docs/post-quantum.md](post-quantum.md).
