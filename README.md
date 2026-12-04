# ZArchiveSharp

[![NuGet](https://img.shields.io/nuget/v/ZArchiveSharp.svg)](https://www.nuget.org/packages/ZArchiveSharp)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ZArchiveSharp.svg)](https://www.nuget.org/packages/ZArchiveSharp)
[![CLI NuGet](https://img.shields.io/nuget/v/ZArchiveSharp.Cli.svg?label=CLI)](https://www.nuget.org/packages/ZArchiveSharp.Cli)
[![GitHub release](https://img.shields.io/github/v/release/purelogiccode/ZArchiveSharp?label=release&sort=semver)](https://github.com/purelogiccode/ZArchiveSharp/releases)
[![CI](https://github.com/purelogiccode/ZArchiveSharp/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/purelogiccode/ZArchiveSharp/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![.NET 8.0 | 9.0 | 10.0 | 11.0](https://img.shields.io/badge/.NET-8.0%20%7C%209.0%20%7C%2010.0%20%7C%2011.0-512BD4.svg)](https://dotnet.microsoft.com/download)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-lightgrey.svg)](https://github.com/purelogiccode/ZArchiveSharp/releases)
[![AOT compatible](https://img.shields.io/badge/AOT-compatible-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Trimmable](https://img.shields.io/badge/trimmable-yes-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/trimming/trim-self-contained)
[![Zero dependencies](https://img.shields.io/badge/dependencies-0-brightgreen.svg)](https://www.nuget.org/packages/ZArchiveSharp#dependencies-body-tab)
[![Byte-identical to libzstd 1.5.7](https://img.shields.io/badge/byte--identical-libzstd%201.5.7-blue.svg)](docs/benchmarks.md)
[![RFC 8878](https://img.shields.io/badge/zstd-RFC%208878-blue.svg)](https://datatracker.ietf.org/doc/html/rfc8878)
[![ZArchive 0.1.2 compatible](https://img.shields.io/badge/ZArchive-0.1.2-blue.svg)](https://github.com/Exzap/ZArchive)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](https://github.com/purelogiccode/ZArchiveSharp/pulls)

**Pure-C# port of the [ZArchive 0.1.2](https://github.com/Exzap/ZArchive) library** — directory-tree archives with per-block zstd compression. Zero native dependencies, BCL only; trimmable and AOT-compatible (`net8.0` / `net9.0` / `net10.0` / `net11.0`).

## Features

- **Byte-identical output** to the original C++ `zarchive.exe` and libzstd 1.5.7
- **Full RFC 8878 zstd encoder & decoder** (levels 1–22, all 9 strategies) — no native dependencies
- **Streaming API** — `ZstdCompressionStream` / `ZstdDecompressionStream` (chunk-size free, 10 MiB round-trips tested)
- **Dictionary use** — compress/decompress with supplied dicts (formatted + raw prefix); `ZstdDictionary`, per-file 4× smaller small entries (training out of scope)
- **At native speed on the hot path** — L6 64 KiB ≈1.0× libzstd 1.5.7, decode ≈1.0× (measured; see [Benchmarks](docs/benchmarks.md))
- **Seekable zstd format** (Foot + Head) — zeekstd-compatible framing
- **Pipeline engine** — parallel batch pack/extract with progress, pause, cancellation & collision policies, byte-identical block-level parallelism inside a single pack/extract, plus the 7z archive-container stage (`.zip/.7z/.rar` → ISO/dir → `.zar` in one `zar --batch` run)
- **Hardened extraction** — zip-slip/device-name rejection with resolved-path re-validation, 1024-level nesting cap, and scratch-and-move writes that never leave truncated files
- **Mount-friendly reader API** — node-handle directory walks, canonical names, seekable per-entry streams, specific open-failure reasons, and parallel block decode (decompression outside the lock) for virtual file systems
- **Name-table order control** — `ZarPipelineOptions.NameOrder` pre-seeds the writer so archives can match discovery-order packers byte-for-byte
- **CLI tool** — `zar` command matching `zarchive.exe` exit codes and behavior, with `--` path escapes, strict option validation, collision policies, and opt-out telemetry (`--no-telemetry` / `ZAR_BUG_REPORT=off`)
- **Trimmable & AOT-compatible** — works with Native AOT deployment
- **Zero runtime dependencies** — BCL only, no `unsafe` code in the zstd path

## Quick Start

### Install

```bash
dotnet add package ZArchiveSharp
```

### Pack & Extract

```csharp
using ZArchiveSharp;

// Pack a directory (each 64 KiB block zstd level 6 by default)
ZArchiveTool.Pack(@"C:\game", @"C:\game.zar");

// Extract it back
ZArchiveTool.Extract(@"C:\game.zar", @"C:\game_out");
```

### Low-Level Writer / Reader

```csharp
using ZArchiveSharp;
using ZArchiveSharp.Zstd;

// Write an archive
using var output = File.Create("game.zar");
using var writer = new ZArchiveWriter(output); // default: ZstdCompressor level 6
writer.StartNewFile("readme.txt");
writer.AppendData("hello"u8);
writer.Finalize();

// Read it back
using var reader = ZArchiveReader.TryOpen("game.zar");
```

### Mount-Friendly Random Access

```csharp
using ZArchiveSharp;

using var reader = ZArchiveReader.TryOpen("game.zar",
    new ZArchiveReaderOptions { FileShare = FileShare.ReadWrite },
    out var failure);
if (reader == null)
{
    Console.WriteLine($"Invalid archive: {failure}");
    return;
}

// Enumerate with node handles (no path rebuilds); stream any file.
for (uint i = 0; i < reader.GetDirEntryCount(ZArchiveReader.RootNode); i++)
{
    if (reader.TryGetDirEntry(ZArchiveReader.RootNode, i, out var node, out var entry) && entry.IsFile)
    {
        using var stream = reader.OpenRead(node);
        // stream.CopyTo(destination);
    }
}
```

`TryGetNodeName` returns the stored (canonical) name for a handle, and
`EntryCount` / `TotalUncompressedSize` report archive stats computed at open.
Open failures are specific: `ZArchiveOpenFailure` distinguishes `BadMagic`,
`UnsupportedVersion`, `LengthMismatch`, `SectionOutOfRange`, `FileNotFound`,
`InvalidPath`, and the other validation and I/O reasons. Distinct 64 KiB
blocks decompress in parallel; `CacheBlockCount` tunes the shared LRU cache.

### Standalone zstd Compression

```csharp
using ZArchiveSharp.Zstd;

// Compress (byte-identical to libzstd)
var compressor = new ZstdCompressor(ZstdCompressionOptions.FromLevel(6));
byte[] frame = compressor.CompressBlock(data); // single-shot, any size

// Decompress
byte[] back = ZstdCompressor.DecompressFrame(frame, maxSize: data.Length);
```

### Streams & Dictionaries

```csharp
using ZArchiveSharp.Zstd;

// Stream a file through zstd (any chunk size; flushed, never closed)
using var input = File.OpenRead("big.bin");
using var output = File.Create("big.zst");
using var enc = new ZstdCompressionStream(output, level: 6);
input.CopyTo(enc);

// Compress small entries with a dictionary (4× smaller here)
var dict = ZstdDictionary.FromRawPrefix(prefixBytes);
var opts = new ZstdCompressionOptions { Level = 6, Dictionary = dict };
byte[] small = new ZstdCompressor(opts).CompressBlock(entry);
byte[] orig = ZstdDecompressor.Decompress(small, dict);
```

### API Surface

| Subsystem | Key types | One line |
|-----------|-----------|----------|
| Container | `ZArchiveWriter`, `ZArchiveReader`, `ZArchiveTool` | Directory-tree `.zar` archives; `Pack`/`Extract` one-liners |
| zstd codec | `ZstdCompressor`, `ZstdDecompressor`, `ZstdCompressionOptions`, `ZstdDecoderOptions` | Levels 1–22, byte-identical to libzstd 1.5.7 |
| Streams & dicts | `ZstdCompressionStream`, `ZstdDecompressionStream`, `ZstdDictionary` | `Stream` wrappers; formatted + raw-prefix dictionary use |
| Seekable | `SeekableWriter`, `SeekableReader`, `SeekTable`, `SeekableOptions` | Foot + Head seek tables, subrange decode |
| Pipeline | `ZarPipeline`, `ZarPackEngine`, `ZarPipelineOptions`, `ZarBatchRequest`, `ProcessRunner`, `SevenZip` | Parallel batches, 7z container stage, collision policies |
| CLI runners | `ZarchiveCli`, `ZstdCli`, `SeekableCli` | Callable forms of every `zar` command (same exit codes) |

Full signatures: [API Reference](docs/api-reference.md).

### CLI Tool

```bash
# Install as a global tool
dotnet tool install -g ZArchiveSharp.Cli

# Pack a directory
zar <directory> [output.zar]

# Extract an archive
zar <archive.zar> [output_dir]

# Convert XISO to .zar (Redump ISOs auto-detected: packs the game partition)
zar --iso <game.iso> [output.zar]

# Raw zstd files (stdin/stdout by default, pipes compose)
zar zstd --compress big.bin big.zst
zar zstd --decompress big.zst big.bin
zar zstd -c big.bin | zar zstd -d > big.bin

# Archives with dictionaries + checksums
zar --dict words.dict --check <directory> [output.zar]

# Seekable zstd files (zeekstd-compatible framing + slicing)
zar seekable compress big.bin big.zst
zar seekable list big.zst
zar seekable decompress --from 1M --to 2M big.zst slice.bin

# Batch: archives through 7z to ISO/dir to .zar, ISOs straight to .zar
zar --batch C:\games C:\archives
zar --batch --mode extract-archive C:\games C:\unpacked
zar --batch --seven-zip "D:\tools\7z.exe" C:\games C:\archives

# Paths that begin with '-' via the option terminator
zar -- -odd-directory out.zar
```

The CLI also ships as framework-dependent standalone bundles (per platform
and architecture; `.zip` on Windows, `.tar.gz` on Linux, `.dmg` on macOS).
The executable is `ZArchiveSharp` (`ZArchiveSharp.exe` on Windows), so
replace `zar` with `ZArchiveSharp` in the examples above. Help and usage text
always print the name it was launched as.

The CLI sends opt-out telemetry (anonymous usage stats, a background update
check, and bug reports for unexpected defects; expected usage, input, and
environment errors are never reported). Disable it with
`--no-telemetry` or `ZAR_BUG_REPORT=off`; `--help`/`--version` never send
anything.

## Projects

| Project | Description |
|---------|-------------|
| **ZArchiveSharp** | Core library — archive reader/writer, zstd codec, seekable format, pipeline |
| **ZArchiveSharp.Cli** | Command-line tool (`zar`) — pack, extract, convert, batch operations |
| **ZArchiveSharp.Benchmarks** | BenchmarkDotNet performance suite |
| **ZArchiveSharp.Fuzz** | Deterministic ZAR mutation fuzzer for the reader/extractor (CI `fuzz-smoke`) |
| **ZArchiveSharp.Tests** | Comprehensive test suite (4296 tests on .NET 8/9/10/11 + 43 CLI battle tests, parity validation) |

## Documentation

- **[Getting Started](docs/getting-started.md)** — Installation, setup, and first steps
- **[API Reference](docs/api-reference.md)** — Complete library API documentation
- **[CLI Reference](docs/cli-reference.md)** — Command-line tool usage and options
- **[Zstd Compression](docs/zstd-compression.md)** — Compression levels, strategies, and tuning
- **[ZAR Format](docs/zar-format.md)** — Archive format specification and internals
- **[Seekable Format](docs/seekable-format.md)** — Seekable zstd framing (Foot + Head)
- **[Pipeline](docs/pipeline.md)** — Batch operations, progress, and collision handling
- **[Benchmarks](docs/benchmarks.md)** — Performance characteristics and tuning
- **[FAQ](docs/faq.md)** — Frequently asked questions
- **[Release Notes](docs/release-notes.md)** — Version history and upgrade notes
- **[What's New](WhatsNew.md)** — v1.5.0 release notes (.NET 11, decode fuzzing, reader benchmarks, platform bundles, security setup)

## Byte-Identity Target

The encoder, archive container and seekable framing are **byte-identical** to the frozen references (libzstd 1.5.7, zeekstd). The test suite proves it against native tools on thousands of vectors, and `ZArchiveSharp.Tests/Goldens/` pins native bytes so CI holds the line with no toolchain installed.

Two known boundaries:
- The shipped `zarchive.exe` bundles libzstd 1.5.2, whose level 6 can differ from 1.5.7 on multi-transition hetero 64 KiB blocks. Our frames follow the frozen 1.5.7.
- The reference C seekable library writes plain zstd frames while zeekstd sets the frame content-checksum flag. Both flavors are valid; our reader decodes both, our writer emits the zeekstd flavor.

## Limits

- No dictionary *training* (use only), no legacy frames, no multithreading inside one zstd frame (each 64 KiB block is an independent frame, so packs/extracts parallelize across blocks, byte-identical)
- Decoder caps (configurable): 512 MiB window, 512 MiB frame content
- Corrupt archives throw documented exceptions; truncations always fail the open

## Requirements

- .NET 8.0, 9.0, 10.0, or 11.0
- No native dependencies

## Security

Please do not report vulnerabilities in public issues. Use GitHub private
vulnerability reporting at
[Security Advisories](https://github.com/purelogiccode/ZArchiveSharp/security/advisories/new)
or follow [SECURITY.md](SECURITY.md) for the fallback contact, scope, and
response targets.

## License

**MIT** — see [LICENSE](LICENSE). ZArchiveSharp incorporates permissively
licensed components (ZArchive, libzstd, zeekstd, seekable-zstd, benchmark
baselines); their notices are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

Contributions are welcome (accepted under the MIT project license)! Please see
the [issue tracker](https://github.com/purelogiccode/ZArchiveSharp/issues)
for known issues and feature requests. Automated/AI contributors should read
[AGENTS.md](AGENTS.md) first.
