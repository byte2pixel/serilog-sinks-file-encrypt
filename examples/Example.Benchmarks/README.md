# Serilog.Sinks.File.Encrypt Benchmarks

This project contains comprehensive performance benchmarks for the Serilog.Sinks.File.Encrypt library using [BenchmarkDotNet](https://benchmarkdotnet.org/).

## Quick Start

### Prerequisites

- .NET 10.0 or higher

### Running Benchmarks

```bash
cd examples/Example.Benchmarks
dotnet run -c Release --framework net10.0
```

Select from the interactive menu which benchmark(s) to run, or pass the selection as an argument,
for example `dotnet run -c Release -- 5` for the session establishment suite.

| Selection | Suite |
|-----------|-------|
| 1 | Encrypted stream (low-level writer) |
| 2 | Serilog file sink comparison |
| 3 | Web API request simulation |
| 4 | Background worker simulation |
| 5 | Session establishment (RSA-2048/3072/4096, ML-KEM-768/1024, hybrid) |
| 6 | Run all of the above |

Results are saved to `BenchmarkDotNet.Artifacts/results/` with HTML, CSV, and Markdown formats.

### Keys

Each run generates its key pairs in memory during setup, so nothing is read from disk and no key
material is stored in the repository. The suites that write logs take a `Key` parameter that is
RSA-3072 or ML-KEM-768 (the session establishment suite covers every key type). ML-KEM needs the
platform support described in [docs/post-quantum.md](../../docs/post-quantum.md); on an
unsupported platform the setup fails with `PlatformNotSupportedException` instead of reporting
partial numbers.

### Machine state

The tables below come from the 7.0.0 run, which ran all five suites back to back in one sitting of
about 45 minutes with all other applications closed. CPU load was not sampled.
[Benchmarks.md](Benchmarks.md) records the machine and its state beside every run. Compare absolute
times only within the same machine and state.

---

## Performance Summary 📊

### At a Glance

> **Latest run:** 2026-12-22, pre-release 7.0.0, Windows 11 24H2, AMD Ryzen 7 7800X3D, .NET 10.0.16,
> with an RSA-3072 key (v2 format) and an ML-KEM-768 key (v3 format).
> Earlier-era rows were measured on different hardware — compare **percentages/ratios**, not
> absolute values. Raw tables for every era live in [Benchmarks.md](./Benchmarks.md).

#### Time Overhead Benchmark Summary
The fuller the bar the more time overhead compared to baseline.
(lower is better)
```
┌─────────────────────────────────────────────────────────────────┐
│ GOAL: Time Overhead < 50%  (Serilog File Sink, 100 entries)     │
│ v2.x (AES):                                                     │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1-8% (unbuffered)    │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  -23 to -35% (buff.)   │
│ v3.x (AES-GCM):                                                 │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  0-13% (unbuffered)   │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  -25 to -45% (buff.)   │
│ v6.x (AES-GCM + AAD + end-of-log seal):                         │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  0-13% (unbuffered)   │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  -30 to -83% (buff.)   │
│ v7.x (same frames; RSA-3072 or ML-KEM-768 session key):         │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  2-10% (unbuffered)   │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  -15 to -37% (buff.)   │
│ At 10K entries: AES ~18%, AES-GCM ~9-12%, v6 ~7-13%, v7 ~7-14%  │
│ STATUS PASS - Well within target                                │
└─────────────────────────────────────────────────────────────────┘
```

#### Memory Overhead Benchmark Summary

The fuller the bar the more memory used compared to baseline.
(lower is better)
```
┌─────────────────────────────────────────────────────────────────┐
│ GOAL: Memory Overhead < 2x (Serilog File Sink, Medium msgs)     │
│ Baseline (no encryption): ~652.49 KB for 1000 entries           │
│ v2.x (AES):                                                     │
│ ████████████████████████░░░░░░░░░░░░░░░░░  2.15x (unbuffered)   │
│ ███████████████████████░░░░░░░░░░░░░░░░░░  2.02x (buffered)     │
│ v3.x (AES-GCM):                                                 │
│ ██░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1.07x (unbuffered)   │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1.03x (buffered)     │
│ v6.x (AES-GCM + AAD + end-of-log seal):                         │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1.00x (unbuffered)   │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1.01x (buffered)     │
│ v7.x (same frames; RSA-3072 or ML-KEM-768 session key):         │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  <=1.01x (unbuffered) │
│ █░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  1.01x (buffered)     │
│ STATUS: AES could exceed 2x on smaller msgs                     │
│         AES-GCM PASS; v6 and v7 ~= baseline at this size (<=1%) │
└─────────────────────────────────────────────────────────────────┘
```

The chart shows 1,000 medium entries. A short file shows the fixed per-file header: at 100 small
entries the 7.0.0 run allocates 1.05× (RSA-3072) and 1.12× (ML-KEM-768) the baseline unbuffered,
and 1.16× and 1.23× buffered. From 1,000 entries up every ratio is 1.00–1.04×.

#### Throughput Benchmark Summary

The fuller the bar the closer to matching baseline.
(higher is better)
```
┌─────────────────────────────────────────────────────────────────┐
│ GOAL: Throughput > 100,000 logs/sec (File Sink, Small, 100)     │
│ Full logging pipeline: Serilog formatting + file I/O + encrypt  │
│ Earlier hardware - baseline ~174,000 logs/sec:                  │
│   v2.x (AES):     153,200 unbuffered / 311,400 buffered         │
│   v3.0.0:         148,200 unbuffered / 311,900 buffered         │
│ v6.0.0 run (.NET 8) - baseline ~135,900 logs/sec:               │
│ v6.x (AES-GCM + AAD + end-of-log seal):                         │
│ █████████████████████████████████████░░░░  124,700 (unbuffered) │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  240,400 (buffered)    │
│ 7.0.0 run (.NET 10) - baseline ~171,000 logs/sec:               │
│ v7.x with an RSA-3072 key:                                      │
│ █████████████████████████████████████░░░░  154,500 (unbuffered) │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  247,500 (buffered)    │
│ v7.x with an ML-KEM-768 key:                                    │
│ ████████████████████████████████████████░  169,800 (unbuffered) │
│ FASTER ░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░  274,600 (buffered)    │
│ Neither key is consistently faster across sizes (see tables).   │
│ STATUS: PASS - Exceeds 100,000/sec target                       │
└─────────────────────────────────────────────────────────────────┘
```

### Real-World Scenarios (7.0.0 run, 2026-12-22)

Each key is compared with its own unencrypted baseline from the same run.

**Serilog File Sink - Medium Messages (1000 entries)**
```
                       RSA-3072 key (v2)       ML-KEM-768 key (v3)
Time, baseline:        2,850 μs                2,862 μs
Time, unbuffered:      3,151 μs (+11%)         3,245 μs (+13%)
Time, buffered:        1,109 μs (-61%)         1,115 μs (-61%)
Memory, baseline:      652 KB                  652 KB
Memory, unbuffered:    654 KB   (+0.2%)        655 KB   (+0.5%)
Memory, buffered:      657 KB   (+0.7%)        658 KB   (+1.0%)
Logs/sec, baseline:    350,900                 349,400
Logs/sec, unbuffered:  317,300  (-10%)         308,100  (-12%)
Logs/sec, buffered:    901,900  (+157%)        896,700  (+157%)
Verdict:               ✅ Unbuffered remains the default safe choice with either key
Summary:               +11-13% time, <=1% more memory, 10-12% less throughput (unbuffered)
                       Buffered mode: 61% faster than baseline, +157% throughput
```

**Background Worker (10,000 messages)**
```
buffered: true
                       RSA-3072 key (v2)       ML-KEM-768 key (v3)
Time, baseline:        4.72 ms                 4.81 ms
Time, encrypted:       5.22 ms   (+11%)        5.31 ms   (+10%)
Memory:                4.34 MB   (+0%)         4.34 MB   (+0%)
Logs/sec, baseline:    2,118,200               2,078,600
Logs/sec, encrypted:   1,914,600 (-10%)        1,884,300 (-9%)
Verdict:               ✅ Fine for batch processing and logging to file
    Note: unbuffered is +14% (RSA-3072) and +13% (ML-KEM-768) time at 10,000 messages.
```

**Web API Logging To File.Sink (1,000 requests)**
```
buffered: TRUE
                       RSA-3072 key (v2)       ML-KEM-768 key (v3)
Time, baseline:        1.25 ms                 1.27 ms
Time, encrypted:       1.33 ms   (+6%)         1.39 ms   (+9%)
Memory:                1,003 KB  (+0.1%)       1,005 KB  (+0.3%)
Req/sec, baseline:     798,200                 785,700
Req/sec, encrypted:    751,000   (-6%)         721,200   (-8%)
Verdict:               ✅ Acceptable for web API logging to file, especially buffered
                       Note: It is probably best to log to OTEL not to a file sink.
    Note: unbuffered is +9% time with either key and <=0.3% more memory;
    about 271,000 vs 294,000 req/sec.
```

### Session Establishment (7.0.0 run, 2026-12-22)

A writer pays the first-event write once per file, and a reader pays the header read once per session.
Neither cost repeats per event.

| Key | First-event write | Header read |
|-----|------------------:|------------:|
| RSA-2048 | 13.9 μs | 392 μs |
| RSA-3072 | 27.7 μs | 1,256 μs |
| RSA-4096 | 46.6 μs | 2,800 μs |
| ML-KEM-768 | 32.1 μs | 25.6 μs |
| ML-KEM-1024 | 46.3 μs | 32.7 μs |
| Hybrid ML-KEM-768 + P-256 | 1,707 μs | 989 μs |

ML-KEM-768 reads a session header 49× faster than RSA-3072, because RSA's private-key operation is far
slower than ML-KEM decapsulation. The hybrid key, which `serilog-encrypt generate` creates by default,
costs 1.7 ms to write and 1.0 ms to read a header on this machine.

### Key Findings

✅ **Production Ready** - For applications needing encrypted log files.
✅ **Acceptable Throughput** - +2-14% time with unbuffered encryption in the Serilog file sink suite,
with either key.
✅ **Post-Quantum Keys Add No Per-Event Cost** - With an ML-KEM-768 key every log-writing suite stays
in the same overhead band as RSA-3072. The key only changes the once-per-file header.
🚀 **Faster Decryption With ML-KEM** - A reader opens an ML-KEM-768 session 49× faster than an
RSA-3072 session.
✅ **Integrity Effectively Free** - The v2 format's AAD binding + end-of-log seal (v6.0.0) add no
measurable per-event cost: allocations match the baseline at 10K entries (previously up to 1.2x),
and the time-overhead band is unchanged vs v3.x. Short files show only the fixed per-file header.
✅ **Safe by Default** - Unbuffered mode has no data loss risk (only unflushed data at risk)  
🚀 **Performance Mode Available** - Buffered mode is up to ~6x *faster* than no-encryption
unbuffered at 10K entries (and every cleanly closed file still gets its seal on dispose)
⚠️ **Buffering Trade-off** - Better performance but data loss risk on crashes  
✅ **Zero Lock Contentions** - Safe for multithreaded applications through `Serilog.File.Sink`

---

## Benchmark Details

### 1. Encrypted Stream Benchmarks

Tests the raw performance of `LogWriter`, the encrypting stream:

- **Baseline:** Plain `MemoryStream` write operations
- **Test:** A new `LogWriter` per operation, so each measurement is one session setup plus one frame
- **Parameters:** Buffer sizes of 512, 1024, and 2048 bytes; an RSA-3072 or ML-KEM-768 key
- **Data:** Realistic JSON-formatted log entries

### 2. Serilog File Sink Benchmarks

Tests end-to-end Serilog logging with encryption:

- **Scenarios:** Without encryption, with encryption (unbuffered/buffered)
- **Parameters:**
  - Log entry counts: 100, 1,000, 10,000
  - Message sizes: Small, Medium, Large (with structured properties)
  - Key: RSA-3072 or ML-KEM-768
- **Measures:** Complete pipeline including serialization, formatting, and file I/O

### 3. Web API Request Simulation

Simulates realistic web application logging:

- HTTP request/response logging with structured data
- Method, endpoint, status code, duration, user ID, correlation ID
- Parameters: 100 and 1,000 request simulations, Buffered and Unbuffered modes, RSA-3072 or ML-KEM-768 key
- Multithreaded diagnostics enabled

### 4. Background Worker Simulation

Simulates high-volume background processing:

- Job start/complete, progress updates, occasional warnings
- Parameters: 5,000 and 10,000 message simulations, Buffered and Unbuffered modes, RSA-3072 or
  ML-KEM-768 key

### 5. Session Establishment

Measures the once-per-session cost that depends on the key type:

- **FirstEventWrite:** A new `LogWriter` writes its header and one event, then seals the session on
  dispose
- **HeaderRead:** A `LogReader` with a `LocalKeyProvider` reads that one-event session, recovers the
  session key and checks the seal
- **Parameters:** RSA-2048, RSA-3072, RSA-4096, ML-KEM-768, ML-KEM-1024 and hybrid ML-KEM-768 + P-256
  keys

---

## Best Practices

### Before Running Benchmarks

1. **Close unnecessary applications** - Reduce background noise
2. **Use Release mode** - Always benchmark optimized code
3. **Disable power management** - Prevent CPU throttling
4. **Run multiple times** - Verify consistency of results

### Interpreting Results

- Look for consistent patterns across multiple runs
- Compare against baseline measurements
- Watch for memory allocation increases
- Monitor GC collection frequency

---

## Results & Data

- **[Benchmarks.md](./Benchmarks.md)** - Complete historical benchmark data with detailed tables
- **BenchmarkDotNet.Artifacts/** - Latest benchmark runs (HTML, CSV, Markdown formats)
