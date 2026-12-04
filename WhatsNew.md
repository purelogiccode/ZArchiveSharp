# What's New in v1.5.0

**Release automation, .NET 11, decode fuzzing, and actionable diagnostics.**

**Provenance:** `4296/4296` library tests green on **each** target runtime
(`net8.0`, `net9.0`, `net10.0`, `net11.0`), `43/43` CLI battle tests, a
20-second seeded fuzz smoke (3,212 mutations, zero failures), and a clean
`jb inspectcode` warning pass. CI repeats the gate on Ubuntu, Windows and
macOS with no native toolchain installed.

## Highlights

### .NET 11 and refreshed dependencies
- Every project targets `net8.0`, `net9.0`, `net10.0` and `net11.0`;
  `LangVersion` is 15.
- `global.json` pins SDK `11.0.100` (the first installable .NET 11 SDK;
  `setup-dotnet` does not apply `rollForward`).
- Package bumps: XISOSharp 2.2.0, Serilog 4.4.1, Microsoft.NET.Test.Sdk
  18.12.0, xunit.runner.visualstudio 4.0.1, coverlet.collector 10.1.1,
  analyzers 3.0.344/5.0.1, SourceLink 11.0.100; benchmark-only
  ZstdSharp.Port 0.9.1.
- The benchmark project now targets `net11.0`.

### ZAR decode fuzzing and reader benchmarks
- **`ZArchiveSharp.Fuzz`** - a deterministic mutation fuzzer for the ZAR
  reader, mount API, entry streams and extractor. It starts from synthetic
  mixed, long-name and dictionary/checksum archives, mutates bytes and
  structure (bit flips, truncation, appends, zero/splice ranges, footer/tree
  patches), and fails on undocumented exceptions, hangs, overload
  disagreements or mismatched open-failure codes. CI runs a 120-second
  `fuzz-smoke` pass with a fixed seed.
- **`ZarReaderBenchmarks`** - open (byte[]/stream/path), mount enumeration,
  random single/cross-block and cold-cache reads, entry streams, and
  sequential vs parallel extraction. Baselines are recorded in
  `docs/benchmarks.md`.

### Hardening and diagnostics
- Extraction rejects entry names containing control characters (including
  NUL) as unsafe before any host path API sees them; `EnsureWithinRoot` maps
  an invalid host path to the documented corrupt-archive
  `InvalidOperationException` instead of leaking `ArgumentException`.
- Expected user, usage, input and environment failures (invalid option
  values, too many paths, non-zstd input, existing outputs, missing
  dictionaries, cancellation) stay on the console but are no longer uploaded
  to the bug-report API. Only unexpected defects are reported, so entries
  like the invalid `--level`, `Too many paths` and `Bad zstd magic` reports
  no longer become issues.
- A full `jb inspectcode` warning pass is clean; redundant casts and
  assignments, dead branches and nullable-contract mismatches were removed
  without changing archive or zstd bytes.

### Release bundles by platform
Tagged releases now build the tested tag in CI and attach:

- `.tar.gz` bundles for `linux-x64` and `linux-arm64`;
- `.dmg` disk images for `osx-x64` and `osx-arm64`;
- `.zip` bundles for `win-x64` and `win-arm64` (unchanged).

The standalone bundles remain framework-dependent and target .NET 10 (they
run on .NET 10 and 11). macOS bundles are unsigned; the CLI README documents
the Gatekeeper quarantine workaround.

### Repository security
- `SECURITY.md` documents supported versions, private reporting, scope and
  coordinated disclosure.
