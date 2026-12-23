# Example.PostQuantum: one log file, RSA and ML-KEM sessions

This example writes an RSA session and an ML-KEM-768 session into the same encrypted log file,
then decrypts the file with both private keys. The decrypt step prints each session's key
algorithm and its seal status, so you can see which protection each session used.

The three programs are .NET 10 **file-based apps**: standalone `.cs` files that `dotnet run`
builds and runs directly. Each file declares its dependency on the in-repo library on its
first line, so there is no project file to maintain.

| File | What it does |
|------|--------------|
| `setup.cs` | Generates an RSA-3072 key pair and, where the platform supports it, an ML-KEM-768 key pair into `keys/`. |
| `write.cs` | Appends an RSA session and an ML-KEM-768 session to `post-quantum.log`. Checks platform support first. |
| `decrypt.cs` | Decrypts `post-quantum.log` with both private keys and prints each session's algorithm and seal. |

## Platform requirement

ML-KEM is part of the operating system's cryptography, so it needs one of:

- Windows 11 24H2 or later, or Windows Server 2025
- Linux with OpenSSL 3.5 or later (for example Ubuntu 26.04)

It is not available on macOS with .NET 10. The RSA session works everywhere. Without ML-KEM,
`write.cs` writes only the RSA session, and `decrypt.cs` reports that ML-KEM sessions cannot
be read on that machine. See [docs/post-quantum.md](../../docs/post-quantum.md) for the full
platform matrix.

## Walkthrough

Run every command from this directory (`examples/Example.PostQuantum`) with the .NET 10 SDK
from the repository's `global.json`.

### 1. Generate the keys

```bash
dotnet run setup.cs
```

Expected output on a supported machine:

```text
Wrote keys/rsa-public.pem and keys/rsa-private.pem (Rsa, unencrypted private key)
Wrote keys/mlkem-public.pem and keys/mlkem-private.pem (MLKem768, unencrypted private key)
```

The private keys here are not passphrase-protected, to keep the example short. Set
`PQ_KEY_PASSPHRASE` before running `setup.cs` to encrypt them, and set it again before
`decrypt.cs`. The CLI's default is the same: passphrase-protected PKCS#8 PEM.

Running `setup.cs` again keeps a complete key pair. If only one file of a pair exists, for example
after an interrupted run, it names the missing file and exits with code 1 instead of replacing the
file that is there.

### 2. Write both sessions into one file

```bash
dotnet run write.cs
```

Expected output:

```text
[RSA-3072] Appended a Rsa session to post-quantum.log.
[ML-KEM-768] Appended a MLKem768 session to post-quantum.log.
```

Each run appends one RSA session and one ML-KEM session. Run it again to add more sessions to
the same file.

### 3. Decrypt the mixed file

```bash
dotnet run decrypt.cs
```

Expected output after one run of `write.cs`:

```text
Decrypted 6 message(s) from 2 session(s):
  Session 0: Rsa (format v2, key rsa-key), 3 message(s), seal: Sealed
  Session 1: MLKem768 (format v3, key mlkem-key), 3 message(s), seal: Sealed
Decrypted log written to post-quantum-decrypted.log
```

Both sessions report `seal: Sealed`. That means each session ended with an authenticated
end-of-log record, so the file was not truncated. The RSA session uses format v2 and the
ML-KEM session uses format v3. The v3 header carries the ML-KEM ciphertext; the frames and seal
are the same as in v2.

## Reading the output

- **Algorithm.** `Rsa`, `MLKem768`, `MLKem1024` or `MLKem768WithECDiffieHellmanP256` is the
  `KeyAlgorithm` the session's header names. It is read from the file, not from the key you
  supplied.
- **Format.** `v2` is RSA and `v3` is ML-KEM and hybrid. Older logs from before this release
  may show `v1` with seal `NotApplicable`.
- **Seal.** `Sealed` means the session closed cleanly and its frame count matches. `Unsealed`
  means the session ended without a seal, for example after a crash. `SealCountMismatch` or
  `SealInvalid` mean the file was altered or truncated.

## Starting over

Delete `keys/`, `post-quantum.log` and `post-quantum-decrypted.log` to start from nothing. All
three are gitignored.
