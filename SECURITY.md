# Security Policy

## Supported Versions

We release security updates for the following versions:

| Version | Supported          |
|---------|--------------------|
| 7.x.x   | :white_check_mark: |
| 6.x.x   | :white_check_mark: |
| 5.x.x   | :white_check_mark: until January 25, 2027 |
| 4.x.x   | :x:                |
| 3.x.x   | :x:                |
| 2.x.x   | :x:                |

We provide security updates for the latest pre-release version and the current major version and the previous major version for a minimum of 6 months after the next major release.

5.x receives security updates until January 25, 2027, six months after 6.0.0 was released on July 25, 2026. It does not receive them after that date.

Version 7.0.0 targets .NET 10 only, because .NET 8 reached end of support on November 10, 2026. Applications on .NET 8 stay on the 6.x line, which is supported as the previous major version under this policy.

## Reporting a Vulnerability

We take the security of Serilog.Sinks.File.Encrypt seriously. If you believe you have found a security vulnerability, please report it to us as described below.

### How to Report

**Please do not report security vulnerabilities through public GitHub issues.**

Instead, please report them via GitHub Security Advisories:

1. Navigate to the [Security tab](https://github.com/byte2pixel/serilog-sinks-file-encrypt/security/advisories) of this repository
2. Click "Report a vulnerability"
3. Fill out the advisory form with as much detail as possible

### What to Include

Please include the following information in your report:

- Type of issue (e.g., buffer overflow, encryption weakness, key exposure)
- Full paths of source file(s) related to the issue
- Location of the affected source code (tag/branch/commit or direct URL)
- Step-by-step instructions to reproduce the issue
- Proof-of-concept or exploit code (if possible)
- Impact of the issue, including how an attacker might exploit it

### Response Timeline

- **Initial Response**: We will acknowledge receipt of your vulnerability report within 10 business days
- **Assessment**: We will assess the vulnerability and determine its severity within 10 business days
- **Fix Development**: For confirmed vulnerabilities, we will work on a fix and aim to release it within:
  - Critical vulnerabilities: 14 days
  - High severity: 30 days
  - Medium/Low severity: 60 days

## Security Best Practices

When using Serilog.Sinks.File.Encrypt in production, follow these security best practices:

### Key Management

#### Key Storage

**Never store private keys in your application code or configuration files that are committed to version control.**

#### Key Generation

- **Use 3072-bit RSA keys or larger**: 2048-bit is the enforced minimum (smaller keys are rejected). `serilog-encrypt generate --algorithm rsa` writes 3072-bit keys (with no `--algorithm` the CLI writes a hybrid ML-KEM-768 + P-256 key); the `CryptographicUtils.GenerateRsaKeyPair` API defaults to 2048-bit, so pass a larger `keySize` explicitly when calling it. Consider 4096-bit for enhanced security at a performance cost:
  ```bash
  serilog-encrypt generate --output ./keys --algorithm rsa --key-size 4096
  ```

- **Generate unique keys per environment**: Don't reuse the same keys across dev/staging/production
- **Store private keys separately**: Only deploy public keys with your application

#### Key Rotation

Key rotation is essential for long-term security:

1. **Generate new key pair** without replacing the old one
2. **Upgrade every reader first** when the new key is post-quantum: a reader older than 7.0.0 cannot read v3 sessions. Writers switch only after all readers have moved
3. **Deploy application with new public key** for writing new logs. Start a new log file at the switch, because older readers cannot continue a file that holds v3 sessions
4. **Keep old private key available** for reading historical encrypted logs
5. **Archive old logs** after retention period expires
6. **Safely destroy old private keys** when logs are no longer needed. Destroying a key makes every log it wrapped unreadable

### Access Control

- **Restrict file system permissions**: Ensure only authorized users/processes can read encrypted log files
- **Secure the private key**: Private keys should have the most restrictive permissions possible
- **Audit access**: Monitor and log access to encrypted log files and private keys
- **Principle of least privilege**: Only grant decryption capabilities to systems/users that absolutely need them

### Encryption Scope

#### What This Library Protects

✅ **Protects log data at rest**: Encrypted files on disk are unreadable without the private key
✅ **Protects against unauthorized file access**: Even with file system access, logs can't be read
✅ **Tamper evidence within a session (v2 and v3 formats)**: Frame order, session identity, and header metadata are bound into the AES-GCM authenticated data — dropped, reordered, duplicated, or spliced frames fail authentication, and truncation of a cleanly closed (sealed) log is detected via the authenticated end-of-log seal
✅ **Supports compliance requirements**: Helps meet data protection regulations (GDPR, HIPAA, etc.)

#### What This Library Does NOT Protect Against

- ❌ **In-memory data**: Log data is unencrypted in application memory before encryption
- ❌ **Transport encryption**: Logs are encrypted on disk, but should still use secure transport (e.g., TLS) if sent over the network
- ❌ **Key compromise**: If an attacker obtains the private key, all logs can be decrypted
- ❌ **Fabricated sessions**: Encryption needs only the public key, which ships with the application; an attacker with the public key and file write access can append entirely fabricated *sessions* (they cannot alter or inject into existing sessions). Preventing this requires a secret the attacker lacks (an HMAC or producer-side signing key), which this library does not provide
- ❌ **Deletion of entire sessions**: Sessions are independently keyed and not chained together, so removing a whole session from a multi-session file is not detectable by the format
- ❌ **Crash-vs-truncation ambiguity**: A session with no end-of-log seal means the writer crashed *or* the tail was truncated — the two are byte-for-byte indistinguishable by design; the decryptor reports such sessions as *unsealed* rather than guessing
- ❌ **Side-channel attacks**: Physical access to the machine may enable advanced attacks
- ❌ **Malicious code**: Malware running with application privileges can potentially access log data before encryption

### Threat Model

**Attack Vectors Mitigated:**
- Unauthorized access to backup drives
- Stolen or disposed hard drives
- Log file exposure through misconfigured file shares
- Compliance audits requiring encryption at rest
- "Harvest now, decrypt later": with an ML-KEM or hybrid key (v3), a copied log file does not expose its session keys to a future quantum computer that breaks RSA or elliptic-curve cryptography alone. RSA keys (v2 and v1) do not have this protection

**Out of Scope:**
- Origin authentication of any session, for every key type: a holder of only the public key can write sessions the reader accepts
- Protection of RSA-protected logs (v1 and v2) against a quantum adversary. The CLI's `reencrypt` command rewrites such logs under a post-quantum key, but it cannot protect copies of the old files that were already taken
- Protection against privileged users on the host system
- Defense against memory dumping or process inspection
- Protection if the application itself is compromised

## Algorithms by Format Version

The format version of each session is written in its header. The full byte layout is in
[docs/format.md](docs/format.md).

| Format | Written for | Session key protection | Frame and seal protection | Quantum-resistant session key |
|---|---|---|---|---|
| v1 | Library versions 3.0.0 through 5.x; read-only since 6.0.0 | RSA-OAEP-SHA256 | AES-256-GCM, no associated data, no seal | No |
| v2 | RSA keys, 6.0.0 onward | RSA-OAEP-SHA256 | AES-256-GCM, associated data bound to the header, authenticated seal | No |
| v3 | ML-KEM-768, ML-KEM-1024 and hybrid keys, 7.0.0 onward | ML-KEM-768, ML-KEM-1024, or ML-KEM-768 with P-256 (IETF composite) | AES-256-GCM, associated data bound to the header, authenticated seal | Yes |

The frames use AES-256-GCM in every version. Grover's algorithm leaves about 128-bit strength, so
the frame cipher needs no change. Post-quantum protection applies to the session key only.

## Dependency Security

This library uses the .NET cryptographic libraries (`System.Security.Cryptography`) and relies on:

- **RSA-OAEP-SHA256**: For encrypting AES keys and nonce
- **AES-256-GCM**: For log content encryption; in the v2 format (v6.0.0+) each record additionally authenticates 41 bytes of associated data (SHA-256 of the session header + frame sequence + record type), and each cleanly closed session ends with an authenticated seal record carrying the final frame count
- **ML-KEM-768 / ML-KEM-1024 (FIPS 203)**: In the v3 format (v7.0.0+) an ML-KEM encapsulation key protects the session key instead of RSA-OAEP, so recorded files resist a future quantum attacker. The KEM secret is expanded with HKDF-SHA256, and a key check in the header makes a wrong key fail at the header. As with RSA, a holder of only the public key can still fabricate sessions: v3 gives confidentiality and integrity, not origin authentication
- **Hybrid ML-KEM-768 + ECDH P-256**: The hybrid v3 suite is the IETF composite KEM MLKEM768-ECDH-P256-SHA3-256: an ephemeral P-256 key agreement runs beside ML-KEM-768 and SHA3-256 combines both secrets, so a session stays confidential while either algorithm holds. It is the recommended suite for new keys
- **SHA-256**: For hashing the session header into the per-frame associated data

We monitor dependencies through:
- GitHub Dependabot alerts and security updates (vulnerability fixes are proposed as soon as they are available)
- GitHub Dependabot version updates (monthly, minor/patch grouped, with a 7-day release cooldown to avoid adopting compromised releases before they are pulled)
- GitHub Actions pinned to full commit SHAs
- CodeQL analysis (static security scanning)
- Regular security audits of direct dependencies

## Security Updates

When security updates are released:

1. We publish a GitHub Security Advisory
2. We release a new package version to NuGet
3. We update this SECURITY.md file with affected versions
4. We notify users through GitHub release notes

Subscribe to repository releases to stay informed about security updates.

## Additional Resources

- [OWASP Cryptographic Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Cryptographic_Storage_Cheat_Sheet.html)
- [.NET Cryptography Model](https://learn.microsoft.com/en-us/dotnet/standard/security/cryptography-model)
- [Key Management Best Practices](https://csrc.nist.gov/Projects/Key-Management/Key-Management-Guidelines)

---

Thank you for helping keep Serilog.Sinks.File.Encrypt and its users safe!
