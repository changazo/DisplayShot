# Version Compatibility & Portable Build Inventory

## 1. Three-Product Versioning Policy (`Classic v1.0.1` vs `Basic & Eccentric v0.1.0`)

This repository builds **three distinct portable Windows products** with explicit, non-overlapping version lines:

1. **DisplayShot Classic (`v1.0.1` · `DisplayShot.Classic.exe`):**
   - The simpler, standalone single-EXE screenshot app (zero CLI, zero IPC, zero automation/agent plumbing).
   - Preserves the stabilized `v1.0.1` codebase directly under `src/Classic/` (with isolated `DisplayShot.Classic.*` mutex/INI/Run-key identity so it coexists cleanly in the same folder next to Basic and Eccentric).
   - **PE & manifest version:** `AssemblyVersion("1.0.1.0")`, `AssemblyFileVersion("1.0.1.0")`, `AssemblyInformationalVersion("1.0.1")`, `src/Classic/app.manifest` (`1.0.1.0`).
   - **Immutable git tag:** Original single-edition tag `v1.0.1` (`8712afa36d951c40429177f2ce0bc0fbedfc372a`) remains pinned and untouched as the historical rollback artifact and `168,960 B` size-regression baseline.
2. **DisplayShot Basic (`v0.1.0` · `DisplayShot.exe` + `DisplayShot.Basic.Cli.exe`):**
   - New-generation lightweight GUI keeping Basic's exact 7-tool simplicity, paired with the local file-mode CLI, `.dsproj.json` projects, one-shot capture handoff, and optional `DisplayShot.Mcp.exe --edition basic` (17 isolated tools).
3. **DisplayShot Eccentric (`v0.1.0` · `DisplayShot.Eccentric.exe` + `DisplayShot.Eccentric.Cli.exe`):**
   - New-generation offline visual workstation (14 tools, opaque redaction, pins, Beautify & Compose, scroll stitching, GIF/MP4 recording, vetted offline OCR/QR/translate packs, Dark/Light themes, live named-pipe companion sessions) plus optional `DisplayShot.Mcp.exe --edition eccentric` (51 strict-schema tools).

For both `v0.1.0` products (and `DisplayShot.Mcp.exe`):
- **Canonical product version (`VERSION`, `EditionProfile.CurrentAppVersion`, `AssemblyInformationalVersion`, CLI `system version`, MCP `serverInfo.version`, `release-manifest.json` `appVersion`):** `0.1.0`
- **Win32 PE & side-by-side manifest version (`AssemblyVersion`, `AssemblyFileVersion`, `src/Basic/app.manifest`, `src/Eccentric/app.manifest`):** `0.1.0.0`
- **Automated parity enforcement:** `tools/InspectPe.cs --expected-version` (invoked by `build.sh audit-isolation`, `tests/run_all.sh`, `tools/package_release.py`, and `tools/verify_windows.ps1`) verifies `1.0.1` on `DisplayShot.Classic.exe` and `0.1.0` on all 5 `v0.1.0` binaries; `M1-ID-09`, `M2-CLI-01/01b`, `M8-MCP-04/14`, and `REL-01/04` fail closed if any binary, manifest, CLI, or MCP response drifts.

## 2. Protocol Compatibility Matrix (E-05)

Automation protocol compatibility applies to the two `v0.1.0` products (Basic & Eccentric) and is governed by `protocolMajor.protocolMinor` (`1.0`), **not** application release strings.

| CLI / MCP Protocol | GUI / IPC Host Protocol | Result |
|---|---|---|
| `1.0` | `1.0` | Compatible (`OK`). |
| `1.0` | `1.x` (additive minor) | Compatible (`OK`); unknown additive response fields ignored cleanly. |
| `1.x` | `2.0` (major mismatch) | Fail closed with exit `11` (`VERSION_MISMATCH`). |
| `basic` CLI/MCP | `eccentric` GUI/CLI | Fail closed with exit `11` (`EDITION_MISMATCH`). No cross-edition fallback. |
| `0.1.0` CLI (protocol `1.0`) | `DisplayShot.Classic.exe` (`v1.0.1`) or archived `v1.0.1` (`8712afa`) | Unsupported by design (Classic `v1.0.1` is standalone GUI-only with zero CLI/IPC code). |

## 3. Measured Portable Build Inventory (All 3 Products / 6 Binaries)

