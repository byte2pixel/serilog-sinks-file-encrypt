# 7.0.0 Post-Quantum CLI — Manual Acceptance Test Plan (build artifacts)

Tests the packaged `serilog-encrypt` tool for the 7.0.0 post-quantum work
([#141](https://github.com/byte2pixel/serilog-sinks-file-encrypt/issues/141)): `generate
--algorithm`, the hybrid default, multi-key `decrypt`, the per-session key algorithm in the
session table and `--json`, and the messages on a platform without ML-KEM.

> **Status: not yet executed.** Tick each box during the release acceptance run.
>
> This plan covers what 7.0.0 changes. Everything else in the CLI is unchanged: run the
> [6.0.0 plan](TESTPLAN-6.0.0.md) sections 2 to 5 as the regression pass, with one
> substitution: where a 6.0.0 step runs `generate` without `--algorithm`, `--key-size` or
> `--format` and expects an RSA key, add `--algorithm rsa`.
>
> Shell convention and the exit-code oracle are the 6.0.0 plan's. `$SB` is a scratch sandbox:
>
> ```powershell
> $SB = "$env:TEMP\serilog-encrypt-testplan-7"
> New-Item -ItemType Directory -Force $SB | Out-Null
> $env:TP_PASS = "test-passphrase-7"
> ```

## Platforms

| Platform | ML-KEM | Used for |
|---|---|---|
| Windows 11 24H2 or later, or Windows Server 2025 | Yes | Sections 1 to 6 |
| Linux with OpenSSL 3.5 or later (for example Ubuntu 26.04) | Yes | Section 2.8 (Unix permissions) |
| Linux with OpenSSL 3.0 (for example stock Ubuntu 24.04, or WSL) | No | Section 7 |
| macOS | No (.NET 10) | Section 7, optional |

Check a machine with `openssl version` on Linux. On Windows, build 26100 or later is 24H2.

---

## 1. Build and install the artifacts

- [ ] **1.1** `dotnet tool restore` then `dotnet make` completes green, with no skipped PQC
      test (CI runs with `REQUIRE_PQC=true`).
- [ ] **1.2** Install the CLI from `./.artifacts/` pinned to the built version, as in the
      6.0.0 plan step 1.3.
- [ ] **1.3** `serilog-encrypt generate --help` lists `--algorithm` with the four names and
      says `--key-size` is RSA only. `serilog-encrypt decrypt --help` says `-k` and `--id`
      may repeat and shows the two-key example.

## 2. `generate --algorithm`

- [ ] **2.1 Default is the hybrid:**
      `serilog-encrypt generate -o $SB\hybrid --passphrase-env TP_PASS` → exit 0,
      "Successfully generated hybrid ML-KEM-768 + P-256 key pair!". `private_key.pem` holds
      **two** `-----BEGIN ENCRYPTED PRIVATE KEY-----` blocks; `public_key.pem` holds two
      `-----BEGIN PUBLIC KEY-----` blocks and no `PRIVATE`.
- [ ] **2.2 Each algorithm:** repeat 2.1 with `--algorithm ml-kem-768` (`$SB\mlkem768`),
      `ml-kem-1024` (`$SB\mlkem1024`) and `rsa` (`$SB\rsa`). ML-KEM files hold one block each;
      the RSA public key is `-----BEGIN RSA PUBLIC KEY-----` and the message names RSA.
- [ ] **2.3 Names ignore case:** `--algorithm ML-KEM-768` behaves as `ml-kem-768`.
- [ ] **2.4 Unknown name:** `--algorithm ml-kem-512` → exit 2, the error lists
      `rsa, ml-kem-768, ml-kem-1024, ml-kem-768-p256`, nothing written.
- [ ] **2.5 RSA-only options:** `--algorithm ml-kem-768 --key-size 4096` → exit 2,
      "--key-size applies to RSA keys only". `--algorithm ml-kem-1024 -f Xml --plaintext` →
      exit 2, "PEM only". Nothing written in either case.
- [ ] **2.6 6.x command lines keep generating RSA:** `generate -o $SB\legacy-size --key-size
      4096 --plaintext` writes `-----BEGIN RSA PRIVATE KEY-----`; `generate -o $SB\legacy-xml
      -f Xml --plaintext` writes `private_key.xml` starting `<RSAKeyValue>`.
- [ ] **2.7 Windows ACL on a post-quantum key:** `icacls $SB\hybrid\private_key.pem` →
      inheritance disabled, one ACE for your user. `public_key.pem` keeps inherited ACEs.
- [ ] **2.8 Unix 600 on a post-quantum key:** on Linux with OpenSSL 3.5+, generate
      `--algorithm ml-kem-768` onto the Linux filesystem → `ls -l` shows `-rw-------` for
      `private_key.pem`.
- [ ] **2.9 Plaintext post-quantum key:** `--algorithm ml-kem-768 --plaintext` →
      `-----BEGIN PRIVATE KEY-----`, "NOT passphrase-protected" warning.

## 3. Produce a mixed RSA and post-quantum log

`Example.Console` appends to one log file per day under key id `console-key-2026`, so two runs
with different public keys give one file holding an RSA v2 session and a v3 session.

- [ ] **3.1** Back up `examples\Example.Console\public_key.xml` (untracked) to
      `$SB\public_key.xml.bak`. The example appends to one log file per day, so first delete any
      earlier one with
      `Remove-Item examples\Example.Console\bin\Debug\net10.0\Logs\log*.txt -ErrorAction SilentlyContinue`.
      Write `$SB\rsa\public_key.pem` over the key file with
      `Get-Content -Raw $SB\rsa\public_key.pem | Set-Content examples\Example.Console\public_key.xml`
      and run `dotnet run --project examples\Example.Console`. Do not use `Copy-Item`: it keeps the
      key file's older time, so the build does not embed the new key.
- [ ] **3.2** Write `$SB\hybrid\public_key.pem` over the same file the same way and run the example
      again. Copy the day's `log*.txt` to `$SB\logs\mixed.log`. It holds two session headers
      (two `FF 42 32 50` markers).
- [ ] **3.3** Restore the example key from the backup, then run
      `dotnet build examples\Example.Console --no-incremental` so the build drops the test key.
- [ ] **3.4 A session over 8 KB:** write `$SB\logs\big.log`, an RSA session and then a hybrid
      session, 200 lines each, so each is well over 8 KB. Run from the repo root:
```powershell
$repo = (Get-Location).Path
@"
#:project $repo\src\Serilog.Sinks.File.Encrypt\Serilog.Sinks.File.Encrypt.csproj
using Serilog;
using Serilog.Sinks.File.Encrypt;

using var log = new LoggerConfiguration()
    .WriteTo.File(args[1], hooks: new EncryptHooks(File.ReadAllText(args[0]), "console-key-2026"))
    .CreateLogger();
for (int i = 1; i <= 200; i++)
{
    log.Information("Line {Number} of the over-8 KB check", i);
}
"@ | Set-Content $SB\write-big.cs
dotnet run $SB\write-big.cs -- $SB\rsa\public_key.pem $SB\logs\big.log
dotnet run $SB\write-big.cs -- $SB\hybrid\public_key.pem $SB\logs\big.log
```

## 4. `decrypt` with several keys

Throughout: `$env:SERILOG_ENCRYPT_PASSPHRASE = $env:TP_PASS`.

- [ ] **4.1 One run, two keys, one id each:**
  ```powershell
  serilog-encrypt decrypt $SB\logs\mixed.log -k $SB\rsa\private_key.pem --id console-key-2026 -k $SB\hybrid\private_key.pem --id console-key-2026
  ```
  → exit 0; the output holds both runs' lines; the session table shows session 0 as
  `v2 | console-key-2026 | rsa` and session 1 as `v3 | console-key-2026 | ml-kem-768-p256`,
  both Sealed.
- [ ] **4.2 One `--id` for all keys:** the same with a single `--id console-key-2026`, and
      `--force` because 4.1 wrote the output → same result.
- [ ] **4.3 Only one key:** `decrypt $SB\logs\mixed.log -k $SB\rsa\private_key.pem --id
      console-key-2026 --force` → exit 0, only the RSA session decrypted, one failed header
      reported.
- [ ] **4.4 Id count mismatch:** two `-k` and three `--id` → exit 2 naming
      "2 key file(s) and 3 --id value(s)".
- [ ] **4.5 Two RSA keys under one id:** `-k $SB\rsa\private_key.pem -k
      $SB\legacy-size\private_key.pem` with no `--id` → exit 2, "check the --id values".
- [ ] **4.6 Each post-quantum key alone:** for `mlkem768` and `mlkem1024`, delete the day's log
      as in 3.1, write a new one with that key and decrypt it with the matching private key → the table shows the
      key's algorithm. A different post-quantum key, with `--force` to get past the output just
      written → exit 4 (the header key check fails).
- [ ] **4.7 Existing single-key lines:** `decrypt $SB\logs\mixed.log -k
      $SB\rsa\private_key.pem --id console-key-2026 -o $SB\out.log --force` and `--id ""`
      forms still parse.
- [ ] **4.8 Unreadable session over 8 KB:** `serilog-encrypt decrypt $SB\logs\big.log -k
      $SB\hybrid\private_key.pem --id console-key-2026` → exit 0; one failed header reported;
      the hybrid session has 200 messages and the output holds lines 1 to 200.
- [ ] **4.9 A second glob run skips earlier outputs** (an input with no extension):
  ```powershell
  New-Item -ItemType Directory -Force $SB\glob | Out-Null
  Copy-Item $SB\logs\mixed.log $SB\glob\app
  serilog-encrypt decrypt "$SB\glob\*" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026
  serilog-encrypt decrypt "$SB\glob\*" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --force
  ```
  → both runs exit 0 and find 1 file; `$SB\glob` holds only `app` and `app.decrypted`.
- [ ] **4.10 `--require-sealed` with a session it cannot decrypt:** rerun 4.3 with
      `--require-sealed` → exit 5. Repeat with `--json 2>$null | ConvertFrom-Json` →
      `summary.allSessionsSealed` and `files[0].allSessionsSealed` are both false.
- [ ] **4.11 Damaged session start marker:**
  ```powershell
  New-Item -ItemType Directory -Force $SB\mark | Out-Null
  Copy-Item $SB\logs\mixed.log $SB\mark\b-good.log
  $b = [IO.File]::ReadAllBytes("$SB\logs\mixed.log"); $b[0] = 0
  [IO.File]::WriteAllBytes("$SB\mark\a-damaged.log", $b)
  serilog-encrypt decrypt $SB\mark\a-damaged.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --require-sealed
  serilog-encrypt decrypt "$SB\mark\*.log" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --strict --force
  ```
  → the first run exits 5, reports one failed header and decrypts only the hybrid session. The
  second exits 1: `a-damaged.log` fails with "Invalid header marker at position 0", `b-good.log`
  still decrypts, and the summary shows 2 files, 1 succeeded, 1 failed.
- [ ] **4.12 Start marker cut off by the end of the file:**
  ```powershell
  $b = [IO.File]::ReadAllBytes("$SB\logs\mixed.log")
  [IO.File]::WriteAllBytes("$SB\logs\cutmark.log", $b + $b[0..5])
  serilog-encrypt decrypt $SB\logs\cutmark.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --require-sealed
  serilog-encrypt decrypt $SB\logs\cutmark.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --strict --force
  ```
  → the first run exits 5 with both sessions decrypted and one failed header; the second exits 1,
  "is cut off by the end of the file".
- [ ] **4.13 Stray bytes after the last seal:**
  ```powershell
  $b = [IO.File]::ReadAllBytes("$SB\logs\mixed.log")
  [IO.File]::WriteAllBytes("$SB\logs\stray.log", $b + [byte[]](13, 10))
  serilog-encrypt decrypt $SB\logs\stray.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --require-sealed
  ```
  → exit 5, with both sessions decrypted and the last session's seal shown as `Invalid`.
- [ ] **4.14 `--strict` finishes the run after a file that fails:**
  ```powershell
  New-Item -ItemType Directory -Force $SB\strict | Out-Null
  Copy-Item $SB\logs\mixed.log $SB\strict\b-good.log
  $b = [IO.File]::ReadAllBytes("$SB\logs\mixed.log"); $b[8] = 0x7F
  [IO.File]::WriteAllBytes("$SB\strict\a-version.log", $b)
  serilog-encrypt decrypt "$SB\strict\*.log" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --strict --force
  serilog-encrypt decrypt "$SB\strict\*.log" -k $SB\rsa\private_key.pem --id other --strict --force
  ```
  → both runs exit 1 and print the summary. The first fails only `a-version.log` (an unknown
  format version) and decrypts `b-good.log`; the second fails both files (an unknown format
  version, and no key for the file's key id).

## 5. `--json`

- [ ] **5.1** Rerun 4.1 with `--force --json 2>$null | ConvertFrom-Json` → `schemaVersion` is `1`;
      `files[0].sessions[0].keyAlgorithm` is `rsa` and `sessions[1].keyAlgorithm` is
      `ml-kem-768-p256`; every other field is as in 6.0.0.

## 6. `reencrypt`

Throughout: `$env:SERILOG_ENCRYPT_PASSPHRASE = $env:TP_PASS`.

- [ ] **6.1 RSA to hybrid:** `serilog-encrypt reencrypt $SB\logs\mixed.log -k
      $SB\rsa\private_key.pem --id console-key-2026 -k $SB\hybrid\private_key.pem --id
      console-key-2026 --to $SB\hybrid\public_key.pem --to-id pq-2027` → exit 0;
      `$SB\logs\mixed.reencrypted.log` exists and `mixed.log` is byte-identical to before
      (`Get-FileHash`). The table shows both sessions with source seal `Sealed`, written as
      `sealed` (the written-as column is lower case; `--json` says `Sealed`).
- [ ] **6.2 Round trip:** `serilog-encrypt decrypt $SB\logs\mixed.reencrypted.log -k
      $SB\hybrid\private_key.pem --id pq-2027` → exit 0; both sessions are
      `v3 | pq-2027 | ml-kem-768-p256`, Sealed, and the text equals the decrypted `mixed.log`.
- [ ] **6.3 Output rules:** rerun 6.1 → exit 2, refused because the output exists; add
      `--force` → exit 0. `-o $SB\logs\mixed.log --force` → exit 2, "never rewrites a log in
      place", input unchanged.
- [ ] **6.4 Unsealed source:** copy `mixed.log` and cut its last 28 bytes (the seal) →
      `reencrypt` exits 0; the last session's source seal is `Unsealed` and it is written as
      `unsealed` (`--json` says `Unsealed` for both).
- [ ] **6.5 Damaged source:** copy `mixed.log` to `$SB\logs\cut40.log` and cut 40 bytes from
      the end (the seal and part of the last frame) → exit 6, the damaged session is listed, no output file. Add
      `--allow-damaged` → exit 0, that session written unsealed.
- [ ] **6.6 Missing key:** pass only the RSA key, with `--force` because 6.1 wrote the output →
      exit 6, one failed header listed; add `--allow-damaged` → exit 0 and only the RSA session
      written.
- [ ] **6.7 `--json`:** rerun 6.1 with `--force --json 2>$null | ConvertFrom-Json` →
      `schemaVersion` `1`, `targetAlgorithm` `ml-kem-768-p256`, each session with
      `sourceSealStatus` and `action`.
- [ ] **6.8 Unreadable session over 8 KB:** `serilog-encrypt reencrypt $SB\logs\big.log -k
      $SB\hybrid\private_key.pem --id console-key-2026 --to $SB\hybrid\public_key.pem --to-id
      pq-2027 --allow-damaged` → exit 0, one failed header listed. `decrypt
      $SB\logs\big.reencrypted.log -k $SB\hybrid\private_key.pem --id pq-2027` returns lines
      1 to 200.
- [ ] **6.9 A second glob run skips earlier outputs:** with the `$SB\glob` folder of 4.9:
  ```powershell
  serilog-encrypt reencrypt "$SB\glob\*" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --to $SB\hybrid\public_key.pem
  serilog-encrypt reencrypt "$SB\glob\*" -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --to $SB\hybrid\public_key.pem --force
  ```
  → both runs exit 0 and find 1 file; `$SB\glob` holds only `app`, `app.decrypted` and
  `app.reencrypted`.
- [ ] **6.10 `--to` given a private key:** rerun 6.1 with `--to $SB\hybrid\private_key.pem
      --force` → exit 2, "is a private key (ml-kem-768-p256), not a public key";
      `mixed.reencrypted.log` is unchanged.
- [ ] **6.11 Where a damaged session stops:** `serilog-encrypt reencrypt $SB\logs\cut40.log -k
      $SB\rsa\private_key.pem --id console-key-2026 -k $SB\hybrid\private_key.pem --id
      console-key-2026 --to $SB\hybrid\public_key.pem --to-id pq-2027 --allow-damaged --force` →
      exit 0, "Session 1 could not be decrypted from byte N on", with N less than the file's
      size. Repeat with `--json 2>$null | ConvertFrom-Json` →
      `files[0].sessions[1].failedAtPosition` is N and `sessions[0].failedAtPosition` is null.
- [ ] **6.12 `reencrypt` refuses a damaged start marker:** with `a-damaged.log` of 4.11:
  ```powershell
  serilog-encrypt reencrypt $SB\mark\a-damaged.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --to $SB\hybrid\public_key.pem
  ```
  → exit 6, "Session header at byte 0 could not be decrypted", and no
  `a-damaged.reencrypted.log`.
- [ ] **6.13 Damaged hybrid key files are refused:** remove one character from the second block of
  each hybrid key file:
  ```powershell
  foreach ($k in 'public', 'private') {
    $p = Get-Content -Raw "$SB\hybrid\${k}_key.pem"
    $p.Remove($p.IndexOf("`n", $p.LastIndexOf('-----BEGIN')) + 5, 1) | Set-Content -NoNewline "$SB\hybrid\damaged_$k.pem"
  }
  serilog-encrypt reencrypt $SB\logs\mixed.log -k $SB\rsa\private_key.pem -k $SB\hybrid\private_key.pem --id console-key-2026 --to $SB\hybrid\damaged_public.pem -o $SB\logs\never.log
  serilog-encrypt decrypt $SB\logs\mixed.log -k $SB\hybrid\damaged_private.pem --id console-key-2026 -o $SB\logs\never.log
  ```
  → the first run exits 2 and the second exits 1, both naming "Damaged key text"; `never.log` is
  not written.

## 7. Platform without ML-KEM

Run on Linux with OpenSSL 3.0 (stock Ubuntu 24.04 or WSL). Install the tool there from the
artifacts, or publish it self-contained with
`dotnet publish src/Serilog.Sinks.File.Encrypt.Cli -c Release -f net10.0 -r linux-x64 --self-contained`.
The published program is named `Serilog.Sinks.File.Encrypt.Cli`; run it where the steps say
`serilog-encrypt`.
Copy `$SB\logs\mixed.log` and `$SB\rsa\private_key.pem` across.

- [ ] **7.1** `serilog-encrypt generate -o ~/pq --algorithm ml-kem-768 --plaintext` → exit 1,
      "ML-KEM-768 keys are not supported on this platform", naming OpenSSL 3.5, Windows 11
      24H2, Windows Server 2025 and macOS, and suggesting `--algorithm rsa`. No files written.
- [ ] **7.2** `serilog-encrypt generate -o ~/pq --plaintext` (the hybrid default) → the same
      exit 1 and message.
- [ ] **7.3** `serilog-encrypt generate -o ~/rsa --algorithm rsa --plaintext` → exit 0.
- [ ] **7.4** `serilog-encrypt decrypt mixed.log -k private_key.pem --id console-key-2026`
      → exit 0; the RSA session decrypts; an error line reads "1 session(s) use
      ml-kem-768-p256 (key id 'console-key-2026'), which this platform cannot decrypt" with
      the platform requirement.
- [ ] **7.5** The same with `--strict --force` → exit 1, the file fails with the same requirement.
- [ ] **7.6** Decrypt with a post-quantum private key copied from Windows → exit 1 naming the
      platform requirement.
- [ ] **7.7** Copy `$SB\hybrid\public_key.pem` across and run `serilog-encrypt reencrypt
      mixed.log -k private_key.pem --id console-key-2026 --to public_key.pem` → exit 1 naming
      the platform requirement; no `mixed.reencrypted.log` is written.

## 8. Cleanup

- [ ] Uninstall the tool, restore `examples/Example.Console/public_key.xml` from the backup,
      remove `$SB` and the Linux-side folders.
- [ ] `git status --porcelain -- tests/Serilog.Sinks.File.Decrypt.Tests/Fixtures/` prints
      nothing.

## Known coverage notes

- The unsupported-platform paths are also covered by unit tests through the CLI's
  `IAlgorithmSupport` seam, which plays a platform without ML-KEM on one that has it.
- One passphrase serves every encrypted key in a `decrypt` run; keys under different
  passphrases need separate runs.
