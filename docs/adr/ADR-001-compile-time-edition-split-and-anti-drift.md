# ADR-001: Compile-Time Edition Split and Anti-Drift Controls

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §0.1, §1, §2.1–2.2, E-01–E-06, R-01–R-03, R-08
- **Verification Gates:** G0, G1, G3, G11

## Context

DisplayShot currently compiles a single binary (`bin\DisplayShot.exe`, 168,960 bytes at `v1.0.1`, commit `8712afa`) via `build.cmd`, which globs `src\*.cs` and embeds every `assets\*.png`. Adding the 91 Eccentric features (pins, scrolling capture, offline OCR, recording, beautification/composition, history) into a single binary with runtime feature flags or globbed compilation creates three unacceptable failure modes:

1. **Silent Basic bloat:** Eccentric code, assets, or assembly references accidentally compile into `DisplayShot.exe`, breaching the Basic footprint target (`<= 1.25x` of 168,960 bytes) and cold-start latency target (`<= 1.10x` baseline).
2. **Fork drift:** Maintaining two disconnected forks causes coordinate, pixel, and annotation behavior to diverge across Basic and Eccentric.
3. **Fake edition isolation:** Shipping Basic as a flag-gated Eccentric binary violates E-01..E-06 and prevents deploying Basic independently without Eccentric components.

## Decision

DisplayShot uses a **single repository with compile-time edition splitting** into two independently built and released GUI executables (`DisplayShot.exe` for Basic, `DisplayShot.Eccentric.exe` for Eccentric) plus explicit optional companion binaries, governed by strict anti-drift controls:

1. **Two compile-time GUI targets, one neutral core:**
   - **Maintained Basic (`DisplayShot.exe`):** Compiles only `src/Common/` (contracts, geometry, deterministic core helpers, safe settings/path primitives) and `src/Basic/` (legacy WinForms overlay, GDI renderer, tray/background UX, and minimal automation entry hooks). Contains zero Eccentric code, zero Eccentric assets, and zero optional pack loaders.
   - **Eccentric (`DisplayShot.Eccentric.exe`):** Compiles `src/Common/` and `src/Eccentric/` (live document manager, pins, history, scroll stitcher, recording, beautification/composition, OCR orchestration, progressive-disclosure UI). Does not reference or mutate Basic settings.
2. **Positive per-target source and resource manifests replace globs:**
   - Remove `for %%f in (src\*.cs)` and `for %%f in (assets\*.png)` from `build.cmd`.
   - Every target (`basic`, `eccentric`, `basic-cli`, `eccentric-cli`, `mcp`) uses a reviewed, explicitly enumerated `.sources` / `.resources` manifest (or committed `.rsp` input list) checked into version control. Any file not listed in a target's manifest is excluded from compilation and embedding.
3. **Strict dependency direction and zero reflection unlocking:**
   - `Common` must have zero references to `Basic`, `Eccentric`, `Mcp`, or external provider assemblies.
   - `Basic` must not reference `Eccentric` types, assembly names, or runtime edition/feature flags.
   - No `Assembly.Load*`, `Type.GetType`, or `#if` UI-hiding tricks to ship dormant Eccentric code inside Basic.
   - No cross-edition fallback: if an agent or user invokes an Eccentric-only operation on Basic, Basic returns `UNSUPPORTED_FEATURE` (`not_in_edition`) and never launches `DisplayShot.Eccentric.exe`.
4. **Isolated build verification and PE/resource audit:**
   - CI and release builds must verify that Basic compiles and passes its test suite when `src/Eccentric/`, `src/EccentricCli/`, `src/Mcp/`, and optional packs are completely absent from the build tree.
   - Every release build executes a deterministic PE/metadata/resource audit on `DisplayShot.exe` (inspecting assembly references, embedded manifest resource names, PE imports, binary byte size, and SHA-256) and emits a release provenance manifest recording commit SHA, compiler/toolchain version, architecture, protocol version, edition, capability manifest, and dependency licenses.
5. **Independent edition versioning with shared protocol versioning:**
   - Common protocol compatibility is versioned independently (e.g., `protocolVersion` major.minor) from application build versions (`AssemblyVersion` / `AssemblyFileVersion`). CLI/GUI handshakes check both edition match and protocol major compatibility, failing closed with `EDITION_MISMATCH` or `VERSION_MISMATCH`.
   - Historical `v1.0.1` (`8712afa`) remains archived and untouched as the rollback baseline; maintained Basic must never silently forward to `v1.0.1`.

## Alternatives Considered

- **Single binary with runtime edition flag / config toggle:** Rejected. Ships Eccentric code and assets inside Basic, breaks size/startup gates, and violates E-01 and R-01.
- **Two separate repositories / forks:** Rejected. Guarantees coordinate-math and annotation schema drift (R-03) and duplicates test/contract maintenance.
- **Mandatory shared `DisplayShot.Common.dll`:** Rejected for core GUI distribution. Breaks the single-EXE portable core promise (P-03 / §1.3) by turning a 1-file portable utility into a multi-file install. Source-level compilation of `src/Common/` into each executable preserves single-EXE cores without code duplication.

## Consequences

- **Positive:** `DisplayShot.exe` remains a single portable EXE with minimal footprint; adding Eccentric features cannot bloat or break Basic builds; shared geometry/schema contracts stay unified.
- **Negative / Discipline Required:** Developers must update explicit manifest lists when adding source or asset files, and any modification to `src/Common/` triggers Basic regression and footprint checks (G1/G3/G11).
- **Escalation Trigger:** If shared abstractions cause maintained Basic to exceed `1.25x` of `168,960` bytes (`211,200` bytes) or `1.10x` cold/ordinary capture latency, stop and obtain owner decision before merging (E-06, §2.6).