> Note: Linux Mono byte sizes below are verified via `./tests/run_all.sh` (`mcs 6.8.0.105`) and Microsoft `.NET Framework 4.8` (`csc.exe 4.8.3761.0`) sizes via `build.cmd all` in Wine 11.0. Bare-metal Windows 10/11 hardware verification and startup latency benchmarks remain **`PENDING_WINDOWS`** and must be recorded on Windows 10/11 via [`tools/verify_windows.ps1`](../../tools/verify_windows.ps1) before publishing release binaries.

| Deliverable | Product & Version | Portable Tier | MS `csc.exe 4.8` Size | Linux Mono Size | Regression Gate | Referenced Assemblies (PE Audit) | Network Refs |
|---|---|---|---:|---:|---|---|---|
| Tagged `v1.0.1` `DisplayShot.exe` | Historical Baseline (`8712afa`) | Archived tag | `168,960` B (pinned) | — | Baseline (`1.00×`) | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Classic.exe` | **Classic `v1.0.1`** | `DisplayShot-Classic` | **`133,632` B** (`0.7909×`) | `135,168` B (`0.8000×`) | `<= 168,960` B (`1.00×`), zero `Common`/`Eccentric` — **PASS** *(20% smaller via lossless PNG8+tRNS & hybrid `app.ico`)* | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.exe` | **Basic `v0.1.0`** | `DisplayShot-Basic-Core` | **`166,400` B** (`0.9848×`) | `168,960` B (`1.0000×`) | `<= 211,200` B (`1.25×`), zero `Eccentric` — **PASS** *(smaller than `v1.0.1`)* | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Basic.Cli.exe` | **Basic `v0.1.0`** | `DisplayShot-Basic-Agent-Pack` | **`180,736` B** | `187,392` B | Reported separately; zero `Eccentric` types — **PASS** | `mscorlib`, `System`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Eccentric.exe` | **Eccentric `v0.1.0`** | `DisplayShot-Eccentric-Core` | **`848,384` B** (`0.81 MiB`) | `874,496` B | Low single-digit MB target (< 1 MB, incl. 32 assets) — **PASS** | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Eccentric.Cli.exe` | **Eccentric `v0.1.0`** | `DisplayShot-Eccentric-Agent-Pack` | **`525,824` B** (`0.50 MiB`) | `550,912` B | Reported separately — **PASS** | `mscorlib`, `System`, `System.Core`, `System.Drawing`, `System.Windows.Forms` | `0` |
| `DisplayShot.Mcp.exe` | **Optional MCP `v0.1.0`** | `DisplayShot-Optional-Mcp` | **`98,304` B** (`96.0 KiB`) | `100,352` B | Protocol-only (zero WinForms/render engine) — **PASS** | `mscorlib`, `System`, `System.Drawing` | `0` |

## 4. Optional Vetted Offline Pack Manifest Contract (`P-04`) & 6-Tier Release Packager (`E-03`)

- **Pack Builder & Verifier (`tools/pack_tool.py`):** Builds and verifies `pack.manifest.json` (`schemaVersion: "1.0"`, `protocolMajor: 1`) for `"ocr_text"`, `"barcode"`, `"ocr_formula"`, `"media_mp4"`, and `"translate"` packs across `"x64"`, `"x86"`, and `"anycpu"`. Enforces strict pack-root containment (zero `PATH` lookup, zero traversal/symlink escape), required `LICENSE`/`NOTICE` file inside pack root, and exact SHA-256 verification of the executable and every declared data file.
- **6-Tier Portable Release Packager (`tools/package_release.py`):** Stages all 6 separate portable ZIP bundles across the 3 products (`DisplayShot-Classic` `v1.0.1`, `DisplayShot-Basic-Core`, `DisplayShot-Basic-Agent-Pack`, `DisplayShot-Eccentric-Core`, `DisplayShot-Eccentric-Agent-Pack`, and `DisplayShot-Optional-Mcp` `v0.1.0`) into `dist/` (gitignored), runs `InspectPe.exe` isolation, `--expected-version` (`1.0.1` for Classic, `0.1.0` for Basic/Eccentric/MCP), and zero-network audits, embeds live Basic & Eccentric `system capabilities --json` manifests, and writes canonical `release-manifest.json` with `classicVersion` (`1.0.1`), `appVersion` (`0.1.0`), explicit `buildKind` (`linux_mono_cross_build` vs `windows_net4x_native`), and `windowsHardwareVerified` honesty flags.
