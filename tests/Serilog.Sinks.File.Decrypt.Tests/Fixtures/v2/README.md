# v2-format fixture files

These files pin the **v2 on-disk format** as produced by the v6.0.0 writer (`LogWriter`,
written at commit `bb93103`, the main line this fixture set was generated from). v2 is the
format the writer emits today. These fixtures are the backward-compatibility gate for it: every
later reader, and every later writer that still emits v2, must keep decrypting them
byte-for-byte forever.

Do **not** regenerate these files with a newer writer. If the v2 writer ever changes its
bytes, the change is a format break, not a fixture update. If the fixtures ever need to be
regenerated, check out the commit above and use `LogWriter` from there.

| File | Contents |
|---|---|
| `single-session.log` | One sealed session, 5 messages, empty keyId |
| `multi-session.log` | Three independent sealed sessions appended to one file (3 + 4 + 2 messages), empty keyId |
| `with-keyid.log` | One sealed session, 3 messages, keyId `fixture-key` |
| `unsealed-crash.log` | One session of 3 messages with no end-of-log seal, as left by a writer that crashed after flushing; empty keyId |
| `*.expected.txt` | Exact expected plaintext output of decrypting the matching `.log` |
| `fixture-private-key.pem` / `fixture-public-key.pem` | Dedicated throwaway 2048-bit RSA key pair used only for these fixtures. **Not a secret** — never use it for anything else. |

The tests in `V2FixtureTests.cs` decrypt each fixture in
`ErrorHandlingMode.ThrowException`, compare the plaintext byte-for-byte with its
`.expected.txt`, and assert the sealed or unsealed status of every session.

All fixtures were verified to decrypt with the v2 reader in
`ErrorHandlingMode.ThrowException` before being committed.
