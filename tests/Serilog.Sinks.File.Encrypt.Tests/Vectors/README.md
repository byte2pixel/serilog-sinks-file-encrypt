# Hybrid suite known-answer vectors

These files pin the hybrid ML-KEM-768 + P-256 suite (suite `0x0201`, the IETF composite KEM
MLKEM768-ECDH-P256-SHA3-256) against implementations other than this library. `CompositeKemTests.cs`
decapsulates each vector's ciphertext with this library and expects the vector's shared secret.

Each file has the shape of the IETF draft's `testvectors.json`: a `tests` array whose entries hold
the raw composite encapsulation key `ek` (the ML-KEM-768 encapsulation key, then the uncompressed
P-256 point), the raw composite decapsulation key `dk` (the 64-byte ML-KEM seed, then the RFC 5915
`ECPrivateKey`), a ciphertext `c` and its shared secret `k`, all base64.

| File | Source |
|---|---|
| `mlkem768-p256-dotnet11.json` | Three vectors made by .NET 11.0.1's `System.Security.Cryptography.CompositeMLKem` (`CompositeMLKemAlgorithm.MLKem768WithECDiffieHellmanP256`) on Windows 11: a fresh key, `ExportEncapsulationKey`, `ExportDecapsulationKey` and one `Encapsulate` each. |

The draft's own published vector lives in `CompositeKemTests.cs`.

Do **not** regenerate or edit these files: each vector is random, so a regenerated file would test
nothing new and would hide a change in this library's output. Add a new file for new vectors.
The keys are throwaway test values, not secrets.
