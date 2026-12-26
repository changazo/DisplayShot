# Version Compatibility & Portable Build Inventory

## 1. Product Versioning Policy (`v0.1.0`)

Both DisplayShot editions — **DisplayShot Basic** (`DisplayShot.exe` + `DisplayShot.Basic.Cli.exe`) and **DisplayShot Eccentric** (`DisplayShot.Eccentric.exe` + `DisplayShot.Eccentric.Cli.exe`) — together with the optional `DisplayShot.Mcp.exe` adapter share a canonical SemVer product version declared in [`VERSION`](../../VERSION) (**`0.1.0`**):

- **Canonical product version (`VERSION`, `EditionProfile.CurrentAppVersion`, `AssemblyInformationalVersion`, CLI `system version`, MCP `serverInfo.version`, `release-manifest.json`):** `0.1.0`
- **Win32 PE & side-by-side manifest version (`AssemblyVersion`, `AssemblyFileVersion`, `src/Basic/app.manifest`, `src/Eccentric/app.manifest`):** `0.1.0.0`
- **Automated parity enforcement:** `tools/InspectPe.cs --expected-version 0.1.0` (invoked by `build.sh audit-isolation`, `tests/run_all.sh`, `tools/package_release.py`, and `tools/verify_windows.ps1`) plus `M1-ID-09`, `M2-CLI-01/01b`, `M8-MCP-04/14`, and `REL-01/04` fail closed if any binary, manifest, CLI, or MCP response drifts from `VERSION`.
- **Historical baseline:** Single-edition tag `v1.0.1` (`8712afa36d951c40429177f2ce0bc0fbedfc372a`) remains pinned and immutable as the historical rollback artifact and `168,960 B` Basic size-regression baseline.

## 2. Protocol Compatibility Matrix (E-05)

Protocol compatibility is governed by `protocolMajor.protocolMinor` (`1.0`), **not** application release strings.

| CLI / MCP Protocol | GUI / IPC Host Protocol | Result |
|---|---|---|
| `1.0` | `1.0` | Compatible (`OK`). |
| `1.0` | `1.x` (additive minor) | Compatible (`OK`); unknown additive response fields ignored cleanly. |
| `1.x` | `2.0` (major mismatch) | Fail closed with exit `11` (`VERSION_MISMATCH`). |
| `basic` CLI/MCP | `eccentric` GUI/CLI | Fail closed with exit `11` (`EDITION_MISMATCH`). No cross-edition fallback. |
| `0.1.0` CLI (protocol `1.0`) | Archived `v1.0.1` (`8712afa`) | Unsupported (`v1.0.1` is immutable historical rollback artifact; not agent-compatible). |

## 3. Measured Portable Build Inventory (`v0.1.0`)

> Note: Linux Mono byte sizes below are verified via `./tests/run_all.sh` (`mcs 6.8.0.105`) and Microsoft `.NET Framework 4.8` (`csc.exe 4.8.3761.0`) sizes via `build.cmd all` in Wine 11.0. Bare-metal Windows 10/11 hardware verification and startup latency benchmarks remain **`PENDING_WINDOWS`** and must be recorded on Windows 10/11 via [`tools/verify_windows.ps1`](../../tools/verify_windows.ps1) before publishing release binaries.

| Deliverable (`v0.1.0`) | Tier | MS `csc.exe 4.8` Size | Linux Mono Size | Regression Gate | Referenced Assemblies (PE Audit) | Network Refs |
|---|---|---:|---:|---|---|---|
| Historical `v1.0.1` `DisplayShot.exe` | Historical Basic | `168,960` B (pinned) | — | Baseline (`1.00×`) | `mscorlib`, `System`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.exe` (`0.1.0`) | Basic GUI Core | **`166,400` B** (`0.9848×`) | `168,960` B (`1.0000×`) | `<= 211,200` B (`1.25×`) — **PASS** (smaller than `v1.0.1`) | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Basic.Cli.exe` (`0.1.0`) | Basic Agent Pack | **`180,736` B** | `187,392` B | Reported separately; zero Eccentric types — **PASS** | `mscorlib`, `System`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Eccentric.exe` (`0.1.0`) | Eccentric GUI Core | **`848,384` B** (`0.81 MiB`) | `874,496` B | Low single-digit MB target (< 1 MB, incl. 32 assets) — **PASS** | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Eccentric.Cli.exe` (`0.1.0`) | Eccentric Agent Pack | **`525,824` B** (`0.50 MiB`) | `550,912` B | Reported separately — **PASS** | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Mcp.exe` (`0.1.0`) | Optional MCP Adapter | **`98,304` B** (`96.0 KiB`) | `100,352` B | Protocol-only (zero WinForms/render engine) — **PASS** | `mscorlib`, `System`, `System.Drawing` | `0` |

## 4. Optional Vetted Offline Pack Manifest Contract (`P-04`) & 5-Tier Release Packager (`E-03`)

- **Pack Builder & Verifier (`tools/pack_tool.py`):** Builds and verifies `pack.manifest.json` (`schemaVersion: "1.0"`, `protocolMajor: 1`) for `"ocr_text"`, `"barcode"`, `"ocr_formula"`, `"media_mp4"`, and `"translate"` packs across `"x64"`, `"x86"`, and `"anycpu"`. Enforces strict pack-root containment (zero `PATH` lookup, zero traversal/symlink escape), required `LICENSE`/`NOTICE` file inside pack root, and exact SHA-256 verification of the executable and every declared data file.
- **5-Tier Portable Release Packager (`tools/package_release.py`):** Stages the 5 separate portable ZIP tiers (`DisplayShot-Basic-Core`, `DisplayShot-Basic-Agent-Pack`, `DisplayShot-Eccentric-Core`, `DisplayShot-Eccentric-Agent-Pack`, `DisplayShot-Optional-Mcp`) into `dist/` (gitignored), runs `InspectPe.exe` isolation, `--expected-version`, and zero-network audits, embeds live Basic & Eccentric `system capabilities --json` manifests, and writes canonical `release-manifest.json` with `appVersion` (`0.1.0`), explicit `buildKind` (`linux_mono_cross_build` vs `windows_net4x_native`), and `windowsHardwareVerified` honesty flags.
