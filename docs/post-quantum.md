# Post-quantum protection for encrypted logs

This guide explains why the package offers post-quantum key protection, which algorithm to
choose, which platforms can run it, how to generate keys and rotate to them, and what the
limits are. The byte-level layout is in [format.md](format.md). The threat model is in
[SECURITY.md](../SECURITY.md).

## Why

Encrypted logs are long-lived data at rest. Anyone who copies a log file today can keep it until
a quantum computer is able to break the public-key protection on its session keys. This is the
"harvest now, decrypt later" risk.

- Shor's algorithm breaks RSA on a sufficiently large quantum computer, and larger RSA keys do
  not change that.
- The frames are not at risk in the same way. They are AES-256-GCM, and Grover's algorithm leaves
  roughly 128-bit strength, which is still considered sound. Only the session header, which wraps
  each session's AES key, uses public-key cryptography.
- NIST's transition guidance, NIST IR 8547, sets the timeline. As reported at its October 2026
  publication, quantum-vulnerable public-key algorithms are deprecated after 2030 and disallowed
  after 2035, at any key size. Read the NIST publication for the exact wording before you plan
  against these dates.

The package therefore adds an ML-KEM header format (v3) next to the existing RSA format (v2). RSA
keeps working. Post-quantum protection is opt-in per key.

## Choosing an algorithm

| Key algorithm (CLI name) | Suite | What it protects with | Encapsulation | Key files |
|---|---|---|---|---|
| Hybrid ML-KEM-768 + P-256 (`ml-kem-768-p256`) | `0x0201` | ML-KEM-768 and P-256 ECDH, combined | 1153 bytes | Two PEM blocks per file |
| ML-KEM-768 (`ml-kem-768`) | `0x0101` | ML-KEM-768 | 1088 bytes | One PEM block |
| ML-KEM-1024 (`ml-kem-1024`) | `0x0102` | ML-KEM-1024 | 1568 bytes | One PEM block |
| RSA-3072 (`rsa`) | v2 | RSA-OAEP-SHA256 | 384 bytes | PEM |

**Recommendation: hybrid ML-KEM-768 + P-256.** It is the default of `serilog-encrypt generate`.
The library has no default algorithm: `CryptographicUtils.GenerateKeyPair` needs one named. The session
stays confidential while either ML-KEM or P-256 holds, so a flaw in the newer algorithm alone
does not expose old sessions. The cost is a second key pair and a second private key at read time.

Choose **pure ML-KEM-768** when a policy asks for ML-KEM alone. Choose **ML-KEM-1024** when a policy
asks for the higher parameter set. Keep **RSA** only where readers must still run a version older
than 7.0.0, or where the platform cannot run ML-KEM.

The encapsulation sizes are for the header only. Frames cost the same in every format.

## Platform matrix

ML-KEM comes from the operating system's cryptography library, so the platform decides whether
the package can use it.

| Platform | .NET 10 | ML-KEM | Notes |
|---|---|---|---|
| Windows 11 24H2 or later | Yes | Yes | Needs a CNG build with post-quantum support |
| Windows Server 2025 | Yes | Yes | Same CNG requirement |
| Linux with OpenSSL 3.5 or later (for example Ubuntu 26.04) | Yes | Yes | Stock Ubuntu 24.04 ships OpenSSL 3.0, which does not work |
| macOS | Yes | No | ML-KEM is not supported on .NET 10 on macOS |
| Any other platform | Varies | No | RSA only |

Check the platform at run time before you choose a key type:

```csharp
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

bool canUseMlKem = CryptographicUtils.IsAlgorithmSupported(KeyAlgorithm.MLKem768);
```

`IsAlgorithmSupported` returns `false` where the platform cannot run ML-KEM. Generating an ML-KEM
key on such a platform throws `PlatformNotSupportedException`. The CLI reports a v3 session it cannot
open with its key id and algorithm, and still decrypts the other sessions in the file.

**The reader needs the same platform as the writer.** A machine that must decrypt ML-KEM logs needs
ML-KEM support as well.

## Key generation

### With the CLI

```bash
serilog-encrypt generate --output ./keys
```

This writes `public_key.pem` and `private_key.pem` into `./keys`. With no `--algorithm`, the key is
the hybrid suite, unless `--key-size` or `--format` is given: either of those selects RSA, so command
lines written for 6.x keep generating RSA keys. The private key is passphrase-encrypted, and the
passphrase comes from a prompt, `--passphrase-env NAME` or `--passphrase-file PATH`. Key files are
written owner-only.

To name the algorithm, pass `--algorithm`:

```bash
serilog-encrypt generate --output ./keys --algorithm ml-kem-1024
```

