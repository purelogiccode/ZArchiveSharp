# Security Policy

## Supported Versions

Security fixes are shipped for the latest release line. Older versions may
receive a fix when the issue is critical and the change is backportable, but
that is not guaranteed.

| Version | Supported |
|---------|-----------|
| 1.5.x   | Yes       |
| < 1.5   | No        |

The `ZArchiveSharp` library, the `ZArchiveSharp.Cli` (`zar`) tool, and the
standalone release bundles are all covered by this policy.

## Reporting a Vulnerability

**Do not open a public issue for a security problem.**

Use GitHub's private vulnerability reporting for this repository:

<https://github.com/purelogiccode/ZArchiveSharp/security/advisories/new>

If private reporting is unavailable, email **contact@purelogiccode.com** with
`ZArchiveSharp security` in the subject. Encrypting the report is not
required, but please avoid attaching sensitive third-party data unless it is
necessary to reproduce the issue.

Please include:

- affected version (`zar --version`, package version, or commit SHA);
- operating system and runtime;
- a description of the impact and the affected component (library, CLI,
  zstd codec, ZAR container, seekable format, batch/7z pipeline, telemetry);
- minimal reproduction steps or a proof of concept;
- whether the issue is already public, and any planned disclosure date.

## What to Expect

- **Acknowledgement:** within 3 business days.
- **Initial triage:** within 7 business days.
- **Fix and disclosure:** coordinated with the reporter. We aim to ship a
  patched release before publishing details, and we will credit reporters who
  want to be credited.

This is a volunteer-maintained open-source project, so these are targets, not
contractual guarantees. There is no bug bounty program.

## Scope

In scope:

- memory-safety, injection, path-traversal/zip-slip, symlink/junction escape,
  or arbitrary-file-write issues in archive extraction;
- decoder bugs reachable from untrusted `.zar` or zstd input, including
  crashes, hangs, out-of-bounds access, and bypasses of the documented decoder
  caps;
- integer-overflow or length-validation flaws in the ZAR, zstd, seekable, or
  batch pipeline code;
- supply-chain or build/release issues affecting published packages;
- accidental disclosure of secrets or user data by the CLI (telemetry,
  update checker, bug reports).

Out of scope:

- expected failures on malformed input when the CLI returns a documented
  error and exits cleanly (for example `Bad zstd magic`, `Too many paths
  specified`, or an invalid `--level`);
- resource exhaustion that stays within the documented decoder and extraction
  limits;
- vulnerabilities in third-party tools invoked by `--batch` (7z binaries) or
  in the .NET runtime itself - report those upstream;
- issues that require the attacker to already control the user's machine,
  account, or archive output directory.

## Security Design Notes

- Decoder caps are configurable and default to a 512 MiB window and 512 MiB
  frame content size; total output is bounded by
  `ZstdDecoderOptions.MaxTotalOutputSize`.
- Extraction validates entry names before touching host paths, rejects
  traversal/absolute/device names, re-validates resolved paths, caps nesting,
  and writes through scratch files that are moved into place only after the
  size check.
- The CLI never stores dictionaries in archives; `--dict` paths are supplied
  by the caller on both sides.
- Telemetry (usage stats, update checks, bug reports) is opt-out with
  `--no-telemetry` or `ZAR_BUG_REPORT=off`; expected usage/input errors are
  never uploaded.

## Disclosure Policy

We follow coordinated disclosure. Please give us a reasonable opportunity to
release a fix before publishing technical details. If a report is not
acknowledged within the targets above, contact us again at
**contact@purelogiccode.com**.
