# ADR-002: Source Directory Split and Build Graph

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §2.2–2.3, E-01–E-04, P-03, R-02, R-09
- **Verification Gates:** G1, G2, G11

## Context

The current repository places all 22 C# files flat under `src/` and builds `bin\DisplayShot.exe` using `build.cmd`, which invokes `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (falling back to `Framework\v4.0.30319\csc.exe`) with `-target:winexe -platform:anycpu -optimize+ -utf8output` and references only `System.dll`, `System.Drawing.dll`, and `System.Windows.Forms.dll`.

Expanding to two GUI editions, two console CLI frontends, and an optional MCP stdio adapter requires a clean directory topology and build graph that:
- Keeps Basic buildable on a stock Windows 10/11 machine with **zero SDK/Visual Studio/NuGet install**.
- Preserves C# 5 / .NET Framework 4.x compatibility across shared and Basic sources.
- Supports Linux CI/dev cross-verification using Mono's C# 5 compiler (`mcs -langversion:5`) without pretending Linux compiles replace Windows runtime testing.

## Decision

### 1. Canonical Directory Split

Reorganize `src/` (starting in M1) into six strictly bounded source roots plus explicit asset/manifest directories:

```text
src/
  Common/          # Neutral data contracts, geometry, coordinate transforms, deterministic pure render,
                   # JSON/schema helpers, path validation, INI/settings primitives, capability registry
  Basic/           # DisplayShot.exe entry point, legacy WinForms OverlayForm*, GdiSurface, Capture,
                   # WindowList, Background/Tray, Basic Settings wrapper, app.manifest
  BasicCli/        # DisplayShot.Basic.Cli.exe entry point (/target:exe), command dispatch, file-mode execution
  Eccentric/       # DisplayShot.Eccentric.exe entry point, Eccentric UI, live DocumentManager, PinManager,
                   # HistoryStore, ScrollStitchEngine, Recorder, Beautifier, OCR/Media provider host, IPC server
  EccentricCli/    # DisplayShot.Eccentric.Cli.exe entry point (/target:exe), live IPC client + file-mode dispatch
  Mcp/             # DisplayShot.Mcp.exe optional protocol-only stdio adapter (/target:exe)
```

Asset isolation mirrors the source split:
- `assets/common/` (or shared legacy `assets/*.png` explicitly listed in `Basic` and `Eccentric` manifests)
- `assets/eccentric/` (Eccentric-only toolbar glyphs and UI bitmaps; never referenced by `Basic` manifest)
- `manifests/` (or `build/*.sources` and `build/*.resources`): positive per-target file lists.

### 2. Build Graph and Dependency Rules

```text
             +------------------+
             |   src/Common/    |   (C# 5, .NET 4.x BCL only; zero UI-edition refs)
             +------------------+
              /       |        \
             v        v         v
     src/Basic/   src/BasicCli/ src/Eccentric/ <--- src/EccentricCli/
         |            |              |                     |
         v            v              v                     v
  DisplayShot.exe  DisplayShot.  DisplayShot.      DisplayShot.
  (/target:winexe) Basic.Cli.exe Eccentric.exe     Eccentric.Cli.exe
                   (/target:exe) (/target:winexe)  (/target:exe)
                        \                              /
                         +------ spawns via CLI ------+
                                        |
                                  src/Mcp/ -> DisplayShot.Mcp.exe (/target:exe)
```

- **No mandatory shared DLL:** `src/Common/` is compiled directly into each target executable via its positive source manifest. This keeps `DisplayShot.exe` and `DisplayShot.Eccentric.exe` true single-file portable GUI cores and eliminates DLL version/binding skew.
- **No external runtime packages in core:** `Basic`, `BasicCli`, `Eccentric`, and `EccentricCli` target `.NET Framework 4.x` (`csc.exe` v4.0.30319) with C# 5 syntax only (`var`, delegates, `async`/`await` avoided unless verified on stock .NET 4.0/4.5, no C# 6+ features such as `?.`, `$""`, or expression-bodied members).
- **Optional native/SDK helpers:** If an optional Eccentric worker (e.g., Tesseract wrapper or WGC/Media Foundation native helper) requires a C++/WinRT or modern SDK toolchain during development, it is built separately in `packs/` or `helpers/` with pinned artifacts and never becomes a build dependency of `Basic` or `Eccentric` core.

### 3. `build.cmd` Targets and Path Safety

`build.cmd` remains the canonical Windows entrypoint:
- `build.cmd` (no arguments) **defaults to `basic`** (`bin\DisplayShot.exe`), preserving legacy contributor expectations (E-01).
- Supported explicit targets:
  - `build.cmd basic` -> `bin\DisplayShot.exe`
  - `build.cmd eccentric` -> `bin\DisplayShot.Eccentric.exe`
  - `build.cmd agent` -> `bin\DisplayShot.Basic.Cli.exe`, `bin\DisplayShot.Eccentric.Cli.exe`, `bin\DisplayShot.Mcp.exe`
  - `build.cmd all` -> all five executables + provenance manifest
- All paths in generated `.rsp` files must be double-quoted and UTF-8 encoded (`-utf8output`) so spaces and non-ASCII repository paths build reliably (P-03).
- Platform targeting: `DisplayShot.exe` preserves `-platform:anycpu` for v1.0.1 compatibility unless M0 testing reveals a framework defect; Eccentric and CLI/MCP targets default to `-platform:x64` (or `-platform:anycpu` with explicit 64-bit native helper architecture checks per P-01).

### 4. Linux Cross-Verification Build Script

To catch C# 5 syntax errors, missing `Common` isolation, and manifest drift in Linux/CI environments without Windows:
- Maintain a POSIX script (e.g., `tools/verify-compile-mono.sh`) invoking `mcs -langversion:5` against the exact same positive `.sources` manifests.
- Run an isolated Basic pass after temporarily excluding `src/Eccentric/`, `src/EccentricCli/`, and `src/Mcp/` (E-03).
- **Strict honesty boundary:** Mono compilation verifies C# 5 syntax, type closure, and manifest isolation only; it **never** substitutes for Windows `csc.exe`, WinForms, STA/COM, GDI/DWM, or mixed-DPI runtime gates (G2, G3, G11).

## Alternatives Considered

- **MSBuild `.csproj` / SDK-style projects requiring Visual Studio or .NET SDK:** Rejected for core builds. Violates E-04 and P-03 because stock Windows machines ship `csc.exe` v4.0.30319 without MSBuild SDK workloads.
- **Unbounded `src\**\*.cs` wildcards per folder:** Rejected. Positive manifest lists are still required so stale scratch files or misfiled modules fail explicitly rather than compiling silently (R-02).

## Consequences

- **Positive:** Zero-dependency Windows build on stock OS; strict C# 5 compatibility prevents accidental modern language creep; fast isolated Basic verification in both Windows and Linux CI.
- **Negative:** Adding a file requires editing the target `.sources` manifest; developers cannot use C# 6+ syntactic sugar in core modules.
