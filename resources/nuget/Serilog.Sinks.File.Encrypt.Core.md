# Serilog.Sinks.File.Encrypt.Core

[![Build Status](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml/badge.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/actions/workflows/ci.yaml)
[![codecov](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt/graph/badge.svg?token=HCDP3VVZ5B&component=encrypt-core)](https://codecov.io/gh/byte2pixel/serilog-sinks-file-encrypt)
[![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.File.Encrypt.Core.svg)](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt.Core)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/byte2pixel/serilog-sinks-file-encrypt/blob/main/LICENSE.md)

Shared cryptographic primitives for [Serilog.Sinks.File.Encrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Encrypt) and [Serilog.Sinks.File.Decrypt](https://www.nuget.org/packages/Serilog.Sinks.File.Decrypt).

> [!NOTE]
> This package is not intended to be referenced directly. It is automatically included as a transitive dependency when you install either `Serilog.Sinks.File.Encrypt` or `Serilog.Sinks.File.Decrypt`.

## Versioning

All packages in this repository (`Serilog.Sinks.File.Encrypt`, `Serilog.Sinks.File.Decrypt`, `Serilog.Sinks.File.Encrypt.Cli`, `Serilog.Sinks.File.Encrypt.Core`) are released in lockstep. Every package is versioned and published together on every release, even when a change only affects one of them. Always use the same version across all packages you reference.

## What's Included

- `KeyAlgorithm` — enum of the key algorithms: `Rsa`, `MLKem768`, `MLKem1024` and the hybrid `MLKem768WithECDiffieHellmanP256`
- `CryptographicUtils.GenerateKeyPair` — generates PEM key pairs for a named `KeyAlgorithm` (the algorithm has no default), with an optional passphrase for the private key
- `CryptographicUtils.IsAlgorithmSupported` — reports whether the platform can run an algorithm; ML-KEM needs Windows 11 24H2 or later, Windows Server 2025, or Linux with OpenSSL 3.5 or later
- `CryptographicUtils.GenerateRsaKeyPair` — generates RSA key pairs (PEM by default), including an overload that produces passphrase-encrypted PKCS#8 PEM private keys
- `CryptographicUtils.FromString` — RSA key import extension for XML, PEM, and passphrase-encrypted PKCS#8 PEM formats
- `CryptographicUtils.IsEncryptedPem` — detects whether a key string is a passphrase-encrypted PKCS#8 PEM (`ENCRYPTED PRIVATE KEY`)
- `KeyFormat` — enum for specifying XML or PEM key format
