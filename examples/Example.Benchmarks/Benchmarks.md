# Benchmark Results - Raw Data

This document contains the complete historical record of benchmark runs for the Serilog.Sinks.File.Encrypt project.

**For performance analysis and recommendations, see [README.md](./README.md)**

## Important Note on Buffered Results

⚠️ **Data Loss Risk with Buffered Writes:**  
The benchmarks show excellent performance with `buffered: true`, but be aware that buffered writes combined with encryption carry a risk of data loss if the application crashes before flushing. Encryption requires finalizing blocks, so unflushed buffered data cannot be recovered.

**Always use `Log.CloseAndFlush()` in production applications before shutdown.**

---

## Table of Contents

- [Encrypted Stream Benchmarks](#encrypted-stream-benchmarks)
- [Serilog File Sink Benchmarks](#serilog-file-sink-benchmarks)
- [Simulated Scenario Benchmarks](#simulated-scenario-benchmarks)
  - [Web API Request Simulation](#web-api-request-simulation)
  - [Background Worker Simulation](#background-worker-simulation)
- [Session Establishment Benchmarks](#session-establishment-benchmarks)

Every section lists its runs oldest first. The newest run (7.0.0, 2026-12-22) is the last
subsection of each suite.

**Machine state of the 7.0.0 run:** all other applications were closed before the run, and all five
suites ran back to back in one sitting of about 45 minutes. CPU load was not sampled.

---

## Results

### Encrypted Stream Benchmarks

#### Original: AES-CBC no Escaping

Run 1:

| Method                     | BufferSize |         Mean |      Error |     StdDev |    Ratio | RatioSD |   Gen0 |   Gen1 | Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-----------:|-----------:|---------:|--------:|-------:|-------:|----------:|------------:|
| PlainMemoryStreamWrite     | 512        |     20.16 ns |   0.271 ns |   0.254 ns |     1.00 |    0.02 | 0.0105 |      - |     528 B |        1.00 |
| EncryptedMemoryStreamWrite | 512        | 26,535.12 ns |  79.309 ns |  66.226 ns | 1,316.39 |   16.29 | 0.0916 |      - |    5376 B |       10.18 |
|                            |            |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite     | 1024       |     29.58 ns |   0.603 ns |   0.718 ns |     1.00 |    0.03 | 0.0191 |      - |     960 B |        1.00 |
| EncryptedMemoryStreamWrite | 1024       | 27,212.37 ns | 339.388 ns | 317.464 ns |   920.45 |   24.15 | 0.1526 |      - |    9176 B |        9.56 |
|                            |            |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite     | 2048       |     54.55 ns |   1.118 ns |   1.639 ns |     1.00 |    0.04 | 0.0408 | 0.0001 |    2048 B |        1.00 |
| EncryptedMemoryStreamWrite | 2048       | 27,983.58 ns | 135.664 ns | 120.263 ns |   513.42 |   15.09 | 0.2747 |      - |   13992 B |        6.83 |

Run 2:

| Method                     | BufferSize |         Mean |      Error |     StdDev |    Ratio | RatioSD |   Gen0 |   Gen1 | Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-----------:|-----------:|---------:|--------:|-------:|-------:|----------:|------------:|
| PlainMemoryStreamWrite     | 512        |     23.84 ns |   0.495 ns |   0.530 ns |     1.00 |    0.03 | 0.0105 |      - |     528 B |        1.00 |
| EncryptedMemoryStreamWrite | 512        | 26,581.70 ns |  68.580 ns |  57.267 ns | 1,115.64 |   24.39 | 0.0916 |      - |    5504 B |       10.42 |
|                            |            |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite     | 1024       |     34.90 ns |   0.713 ns |   0.821 ns |     1.00 |    0.03 | 0.0191 |      - |     960 B |        1.00 |
| EncryptedMemoryStreamWrite | 1024       | 27,227.10 ns | 118.212 ns | 104.792 ns |   780.61 |   18.12 | 0.1831 |      - |    9304 B |        9.69 |
|                            |            |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite     | 2048       |     62.74 ns |   1.272 ns |   2.358 ns |     1.00 |    0.05 | 0.0408 | 0.0001 |    2048 B |        1.00 |
| EncryptedMemoryStreamWrite | 2048       | 28,190.59 ns |  99.900 ns |  88.559 ns |   449.90 |   16.43 | 0.2747 |      - |   14120 B |        6.89 |

#### Refactored: AES-GCM /w Escaping

Run 1:

| Method                     | BufferSize |         Mean |        Error |       StdDev |    Ratio |  RatioSD |       Gen0 |  Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-------------:|-------------:|---------:|---------:|-----------:|-----------:|------------:|
| **PlainMemoryStreamWrite** | **512**    | **24.08 ns** | **0.121 ns** | **0.101 ns** | **1.00** | **0.01** | **0.0105** |  **528 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 512        | 38,664.38 ns |    77.790 ns |    72.764 ns | 1,605.36 |     7.12 |     0.0610 |     4496 B |        8.52 |
|                            |            |              |              |              |          |          |            |            |             |
| **PlainMemoryStreamWrite** | **1024**   | **32.62 ns** | **0.164 ns** | **0.153 ns** | **1.00** | **0.01** | **0.0191** |  **960 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 1024       | 38,658.60 ns |    30.808 ns |    28.818 ns | 1,185.19 |     5.48 |     0.0610 |     5024 B |        5.23 |
|                            |            |              |              |              |          |          |            |            |             |
| **PlainMemoryStreamWrite** | **2048**   | **57.80 ns** | **0.290 ns** | **0.257 ns** | **1.00** | **0.01** | **0.0404** | **2032 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 2048       | 38,926.02 ns |   104.531 ns |    97.779 ns |   673.51 |     3.33 |     0.1221 |     7200 B |        3.54 |

Run 2:

| Method                     | BufferSize |         Mean |        Error |       StdDev |    Ratio |  RatioSD |       Gen0 |       Gen1 |  Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-------------:|-------------:|---------:|---------:|-----------:|-----------:|-----------:|------------:|
| **PlainMemoryStreamWrite** | **512**    | **23.39 ns** | **0.067 ns** | **0.059 ns** | **1.00** | **0.00** | **0.0105** |      **-** |  **528 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 512        | 38,479.93 ns |    62.861 ns |    55.724 ns | 1,645.29 |     4.64 |     0.0610 |          - |     4496 B |        8.52 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **1024**   | **31.87 ns** | **0.156 ns** | **0.145 ns** | **1.00** | **0.01** | **0.0191** |      **-** |  **960 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 1024       | 38,579.88 ns |    49.957 ns |    44.286 ns | 1,210.61 |     5.51 |     0.0610 |          - |     5024 B |        5.23 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **2048**   | **57.97 ns** | **0.175 ns** | **0.155 ns** | **1.00** | **0.00** | **0.0408** | **0.0001** | **2048 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 2048       | 38,903.03 ns |    48.255 ns |    42.776 ns |   671.14 |     1.88 |     0.1221 |          - |     7200 B |        3.52 |

#### Refactored: AES-GCM w/o Escaping

Run 1:

| Method                     | BufferSize |         Mean |        Error |       StdDev |    Ratio |  RatioSD |       Gen0 |       Gen1 |  Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-------------:|-------------:|---------:|---------:|-----------:|-----------:|-----------:|------------:|
| **PlainMemoryStreamWrite** | **512**    | **23.20 ns** | **0.051 ns** | **0.048 ns** | **1.00** | **0.00** | **0.0105** |      **-** |  **528 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 512        | 13,592.41 ns |    18.290 ns |    17.109 ns |   585.98 |     1.37 |     0.0458 |          - |     3016 B |        5.71 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **1024**   | **32.41 ns** | **0.096 ns** | **0.090 ns** | **1.00** | **0.00** | **0.0191** |      **-** |  **960 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 1024       | 13,669.05 ns |    29.925 ns |    27.992 ns |   421.76 |     1.41 |     0.0610 |          - |     3568 B |        3.72 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **2048**   | **57.97 ns** | **0.134 ns** | **0.125 ns** | **1.00** | **0.00** | **0.0408** | **0.0001** | **2048 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 2048       | 13,872.49 ns |    19.956 ns |    16.664 ns |   239.29 |     0.57 |     0.1068 |          - |     5752 B |        2.81 |

Run 2:

| Method                     | BufferSize |         Mean |        Error |       StdDev |    Ratio |  RatioSD |       Gen0 |       Gen1 |  Allocated | Alloc Ratio |
|----------------------------|------------|-------------:|-------------:|-------------:|---------:|---------:|-----------:|-----------:|-----------:|------------:|
| **PlainMemoryStreamWrite** | **512**    | **23.31 ns** | **0.054 ns** | **0.051 ns** | **1.00** | **0.00** | **0.0105** |      **-** |  **528 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 512        | 13,600.19 ns |    42.163 ns |    37.376 ns |   583.49 |     1.98 |     0.0458 |          - |     3016 B |        5.71 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **1024**   | **31.88 ns** | **0.108 ns** | **0.101 ns** | **1.00** | **0.00** | **0.0190** |      **-** |  **952 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 1024       | 13,706.63 ns |    16.332 ns |    15.277 ns |   429.95 |     1.40 |     0.0610 |          - |     3576 B |        3.76 |
|                            |            |              |              |              |          |          |            |            |            |             |
| **PlainMemoryStreamWrite** | **2048**   | **58.22 ns** | **0.211 ns** | **0.197 ns** | **1.00** | **0.00** | **0.0408** | **0.0001** | **2048 B** |    **1.00** |
| EncryptedMemoryStreamWrite | 2048       | 13,946.36 ns |    20.492 ns |    19.168 ns |   239.56 |     0.85 |     0.1068 |          - |     5752 B |        2.81 |

#### v2 format: AES-GCM + AAD + seal (v6.0.0)

Run (2026-07-03, branch `feature/83-v2-format`, BenchmarkDotNet v0.14.0, Windows 11, .NET 8.0.28):

> ⚠️ Different machine than the earlier eras — compare **ratios**, not absolute times. Each frame now
> binds 41 bytes of associated data; each `LogWriter` construction also derives the seal nonce.

| Method                  | BufferSize | Mean         | Error      | StdDev     | Ratio  | RatioSD | Gen0   | Gen1   | Allocated | Alloc Ratio |
|------------------------ |----------- |-------------:|-----------:|-----------:|-------:|--------:|-------:|-------:|----------:|------------:|
| PlainMemoryStreamWrite  | 512        |     26.92 ns |   0.557 ns |   0.975 ns |   1.00 |    0.05 | 0.0105 |      - |     528 B |        1.00 |
| EncryptedLogStreamWrite | 512        | 14,599.75 ns | 210.698 ns | 175.942 ns | 543.00 |   20.10 | 0.0610 |      - |    3064 B |        5.80 |
|                         |            |              |            |            |        |         |        |        |           |             |
| PlainMemoryStreamWrite  | 1024       |     37.97 ns |   0.734 ns |   1.595 ns |   1.00 |    0.06 | 0.0190 |      - |     952 B |        1.00 |
| EncryptedLogStreamWrite | 1024       | 14,883.68 ns | 205.799 ns | 192.505 ns | 392.69 |   16.55 | 0.1068 |      - |    5464 B |        5.74 |
|                         |            |              |            |            |        |         |        |        |           |             |
| PlainMemoryStreamWrite  | 2048       |     70.68 ns |   1.466 ns |   4.158 ns |   1.00 |    0.08 | 0.0408 | 0.0001 |    2048 B |        1.00 |
| EncryptedLogStreamWrite | 2048       | 15,216.53 ns | 202.595 ns | 189.508 ns | 215.99 |   12.38 | 0.1678 |      - |    8664 B |        4.23 |

This benchmark creates a new `LogWriter` per operation, so it measures **per-session setup** (RSA-OAEP
key wrap dominates the ~14–15 μs) plus one frame — not steady-state frame throughput. Comparable to the
prior AES-GCM era (~13.6–13.9 μs on faster hardware); the AAD adds no measurable per-frame cost.

#### v2 and v3 formats: RSA-3072 and ML-KEM-768 keys (7.0.0)

Run (2026-12-22, pre-release 7.0.0 code, BenchmarkDotNet v0.15.8, Windows 11 24H2 build 26100,
AMD Ryzen 7 7800X3D, .NET SDK 10.0.405 with .NET 10.0.16; all other applications closed). Each
row uses an RSA-3072 key (v2 format) or an ML-KEM-768 key (v3 format), generated in memory at setup.
This run moved from .NET 8 to .NET 10, so compare **ratios** with earlier eras, not absolute times.

| Method                  | BufferSize | Key      | Mean         | Error      | StdDev     | Ratio    | RatioSD | Gen0   | Gen1   | Allocated | Alloc Ratio |
|------------------------ |----------- |--------- |-------------:|-----------:|-----------:|---------:|--------:|-------:|-------:|----------:|------------:|
| PlainMemoryStreamWrite  | 512        | Rsa3072  |     20.36 ns |   0.194 ns |   0.162 ns |     1.00 |    0.01 | 0.0105 |      - |     528 B |        1.00 |
| EncryptedLogStreamWrite | 512        | Rsa3072  | 27,840.01 ns |  77.375 ns |  68.591 ns | 1,367.64 |   10.98 | 0.0916 |      - |    4608 B |        8.73 |
|                         |            |          |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite  | 512        | MLKem768 |     19.96 ns |   0.052 ns |   0.046 ns |     1.00 |    0.00 | 0.0105 |      - |     528 B |        1.00 |
| EncryptedLogStreamWrite | 512        | MLKem768 | 32,113.82 ns | 130.577 ns | 122.142 ns | 1,609.07 |    6.93 | 0.1221 |      - |    7016 B |       13.29 |
|                         |            |          |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite  | 1024       | Rsa3072  |     28.90 ns |   0.187 ns |   0.166 ns |     1.00 |    0.01 | 0.0191 |      - |     960 B |        1.00 |
| EncryptedLogStreamWrite | 1024       | Rsa3072  | 27,845.55 ns |  46.299 ns |  43.308 ns |   963.50 |    5.51 | 0.0916 |      - |    4608 B |        4.80 |
|                         |            |          |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite  | 1024       | MLKem768 |     28.53 ns |   0.156 ns |   0.146 ns |     1.00 |    0.01 | 0.0191 |      - |     960 B |        1.00 |
| EncryptedLogStreamWrite | 1024       | MLKem768 | 32,097.76 ns | 125.664 ns | 117.546 ns | 1,125.25 |    6.83 | 0.1221 |      - |    7016 B |        7.31 |
|                         |            |          |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite  | 2048       | Rsa3072  |     52.67 ns |   0.270 ns |   0.252 ns |     1.00 |    0.01 | 0.0408 | 0.0001 |    2048 B |        1.00 |
| EncryptedLogStreamWrite | 2048       | Rsa3072  | 28,348.85 ns |  79.961 ns |  74.795 ns |   538.28 |    2.85 | 0.1831 |      - |   10056 B |        4.91 |
|                         |            |          |              |            |            |          |         |        |        |           |             |
| PlainMemoryStreamWrite  | 2048       | MLKem768 |     53.65 ns |   0.935 ns |   1.638 ns |     1.00 |    0.04 | 0.0408 | 0.0001 |    2048 B |        1.00 |
| EncryptedLogStreamWrite | 2048       | MLKem768 | 32,499.07 ns | 114.267 ns | 106.886 ns |   606.26 |   17.34 | 0.1831 | 0.0610 |   11648 B |        5.69 |

This benchmark still creates a new `LogWriter` per operation, so each row is one session setup plus one
frame. The RSA-3072 rows (~27.8 μs) are about twice the v6.0.0 rows. This run uses a 3072-bit key; the
v6.0.0 run did not record its key size, but its ~14.6 μs is close to this run's RSA-2048 first-event
write (13.9 μs, see [Session Establishment](#session-establishment-benchmarks)). ML-KEM-768 takes
~32.1 μs and allocates ~2.4 KB more per session for its larger header. Neither key changes the frames,
which are the same AES-256-GCM frames in both formats.

### Serilog File Sink Benchmarks

#### Original: AES-CBC no Escaping

Run 1:

| Method                    | LogEntryCount | MessageSize |        Mean |     Error |      StdDev |      Median | Ratio | RatioSD | Completed Work Items | Lock Contentions |      Gen0 |      Gen1 |      Gen2 |   Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|------------:|----------:|------------:|------------:|------:|--------:|---------------------:|-----------------:|----------:|----------:|----------:|------------:|------------:|
| LogWithoutEncryption      | 100           | Large       |    887.4 us |   8.24 us |     6.43 us |    887.2 us |  1.00 |    0.01 |                    - |                - |    3.9063 |         - |         - |   235.19 KB |        1.00 |
| LogWithEncryption         | 100           | Large       |    938.1 us |  18.59 us |    37.98 us |    924.2 us |  1.06 |    0.04 |                    - |                - |    7.8125 |         - |         - |   462.16 KB |        1.97 |
| LogWithEncryptionBuffered | 100           | Large       |    634.9 us |  15.52 us |    44.03 us |    615.8 us |  0.72 |    0.05 |                    - |                - |    7.8125 |         - |         - |   420.49 KB |        1.79 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 100           | Medium      |    714.6 us |  12.83 us |    17.98 us |    707.2 us |  1.00 |    0.03 |                    - |                - |         - |         - |         - |    75.13 KB |        1.00 |
| LogWithEncryption         | 100           | Medium      |    745.0 us |  16.90 us |    47.11 us |    738.2 us |  1.04 |    0.07 |                    - |                - |    1.9531 |         - |         - |   162.25 KB |        2.16 |
| LogWithEncryptionBuffered | 100           | Medium      |    525.0 us |  11.15 us |    29.18 us |    522.1 us |  0.74 |    0.04 |                    - |                - |    1.9531 |         - |         - |   137.08 KB |        1.82 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 100           | Small       |    674.3 us |  13.26 us |    20.64 us |    677.4 us |  1.00 |    0.04 |                    - |                - |         - |         - |         - |    28.17 KB |        1.00 |
| LogWithEncryption         | 100           | Small       |    665.1 us |  11.17 us |     9.33 us |    664.9 us |  0.99 |    0.03 |                    - |                - |    1.9531 |         - |         - |   107.49 KB |        3.82 |
| LogWithEncryptionBuffered | 100           | Small       |    466.1 us |  17.86 us |    51.24 us |    447.7 us |  0.69 |    0.08 |                    - |                - |    0.9766 |         - |         - |    66.14 KB |        2.35 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Large       |  5,056.6 us | 133.51 us |   380.92 us |  4,915.2 us |  1.01 |    0.10 |                    - |                - |   31.2500 |         - |         - |  2225.83 KB |        1.00 |
| LogWithEncryption         | 1000          | Large       |  5,729.4 us | 113.12 us |   165.81 us |  5,679.7 us |  1.14 |    0.09 |                    - |                - |   78.1250 |         - |         - |  4372.42 KB |        1.96 |
| LogWithEncryptionBuffered | 1000          | Large       |  3,072.2 us |  61.29 us |   156.00 us |  3,038.0 us |  0.61 |    0.05 |                    - |                - |  398.4375 |  398.4375 |  398.4375 |  3706.82 KB |        1.67 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Medium      |  3,571.9 us |  51.31 us |    40.06 us |  3,568.3 us |  1.00 |    0.02 |                    - |                - |         - |         - |         - |   652.51 KB |        1.00 |
| LogWithEncryption         | 1000          | Medium      |  4,003.8 us |  78.71 us |   117.81 us |  3,975.5 us |  1.12 |    0.03 |                    - |                - |   23.4375 |         - |         - |  1400.58 KB |        2.15 |
| LogWithEncryptionBuffered | 1000          | Medium      |  1,393.1 us |  27.83 us |    21.73 us |  1,387.6 us |  0.39 |    0.01 |                    - |                - |  164.0625 |  164.0625 |  164.0625 |  1320.53 KB |        2.02 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Small       |  3,294.8 us |  65.04 us |   149.44 us |  3,239.3 us |  1.00 |    0.06 |                    - |                - |         - |         - |         - |   168.74 KB |        1.00 |
| LogWithEncryption         | 1000          | Small       |  3,444.5 us |  68.68 us |   110.90 us |  3,392.6 us |  1.05 |    0.06 |                    - |                - |   15.6250 |         - |         - |   838.71 KB |        4.97 |
| LogWithEncryptionBuffered | 1000          | Small       |    774.9 us |  14.97 us |    15.38 us |    772.0 us |  0.24 |    0.01 |                    - |                - |    5.8594 |    1.9531 |         - |   371.58 KB |        2.20 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Large       | 42,536.1 us | 250.25 us |   208.97 us | 42,461.6 us |  1.00 |    0.01 |                    - |                - |  375.0000 |         - |         - | 22265.07 KB |        1.00 |
| LogWithEncryption         | 10000         | Large       | 49,943.2 us | 514.15 us |   429.34 us | 49,869.4 us |  1.17 |    0.01 |                    - |                - |  800.0000 |         - |         - | 43607.71 KB |        1.96 |
| LogWithEncryptionBuffered | 10000         | Large       | 26,868.4 us | 527.66 us | 1,147.08 us | 26,323.2 us |  0.63 |    0.03 |                    - |                - | 1312.5000 | 1000.0000 | 1000.0000 |  43123.3 KB |        1.94 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Medium      | 30,448.2 us | 383.75 us |   320.45 us | 30,350.5 us |  1.00 |    0.01 |                    - |                - |  125.0000 |         - |         - |  6558.79 KB |        1.00 |
| LogWithEncryption         | 10000         | Medium      | 35,132.9 us | 571.50 us |   506.62 us | 34,990.2 us |  1.15 |    0.02 |                    - |                - |  266.6667 |         - |         - | 14057.19 KB |        2.14 |
| LogWithEncryptionBuffered | 10000         | Medium      |  9,269.4 us | 167.43 us |   148.42 us |  9,199.9 us |  0.30 |    0.01 |                    - |                - | 1171.8750 | 1046.8750 | 1046.8750 | 12086.89 KB |        1.84 |
|                           |               |             |             |           |             |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Small       | 25,694.5 us | 134.40 us |   112.23 us | 25,699.6 us |  1.00 |    0.01 |                    - |                - |         - |         - |         - |  1575.05 KB |        1.00 |
| LogWithEncryption         | 10000         | Small       | 30,024.4 us | 302.90 us |   283.34 us | 29,895.5 us |  1.17 |    0.01 |                    - |                - |  156.2500 |         - |         - |  8151.39 KB |        5.18 |
| LogWithEncryptionBuffered | 10000         | Small       |  4,448.4 us |  35.11 us |    29.32 us |  4,442.0 us |  0.17 |    0.00 |                    - |                - |  742.1875 |  742.1875 |  742.1875 |  4227.42 KB |        2.68 |

Run 2:

| Method                    | LogEntryCount | MessageSize |        Mean |     Error |    StdDev |      Median | Ratio | RatioSD | Completed Work Items | Lock Contentions |      Gen0 |      Gen1 |      Gen2 |   Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|------------:|----------:|----------:|------------:|------:|--------:|---------------------:|-----------------:|----------:|----------:|----------:|------------:|------------:|
| LogWithoutEncryption      | 100           | Large       |    902.5 us |  16.65 us |  13.90 us |    896.1 us |  1.00 |    0.02 |                    - |                - |    3.9063 |         - |         - |   235.19 KB |        1.00 |
| LogWithEncryption         | 100           | Large       |    923.2 us |  18.02 us |  18.50 us |    920.9 us |  1.02 |    0.03 |                    - |                - |    7.8125 |         - |         - |   462.16 KB |        1.97 |
| LogWithEncryptionBuffered | 100           | Large       |    628.5 us |  12.59 us |  33.37 us |    618.7 us |  0.70 |    0.04 |                    - |                - |    7.8125 |         - |         - |    420.5 KB |        1.79 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 100           | Medium      |    748.7 us |  13.47 us |  14.98 us |    747.1 us |  1.00 |    0.03 |                    - |                - |         - |         - |         - |    75.13 KB |        1.00 |
| LogWithEncryption         | 100           | Medium      |    715.2 us |   9.69 us |   8.10 us |    712.0 us |  0.96 |    0.02 |                    - |                - |    1.9531 |         - |         - |   162.26 KB |        2.16 |
| LogWithEncryptionBuffered | 100           | Medium      |    517.3 us |  24.02 us |  63.69 us |    495.3 us |  0.69 |    0.09 |                    - |                - |    1.9531 |         - |         - |   137.15 KB |        1.83 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 100           | Small       |    706.5 us |   9.90 us |   8.27 us |    706.7 us |  1.00 |    0.02 |                    - |                - |         - |         - |         - |    28.12 KB |        1.00 |
| LogWithEncryption         | 100           | Small       |    781.0 us |  25.95 us |  73.61 us |    767.8 us |  1.11 |    0.10 |                    - |                - |    1.9531 |         - |         - |   107.48 KB |        3.82 |
| LogWithEncryptionBuffered | 100           | Small       |    555.3 us |  20.24 us |  57.09 us |    540.7 us |  0.79 |    0.08 |                    - |                - |    0.9766 |         - |         - |    66.15 KB |        2.35 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Large       |  5,237.8 us | 113.95 us | 330.60 us |  5,229.8 us |  1.00 |    0.09 |                    - |                - |   31.2500 |         - |         - |  2225.85 KB |        1.00 |
| LogWithEncryption         | 1000          | Large       |  6,110.6 us | 135.84 us | 371.87 us |  5,978.7 us |  1.17 |    0.10 |                    - |                - |   78.1250 |         - |         - |  4372.42 KB |        1.96 |
| LogWithEncryptionBuffered | 1000          | Large       |  3,345.9 us |  72.12 us | 194.98 us |  3,313.2 us |  0.64 |    0.05 |                    - |                - |  398.4375 |  398.4375 |  398.4375 |  3706.82 KB |        1.67 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Medium      |  3,887.0 us |  81.49 us | 229.84 us |  3,812.2 us |  1.00 |    0.08 |                    - |                - |         - |         - |         - |   652.49 KB |        1.00 |
| LogWithEncryption         | 1000          | Medium      |  4,248.6 us |  77.82 us | 183.43 us |  4,206.5 us |  1.10 |    0.08 |                    - |                - |   23.4375 |         - |         - |  1400.58 KB |        2.15 |
| LogWithEncryptionBuffered | 1000          | Medium      |  1,482.9 us |  39.58 us | 105.64 us |  1,462.3 us |  0.38 |    0.03 |                    - |                - |  164.0625 |  164.0625 |  164.0625 |  1320.53 KB |        2.02 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 1000          | Small       |  3,131.1 us |  56.46 us |  52.81 us |  3,115.9 us |  1.00 |    0.02 |                    - |                - |         - |         - |         - |   168.74 KB |        1.00 |
| LogWithEncryption         | 1000          | Small       |  3,453.1 us |  53.71 us |  47.61 us |  3,443.9 us |  1.10 |    0.02 |                    - |                - |   15.6250 |         - |         - |   838.76 KB |        4.97 |
| LogWithEncryptionBuffered | 1000          | Small       |    768.4 us |   6.87 us |   7.64 us |    767.8 us |  0.25 |    0.00 |                    - |                - |    3.9063 |         - |         - |   371.58 KB |        2.20 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Large       | 42,244.9 us | 421.87 us | 394.61 us | 42,231.1 us |  1.00 |    0.01 |                    - |                - |  400.0000 |         - |         - |  22265.1 KB |        1.00 |
| LogWithEncryption         | 10000         | Large       | 50,063.2 us | 445.56 us | 394.98 us | 49,973.8 us |  1.19 |    0.01 |                    - |                - |  800.0000 |         - |         - | 43607.71 KB |        1.96 |
| LogWithEncryptionBuffered | 10000         | Large       | 26,469.6 us | 419.19 us | 392.11 us | 26,381.0 us |  0.63 |    0.01 |                    - |                - | 1312.5000 | 1000.0000 | 1000.0000 | 43123.31 KB |        1.94 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Medium      | 30,301.9 us | 347.69 us | 290.34 us | 30,133.7 us |  1.00 |    0.01 |                    - |                - |  125.0000 |         - |         - |  6558.78 KB |        1.00 |
| LogWithEncryption         | 10000         | Medium      | 34,858.6 us | 153.81 us | 120.09 us | 34,896.0 us |  1.15 |    0.01 |                    - |                - |  266.6667 |         - |         - | 14057.19 KB |        2.14 |
| LogWithEncryptionBuffered | 10000         | Medium      |  9,327.5 us | 177.33 us | 182.10 us |  9,330.9 us |  0.31 |    0.01 |                    - |                - | 1171.8750 | 1046.8750 | 1046.8750 | 12087.18 KB |        1.84 |
|                           |               |             |             |           |           |             |       |         |                      |                  |           |           |           |             |             |
| LogWithoutEncryption      | 10000         | Small       | 26,457.8 us | 511.60 us | 647.01 us | 26,089.8 us |  1.00 |    0.03 |                    - |                - |   31.2500 |         - |         - |  1575.01 KB |        1.00 |
| LogWithEncryption         | 10000         | Small       | 30,260.0 us | 206.22 us | 172.20 us | 30,234.8 us |  1.14 |    0.03 |                    - |                - |  156.2500 |         - |         - |  8151.39 KB |        5.18 |
| LogWithEncryptionBuffered | 10000         | Small       |  4,415.2 us |  66.52 us |  51.93 us |  4,407.0 us |  0.17 |    0.00 |                    - |                - |  742.1875 |  742.1875 |  742.1875 |   4227.5 KB |        2.68 |

#### Refactored: AES-GCM /w Escaping

Run 1:

| Method                    | LogEntryCount | MessageSize |            Mean |         Error |        StdDev |          Median |    Ratio |  RatioSD | Completed Work Items | Lock Contentions |         Gen0 |       Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|----------------:|--------------:|--------------:|----------------:|---------:|---------:|---------------------:|-----------------:|-------------:|----------------:|------------:|
| **LogWithoutEncryption**  | **100**       | **Large**   |    **739.2 μs** |   **5.70 μs** |   **4.76 μs** |    **739.1 μs** | **1.00** | **0.01** |                **-** |            **-** |   **3.9063** |   **235.19 KB** |    **1.00** |
| LogWithEncryption         | 100           | Large       |        778.7 μs |      15.38 μs |      30.72 μs |        764.3 μs |     1.05 |     0.04 |                    - |                - |       3.9063 |       251.78 KB |        1.07 |
| LogWithEncryptionBuffered | 100           | Large       |        604.9 μs |      12.05 μs |      33.79 μs |        602.8 μs |     0.82 |     0.05 |                    - |                - |       3.9063 |       250.09 KB |        1.06 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **100**       | **Medium**  |    **601.1 μs** |   **8.66 μs** |   **7.68 μs** |    **600.7 μs** | **1.00** | **0.02** |                **-** |            **-** |   **0.9766** |    **75.13 KB** |    **1.00** |
| LogWithEncryption         | 100           | Medium      |        607.3 μs |       3.62 μs |       3.02 μs |        607.1 μs |     1.01 |     0.01 |                    - |                - |            - |        91.72 KB |        1.22 |
| LogWithEncryptionBuffered | 100           | Medium      |        391.6 μs |       7.06 μs |       8.67 μs |        389.3 μs |     0.65 |     0.02 |                    - |                - |       0.9766 |         92.1 KB |        1.23 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **100**       | **Small**   |    **568.2 μs** |  **10.96 μs** |  **12.18 μs** |    **568.3 μs** | **1.00** | **0.03** |                **-** |            **-** |        **-** |    **28.14 KB** |    **1.00** |
| LogWithEncryption         | 100           | Small       |        559.8 μs |       8.00 μs |       6.68 μs |        558.0 μs |     0.99 |     0.02 |                    - |                - |            - |         44.7 KB |        1.59 |
| LogWithEncryptionBuffered | 100           | Small       |        349.7 μs |       5.38 μs |       4.20 μs |        350.1 μs |     0.62 |     0.01 |                    - |                - |            - |        44.82 KB |        1.59 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Large**   |  **4,153.8 μs** |  **37.08 μs** |  **32.87 μs** |  **4,151.8 μs** | **1.00** | **0.01** |                **-** |            **-** |  **31.2500** |  **2225.83 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Large       |      4,512.2 μs |      18.05 μs |      15.07 μs |      4,505.9 μs |     1.09 |     0.01 |                    - |                - |      31.2500 |      2270.59 KB |        1.02 |
| LogWithEncryptionBuffered | 1000          | Large       |      2,623.5 μs |      23.40 μs |      19.54 μs |      2,621.5 μs |     0.63 |     0.01 |                    - |                - |      39.0625 |      2253.26 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Medium**  |  **2,949.4 μs** |  **20.52 μs** |  **17.14 μs** |  **2,953.9 μs** | **1.00** | **0.01** |                **-** |            **-** |   **7.8125** |   **652.49 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Medium      |      3,229.1 μs |      10.61 μs |       8.86 μs |      3,226.8 μs |     1.09 |     0.01 |                    - |                - |       7.8125 |       697.21 KB |        1.07 |
| LogWithEncryptionBuffered | 1000          | Medium      |      1,145.2 μs |      11.29 μs |       9.43 μs |      1,146.1 μs |     0.39 |     0.00 |                    - |                - |      11.7188 |       673.45 KB |        1.03 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Small**   |  **2,584.5 μs** |  **30.46 μs** |  **28.50 μs** |  **2,573.9 μs** | **1.00** | **0.02** |                **-** |            **-** |        **-** |   **168.76 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Small       |      2,843.8 μs |      16.65 μs |      13.00 μs |      2,845.6 μs |     1.10 |     0.01 |                    - |                - |            - |       213.52 KB |        1.27 |
| LogWithEncryptionBuffered | 1000          | Small       |        712.3 μs |      14.15 μs |      19.36 μs |        703.0 μs |     0.28 |     0.01 |                    - |                - |       1.9531 |       187.11 KB |        1.11 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Large**   | **38,731.7 μs** | **270.44 μs** | **239.74 μs** | **38,642.1 μs** | **1.00** | **0.01** |                **-** |            **-** | **375.0000** | **22265.07 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Large       |     41,800.5 μs |     198.49 μs |     165.75 μs |     41,858.1 μs |     1.08 |     0.01 |                    - |                - |     416.6667 |     22591.49 KB |        1.01 |
| LogWithEncryptionBuffered | 10000         | Large       |     22,603.5 μs |     237.17 μs |     221.85 μs |     22,666.6 μs |     0.58 |     0.01 |                    - |                - |     437.5000 |     22418.27 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Medium**  | **26,325.8 μs** |  **79.64 μs** |  **62.18 μs** | **26,311.5 μs** | **1.00** | **0.00** |                **-** |            **-** | **125.0000** |  **6558.78 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Medium      |     29,624.2 μs |      83.19 μs |      64.95 μs |     29,636.9 μs |     1.13 |     0.00 |                    - |                - |     125.0000 |      6884.88 KB |        1.05 |
| LogWithEncryptionBuffered | 10000         | Medium      |      8,444.4 μs |      41.58 μs |      34.72 μs |      8,439.1 μs |     0.32 |     0.00 |                    - |                - |     125.0000 |       6619.6 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |                      |                  |              |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Small**   | **22,458.7 μs** | **164.13 μs** | **137.05 μs** | **22,445.4 μs** | **1.00** | **0.01** |                **-** |            **-** |  **31.2500** |  **1575.01 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Small       |     25,642.8 μs |      87.40 μs |      77.48 μs |     25,640.4 μs |     1.14 |     0.01 |                    - |                - |      31.2500 |      1901.09 KB |        1.21 |
| LogWithEncryptionBuffered | 10000         | Small       |      4,137.7 μs |      52.08 μs |      48.71 μs |      4,125.3 μs |     0.18 |     0.00 |                    - |                - |      31.2500 |      1609.93 KB |        1.02 |

Run 2:

| Method                    | LogEntryCount | MessageSize |            Mean |         Error |        StdDev |          Median |    Ratio |  RatioSD |         Gen0 | Completed Work Items | Lock Contentions |       Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|----------------:|--------------:|--------------:|----------------:|---------:|---------:|-------------:|---------------------:|-----------------:|----------------:|------------:|
| **LogWithoutEncryption**  | **100**       | **Large**   |    **743.7 μs** |   **3.35 μs** |   **2.62 μs** |    **743.9 μs** | **1.00** | **0.00** |   **3.9063** |                **-** |            **-** |   **235.19 KB** |    **1.00** |
| LogWithEncryption         | 100           | Large       |        764.7 μs |      11.30 μs |      12.09 μs |        761.2 μs |     1.03 |     0.02 |       3.9063 |                    - |                - |       251.85 KB |        1.07 |
| LogWithEncryptionBuffered | 100           | Large       |        592.3 μs |      11.55 μs |      24.61 μs |        579.3 μs |     0.80 |     0.03 |       3.9063 |                    - |                - |       250.09 KB |        1.06 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Medium**  |    **588.5 μs** |   **7.76 μs** |   **7.62 μs** |    **588.7 μs** | **1.00** | **0.02** |        **-** |                **-** |            **-** |    **75.16 KB** |    **1.00** |
| LogWithEncryption         | 100           | Medium      |        636.1 μs |      12.68 μs |      28.09 μs |        623.6 μs |     1.08 |     0.05 |            - |                    - |                - |        91.72 KB |        1.22 |
| LogWithEncryptionBuffered | 100           | Medium      |        386.2 μs |       7.55 μs |       6.31 μs |        384.2 μs |     0.66 |     0.01 |       0.9766 |                    - |                - |         92.1 KB |        1.23 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Small**   |    **582.9 μs** |  **11.07 μs** |   **9.24 μs** |    **579.0 μs** | **1.00** | **0.02** |        **-** |                **-** |            **-** |    **28.11 KB** |    **1.00** |
| LogWithEncryption         | 100           | Small       |        564.9 μs |       3.85 μs |       3.41 μs |        564.3 μs |     0.97 |     0.02 |            - |                    - |                - |        44.77 KB |        1.59 |
| LogWithEncryptionBuffered | 100           | Small       |        353.7 μs |       6.67 μs |       6.85 μs |        353.2 μs |     0.61 |     0.01 |            - |                    - |                - |         44.9 KB |        1.60 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Large**   |  **4,140.3 μs** |  **55.71 μs** |  **52.11 μs** |  **4,136.9 μs** | **1.00** | **0.02** |  **31.2500** |                **-** |            **-** |  **2225.83 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Large       |      4,449.5 μs |      49.80 μs |      44.14 μs |      4,453.1 μs |     1.07 |     0.02 |      31.2500 |                    - |                - |      2270.59 KB |        1.02 |
| LogWithEncryptionBuffered | 1000          | Large       |      2,628.8 μs |      18.36 μs |      15.33 μs |      2,625.7 μs |     0.64 |     0.01 |      39.0625 |                    - |                - |      2253.26 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Medium**  |  **2,986.9 μs** |  **12.42 μs** |  **10.37 μs** |  **2,987.1 μs** | **1.00** | **0.00** |   **7.8125** |                **-** |            **-** |   **652.49 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Medium      |      3,251.3 μs |      22.94 μs |      19.15 μs |      3,242.9 μs |     1.09 |     0.01 |       7.8125 |                    - |                - |       697.27 KB |        1.07 |
| LogWithEncryptionBuffered | 1000          | Medium      |      2,265.0 μs |      42.52 μs |      35.50 μs |      2,258.7 μs |     0.76 |     0.01 |            - |                    - |                - |       673.49 KB |        1.03 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Small**   |  **2,582.4 μs** |  **11.66 μs** |   **9.74 μs** |  **2,584.6 μs** | **1.00** | **0.01** |        **-** |                **-** |            **-** |   **168.74 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Small       |      2,858.2 μs |      14.19 μs |      11.08 μs |      2,860.0 μs |     1.11 |     0.01 |            - |                    - |                - |       213.46 KB |        1.27 |
| LogWithEncryptionBuffered | 1000          | Small       |        692.4 μs |      12.16 μs |      10.78 μs |        689.9 μs |     0.27 |     0.00 |       1.9531 |                    - |                - |       187.11 KB |        1.11 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Large**   | **38,645.3 μs** | **762.06 μs** | **748.45 μs** | **38,598.8 μs** | **1.00** | **0.03** | **384.6154** |                **-** |            **-** | **22265.02 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Large       |     42,136.3 μs |     175.71 μs |     164.36 μs |     42,167.1 μs |     1.09 |     0.02 |     416.6667 |                    - |                - |     22591.48 KB |        1.01 |
| LogWithEncryptionBuffered | 10000         | Large       |     22,778.0 μs |     302.93 μs |     252.96 μs |     22,701.8 μs |     0.59 |     0.01 |     437.5000 |                    - |                - |     22418.26 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Medium**  | **26,632.9 μs** | **142.54 μs** | **126.35 μs** | **26,615.7 μs** | **1.00** | **0.01** | **125.0000** |                **-** |            **-** |  **6558.78 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Medium      |     29,470.8 μs |     140.01 μs |     130.96 μs |     29,480.1 μs |     1.11 |     0.01 |     125.0000 |                    - |                - |      6884.95 KB |        1.05 |
| LogWithEncryptionBuffered | 10000         | Medium      |      8,307.0 μs |      22.59 μs |      18.87 μs |      8,306.4 μs |     0.31 |     0.00 |     125.0000 |                    - |                - |      6619.67 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Small**   | **22,628.2 μs** | **142.96 μs** | **119.38 μs** | **22,638.2 μs** | **1.00** | **0.01** |  **31.2500** |                **-** |            **-** |  **1575.01 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Small       |     25,682.4 μs |     157.40 μs |     147.23 μs |     25,646.9 μs |     1.14 |     0.01 |      31.2500 |                    - |                - |       1901.1 KB |        1.21 |
| LogWithEncryptionBuffered | 10000         | Small       |      4,146.8 μs |      79.17 μs |      88.00 μs |      4,102.4 μs |     0.18 |     0.00 |      31.2500 |                    - |                - |      1609.94 KB |        1.02 |

#### Refactored: AES-GCM w/o Escaping

Run 1:

| Method                    | LogEntryCount | MessageSize |            Mean |         Error |        StdDev |          Median |    Ratio |  RatioSD |         Gen0 | Completed Work Items | Lock Contentions |       Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|----------------:|--------------:|--------------:|----------------:|---------:|---------:|-------------:|---------------------:|-----------------:|----------------:|------------:|
| **LogWithoutEncryption**  | **100**       | **Large**   |    **787.7 μs** |   **9.83 μs** |   **8.21 μs** |    **788.0 μs** | **1.00** | **0.01** |   **3.9063** |                **-** |            **-** |   **235.19 KB** |    **1.00** |
| LogWithEncryption         | 100           | Large       |        746.3 μs |      14.28 μs |      17.00 μs |        737.8 μs |     0.95 |     0.02 |       3.9063 |                    - |                - |       251.23 KB |        1.07 |
| LogWithEncryptionBuffered | 100           | Large       |        587.1 μs |      11.45 μs |      28.51 μs |        586.0 μs |     0.75 |     0.04 |       3.9063 |                    - |                - |       249.47 KB |        1.06 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Medium**  |    **660.8 μs** |  **18.25 μs** |  **52.37 μs** |    **649.3 μs** | **1.01** | **0.11** |   **0.9766** |                **-** |            **-** |    **75.13 KB** |    **1.00** |
| LogWithEncryption         | 100           | Medium      |        674.1 μs |       9.24 μs |       8.19 μs |        676.1 μs |     1.03 |     0.08 |            - |                    - |                - |        91.15 KB |        1.21 |
| LogWithEncryptionBuffered | 100           | Medium      |        360.7 μs |       3.65 μs |       3.05 μs |        361.2 μs |     0.55 |     0.04 |       0.9766 |                    - |                - |        91.53 KB |        1.22 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Small**   |    **561.6 μs** |   **6.58 μs** |   **6.15 μs** |    **561.9 μs** | **1.00** | **0.01** |        **-** |                **-** |            **-** |    **28.11 KB** |    **1.00** |
| LogWithEncryption         | 100           | Small       |        651.1 μs |       4.18 μs |       3.49 μs |        651.1 μs |     1.16 |     0.01 |            - |                    - |                - |        44.15 KB |        1.57 |
| LogWithEncryptionBuffered | 100           | Small       |        400.7 μs |      31.54 μs |      87.39 μs |        367.0 μs |     0.71 |     0.16 |       0.4883 |                    - |                - |         44.2 KB |        1.57 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Large**   |  **4,194.9 μs** |  **80.96 μs** |  **93.24 μs** |  **4,157.7 μs** | **1.00** | **0.03** |  **31.2500** |                **-** |            **-** |  **2225.83 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Large       |      4,500.0 μs |      88.87 μs |      95.09 μs |      4,463.3 μs |     1.07 |     0.03 |      31.2500 |                    - |                - |      2270.04 KB |        1.02 |
| LogWithEncryptionBuffered | 1000          | Large       |      2,625.1 μs |      50.95 μs |      47.66 μs |      2,604.8 μs |     0.63 |     0.02 |      39.0625 |                    - |                - |      2252.68 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Medium**  |  **3,547.6 μs** | **197.25 μs** | **543.29 μs** |  **3,244.5 μs** | **1.02** | **0.21** |   **7.8125** |                **-** |            **-** |   **652.49 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Medium      |      3,494.2 μs |      45.59 μs |      38.07 μs |      3,489.0 μs |     1.01 |     0.13 |            - |                    - |                - |       696.62 KB |        1.07 |
| LogWithEncryptionBuffered | 1000          | Medium      |      1,189.7 μs |      23.06 μs |      41.59 μs |      1,173.7 μs |     0.34 |     0.05 |      11.7188 |                    - |                - |       672.77 KB |        1.03 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Small**   |  **2,592.6 μs** |  **27.09 μs** |  **30.11 μs** |  **2,606.2 μs** | **1.00** | **0.02** |        **-** |                **-** |            **-** |   **168.74 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Small       |      2,981.4 μs |      58.32 μs |      51.70 μs |      2,955.7 μs |     1.15 |     0.02 |            - |                    - |                - |       212.91 KB |        1.26 |
| LogWithEncryptionBuffered | 1000          | Small       |        673.2 μs |      12.35 μs |      13.72 μs |        673.6 μs |     0.26 |     0.01 |       1.9531 |                    - |                - |       186.48 KB |        1.11 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Large**   | **39,276.2 μs** | **543.44 μs** | **508.34 μs** | **39,220.2 μs** | **1.00** | **0.02** | **363.6364** |                **-** |            **-** | **22265.03 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Large       |     42,032.1 μs |     593.86 μs |     495.90 μs |     42,202.6 μs |     1.07 |     0.02 |     416.6667 |                    - |                - |     22590.82 KB |        1.01 |
| LogWithEncryptionBuffered | 10000         | Large       |     23,108.1 μs |     375.07 μs |     350.84 μs |     23,137.5 μs |     0.59 |     0.01 |     437.5000 |                    - |                - |     22417.65 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Medium**  | **26,465.1 μs** | **186.26 μs** | **145.42 μs** | **26,467.0 μs** | **1.00** | **0.01** | **125.0000** |                **-** |            **-** |  **6558.78 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Medium      |     30,480.6 μs |     596.65 μs |     775.81 μs |     30,422.8 μs |     1.15 |     0.03 |     100.0000 |                    - |                - |      6884.36 KB |        1.05 |
| LogWithEncryptionBuffered | 10000         | Medium      |      8,705.1 μs |     139.00 μs |     130.02 μs |      8,756.4 μs |     0.33 |     0.01 |     125.0000 |                    - |                - |      6618.98 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Small**   | **22,581.4 μs** | **253.90 μs** | **212.02 μs** | **22,617.8 μs** | **1.00** | **0.01** |  **31.2500** |                **-** |            **-** |  **1575.01 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Small       |     26,095.6 μs |     228.35 μs |     190.68 μs |     26,166.2 μs |     1.16 |     0.01 |      31.2500 |                    - |                - |      1900.47 KB |        1.21 |
| LogWithEncryptionBuffered | 10000         | Small       |      4,286.8 μs |      84.21 μs |     120.77 μs |      4,258.6 μs |     0.19 |     0.01 |      31.2500 |                    - |                - |      1609.31 KB |        1.02 |

Run 2:

| Method                    | LogEntryCount | MessageSize |            Mean |         Error |        StdDev |          Median |    Ratio |  RatioSD |         Gen0 | Completed Work Items | Lock Contentions |       Allocated | Alloc Ratio |
|---------------------------|---------------|-------------|----------------:|--------------:|--------------:|----------------:|---------:|---------:|-------------:|---------------------:|-----------------:|----------------:|------------:|
| **LogWithoutEncryption**  | **100**       | **Large**   |    **737.1 μs** |   **6.13 μs** |   **4.79 μs** |    **738.0 μs** | **1.00** | **0.01** |   **3.9063** |                **-** |            **-** |   **235.19 KB** |    **1.00** |
| LogWithEncryption         | 100           | Large       |        742.8 μs |      14.70 μs |      24.56 μs |        736.7 μs |     1.01 |     0.03 |       3.9063 |                    - |                - |       251.21 KB |        1.07 |
| LogWithEncryptionBuffered | 100           | Large       |        565.0 μs |      10.80 μs |      25.87 μs |        554.4 μs |     0.77 |     0.04 |       3.9063 |                    - |                - |       249.47 KB |        1.06 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Medium**  |    **600.1 μs** |   **9.40 μs** |   **7.85 μs** |    **598.1 μs** | **1.00** | **0.02** |   **0.9766** |                **-** |            **-** |    **75.13 KB** |    **1.00** |
| LogWithEncryption         | 100           | Medium      |        683.0 μs |      10.92 μs |       9.68 μs |        681.1 μs |     1.14 |     0.02 |       0.9766 |                    - |                - |        91.16 KB |        1.21 |
| LogWithEncryptionBuffered | 100           | Medium      |        360.8 μs |       4.26 μs |       3.33 μs |        360.6 μs |     0.60 |     0.01 |       0.9766 |                    - |                - |        91.47 KB |        1.22 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **100**       | **Small**   |    **572.4 μs** |   **8.76 μs** |   **7.31 μs** |    **571.1 μs** | **1.00** | **0.02** |        **-** |                **-** |            **-** |    **28.11 KB** |    **1.00** |
| LogWithEncryption         | 100           | Small       |        652.6 μs |       3.96 μs |       3.31 μs |        652.2 μs |     1.14 |     0.01 |            - |                    - |                - |        44.07 KB |        1.57 |
| LogWithEncryptionBuffered | 100           | Small       |        321.1 μs |       3.67 μs |       3.06 μs |        319.7 μs |     0.56 |     0.01 |            - |                    - |                - |        44.26 KB |        1.57 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Large**   |  **4,139.5 μs** |  **43.76 μs** |  **36.54 μs** |  **4,141.4 μs** | **1.00** | **0.01** |  **31.2500** |                **-** |            **-** |  **2225.83 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Large       |      4,467.1 μs |      38.70 μs |      32.32 μs |      4,462.9 μs |     1.08 |     0.01 |      31.2500 |                    - |                - |      2269.96 KB |        1.02 |
| LogWithEncryptionBuffered | 1000          | Large       |      2,609.9 μs |      17.43 μs |      14.56 μs |      2,615.3 μs |     0.63 |     0.01 |      39.0625 |                    - |                - |      2252.63 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Medium**  |  **2,999.0 μs** |  **26.30 μs** |  **21.96 μs** |  **2,991.6 μs** | **1.00** | **0.01** |   **7.8125** |                **-** |            **-** |   **652.49 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Medium      |      3,345.0 μs |      10.81 μs |       9.03 μs |      3,343.5 μs |     1.12 |     0.01 |       7.8125 |                    - |                - |       696.66 KB |        1.07 |
| LogWithEncryptionBuffered | 1000          | Medium      |      1,122.8 μs |       8.24 μs |       7.30 μs |      1,125.2 μs |     0.37 |     0.00 |      11.7188 |                    - |                - |       672.77 KB |        1.03 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **1000**      | **Small**   |  **2,603.5 μs** |  **17.11 μs** |  **13.36 μs** |  **2,601.7 μs** | **1.00** | **0.01** |        **-** |                **-** |            **-** |   **168.74 KB** |    **1.00** |
| LogWithEncryption         | 1000          | Small       |      2,892.5 μs |      14.73 μs |      12.30 μs |      2,888.6 μs |     1.11 |     0.01 |            - |                    - |                - |       212.83 KB |        1.26 |
| LogWithEncryptionBuffered | 1000          | Small       |        674.8 μs |      11.38 μs |       9.50 μs |        674.5 μs |     0.26 |     0.00 |       1.9531 |                    - |                - |       186.48 KB |        1.11 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Large**   | **37,867.3 μs** | **178.52 μs** | **158.26 μs** | **37,859.9 μs** | **1.00** | **0.01** | **384.6154** |                **-** |            **-** | **22265.02 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Large       |     41,857.4 μs |     258.13 μs |     241.46 μs |     41,820.1 μs |     1.11 |     0.01 |     416.6667 |                    - |                - |     22590.87 KB |        1.01 |
| LogWithEncryptionBuffered | 10000         | Large       |     22,820.3 μs |     132.80 μs |     117.73 μs |     22,846.4 μs |     0.60 |     0.00 |     437.5000 |                    - |                - |     22417.71 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Medium**  | **26,168.1 μs** | **122.60 μs** |  **95.72 μs** | **26,161.9 μs** | **1.00** | **0.00** | **125.0000** |                **-** |            **-** |  **6558.78 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Medium      |     29,712.0 μs |     133.03 μs |     117.93 μs |     29,688.5 μs |     1.14 |     0.01 |      76.9231 |                    - |                - |       6884.3 KB |        1.05 |
| LogWithEncryptionBuffered | 10000         | Medium      |      8,388.3 μs |      42.99 μs |      35.90 μs |      8,393.2 μs |     0.32 |     0.00 |     125.0000 |                    - |                - |      6618.98 KB |        1.01 |
|                           |               |             |                 |               |               |                 |          |          |              |                      |                  |                 |             |
| **LogWithoutEncryption**  | **10000**     | **Small**   | **22,344.8 μs** | **107.57 μs** |  **95.35 μs** | **22,326.0 μs** | **1.00** | **0.01** |        **-** |                **-** |            **-** |  **1575.05 KB** |    **1.00** |
| LogWithEncryption         | 10000         | Small       |     25,526.2 μs |      81.35 μs |      67.93 μs |     25,515.2 μs |     1.14 |     0.01 |      31.2500 |                    - |                - |      1900.41 KB |        1.21 |
| LogWithEncryptionBuffered | 10000         | Small       |      4,275.5 μs |      30.97 μs |      27.46 μs |      4,271.7 μs |     0.19 |     0.00 |      31.2500 |                    - |                - |      1609.29 KB |        1.02 |

#### v2 format: AES-GCM + AAD + seal (v6.0.0)

Run (2026-07-03, branch `feature/83-v2-format`, BenchmarkDotNet v0.14.0, Windows 11, .NET 8.0.28):


| Method                    | LogEntryCount | MessageSize | Mean        | Error     | StdDev    | Median      | Ratio | RatioSD | Gen0     | Completed Work Items | Lock Contentions | Allocated   | Alloc Ratio |
|-------------------------- |-------------- |------------ |------------:|----------:|----------:|------------:|------:|--------:|---------:|---------------------:|-----------------:|------------:|------------:|
| LogWithoutEncryption      | 100           | Large       |    991.1 μs |  19.25 μs |  24.35 μs |    985.5 μs |  1.00 |    0.03 |   3.9063 |                    - |                - |   235.19 KB |        1.00 |
| LogWithEncryption         | 100           | Large       |    925.2 μs |  18.43 μs |  36.37 μs |    922.6 μs |  0.93 |    0.04 |   3.9063 |                    - |                - |   235.97 KB |        1.00 |
| LogWithEncryptionBuffered | 100           | Large       |    695.3 μs |  18.30 μs |  49.46 μs |    680.5 μs |  0.70 |    0.05 |        - |                    - |                - |   236.01 KB |        1.00 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 100           | Medium      |    788.9 μs |  15.45 μs |  20.08 μs |    782.6 μs |  1.00 |    0.03 |        - |                    - |                - |    75.13 KB |        1.00 |
| LogWithEncryption         | 100           | Medium      |    846.6 μs |  15.57 μs |  18.53 μs |    842.6 μs |  1.07 |    0.03 |        - |                    - |                - |    75.92 KB |        1.01 |
| LogWithEncryptionBuffered | 100           | Medium      |    525.0 μs |  16.38 μs |  48.05 μs |    519.5 μs |  0.67 |    0.06 |   0.9766 |                    - |                - |    78.98 KB |        1.05 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 100           | Small       |    735.7 μs |  13.69 μs |  19.63 μs |    732.2 μs |  1.00 |    0.04 |        - |                    - |                - |    28.14 KB |        1.00 |
| LogWithEncryption         | 100           | Small       |    802.1 μs |  16.03 μs |  20.84 μs |    802.7 μs |  1.09 |    0.04 |        - |                    - |                - |    28.89 KB |        1.03 |
| LogWithEncryptionBuffered | 100           | Small       |    416.0 μs |   6.58 μs |   5.50 μs |    415.7 μs |  0.57 |    0.02 |        - |                    - |                - |    31.96 KB |        1.14 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 1000          | Large       |  4,938.4 μs |  96.39 μs | 114.75 μs |  4,897.6 μs |  1.00 |    0.03 |  39.0625 |                    - |                - |  2225.83 KB |        1.00 |
| LogWithEncryption         | 1000          | Large       |  5,239.6 μs | 101.94 μs | 152.57 μs |  5,245.8 μs |  1.06 |    0.04 |  39.0625 |                    - |                - |  2226.62 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Large       |  2,958.1 μs |  58.69 μs | 141.75 μs |  2,918.0 μs |  0.60 |    0.03 |        - |                    - |                - |   2226.7 KB |        1.00 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 1000          | Medium      |  3,560.2 μs |  48.61 μs |  40.59 μs |  3,543.7 μs |  1.00 |    0.02 |  11.7188 |                    - |                - |   652.48 KB |        1.00 |
| LogWithEncryption         | 1000          | Medium      |  3,937.2 μs |  56.30 μs |  52.66 μs |  3,926.5 μs |  1.11 |    0.02 |        - |                    - |                - |   653.28 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Medium      |  1,322.8 μs |  26.15 μs |  49.76 μs |  1,307.6 μs |  0.37 |    0.01 |   7.8125 |                    - |                - |   656.33 KB |        1.01 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 1000          | Small       |  3,191.7 μs |  42.66 μs |  35.63 μs |  3,200.6 μs |  1.00 |    0.02 |        - |                    - |                - |   168.76 KB |        1.00 |
| LogWithEncryption         | 1000          | Small       |  3,515.2 μs |  49.72 μs |  38.81 μs |  3,514.5 μs |  1.10 |    0.02 |        - |                    - |                - |   169.52 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Small       |    817.8 μs |  16.15 μs |  35.79 μs |    807.9 μs |  0.26 |    0.01 |   1.9531 |                    - |                - |   172.58 KB |        1.02 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 10000         | Large       | 44,265.3 μs | 845.73 μs | 749.72 μs | 43,993.1 μs |  1.00 |    0.02 | 400.0000 |                    - |                - |  22265.1 KB |        1.00 |
| LogWithEncryption         | 10000         | Large       | 47,237.6 μs | 518.65 μs | 459.77 μs | 47,140.9 μs |  1.07 |    0.02 | 363.6364 |                    - |                - | 22265.91 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Large       | 24,735.7 μs | 292.65 μs | 259.43 μs | 24,696.5 μs |  0.56 |    0.01 | 437.5000 |                    - |                - |  22265.9 KB |        1.00 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 10000         | Medium      | 31,168.7 μs | 327.56 μs | 290.38 μs | 31,134.0 μs |  1.00 |    0.01 | 133.3333 |                    - |                - |   6558.8 KB |        1.00 |
| LogWithEncryption         | 10000         | Medium      | 33,877.8 μs | 273.75 μs | 213.73 μs | 33,856.6 μs |  1.09 |    0.01 | 133.3333 |                    - |                - |  6559.61 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Medium      |  9,047.8 μs | 124.43 μs | 110.30 μs |  9,080.6 μs |  0.29 |    0.00 | 125.0000 |                    - |                - |  6562.63 KB |        1.00 |
|                           |               |             |             |           |           |             |       |         |          |                      |                  |             |             |
| LogWithoutEncryption      | 10000         | Small       | 26,634.9 μs | 288.68 μs | 255.91 μs | 26,596.8 μs |  1.00 |    0.01 |        - |                    - |                - |  1575.05 KB |        1.00 |
| LogWithEncryption         | 10000         | Small       | 29,986.5 μs | 489.36 μs | 433.80 μs | 29,808.4 μs |  1.13 |    0.02 |  31.2500 |                    - |                - |   1575.8 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Small       |  4,413.6 μs |  73.99 μs |  61.78 μs |  4,423.2 μs |  0.17 |    0.00 |  31.2500 |                    - |                - |  1578.85 KB |        1.00 |

The README cited this run until 7.0.0. Unbuffered encryption is a clean +7–13% (the lone
`0.93` at `100 / Large` is small-sample baseline noise), buffered is 0.17–0.70× baseline, and every
allocation ratio is 1.00–1.14x. Notable vs the previous AES-GCM era: **allocation overhead is now
~1.00x across the board** (previously up to 1.21x at 10K Small) thanks to the post-5.0.0 pooled-buffer
fixes, even with the added AAD + seal.

#### v2 and v3 formats: RSA-3072 and ML-KEM-768 keys (7.0.0)

Run (2026-12-22, pre-release 7.0.0 code, BenchmarkDotNet v0.15.8, Windows 11 24H2 build 26100,
AMD Ryzen 7 7800X3D, .NET SDK 10.0.405 with .NET 10.0.16; all other applications closed). Each
row uses an RSA-3072 key (v2 format) or an ML-KEM-768 key (v3 format), generated in memory at setup.
This run moved from .NET 8 to .NET 10, so compare **ratios** with earlier eras, not absolute times.

| Method                    | LogEntryCount | MessageSize | Key      | Mean        | Error     | StdDev    | Median      | Ratio | RatioSD | Completed Work Items | Lock Contentions | Gen0     | Allocated   | Alloc Ratio |
|-------------------------- |-------------- |------------ |--------- |------------:|----------:|----------:|------------:|------:|--------:|---------------------:|-----------------:|---------:|------------:|------------:|
| LogWithoutEncryption      | 100           | Large       | Rsa3072  |    775.1 μs |  15.46 μs |  29.79 μs |    766.8 μs |  1.00 |    0.05 |                    - |                - |   3.9063 |   234.88 KB |        1.00 |
| LogWithEncryption         | 100           | Large       | Rsa3072  |    789.4 μs |  14.17 μs |  35.03 μs |    776.9 μs |  1.02 |    0.06 |                    - |                - |   3.9063 |   236.31 KB |        1.01 |
| LogWithEncryptionBuffered | 100           | Large       | Rsa3072  |    603.0 μs |  11.82 μs |  24.41 μs |    598.4 μs |  0.78 |    0.04 |                    - |                - |   3.9063 |   236.34 KB |        1.01 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 100           | Large       | MLKem768 |    725.6 μs |   9.79 μs |  10.89 μs |    724.6 μs |  1.00 |    0.02 |                    - |                - |        - |   234.89 KB |        1.00 |
| LogWithEncryption         | 100           | Large       | MLKem768 |    795.8 μs |  15.45 μs |  31.92 μs |    787.5 μs |  1.10 |    0.05 |                    - |                - |   3.9063 |    238.2 KB |        1.01 |
| LogWithEncryptionBuffered | 100           | Large       | MLKem768 |    615.1 μs |  18.08 μs |  49.81 μs |    592.7 μs |  0.85 |    0.07 |                    - |                - |   3.9063 |   238.23 KB |        1.01 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 100           | Medium      | Rsa3072  |    621.2 μs |  12.08 μs |  13.42 μs |    617.0 μs |  1.00 |    0.03 |                    - |                - |   0.9766 |    74.74 KB |        1.00 |
| LogWithEncryption         | 100           | Medium      | Rsa3072  |    630.8 μs |  11.51 μs |  12.32 μs |    628.7 μs |  1.02 |    0.03 |                    - |                - |   0.9766 |    76.17 KB |        1.02 |
| LogWithEncryptionBuffered | 100           | Medium      | Rsa3072  |    394.6 μs |   7.31 μs |   6.11 μs |    394.1 μs |  0.64 |    0.02 |                    - |                - |   0.9766 |    79.23 KB |        1.06 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 100           | Medium      | MLKem768 |    608.4 μs |  12.02 μs |  15.20 μs |    605.8 μs |  1.00 |    0.03 |                    - |                - |        - |    74.76 KB |        1.00 |
| LogWithEncryption         | 100           | Medium      | MLKem768 |    643.0 μs |  10.44 μs |  13.57 μs |    641.5 μs |  1.06 |    0.03 |                    - |                - |   0.9766 |    78.06 KB |        1.04 |
| LogWithEncryptionBuffered | 100           | Medium      | MLKem768 |    402.2 μs |   6.39 μs |   7.36 μs |    401.6 μs |  0.66 |    0.02 |                    - |                - |   0.9766 |    81.12 KB |        1.09 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 100           | Small       | Rsa3072  |    587.2 μs |  11.69 μs |  15.60 μs |    581.9 μs |  1.00 |    0.04 |                    - |                - |        - |     27.8 KB |        1.00 |
| LogWithEncryption         | 100           | Small       | Rsa3072  |    647.3 μs |   9.65 μs |   8.06 μs |    643.5 μs |  1.10 |    0.03 |                    - |                - |        - |    29.23 KB |        1.05 |
| LogWithEncryptionBuffered | 100           | Small       | Rsa3072  |    404.0 μs |  15.05 μs |  42.21 μs |    385.9 μs |  0.69 |    0.07 |                    - |                - |   0.4883 |    32.29 KB |        1.16 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 100           | Small       | MLKem768 |    580.4 μs |  11.00 μs |  12.22 μs |    575.9 μs |  1.00 |    0.03 |                    - |                - |        - |     27.8 KB |        1.00 |
| LogWithEncryption         | 100           | Small       | MLKem768 |    588.9 μs |  10.65 μs |   9.44 μs |    585.1 μs |  1.02 |    0.03 |                    - |                - |        - |    31.12 KB |        1.12 |
| LogWithEncryptionBuffered | 100           | Small       | MLKem768 |    364.2 μs |   4.94 μs |   4.13 μs |    363.1 μs |  0.63 |    0.01 |                    - |                - |        - |    34.18 KB |        1.23 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Large       | Rsa3072  |  3,939.7 μs |  41.44 μs |  38.77 μs |  3,929.4 μs |  1.00 |    0.01 |                    - |                - |  31.2500 |  2225.52 KB |        1.00 |
| LogWithEncryption         | 1000          | Large       | Rsa3072  |  4,265.1 μs |  38.21 μs |  33.87 μs |  4,259.0 μs |  1.08 |    0.01 |                    - |                - |  31.2500 |  2226.95 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Large       | Rsa3072  |  2,464.1 μs |  47.41 μs |  39.59 μs |  2,455.1 μs |  0.63 |    0.01 |                    - |                - |  39.0625 |  2226.98 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Large       | MLKem768 |  3,978.6 μs |  30.74 μs |  28.75 μs |  3,986.2 μs |  1.00 |    0.01 |                    - |                - |  31.2500 |  2225.52 KB |        1.00 |
| LogWithEncryption         | 1000          | Large       | MLKem768 |  4,345.6 μs |  39.41 μs |  34.93 μs |  4,348.0 μs |  1.09 |    0.01 |                    - |                - |  31.2500 |  2228.86 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Large       | MLKem768 |  2,518.5 μs |  50.18 μs |  39.18 μs |  2,507.7 μs |  0.63 |    0.01 |                    - |                - |  39.0625 |  2228.89 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Medium      | Rsa3072  |  2,849.7 μs |  16.95 μs |  14.15 μs |  2,848.9 μs |  1.00 |    0.01 |                    - |                - |   7.8125 |   652.09 KB |        1.00 |
| LogWithEncryption         | 1000          | Medium      | Rsa3072  |  3,151.4 μs |  38.28 μs |  33.94 μs |  3,151.8 μs |  1.11 |    0.01 |                    - |                - |   7.8125 |   653.51 KB |        1.00 |
| LogWithEncryptionBuffered | 1000          | Medium      | Rsa3072  |  1,108.8 μs |  20.87 μs |  19.52 μs |  1,108.0 μs |  0.39 |    0.01 |                    - |                - |  11.7188 |   656.58 KB |        1.01 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Medium      | MLKem768 |  2,862.3 μs |  55.45 μs |  59.33 μs |  2,851.4 μs |  1.00 |    0.03 |                    - |                - |  11.7188 |   652.09 KB |        1.00 |
| LogWithEncryption         | 1000          | Medium      | MLKem768 |  3,245.3 μs |  61.42 μs |  60.33 μs |  3,243.1 μs |  1.13 |    0.03 |                    - |                - |   7.8125 |   655.41 KB |        1.01 |
| LogWithEncryptionBuffered | 1000          | Medium      | MLKem768 |  1,115.2 μs |  20.19 μs |  26.96 μs |  1,105.9 μs |  0.39 |    0.01 |                    - |                - |  11.7188 |   658.47 KB |        1.01 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Small       | Rsa3072  |  2,466.3 μs |  28.81 μs |  53.41 μs |  2,457.2 μs |  1.00 |    0.03 |                    - |                - |        - |   168.44 KB |        1.00 |
| LogWithEncryption         | 1000          | Small       | Rsa3072  |  2,753.1 μs |  17.63 μs |  14.72 μs |  2,753.3 μs |  1.12 |    0.02 |                    - |                - |        - |   169.86 KB |        1.01 |
| LogWithEncryptionBuffered | 1000          | Small       | Rsa3072  |    655.5 μs |  12.75 μs |  18.28 μs |    648.9 μs |  0.27 |    0.01 |                    - |                - |   1.9531 |   172.92 KB |        1.03 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 1000          | Small       | MLKem768 |  2,457.6 μs |  35.13 μs |  32.86 μs |  2,451.3 μs |  1.00 |    0.02 |                    - |                - |        - |   168.44 KB |        1.00 |
| LogWithEncryption         | 1000          | Small       | MLKem768 |  2,749.1 μs |  43.15 μs |  36.03 μs |  2,731.8 μs |  1.12 |    0.02 |                    - |                - |        - |   171.75 KB |        1.02 |
| LogWithEncryptionBuffered | 1000          | Small       | MLKem768 |    666.5 μs |  11.89 μs |  10.54 μs |    663.6 μs |  0.27 |    0.01 |                    - |                - |        - |   174.81 KB |        1.04 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Large       | Rsa3072  | 36,081.6 μs | 239.54 μs | 224.07 μs | 36,114.7 μs |  1.00 |    0.01 |                    - |                - | 444.4444 | 22264.67 KB |        1.00 |
| LogWithEncryption         | 10000         | Large       | Rsa3072  | 38,555.3 μs | 320.62 μs | 284.22 μs | 38,437.6 μs |  1.07 |    0.01 |                    - |                - | 428.5714 | 22266.18 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Large       | Rsa3072  | 20,465.9 μs | 210.44 μs | 186.55 μs | 20,420.1 μs |  0.57 |    0.01 |                    - |                - | 437.5000 | 22266.23 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Large       | MLKem768 | 35,427.3 μs | 504.09 μs | 420.94 μs | 35,409.6 μs |  1.00 |    0.02 |                    - |                - | 400.0000 | 22264.67 KB |        1.00 |
| LogWithEncryption         | 10000         | Large       | MLKem768 | 38,541.4 μs | 138.59 μs | 115.73 μs | 38,536.3 μs |  1.09 |    0.01 |                    - |                - | 384.6154 | 22268.29 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Large       | MLKem768 | 20,307.4 μs | 223.93 μs | 174.83 μs | 20,286.1 μs |  0.57 |    0.01 |                    - |                - | 437.5000 | 22268.32 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Medium      | Rsa3072  | 24,449.8 μs | 103.90 μs |  86.76 μs | 24,487.0 μs |  1.00 |    0.00 |                    - |                - | 125.0000 |  6558.37 KB |        1.00 |
| LogWithEncryption         | 10000         | Medium      | Rsa3072  | 27,035.2 μs | 136.08 μs | 120.63 μs | 27,033.7 μs |  1.11 |    0.01 |                    - |                - | 125.0000 |  6559.83 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Medium      | Rsa3072  |  7,471.1 μs | 138.70 μs | 122.96 μs |  7,486.4 μs |  0.31 |    0.00 |                    - |                - | 125.0000 |  6562.88 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Medium      | MLKem768 | 24,521.2 μs |  75.31 μs |  66.76 μs | 24,507.7 μs |  1.00 |    0.00 |                    - |                - | 125.0000 |  6558.38 KB |        1.00 |
| LogWithEncryption         | 10000         | Medium      | MLKem768 | 27,451.1 μs | 113.77 μs |  95.01 μs | 27,442.9 μs |  1.12 |    0.00 |                    - |                - | 125.0000 |  6561.79 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Medium      | MLKem768 |  7,287.2 μs | 100.12 μs |  78.17 μs |  7,281.5 μs |  0.30 |    0.00 |                    - |                - | 125.0000 |  6564.83 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Small       | Rsa3072  | 20,589.9 μs |  89.94 μs |  79.73 μs | 20,586.9 μs |  1.00 |    0.01 |                    - |                - |  31.2500 |  1574.69 KB |        1.00 |
| LogWithEncryption         | 10000         | Small       | Rsa3072  | 23,473.9 μs |  77.87 μs |  65.02 μs | 23,468.6 μs |  1.14 |    0.01 |                    - |                - |  31.2500 |  1576.12 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Small       | Rsa3072  |  3,358.6 μs |  44.95 μs |  56.85 μs |  3,353.1 μs |  0.16 |    0.00 |                    - |                - |  31.2500 |  1579.18 KB |        1.00 |
|                           |               |             |          |             |           |           |             |       |         |                      |                  |          |             |             |
| LogWithoutEncryption      | 10000         | Small       | MLKem768 | 21,318.2 μs | 425.61 μs | 830.12 μs | 20,927.6 μs |  1.00 |    0.05 |                    - |                - |        - |  1574.72 KB |        1.00 |
| LogWithEncryption         | 10000         | Small       | MLKem768 | 23,368.9 μs |  82.80 μs |  73.40 μs | 23,367.3 μs |  1.10 |    0.04 |                    - |                - |  31.2500 |  1578.02 KB |        1.00 |
| LogWithEncryptionBuffered | 10000         | Small       | MLKem768 |  3,345.4 μs |  50.79 μs |  39.65 μs |  3,344.2 μs |  0.16 |    0.01 |                    - |                - |  31.2500 |  1581.09 KB |        1.00 |

Unbuffered encryption costs +2–14% with either key, and buffered writes run at 0.16–0.85× the
unencrypted unbuffered baseline. Neither key is consistently faster: the gaps between them run both
ways and are largest at 100 entries, where run-to-run noise is largest. The key only protects the
session key once per file, so it does not change the per-event cost. Allocation ratios are
1.00–1.23×. The highest are the 100-entry Small rows, where the ML-KEM header's extra ~1.9 KB per file
is a visible share of a ~28 KB total; from 1,000 entries up every ratio is 1.00–1.04×. This is the run
the README's summary tables cite.

### Simulated Scenario Benchmarks

#### Web API Request Simulation

##### Original: AES-CBC

Run 1:

| Method                               | RequestCount |       Mean |    Error |   StdDev | Ratio | RatioSD | Completed Work Items | Lock Contentions |    Gen0 | Allocated | Alloc Ratio |
|--------------------------------------|--------------|-----------:|---------:|---------:|------:|--------:|---------------------:|-----------------:|--------:|----------:|------------:|
| SimulateApiRequestsWithoutEncryption | 100          |   814.8 us | 15.18 us | 13.46 us |  1.00 |    0.02 |                    - |                - |  1.9531 | 114.28 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | 100          |   789.4 us |  8.34 us |  6.97 us |  0.97 |    0.02 |                    - |                - |  3.9063 | 215.11 KB |        1.88 |
|                                      |              |            |          |          |       |         |                      |                  |         |           |             |
| SimulateApiRequestsWithoutEncryption | 1000         | 4,073.2 us | 45.79 us | 38.24 us |  1.00 |    0.01 |                    - |                - |       - | 999.16 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | 1000         | 4,675.1 us | 26.33 us | 21.98 us |  1.15 |    0.01 |                    - |                - | 31.2500 | 1889.3 KB |        1.89 |

Run 2:

| Method                               | RequestCount |       Mean |     Error |    StdDev | Ratio | RatioSD | Completed Work Items | Lock Contentions |    Gen0 |  Allocated | Alloc Ratio |
|--------------------------------------|--------------|-----------:|----------:|----------:|------:|--------:|---------------------:|-----------------:|--------:|-----------:|------------:|
| SimulateApiRequestsWithoutEncryption | 100          |   872.6 us |  17.11 us |  16.00 us |  1.00 |    0.02 |                    - |                - |  1.9531 |  114.28 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | 100          |   904.2 us |  26.63 us |  71.07 us |  1.04 |    0.08 |                    - |                - |  3.9063 |  215.13 KB |        1.88 |
|                                      |              |            |           |           |       |         |                      |                  |         |            |             |
| SimulateApiRequestsWithoutEncryption | 1000         | 4,460.7 us |  88.87 us | 185.51 us |  1.00 |    0.06 |                    - |                - | 15.6250 |   999.1 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | 1000         | 5,117.5 us | 101.66 us | 253.17 us |  1.15 |    0.07 |                    - |                - | 31.2500 | 1889.29 KB |        1.89 |

##### Refactored: AES-GCM /w Escaping

Run 1:

| Method                                   | RequestCount |           Mean |        Error |       StdDev |    Ratio | Completed Work Items | Lock Contentions |       Gen0 |     Allocated | Alloc Ratio |
|------------------------------------------|--------------|---------------:|-------------:|-------------:|---------:|---------------------:|-----------------:|-----------:|--------------:|------------:|
| **SimulateApiRequestsWithoutEncryption** | **100**      |   **687.7 μs** |  **4.45 μs** |  **3.47 μs** | **1.00** |                **-** |            **-** | **1.9531** | **114.28 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 100          |       685.7 μs |      4.06 μs |      3.39 μs |     1.00 |                    - |                - |     1.9531 |     131.46 KB |        1.15 |
|                                          |              |                |              |              |          |                      |                  |            |               |             |
| **SimulateApiRequestsWithoutEncryption** | **1000**     | **3,565.4 μs** | **30.18 μs** | **26.76 μs** | **1.00** |                **-** |            **-** |      **-** | **999.12 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 1000         |     3,937.5 μs |     22.83 μs |     19.07 μs |     1.10 |                    - |                - |    15.6250 |    1049.45 KB |        1.05 |

Run 2:

| Method                                   | RequestCount |           Mean |        Error |       StdDev |    Ratio |  RatioSD |       Gen0 | Completed Work Items | Lock Contentions |     Allocated | Alloc Ratio |
|------------------------------------------|--------------|---------------:|-------------:|-------------:|---------:|---------:|-----------:|---------------------:|-----------------:|--------------:|------------:|
| **SimulateApiRequestsWithoutEncryption** | **100**      |   **707.0 μs** | **13.88 μs** | **28.66 μs** | **1.00** | **0.05** | **1.9531** |                **-** |            **-** | **114.28 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 100          |       699.2 μs |     13.91 μs |     19.94 μs |     0.99 |     0.05 |     1.9531 |                    - |                - |     131.48 KB |        1.15 |
|                                          |              |                |              |              |          |          |            |                      |                  |               |             |
| **SimulateApiRequestsWithoutEncryption** | **1000**     | **3,556.7 μs** | **27.30 μs** | **26.82 μs** | **1.00** | **0.01** |      **-** |                **-** |            **-** | **999.11 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 1000         |     4,017.7 μs |     26.66 μs |     23.64 μs |     1.13 |     0.01 |    15.6250 |                    - |                - |    1049.45 KB |        1.05 |

##### Refactored: AES-GCM w/o Escaping

Run 1:

| Method                                   | RequestCount |           Mean |        Error |       StdDev |         Median |    Ratio |  RatioSD |        Gen0 | Completed Work Items | Lock Contentions |      Allocated | Alloc Ratio |
|------------------------------------------|--------------|---------------:|-------------:|-------------:|---------------:|---------:|---------:|------------:|---------------------:|-----------------:|---------------:|------------:|
| **SimulateApiRequestsWithoutEncryption** | **100**      |   **400.9 μs** | **15.34 μs** | **43.26 μs** |   **381.9 μs** | **1.01** | **0.14** |  **1.9531** |                **-** |            **-** |   **117.6 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 100          |       441.1 μs |     15.37 μs |     42.58 μs |       424.8 μs |     1.11 |     0.15 |      1.9531 |                    - |                - |      131.08 KB |        1.11 |
|                                          |              |                |              |              |                |          |          |             |                      |                  |                |             |
| **SimulateApiRequestsWithoutEncryption** | **1000**     | **1,326.5 μs** | **22.42 μs** | **33.56 μs** | **1,320.8 μs** | **1.00** | **0.03** | **19.5313** |                **-** |            **-** | **1002.41 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 1000         |     1,519.0 μs |     30.10 μs |     69.76 μs |     1,488.7 μs |     1.15 |     0.06 |     15.6250 |                    - |                - |     1020.69 KB |        1.02 |

Run 2:

| Method                                   | RequestCount |           Mean |        Error |       StdDev |         Median |    Ratio |  RatioSD |        Gen0 | Completed Work Items | Lock Contentions |      Allocated | Alloc Ratio |
|------------------------------------------|--------------|---------------:|-------------:|-------------:|---------------:|---------:|---------:|------------:|---------------------:|-----------------:|---------------:|------------:|
| **SimulateApiRequestsWithoutEncryption** | **100**      |   **374.4 μs** |  **8.68 μs** | **23.18 μs** |   **366.2 μs** | **1.00** | **0.08** |  **1.9531** |           **0.0010** |            **-** |   **117.6 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 100          |       435.2 μs |     10.26 μs |     29.09 μs |       422.8 μs |     1.17 |     0.10 |      1.9531 |               0.0010 |                - |         131 KB |        1.11 |
|                                          |              |                |              |              |                |          |          |             |                      |                  |                |             |
| **SimulateApiRequestsWithoutEncryption** | **1000**     | **1,312.0 μs** | **25.71 μs** | **42.24 μs** | **1,291.5 μs** | **1.00** | **0.04** | **19.5313** |           **0.0039** |            **-** | **1002.41 KB** |    **1.00** |
| SimulateApiRequestsWithEncryption        | 1000         |     1,481.6 μs |     26.31 μs |     67.92 μs |     1,457.5 μs |     1.13 |     0.06 |     15.6250 |                    - |                - |     1020.69 KB |        1.02 |

##### v2 format: AES-GCM + AAD + seal (v6.0.0)

Run (2026-07-03, branch `feature/83-v2-format`, BenchmarkDotNet v0.14.0, Windows 11, .NET 8.0.28 —
different machine than earlier eras; the benchmark now also has a `Buffered` parameter):

| Method                               | Buffered | RequestCount | Mean       | Error    | StdDev   | Ratio | RatioSD | Completed Work Items | Lock Contentions | Gen0    | Allocated  | Alloc Ratio |
|------------------------------------- |--------- |------------- |-----------:|---------:|---------:|------:|--------:|---------------------:|-----------------:|--------:|-----------:|------------:|
| SimulateApiRequestsWithoutEncryption | False    | 100          |   858.6 μs | 13.42 μs | 10.47 μs |  1.00 |    0.02 |               0.0039 |                - |  1.9531 |  114.57 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 100          |   923.2 μs | 17.45 μs | 14.57 μs |  1.08 |    0.02 |               0.0020 |                - |  1.9531 |  115.35 KB |        1.01 |
|                                      |          |              |            |          |          |       |         |                      |                  |         |            |             |
| SimulateApiRequestsWithoutEncryption | False    | 1000         | 4,267.1 μs | 76.95 μs | 68.22 μs |  1.00 |    0.02 |                    - |                - | 15.6250 |  999.38 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 1000         | 4,737.6 μs | 41.89 μs | 34.98 μs |  1.11 |    0.02 |               0.0156 |                - | 15.6250 | 1000.17 KB |        1.00 |
|                                      |          |              |            |          |          |       |         |                      |                  |         |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 100          |   464.3 μs |  7.17 μs |  6.36 μs |  1.00 |    0.02 |                    - |                - |  1.9531 |   117.6 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 100          |   523.8 μs |  8.96 μs | 17.27 μs |  1.13 |    0.04 |               0.0049 |                - |  1.9531 |  118.38 KB |        1.01 |
|                                      |          |              |            |          |          |       |         |                      |                  |         |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 1000         | 1,485.3 μs | 25.74 μs | 20.09 μs |  1.00 |    0.02 |                    - |                - | 19.5313 | 1002.41 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 1000         | 1,647.2 μs | 30.12 μs | 46.00 μs |  1.11 |    0.03 |               0.0078 |                - | 15.6250 |  1003.2 KB |        1.00 |

Well-behaved throughout (StdDev well under the mean everywhere): unbuffered +8–13%, buffered +11–13%,
allocations 1.00–1.01x. The README's Web API scenario cell cited this run until 7.0.0.

##### v2 and v3 formats: RSA-3072 and ML-KEM-768 keys (7.0.0)

Run (2026-12-22, pre-release 7.0.0 code, BenchmarkDotNet v0.15.8, Windows 11 24H2 build 26100,
AMD Ryzen 7 7800X3D, .NET SDK 10.0.405 with .NET 10.0.16; all other applications closed). Each
row uses an RSA-3072 key (v2 format) or an ML-KEM-768 key (v3 format), generated in memory at setup.
This run moved from .NET 8 to .NET 10, so compare **ratios** with earlier eras, not absolute times.

| Method                               | Buffered | RequestCount | Key      | Mean       | Error    | StdDev   | Median     | Ratio | RatioSD | Gen0    | Completed Work Items | Lock Contentions | Allocated  | Alloc Ratio |
|------------------------------------- |--------- |------------- |--------- |-----------:|---------:|---------:|-----------:|------:|--------:|--------:|---------------------:|-----------------:|-----------:|------------:|
| SimulateApiRequestsWithoutEncryption | False    | 100          | Rsa3072  |   698.8 μs |  6.21 μs |  5.19 μs |   699.1 μs |  1.00 |    0.01 |  1.9531 |                    - |                - |  113.79 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 100          | Rsa3072  |   707.6 μs | 14.14 μs | 24.38 μs |   699.9 μs |  1.01 |    0.04 |  1.9531 |                    - |                - |  115.18 KB |        1.01 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | False    | 100          | MLKem768 |   675.6 μs |  8.30 μs |  6.93 μs |   674.2 μs |  1.00 |    0.01 |       - |               0.0039 |                - |  113.79 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 100          | MLKem768 |   706.4 μs | 10.37 μs |  9.19 μs |   705.7 μs |  1.05 |    0.02 |  1.9531 |                    - |                - |  117.07 KB |        1.03 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | False    | 1000         | Rsa3072  | 3,401.9 μs | 60.45 μs | 50.48 μs | 3,398.8 μs |  1.00 |    0.02 | 15.6250 |                    - |                - |   998.6 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 1000         | Rsa3072  | 3,692.8 μs | 33.77 μs | 28.20 μs | 3,696.8 μs |  1.09 |    0.02 | 15.6250 |                    - |                - |    1000 KB |        1.00 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | False    | 1000         | MLKem768 | 3,386.1 μs | 24.22 μs | 18.91 μs | 3,387.6 μs |  1.00 |    0.01 | 15.6250 |                    - |                - |   998.6 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | False    | 1000         | MLKem768 | 3,688.4 μs | 64.57 μs | 50.41 μs | 3,684.9 μs |  1.09 |    0.02 | 15.6250 |                    - |                - |  1001.9 KB |        1.00 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 100          | Rsa3072  |   395.4 μs |  7.79 μs |  9.27 μs |   391.9 μs |  1.00 |    0.03 |  1.9531 |               0.0020 |                - |  116.82 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 100          | Rsa3072  |   451.4 μs |  8.58 μs |  8.03 μs |   452.0 μs |  1.14 |    0.03 |  1.9531 |               0.0010 |                - |  118.21 KB |        1.01 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 100          | MLKem768 |   421.7 μs | 11.04 μs | 30.96 μs |   409.6 μs |  1.00 |    0.10 |  1.9531 |               0.0020 |                - |  116.82 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 100          | MLKem768 |   471.2 μs |  9.24 μs | 23.35 μs |   461.9 μs |  1.12 |    0.09 |  1.9531 |                    - |                - |   120.1 KB |        1.03 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 1000         | Rsa3072  | 1,252.8 μs | 24.68 μs | 53.64 μs | 1,240.5 μs |  1.00 |    0.06 | 15.6250 |                    - |                - | 1001.63 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 1000         | Rsa3072  | 1,331.5 μs | 24.78 μs | 24.34 μs | 1,328.1 μs |  1.06 |    0.05 | 19.5313 |                    - |                - | 1003.03 KB |        1.00 |
|                                      |          |              |          |            |          |          |            |       |         |         |                      |                  |            |             |
| SimulateApiRequestsWithoutEncryption | True     | 1000         | MLKem768 | 1,272.7 μs | 24.93 μs | 42.33 μs | 1,262.5 μs |  1.00 |    0.05 | 19.5313 |                    - |                - | 1001.63 KB |        1.00 |
| SimulateApiRequestsWithEncryption    | True     | 1000         | MLKem768 | 1,386.6 μs | 27.60 μs | 56.37 μs | 1,364.9 μs |  1.09 |    0.06 | 19.5313 |               0.0117 |                - | 1004.93 KB |        1.00 |

Unbuffered +1–9%, buffered +6–14% and allocations 1.00–1.03×, with no consistent difference between the
keys. This is the run the README's Web API scenario cell cites.

#### Background Worker Simulation

##### Original: AES-CBC

Run 1:

| Method                                    | MessageCount |     Mean |     Error |    StdDev | Ratio | RatioSD | Completed Work Items | Lock Contentions |     Gen0 |     Gen1 |     Gen2 | Allocated | Alloc Ratio |
|-------------------------------------------|--------------|---------:|----------:|----------:|------:|--------:|---------------------:|-----------------:|---------:|---------:|---------:|----------:|------------:|
| SimulateBackgroundWorkerWithoutEncryption | 5000         | 3.211 ms | 0.0440 ms | 0.0368 ms |  1.00 |    0.02 |                    - |                - |  31.2500 |        - |        - |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | 5000         | 3.420 ms | 0.0282 ms | 0.0236 ms |  1.07 |    0.01 |                    - |                - | 390.6250 | 390.6250 | 390.6250 |   3.58 MB |        1.64 |
|                                           |              |          |           |           |       |         |                      |                  |          |          |          |           |             |
| SimulateBackgroundWorkerWithoutEncryption | 10000        | 6.080 ms | 0.1176 ms | 0.1723 ms |  1.00 |    0.04 |                    - |                - |  85.9375 |        - |        - |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | 10000        | 6.446 ms | 0.0673 ms | 0.0597 ms |  1.06 |    0.03 |                    - |                - | 757.8125 | 671.8750 | 671.8750 |   7.13 MB |        1.64 |

Run 2:

| Method                                    | MessageCount |     Mean |     Error |    StdDev | Ratio | RatioSD | Completed Work Items | Lock Contentions |     Gen0 |     Gen1 |     Gen2 | Allocated | Alloc Ratio |
|-------------------------------------------|--------------|---------:|----------:|----------:|------:|--------:|---------------------:|-----------------:|---------:|---------:|---------:|----------:|------------:|
| SimulateBackgroundWorkerWithoutEncryption | 5000         | 3.208 ms | 0.0404 ms | 0.0358 ms |  1.00 |    0.02 |                    - |                - |  31.2500 |        - |        - |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | 5000         | 3.373 ms | 0.0300 ms | 0.0250 ms |  1.05 |    0.01 |                    - |                - | 398.4375 | 398.4375 | 398.4375 |   3.58 MB |        1.64 |
|                                           |              |          |           |           |       |         |                      |                  |          |          |          |           |             |
| SimulateBackgroundWorkerWithoutEncryption | 10000        | 6.025 ms | 0.1066 ms | 0.0890 ms |  1.00 |    0.02 |                    - |                - |  85.9375 |        - |        - |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | 10000        | 6.480 ms | 0.0676 ms | 0.0599 ms |  1.08 |    0.02 |                    - |                - | 757.8125 | 671.8750 | 671.8750 |   7.13 MB |        1.64 |

##### Refactored: AES-GCM /w Escaping Background Worker Simulation

Run 1:

| Method                                        | MessageCount |         Mean |         Error |        StdDev |    Ratio | Completed Work Items | Lock Contentions |        Gen0 |   Allocated | Alloc Ratio |
|-----------------------------------------------|--------------|-------------:|--------------:|--------------:|---------:|---------------------:|-----------------:|------------:|------------:|------------:|
| **SimulateBackgroundWorkerWithoutEncryption** | **5000**     | **3.075 ms** | **0.0212 ms** | **0.0188 ms** | **1.00** |                **-** |            **-** | **31.2500** | **2.18 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 5000         |     3.259 ms |     0.0241 ms |     0.0201 ms |     1.06 |                    - |                - |     31.2500 |      2.2 MB |        1.01 |
|                                               |              |              |               |               |          |                      |                  |             |             |             |
| **SimulateBackgroundWorkerWithoutEncryption** | **10000**    | **5.652 ms** | **0.0547 ms** | **0.0485 ms** | **1.00** |                **-** |            **-** | **85.9375** | **4.34 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 10000        |     6.065 ms |     0.0543 ms |     0.0481 ms |     1.07 |                    - |                - |     85.9375 |     4.38 MB |        1.01 |

Run 2:

| Method                                        | MessageCount |         Mean |         Error |        StdDev |    Ratio |        Gen0 | Completed Work Items | Lock Contentions |   Allocated | Alloc Ratio |
|-----------------------------------------------|--------------|-------------:|--------------:|--------------:|---------:|------------:|---------------------:|-----------------:|------------:|------------:|
| **SimulateBackgroundWorkerWithoutEncryption** | **5000**     | **3.052 ms** | **0.0317 ms** | **0.0297 ms** | **1.00** | **31.2500** |                **-** |            **-** | **2.18 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 5000         |     3.142 ms |     0.0358 ms |     0.0317 ms |     1.03 |     31.2500 |                    - |                - |      2.2 MB |        1.01 |
|                                               |              |              |               |               |          |             |                      |                  |             |             |
| **SimulateBackgroundWorkerWithoutEncryption** | **10000**    | **5.680 ms** | **0.0350 ms** | **0.0292 ms** | **1.00** | **85.9375** |                **-** |            **-** | **4.34 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 10000        |     6.128 ms |     0.0343 ms |     0.0304 ms |     1.08 |     85.9375 |                    - |                - |     4.38 MB |        1.01 |

##### Refactored: AES-GCM w/o Escaping Background Worker Simulation

Run 1:

| Method                                        | MessageCount |         Mean |         Error |        StdDev |    Ratio |  RatioSD |        Gen0 | Completed Work Items | Lock Contentions |   Allocated | Alloc Ratio |
|-----------------------------------------------|--------------|-------------:|--------------:|--------------:|---------:|---------:|------------:|---------------------:|-----------------:|------------:|------------:|
| **SimulateBackgroundWorkerWithoutEncryption** | **5000**     | **3.032 ms** | **0.0574 ms** | **0.0805 ms** | **1.00** | **0.04** | **31.2500** |                **-** |            **-** | **2.18 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 5000         |     3.160 ms |     0.0307 ms |     0.0240 ms |     1.04 |     0.03 |     31.2500 |                    - |                - |      2.2 MB |        1.01 |
|                                               |              |              |               |               |          |          |             |                      |                  |             |             |
| **SimulateBackgroundWorkerWithoutEncryption** | **10000**    | **5.909 ms** | **0.0820 ms** | **0.0685 ms** | **1.00** | **0.02** | **85.9375** |                **-** |            **-** | **4.34 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 10000        |     6.337 ms |     0.0890 ms |     0.0743 ms |     1.07 |     0.02 |     85.9375 |                    - |                - |     4.38 MB |        1.01 |

Run 2:

| Method                                        | MessageCount |         Mean |         Error |        StdDev |    Ratio |        Gen0 | Completed Work Items | Lock Contentions |   Allocated | Alloc Ratio |
|-----------------------------------------------|--------------|-------------:|--------------:|--------------:|---------:|------------:|---------------------:|-----------------:|------------:|------------:|
| **SimulateBackgroundWorkerWithoutEncryption** | **5000**     | **3.015 ms** | **0.0270 ms** | **0.0240 ms** | **1.00** | **31.2500** |                **-** |            **-** | **2.18 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 5000         |     3.285 ms |     0.0170 ms |     0.0151 ms |     1.09 |     31.2500 |                    - |                - |      2.2 MB |        1.01 |
|                                               |              |              |               |               |          |             |                      |                  |             |             |
| **SimulateBackgroundWorkerWithoutEncryption** | **10000**    | **5.675 ms** | **0.0281 ms** | **0.0219 ms** | **1.00** | **85.9375** |                **-** |            **-** | **4.34 MB** |    **1.00** |
| SimulateBackgroundWorkerWithEncryption        | 10000        |     6.256 ms |     0.0376 ms |     0.0333 ms |     1.10 |     85.9375 |                    - |                - |     4.38 MB |        1.01 |

##### v2 format: AES-GCM + AAD + seal (v6.0.0)

Run (2026-07-03, branch `feature/83-v2-format`, BenchmarkDotNet v0.14.0, Windows 11, .NET 8.0.28 —
different machine than earlier eras; the benchmark now also has a `Buffered` parameter):

| Method                                    | Buffered | MessageCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Completed Work Items | Lock Contentions | Gen0    | Allocated | Alloc Ratio |
|------------------------------------------ |--------- |------------- |----------:|----------:|----------:|------:|--------:|---------------------:|-----------------:|--------:|----------:|------------:|
| SimulateBackgroundWorkerWithoutEncryption | False    | 5000         | 15.672 ms | 0.2738 ms | 0.2287 ms |  1.00 |    0.02 |                    - |                - | 31.2500 |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 5000         | 17.431 ms | 0.3296 ms | 0.3083 ms |  1.11 |    0.02 |                    - |                - | 31.2500 |   2.18 MB |        1.00 |
|                                           |          |              |           |           |           |       |         |                      |                  |         |           |             |
| SimulateBackgroundWorkerWithoutEncryption | False    | 10000        | 30.387 ms | 0.3194 ms | 0.2667 ms |  1.00 |    0.01 |                    - |                - | 83.3333 |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 10000        | 33.696 ms | 0.3295 ms | 0.2921 ms |  1.11 |    0.01 |                    - |                - | 66.6667 |   4.34 MB |        1.00 |
|                                           |          |              |           |           |           |       |         |                      |                  |         |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 5000         |  3.218 ms | 0.0605 ms | 0.0621 ms |  1.00 |    0.03 |                    - |                - | 31.2500 |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 5000         |  3.719 ms | 0.0710 ms | 0.1884 ms |  1.16 |    0.06 |                    - |                - | 39.0625 |   2.18 MB |        1.00 |
|                                           |          |              |           |           |           |       |         |                      |                  |         |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 10000        |  6.665 ms | 0.1087 ms | 0.1451 ms |  1.00 |    0.03 |                    - |                - | 85.9375 |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 10000        |  7.119 ms | 0.1367 ms | 0.1916 ms |  1.07 |    0.04 |                    - |                - | 85.9375 |   4.34 MB |        1.00 |

With tight StdDev throughout, unbuffered settles at a clean **+11%** at both 5,000 and 10,000 messages,
buffered is +7–16%, and allocations are identical to baseline. The README's Background Worker
scenario cell cited this run until 7.0.0.

##### v2 and v3 formats: RSA-3072 and ML-KEM-768 keys (7.0.0)

Run (2026-12-22, pre-release 7.0.0 code, BenchmarkDotNet v0.15.8, Windows 11 24H2 build 26100,
AMD Ryzen 7 7800X3D, .NET SDK 10.0.405 with .NET 10.0.16; all other applications closed). Each
row uses an RSA-3072 key (v2 format) or an ML-KEM-768 key (v3 format), generated in memory at setup.
This run moved from .NET 8 to .NET 10, so compare **ratios** with earlier eras, not absolute times.

| Method                                    | Buffered | MessageCount | Key      | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0    | Completed Work Items | Lock Contentions | Allocated | Alloc Ratio |
|------------------------------------------ |--------- |------------- |--------- |----------:|----------:|----------:|------:|--------:|--------:|---------------------:|-----------------:|----------:|------------:|
| SimulateBackgroundWorkerWithoutEncryption | False    | 5000         | Rsa3072  | 12.190 ms | 0.0641 ms | 0.0535 ms |  1.00 |    0.01 | 31.2500 |                    - |                - |   2.17 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 5000         | Rsa3072  | 13.555 ms | 0.0341 ms | 0.0285 ms |  1.11 |    0.01 | 31.2500 |                    - |                - |   2.18 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | False    | 5000         | MLKem768 | 12.158 ms | 0.0698 ms | 0.0619 ms |  1.00 |    0.01 |       - |                    - |                - |   2.17 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 5000         | MLKem768 | 13.550 ms | 0.0531 ms | 0.0470 ms |  1.11 |    0.01 | 31.2500 |                    - |                - |   2.18 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | False    | 10000        | Rsa3072  | 23.862 ms | 0.0976 ms | 0.0815 ms |  1.00 |    0.00 | 66.6667 |                    - |                - |   4.33 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 10000        | Rsa3072  | 27.181 ms | 0.3174 ms | 0.2969 ms |  1.14 |    0.01 | 62.5000 |                    - |                - |   4.34 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | False    | 10000        | MLKem768 | 23.721 ms | 0.1326 ms | 0.1107 ms |  1.00 |    0.01 | 62.5000 |                    - |                - |   4.33 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | False    | 10000        | MLKem768 | 26.743 ms | 0.2125 ms | 0.1884 ms |  1.13 |    0.01 | 62.5000 |                    - |                - |   4.34 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 5000         | Rsa3072  |  2.571 ms | 0.0448 ms | 0.0419 ms |  1.00 |    0.02 | 31.2500 |                    - |                - |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 5000         | Rsa3072  |  2.759 ms | 0.0481 ms | 0.0427 ms |  1.07 |    0.02 | 39.0625 |                    - |                - |   2.18 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 5000         | MLKem768 |  2.534 ms | 0.0506 ms | 0.0422 ms |  1.00 |    0.02 | 42.9688 |                    - |                - |   2.18 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 5000         | MLKem768 |  2.822 ms | 0.0407 ms | 0.0318 ms |  1.11 |    0.02 | 31.2500 |                    - |                - |   2.18 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 10000        | Rsa3072  |  4.721 ms | 0.0525 ms | 0.0410 ms |  1.00 |    0.01 | 85.9375 |                    - |                - |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 10000        | Rsa3072  |  5.223 ms | 0.0892 ms | 0.1128 ms |  1.11 |    0.03 | 78.1250 |                    - |                - |   4.34 MB |        1.00 |
|                                           |          |              |          |           |           |           |       |         |         |                      |                  |           |             |
| SimulateBackgroundWorkerWithoutEncryption | True     | 10000        | MLKem768 |  4.811 ms | 0.0959 ms | 0.1345 ms |  1.00 |    0.04 | 85.9375 |                    - |                - |   4.34 MB |        1.00 |
| SimulateBackgroundWorkerWithEncryption    | True     | 10000        | MLKem768 |  5.307 ms | 0.0321 ms | 0.0250 ms |  1.10 |    0.03 | 85.9375 |                    - |                - |   4.34 MB |        1.00 |

Unbuffered +11–14%, buffered +7–11% and allocations 1.00× with either key. This is the run the README's
Background Worker scenario cell cites.

### Session Establishment Benchmarks

#### Every key type (7.0.0)

Run (2026-12-22, pre-release 7.0.0 code, BenchmarkDotNet v0.15.8, Windows 11 24H2 build 26100,
AMD Ryzen 7 7800X3D, .NET SDK 10.0.405 with .NET 10.0.16; all other applications closed). Keys are
generated in memory at setup.

| Method          | Key       | Mean        | Error    | StdDev   | Gen0   | Gen1   | Allocated |
|---------------- |---------- |------------:|---------:|---------:|-------:|-------:|----------:|
| FirstEventWrite | Rsa2048   |    13.86 μs | 0.026 μs | 0.023 μs | 0.0305 |      - |   2.17 KB |
| HeaderRead      | Rsa2048   |   391.78 μs | 0.379 μs | 0.336 μs |      - |      - |   2.68 KB |
| FirstEventWrite | Rsa3072   |    27.69 μs | 0.049 μs | 0.046 μs | 0.0305 |      - |    2.8 KB |
| HeaderRead      | Rsa3072   | 1,255.73 μs | 3.379 μs | 3.161 μs |      - |      - |   2.81 KB |
| FirstEventWrite | Rsa4096   |    46.58 μs | 0.086 μs | 0.080 μs | 0.0610 |      - |   3.42 KB |
| HeaderRead      | Rsa4096   | 2,799.58 μs | 2.052 μs | 1.920 μs |      - |      - |   2.93 KB |
| FirstEventWrite | MLKem768  |    32.10 μs | 0.094 μs | 0.083 μs | 0.1221 |      - |   6.77 KB |
| HeaderRead      | MLKem768  |    25.64 μs | 0.094 μs | 0.088 μs | 0.1831 |      - |   9.22 KB |
| FirstEventWrite | MLKem1024 |    46.29 μs | 0.122 μs | 0.114 μs | 0.1831 | 0.0610 |   9.12 KB |
| HeaderRead      | MLKem1024 |    32.71 μs | 0.158 μs | 0.140 μs | 0.1831 |      - |  11.56 KB |
| FirstEventWrite | Hybrid    | 1,707.25 μs | 2.305 μs | 2.156 μs |      - |      - |  11.57 KB |
| HeaderRead      | Hybrid    |   989.15 μs | 1.204 μs | 0.940 μs |      - |      - |  11.69 KB |

`FirstEventWrite` is what a writer pays once per file: it builds the header, protects a new session key
with the public key, writes one event and seals the session. `HeaderRead` is what a reader pays once per
session: it reads the header, recovers the session key through a `LocalKeyProvider`, decrypts the event
and checks the seal.

RSA header reads grow steeply with key size (0.39 ms, 1.26 ms and 2.80 ms for 2048, 3072 and 4096
bits), because decryption is RSA's slow private-key operation. ML-KEM-768 reads a header 49× faster
than RSA-3072, and ML-KEM-1024 38× faster, while writing costs somewhat more than RSA-3072 (32.1 μs and
46.3 μs against 27.7 μs). The hybrid ML-KEM-768 + P-256 key costs 1.7 ms to write and 1.0 ms to read a
header on this machine, about 40–50× ML-KEM-768 alone. All of these are once-per-session costs; every
frame after the header costs the same for any key.

