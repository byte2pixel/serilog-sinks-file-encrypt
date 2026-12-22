# v3 hybrid-suite fixture files

These files pin the **v3 on-disk format with the hybrid ML-KEM-768 + P-256 suite** (suite `0x0201`,
the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256) as produced by the first writer that emitted it,
added by the commit that introduces this folder. They are the backward-compatibility gate for that
suite: every later reader, and every later writer that still emits it, must keep decrypting them
byte-for-byte forever. The pure ML-KEM suites keep their own gate in `Fixtures/v3`.

Do **not** regenerate these files with a newer writer. If the hybrid writer ever changes its bytes,
the change is a format break, not a fixture update. If the fixtures ever need to be regenerated,
check out the commit that added this folder (`git log --diff-filter=A -- tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/v3-hybrid`) and use `LogWriter` from there.

| File | Contents |
|---|---|
| `single-session.log` | One sealed hybrid session, 4 messages, empty keyId (a 1185-byte header) |
| `multi-session-with-keyid.log` | Three independent sealed hybrid sessions appended to one file (2 + 3 + 1 messages), keyId `fixture-hybrid-key` |
| `*.expected.txt` | Exact expected plaintext output of decrypting the matching `.log` |
| `fixture-hybrid-public-key.pem` / `fixture-hybrid-private-key.pem` | A dedicated throwaway hybrid key pair used only for these fixtures: two PEM blocks per file, the ML-KEM-768 key (SubjectPublicKeyInfo, or seed-form PKCS#8) first and the P-256 key second. **Not secrets** — never use them for anything else. |

The tests in `V3HybridFixtureTests.cs` decrypt each fixture in `ErrorHandlingMode.ThrowException`,
compare the plaintext byte-for-byte with its `.expected.txt`, assert that every session is sealed
and reports the hybrid algorithm, and check the header fields (version, suite, key id, lengths)
against the specification.