- Dependabot alerts and security updates, secret scanning with push
  protection, private vulnerability reporting, and CodeQL default setup
  (C# + GitHub Actions, weekly) are enabled.
- `AGENTS.md` documents build/test/release invariants for automated
  contributors.

## Upgrade notes

- **No wire-format changes.** ZAR archives, zstd frames, seekable framing and
  CLI exit codes are unchanged; recompiling is enough.
- **Public API nullability only.** `ZArchiveReader.TryOpen` byte-array/stream
  overloads and `LookUp` now annotate their null-tolerant parameters as
  nullable; runtime behavior is unchanged.
- **Bundle runtime:** standalone bundles target .NET 10; the global tool and
  NuGet package select the best installed runtime from the multi-target
  package.
- **CI:** tag pushes publish NuGet packages and attach the platform bundles
  to the GitHub release.

# What's New in v1.4.0

**Versioning:** package versions derive from git tags via MinVer
(`v`-prefixed annotated tags). Tagging `v1.4.0` stamps 1.4.0 on the
`ZArchiveSharp` library, the `ZArchiveSharp.Cli` (`zar`) tool, the test
projects and the benchmarks together.

**Provenance:** Release build, `0` warnings / `0` errors;
`4292/4292` library tests green on **each** target runtime (`net8.0`,
`net9.0`, `net10.0`) plus `43/43` CLI battle tests. CI
(`.github/workflows/ci.yml`) repeats the suites on Ubuntu/Windows/macOS —
with no native toolchain installed — and packs both NuGet packages on every
push.

**License:** **MIT**, for the complete codebase. See [LICENSE](LICENSE) and
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Highlights

### Original, MIT-licensed pipeline layer
The batch pipeline was rewritten as an independent implementation:
`ZarPipeline`, `ZarPackEngine`, `ProcessRunner`, `SevenZip`,
`ProcessableFiles`, `ZarSettings`, the stage-weight/progress model and the
CLI batch orchestration. The public surface is unchanged — same types,
members, progress semantics, collision policies and exit codes — but the
repository no longer contains code derived from non-MIT sources. The frozen
reference sources (ZArchive, libzstd, zeekstd, ZstdSharp) remain
acknowledged in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) as
specification/oracle references only.

### Stricter per-item batch isolation
- **Malformed source paths fail their own batch item.** Destination
  resolution now runs inside the per-item fault guard, so a source that
  cannot be mapped to an output (invalid path characters, for example) comes
  back as a `Failed` `ZarItemResult` for that item instead of an
  `AggregateException` that aborts `ZarPipeline.PackBatch`/`ExtractBatch`.
- **`ProcessRunner` cannot stall on a held stderr pipe.** When a grandchild
  process inherits the tool's stderr and keeps it open past the tool's exit,
  the bounded drain wait now stops the asynchronous pump — keeping the lines
  already read for the failure message — instead of leaving it hanging.

### Continuous integration
`.github/workflows/ci.yml` builds and tests on Ubuntu, Windows and macOS,
packs both NuGet packages, and publishes on `v*` tags:

- full history is fetched so MinVer sees the release tags (a shallow
  checkout stamped `0.0.0-alpha` and broke the `--iso` tests);
- the library test project multi-targets `net8.0`/`net9.0`/`net10.0`, so the
  full suite runs against every runtime the packages target;
- CLI test harnesses fold POSIX exit statuses back to the signed codes the
  assertions use and quote the resolved executable path;
- the same-stem batch tar test writes Ustar (the Homebrew 7z on macOS
  runners cannot read .NET's default PAX tar).

### Maintenance
- Package bumps: Meziantou.Analyzer 3.0.290, Microsoft.NET.Test.Sdk
  18.10.1, coverlet.collector 10.1.0, XISOSharp 1.4.0.
- IDE/analyzer cleanups; the batch settled-counter is now a small reference
  type instead of a captured mutable local.

## Upgrade notes

- **No API, wire-format or CLI changes since v1.3.0.** Archive bytes, zstd
  frames, exit codes and the reader surface are unchanged; recompiling is
  enough, and no data migration is needed.
- **NuGet metadata:** packages now declare the SPDX expression
  `<license type="expression">MIT</license>` instead of embedding the
  license as `PackageLicenseFile`. `LICENSE` and `THIRD-PARTY-NOTICES.md`
  are still packed into every package.
- **Behavior changes only for malformed input:** a batch item whose output
  path cannot be resolved now reports `Failed` for that item instead of
  throwing, and a tool whose stderr stays open past exit no longer delays
  the result.

## Full change list since v1.3.0

- `license:` relicense under MIT and rewrite the pipeline layer as an
  original implementation; scrub third-party derivations from code, docs,
  packaging and git history
- `fix:` batch destination-resolution faults are isolated per item
- `fix:` stop the stderr drain pump when a grandchild holds the pipe open
- `ci:` GitHub Actions matrix (Ubuntu/Windows/macOS), NuGet packing and
  tag-driven publishing; full-history checkout for MinVer; portable CLI test
  harnesses
- `test:` Ustar same-stem batch tar; malformed-path batch isolation test
- `chore:` analyzer, test SDK, coverlet and XISOSharp package bumps
- `refactor:` captured batch settled-counter replaced by a counter object;
  IDE style cleanups
- `docs:` README, FAQ, pipeline and release-notes updates for the MIT
  relicense