Accepted values are `ml-kem-768-p256`, `ml-kem-768`, `ml-kem-1024` and `rsa`. Post-quantum keys are
always PEM: with a post-quantum algorithm, `--key-size` and `--format Xml` are a usage error (exit 2),
and `--format Pem` is accepted.

Use `--plaintext` only for a throwaway key. Do not use it for a key that protects real logs.

### With the library

```csharp
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

var (publicKey, privateKey) = CryptographicUtils.GenerateKeyPair(
    KeyAlgorithm.MLKem768WithECDiffieHellmanP256,
    passphrase.AsSpan()
);
```

The algorithm has no default in the library, so every caller names one. The passphrase is optional.
Distribute only `publicKey` to the processes that write logs. Keep `privateKey` with the process
or people that read them.

### Damaged key files

A hybrid key file holds two PEM blocks. If the second block has lost a character, its `END` line or
part of its `BEGIN` line, the key is rejected with a "Damaged key text" error. A post-quantum key
file also gets this error when it still has a readable block and has something other than white space
after its last one. RSA keys are not affected.

Other damage to a post-quantum key is reported differently:

- A damaged first block of a hybrid key gives "Damaged key text", or "Unsupported post-quantum key
  text" when its `BEGIN` line is what is damaged. For a passphrase-encrypted private key, the error
  says to check the passphrase.
- A damaged ML-KEM-768 or ML-KEM-1024 key, which has one block, fails as an RSA key that cannot be
  imported. For a passphrase-encrypted private key, the error says to check the passphrase.

The check looks at how the PEM blocks are framed, not at the key inside them. A changed character,
unlike a missing one, can still decode as a well-formed block.

**A hybrid file cut cleanly after its first block is accepted.** What is left is a valid ML-KEM-768
key, and nothing in it says that a second block existed. A writer given such a public key writes
ML-KEM-768 sessions without the P-256 protection, and the full hybrid private key does not open them.
The first block of the matching private key does. After you copy or paste a public key, check the
algorithm the program loaded:

```csharp
EncryptionKey key = EncryptionKey.FromPem(publicKey);
Console.WriteLine(key.Algorithm); // MLKem768WithECDiffieHellmanP256 for a whole hybrid key
```

## Writing and reading

```csharp
using Serilog;
using Serilog.Core;
using Serilog.Sinks.File.Encrypt;
using Serilog.Sinks.File.Encrypt.Models;

EncryptionKey key = EncryptionKey.FromPem(publicKey);

using Logger logger = new LoggerConfiguration()
    .WriteTo.File("app.log", hooks: new EncryptHooks(key, keyId: "app-2026"))
    .CreateLogger();
```

Read with a `LocalKeyProvider` that holds the private key. It implements both key-provider
interfaces, so it serves RSA and ML-KEM sessions.

```csharp
using Serilog.Sinks.File.Decrypt;
using Serilog.Sinks.File.Decrypt.Models;

var provider = new LocalKeyProvider("app-2026", privateKey, passphrase);

var options = new DecryptionOptions
{
    KeyProvider = provider,
    KemKeyProvider = provider,
};
```

Set **both** `KeyProvider` and `KemKeyProvider` when a file can contain RSA and ML-KEM sessions. The
reader does not fall back from one to the other, so an ML-KEM session with no `KemKeyProvider` does
not decrypt, and neither does an RSA session with no `KeyProvider`. In the default
`ErrorHandlingMode.Skip` such a session is counted in `DecryptionResult.FailedHeaders` and the reader
goes on to the next session. In `ErrorHandlingMode.ThrowException` the reader stops with an
`InvalidOperationException` that names the missing option.

## Switch-day rotation

Switching a service to post-quantum keys is a sequence, and the order matters.

1. **Upgrade every reader first.** Each process that reads logs, and each tool that decrypts them,
   moves to 7.0.0 before any writer switches. A 6.x reader cannot read a v3 session.
2. **Generate the new key pair** with the hybrid algorithm, and give it its own key id. Do not reuse
   the id of an RSA key, because the key id selects the key at read time.
3. **Switch the writers.** New sessions use the new key. A rolling file can then hold a v2 RSA
   session followed by a v3 ML-KEM session. This is expected and decrypts in one pass when the
   reader holds both keys.
4. **Roll the file at the switch.** A 6.x reader cannot continue a file that holds v3 sessions, so
   start a new log file at the switch rather than appending to one a 6.x reader still reads.
5. **Keep the RSA private key** for as long as any log encrypted with it must be read. Deleting it
   early makes those logs unreadable. The RSA deadline above concerns the algorithm, not your logs.

Logs written before the switch stay RSA-protected until you re-encrypt them.

### Re-encrypting old logs

Because each frame is authenticated against the whole header, a header cannot be swapped for a new
one. Converting an old log means decrypting it and writing a new one. The CLI does this with
`reencrypt`, given the old private key and the new public key:

