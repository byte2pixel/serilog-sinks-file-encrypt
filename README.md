# Serilog.Sinks.File.Encrypt

[![Build Status](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml/badge.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml)
[![CodeQL](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/codeql-analysis.yaml/badge.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/codeql-analysis.yaml)
[![codecov](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt/graph/badge.svg?token=HCDP3VVZ5B)](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt)

A [Serilog.File.Sink](https://github.com/serilog/serilog-sinks-file) hook that encrypts log files with AES-256-GCM, using RSA or post-quantum ML-KEM keys to protect each session's key. This package provides secure logging by encrypting log data before writing to disk, ensuring sensitive information remains protected.

## 📦 Packages

| Package | NuGet | Description |
|---------|-------|-------------|
| **[Serilog.Sinks.File.Encrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt)** | [![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt) | File sink hook — encrypts log entries as they are written |
| **[Serilog.Sinks.File.Decrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt)** | [![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Decrypt.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt) | Library for programmatic decryption of encrypted log files |
| **[Serilog.Sinks.File.Encrypt.Cli](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli)** | [![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.Cli.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Cli) | CLI tool for key generation, ad-hoc log decryption and re-encryption |
| **[Serilog.Sinks.File.Encrypt.Core](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Core)** | [![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.Core.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Core) | Shared cryptographic primitives — transitive dependency, no direct reference needed |

## 📌 Versioning

All packages in this repository are released **in lockstep** — every package is versioned and published together on every release, even when a change only affects one of them.

| Package | Always versioned together |
|---------|--------------------------|
| `Serilog.Sinks.File.Encrypt` | ✅ |
| `Serilog.Sinks.File.Decrypt` | ✅ |
| `Serilog.Sinks.File.Encrypt.Cli` | ✅ |
| `Serilog.Sinks.File.Encrypt.Core` | ✅ |

**Always use the same version across all packages.** For example, if you install `Serilog.Sinks.File.Encrypt` v7.0.0, install `Serilog.Sinks.File.Decrypt` v7.0.0 as well. Mixing versions is not supported and may produce unexpected behaviour.

## ✨ Features

- Transparent encryption of log files using AES-256-GCM frames, with the session key protected by RSA-OAEP or by ML-KEM
- **Post-quantum key protection (v3 format)** — ML-KEM-768, ML-KEM-1024 and a hybrid ML-KEM-768 + P-256 key (the CLI's default) protect each session's key, so a copied log does not expose it to a future quantum computer. Requires Windows 11 24H2 or later, Windows Server 2025, or Linux with OpenSSL 3.5 or later; see [the post-quantum guide](docs/post-quantum.md)
- **Tamper-evident v2 and v3 formats (v6.0.0+)** — frame ordering and session identity are bound into the AES-GCM authenticated data, and cleanly closed logs end with an authenticated seal, making truncation, reordering, and splicing detectable; per-session `SealStatus` is reported on decryption
- **Key rotation** — assign a key ID to each `EncryptHooks` instance; the decryption layer selects the correct key automatically
- CLI utilities for key generation, decryption (including `--require-sealed` verification), re-encryption of old logs under a new key, and batch processing of encrypted logs
- Memory-optimized streaming for large log files
- Programmatic decryption via `Serilog.Sinks.File.Decrypt` — supports custom key providers for Azure Key Vault, AWS KMS, etc.
- **Backward compatible reading** — v7.x reads v1, v2 and v3 files, and one file may hold all three. v6.x reads v1 and v2 (v5.x and earlier cannot read v6 files). See the [format versions table in the changelog](CHANGELOG.md)

## 📖 Documentation

Detailed installation, configuration, and usage instructions are provided in the package-specific README files:

- 📄 [Serilog.Sinks.File.Encrypt](resources/nuget/Serilog.Sinks.File.Encrypt.md) — encrypting log files with Serilog
- 📄 [Serilog.Sinks.File.Decrypt](resources/nuget/Serilog.Sinks.File.Decrypt.md) — programmatic decryption API
- 📄 [Serilog.Sinks.File.Encrypt.Cli](resources/nuget/Serilog.Sinks.File.Encrypt.Cli.md) — CLI key generation and decryption tool
- 📄 [Serilog.Sinks.File.Encrypt.Core](resources/nuget/Serilog.Sinks.File.Encrypt.Core.md) — shared primitives (transitive dependency)
- 📊 [Performance Benchmarks & Analysis](examples/Example.Benchmarks/README.md)
- 📋 [Changelog & Migration Guide](CHANGELOG.md)
- 🔐 [Post-quantum protection guide](docs/post-quantum.md) — why, which algorithm, platform matrix, key generation, rotation, cloud key services
- 📐 [On-disk format specification](docs/format.md) — byte-level layout of v1, v2 and v3
- 🛡️ [Security policy, algorithms and threat model](SECURITY.md)

Runnable examples live in [`examples/`](examples):

- 🖥️ [Console application](examples/Example.Console) — end-to-end walkthrough: generate keys, write encrypted logs, decrypt with the CLI
- 🌐 [ASP.NET Core Web API](examples/Example.WebApi) — environment-specific configuration with encryption enabled only in Production
- 🔀 [Mixed-version decryption](examples/Example.FileBasedApp) — proves v6.0.0 decrypts a single file containing sessions written by both v4.0.0 (v1 format) and v6.0.0 (v2 format)
- 🔑 [Post-quantum file-based apps](examples/Example.PostQuantum) — one file holding an RSA session and an ML-KEM session, decrypted in one pass with a capability check

Please refer to these files for up-to-date and comprehensive documentation for each package.

## 🎯 .NET Support Policy

This library targets .NET **Long-Term Support (LTS)** releases only. The current target is `net10.0`. Version 7.0.0 dropped `net8.0` after .NET 8 reached end of support on November 10, 2026; applications on .NET 8 stay on the 6.x package.

- A new LTS TFM is added when Microsoft ships it (approximately every 2 years).
- The oldest LTS TFM is dropped when Microsoft ends support for it.
- Users on STS or end-of-life runtimes can pin an older package version — .NET's runtime forward-compatibility means a `net10.0` package will run on any higher runtime version.

## 🤝 Build & Contributing

Contributions are welcome! Please see [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines on how to build, test, and contribute to the project.

## 📝 License

This project is licensed under the terms of the [MIT License](LICENSE.md).

## 🔐 Support & Security

For security issues, please see [SECURITY.md](SECURITY.md).

For questions or support, please open an issue on GitHub.