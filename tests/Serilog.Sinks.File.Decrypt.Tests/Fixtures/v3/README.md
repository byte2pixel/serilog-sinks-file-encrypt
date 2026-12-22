# v3-format fixture files

These files pin the **v3 on-disk format** (ML-KEM session-key protection) as produced by the first
writer that emitted it, added by the commit that introduces this folder. They are the backward-compatibility gate
for v3: every later reader, and every later writer that still emits v3, must keep decrypting them
byte-for-byte forever.

Do **not** regenerate these files with a newer writer. If the v3 writer ever changes its bytes, the
change is a format break, not a fixture update. If the fixtures ever need to be regenerated, check
out the commit that added this folder (`git log --diff-filter=A -- tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v3`) and use `LogWriter` from there.

| File | Contents |
|---|---|
| `single-session.log` | One sealed ML-KEM-768 session, 5 messages, empty keyId |
| `multi-session.log` | Three independent sealed ML-KEM-768 sessions appended to one file (3 + 4 + 2 messages), empty keyId |
| `with-keyid.log` | One sealed ML-KEM-1024 session, 3 messages, keyId `fixture-key` |
| `unsealed-crash.log` | One ML-KEM-768 session of 3 messages with no end-of-log seal, as left by a writer that crashed after flushing; empty keyId |
| `*.expected.txt` | Exact expected plaintext output of decrypting the matching `.log` |
| `fixture-mlkem768-*.pem` / `fixture-mlkem1024-*.pem` | Dedicated throwaway key pairs (SubjectPublicKeyInfo public keys, seed-form PKCS#8 private keys) used only for these fixtures. **Not secrets** — never use them for anything else. |

The tests in `V3FixtureTests.cs` decrypt each fixture in `ErrorHandlingMode.ThrowException`, compare
the plaintext byte-for-byte with its `.expected.txt`, assert the sealed or unsealed status of every
session, and check the header fields (version, suite, key id, lengths) against the specification.