```bash
serilog-encrypt reencrypt app.log --key rsa_private_key.pem --to pq_public_key.pem
```

It writes `app.reencrypted.log` beside the input and never changes the input. Every session becomes a
v3 session under the new key, in the same order, with the same messages. Pass `--to-id` to give the
new sessions a key id, and `--json` for a report of each file and session.

**Re-encryption cannot protect copies of old logs that were already taken.** A copy of an RSA-protected
file, a backup or a file someone has already harvested, stays RSA-protected, and a future quantum
computer that breaks RSA can still read it. Re-encryption protects only the files you keep from now on.
After you verify the new file decrypts, delete the old file and its backups yourself.

The seal on each new session reflects what the old session proved, never more:

| Source session | Re-encrypted session |
|----------------|----------------------|
| Sealed (verified complete) | Sealed |
| Unsealed (a crash or a truncated tail), or v1 (no seal) | Written unsealed |
| Seal count mismatch, invalid seal, or a span that would not decrypt | Refused |

A refused session means the file was truncated, tampered with, or partly written under a key you did
not pass. The run then writes no output for that file, lists each damaged session, and exits with code
`6`. A process that crashed while writing a frame leaves a partial frame, which also counts as damage.
`--allow-damaged` writes what did decrypt, every such session unsealed, so the new file never claims
more integrity than the old one proved. Undecryptable spans are left out. The report gives the byte
position of a session header, frame or seal that did not decrypt, and of undecryptable bytes before
the first session. Frames missing before an intact seal have no position.

Run `reencrypt` on a platform that supports the new key: ML-KEM and hybrid keys need the platforms in
the matrix above, and the command exits `1` with the requirement elsewhere.

## Cloud key management

The package does not call a cloud key service. Writers use the public key you export. Readers can
use a key service through a custom `IKemKeyProvider`, which this package does not ship. The notes
below were checked on December 22, 2026, and cloud support changes, so confirm them in each
provider's current documentation before you rely on them.

- **AWS KMS** offers ML-KEM keys with the `ML_KEM_512`, `ML_KEM_768` and `ML_KEM_1024` key specs and
  the `ENCAPSULATE_DECAPSULATE` usage. Its `Encapsulate` and `Decapsulate` operations follow FIPS 203.
  The private key stays in KMS hardware. Encapsulation needs only the public key, so a writer can
  encapsulate locally. The package's pure ML-KEM suites (`0x0101` and `0x0102`) map onto KMS ML-KEM-768
  and ML-KEM-1024 keys. The hybrid suite also needs a P-256 private key, which a KMS ML-KEM key does
  not provide, so a custom provider must hold that half itself.
- **Google Cloud KMS** offers ML-KEM-768 and ML-KEM-1024 key encapsulation keys, and a hybrid X-Wing
  key that combines ML-KEM-768 with X25519, which is not one of this package's suites. Its release
  stage was reported as preview in October 2025 and as generally available in later posts. Check the
  current Cloud KMS documentation for the stage in your region.
- **Azure Key Vault** does not offer ML-KEM key types. Our check of Microsoft's documentation and
  announcements on December 22, 2026 found no native ML-KEM key type, so a private key would have to
  be stored and handled outside it. Confirm this in the current Key Vault documentation before you plan
  around it.

## FAQ

**Why are the frames still AES-256-GCM?**
The frame keys are random 256-bit AES keys, and Grover's algorithm only halves their effective
strength, which leaves about 128 bits. The only part that a quantum computer breaks is the public-key
wrap of the session key. The post-quantum work therefore replaces that wrap, and the frame format and
its authentication stay as they were. Changing the frames would change the on-disk format for no gain
in quantum resistance.

**Does ML-KEM sign the log?**
No. ML-KEM is a key-encapsulation mechanism. It proves nothing about who wrote a session. Anyone with
the public key can write a session the reader accepts. See [SECURITY.md](../SECURITY.md).

**Why a hybrid key by default?**
The hybrid suite stays confidential while either ML-KEM or P-256 holds. It is the safest choice during
the transition, when the newer algorithm has had less scrutiny than the older one.

**Can an RSA key keep writing RSA sessions?**
Yes. RSA keys keep writing v2, byte-identical to 6.x. Only ML-KEM and hybrid keys write v3.

**Why does a wrong key fail at the header?**
ML-KEM decapsulation does not fail on a wrong key. It returns a value that is not the writer's. The v3
header therefore carries a key check, compared in constant time, that a reader can verify before it
reads any frame. A wrong key is reported as a header failure.

**Does the seal still protect against truncation?**
Yes. v3 frames and the seal are the same as v2, and the seal still reports a truncated tail.

**Can a 6.x reader read a v3 file?**
No. Upgrade the readers before the writers switch. See the rotation steps above.

**Where is the byte layout?**
In [format.md](format.md), section 8 for v3.
