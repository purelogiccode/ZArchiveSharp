# AGENTS.md

Instructions for AI coding agents and automated contributors working in this
repository. Read `README.md`, `docs/cli-reference.md`, and `SECURITY.md` before
changing behavior.

## Repository Layout

| Path | Purpose |
|------|---------|
| `ZArchiveSharp/` | Core library: ZAR container, zstd codec, seekable format, pipeline engine |
| `ZArchiveSharp.Cli/` | `zar` CLI (`ZArchiveSharp` executable in release bundles) |
| `ZArchiveSharp.Tests/` | Main test suite and native-vector parity tests |
| `ZArchiveSharp.CliBattleTests/` | CLI contract tests against the oracle (when available) |
| `ZArchiveSharp.Fuzz/` | Deterministic ZAR mutation fuzzer |
| `ZArchiveSharp.Benchmarks/` | BenchmarkDotNet suite; baselines live in `docs/benchmarks.md` |
| `References/` | Frozen native reference binaries/vectors used by parity tests |
| `docs/` | User and format documentation |
| `.github/workflows/` | CI, fuzzing, packing, release publishing |

## Build and Test

Use the pinned SDK from `global.json` (.NET 11 toolchain). Projects multi-target
`net8.0`, `net9.0`, `net10.0`, and `net11.0`; keep new code compatible with the
oldest target unless the project explicitly says otherwise.

```bash
dotnet restore
dotnet build --configuration Release

# Full library suite (one TFM at a time; timing tests are sensitive)
dotnet test ZArchiveSharp.Tests/ZArchiveSharp.Tests.csproj -c Release -f net10.0

# CLI battle tests (net11.0; oracle comparisons skip when References/zarchive.exe is absent)
dotnet test ZArchiveSharp.CliBattleTests/ZArchiveSharp.CliBattleTests.csproj -c Release -f net11.0

# Deterministic fuzz smoke (2 minutes)
dotnet run --project ZArchiveSharp.Fuzz/ZArchiveSharp.Fuzz.csproj -c Release -- --seconds 120 --seed 20261107
```

Treat warnings as errors. The projects run Meziantou.Analyzer and
Roslynator.Analyzers, so fix diagnostics instead of suppressing them unless a
suppression is already justified in the surrounding code.

## Hard Invariants

- **Byte identity:** zstd frames, ZAR archives, and seekable framing are
  compared byte-for-byte with libzstd 1.5.7, zeekstd, and the frozen
  `zarchive.exe` vectors. Do not change output bytes for existing inputs.
- **CLI parity:** stdout/stderr text and exit codes follow the
  `zarchive.exe` contract unless a deviation is documented in
  `docs/cli-reference.md` and covered by tests.
- **No new runtime dependencies** in the library; it must stay BCL-only,
  trimmable, and Native AOT compatible. Do not add `unsafe` code to the zstd
  path.
- **Determinism:** packing order and parallel block output must not depend on
  worker scheduling.
- **Security:** extraction is hostile-input code. Preserve zip-slip checks,
  resolved-path re-validation, nesting caps, and scratch-and-move writes. See
  `SECURITY.md`.
- **Telemetry:** expected user/input/environment errors stay console-only.
  Tag them with `CliLog.UserError`; only unexpected defects should reach the
  bug-report sink.

## Code Style

- Follow the existing file-scoped namespaces, `var` usage, nullable
  annotations, and XML documentation on public/internal members.
- Prefer small, explicit changes over broad rewrites; match surrounding naming
  and patterns.
- Keep CLI messages stable. If a message must change, update the battle tests
  and `docs/cli-reference.md` together.
- Add a focused regression test for every bug fix. For CLI behavior, prefer a
  black-box test in `ZArchiveSharp.Tests` or `ZArchiveSharp.CliBattleTests`.
- Do not commit generated `bin/`, `obj/`, benchmark artifacts, secrets, API
  keys, or user paths. The bug-report API key is intentionally obfuscated;
  never replace it with a plaintext credential.

## Pull Request Checklist

- [ ] `dotnet build -c Release` passes with zero warnings/errors.
- [ ] Relevant tests pass on at least `net10.0`; run the full suite when the
      change touches shared codec/container code.
- [ ] New behavior is documented in `docs/` or `WhatsNew.md`.
- [ ] Security-sensitive changes consider `SECURITY.md` and the fuzzer.
- [ ] No telemetry or bug-report noise is introduced for expected user errors.
- [ ] Commit messages use the existing `fix:`, `feat:`, `test:`, `docs:`,
      `build:`, `ci:`, or `chore:` prefixes.

## Releases

Tagging `v*` runs CI and publishes both NuGet packages. The same tag builds
standalone framework-dependent bundles for `win-x64`/`win-arm64` (`.zip`),
`linux-x64`/`linux-arm64` (`.tar.gz`), and `osx-x64`/`osx-arm64` (`.dmg`), then
attaches them to the GitHub release. The bundle TFM, RIDs, and archive formats
live in `.github/workflows/ci.yml`; keep `docs/cli-reference.md` and the CLI
README in sync when they change.

## Useful Commands

```bash
# Build and run the CLI from source
dotnet run --project ZArchiveSharp.Cli/ZArchiveSharp.Cli.csproj -- --help

# Pack/extract a scratch directory
dotnet run --project ZArchiveSharp.Cli/ZArchiveSharp.Cli.csproj -- ./scratch ./scratch.zar

# Disable all outbound telemetry while testing
ZAR_BUG_REPORT=off dotnet run --project ZArchiveSharp.Cli/ZArchiveSharp.Cli.csproj -- --help
```

On Windows PowerShell, set `$env:ZAR_BUG_REPORT = "off"` for the session.

## Reporting Security Issues

Do not open a public issue or include exploit details in a PR. Follow
`SECURITY.md` and use GitHub private vulnerability reporting:
<https://github.com/purelogiccode/ZArchiveSharp/security/advisories/new>.
