# DisplayShot — Dependencies, Provenance & License Inventory

**Date:** 2026-12-23  
**Milestone:** M0 (Governance & Provenance Audit)  
**Policy Authority:** Specification §1 (Hard Constraints), §2.3 (`P-03`, `P-04`, `P-05`, `P-07`), §4, §9, §11 (`R-15`)

---

## 1. Original DisplayShot Code & Artwork License

| Asset / Scope | License | Copyright / Author | Notes |
|---|---|---|---|
| All original DisplayShot source files (`src/*.cs`, `src/app.manifest`, `build.cmd`, `tools/make_assets.py`) | **MIT License** | © 2026 Juan Cruz Changazo | See [`LICENSE`](../../LICENSE) (`SHA-256: 32a26219be5ddad58b063d1ab5024cf7b3edd82a292ed8aec9262c339e130d71`) |
| Embedded artwork (`assets/app.ico`, `assets/logo.png`, `assets/action-*.png`, `assets/pen-*.png`, `assets/tool-*.png`) and `docs/images/*.png` | **MIT License** | © 2026 Juan Cruz Changazo | Generated procedurally from scratch by `tools/make_assets.py` using local Windows system fonts (`palab.ttf`, `seguisb.ttf`) at build-asset time only; **no font files are distributed** |
| New Basic / Eccentric managed modules authored for M1–M8 | **MIT License** | © 2026 DisplayShot contributors | Must preserve MIT compatibility across all core binaries |

---

## 2. Explicit Non-Copying & Donor Compliance Record

DisplayShot is an original clean-room implementation. **Zero source code, zero compiled binaries, zero UI layouts, and zero artwork** have been or may be copied, translated, or derived from non-permissive or incompatible reference projects:

| External Reference | Upstream License | Compliance Status & Rule |
|---|---|---|
| **MSnip** (`xy-tuoren/MSnip`) | **PolyForm Noncommercial 1.0.0** | **STRICTLY PROHIBITED AS CODE/ARTWORK DONOR.** Functional behavioral reference only; zero code, Swift/C# translations, or assets copied |
| **AInotate** (`dontpayfull/AInotate`) | **AGPL-3.0-or-later** | **PROHIBITED AS CODE DONOR.** Conceptual reference only for declarative annotation/disambiguation |
| **ShareX** (`ShareX/ShareX`) | **GPL-3.0** | **PROHIBITED AS CODE DONOR.** CLI/hotkey conceptual reference only |
| **Flameshot** (`flameshot-org/flameshot`) | **GPL-3.0** | **PROHIBITED AS CODE DONOR.** CLI parameter conceptual reference only |
| **Snipaste** (`Snipaste/feedback`) | **Proprietary** | **PROHIBITED AS CODE DONOR.** Behavioral reference only |
| **IObit ScreenShot 7.0** | **Closed / Proprietary** | **PROHIBITED AS CODE DONOR.** Original inspiration noted in `README.md`; zero IObit code or artwork exists in DisplayShot |
| Permissive references (`Pointframe` [MIT], `mcp-screenshot-server` [MIT], `annotate-screenshots` [MIT], `image-annotate-mcp` [MIT], `AA.Annotate` [Apache-2.0], `Screen MCP Overlay` [Apache-2.0]) | MIT / Apache-2.0 | **No source currently imported.** Any future reuse requires commit-level provenance check, transitive dependency audit, and license notice inclusion prior to merging |

---

## 3. Windows System Runtime Prerequisites (Core Basic & Core Eccentric)

Both **Basic Core** (`DisplayShot.exe`) and **Eccentric Core** (`DisplayShot.Eccentric.exe`) run as single portable `.NET Framework 4.x` WinForms EXEs relying strictly on pre-installed Windows OS components. No installer, admin rights, SDK, or self-contained CLR bundle is required at runtime.

### 3.1 Managed Framework Assemblies

| Assembly | Baseline (`v1.0.1`) | Planned M1–M8 | Purpose |
|---|---|---|---|
| `mscorlib.dll` / `.NET Framework 4.x` | Required | Required | OS-supplied CLR on Windows 10/11 |
| `System.dll` | Required | Required | Diagnostics, IO, collections, basic runtime types |
| `System.Drawing.dll` | Required | Required | GDI+ `Bitmap`, `Graphics`, `ImageFormat` encoders/decoders |
| `System.Windows.Forms.dll` | Required | Required | WinForms overlay, toolbar, tray `NotifyIcon`, clipboard STA, dialogs |
| `System.Core.dll` | Not referenced | Optional (if needed) | Standard Framework 4.x core assembly; verify target host availability before adding |

### 3.2 Win32 / COM OS Libraries (P/Invoke & Runtime-Probed APIs)

| System Binary / API | Edition Scope | Loading Policy | Purpose & Fallback |
|---|---|---|---|
| `user32.dll`, `gdi32.dll`, `kernel32.dll` | Basic + Eccentric | Direct P/Invoke (baseline) | Virtual screen metrics, `BitBlt`, DIB sections, hotkeys, INI `PrivateProfile`, `LoadLibrary` |
| `dwmapi.dll`, `shcore.dll`, `msimg32.dll`, `shell32.dll` | Basic + Eccentric | Direct / guarded P/Invoke (baseline) | `DwmFlush`, `DwmGetWindowAttribute`, `GetDpiForMonitor` (guarded `DllNotFoundException`/`EntryPointNotFoundException`), `AlphaBlend`, `ExtractIconEx`, `SHCreateItemFromParsingName` |
| `msftedit.dll` (`RICHEDIT50W`) | Basic + Eccentric | `LoadLibrary` (baseline) | Transparent inline annotation text box |
| `Shell32` COM (`FileOpenDialog`, `IFileDialog`, `IShellItem`) | Basic + Eccentric | COM STA (baseline) | Folder picker for Quick Save |
| `UIAutomationCore` | Eccentric (`CAP-06`) | On-demand / lazy | Bounded control-tree bounding rectangles under cursor; never scrapes text; manual rectangle fallback |
| `Windows.Graphics.Capture` (`IGraphicsCaptureItemInterop.CreateForWindow`) | Eccentric (`CAP-07`, `REC-*`) | **Runtime-probed** (Win10 1903+) | Isolated window capture / live region frames where supported; never assumed from OS marketing version; fails closed on protected/minimized windows |
| Windows `Media Foundation` (`mfplat.dll`, `mfreadwrite.dll` Sink Writer) | Eccentric (`REC-02/05/06`) | **Runtime-probed** | Native H.264/MP4 encoding/trimming when OS codecs exist; gracefully reports `unavailable_on_this_host` on Windows N editions without Media Feature Pack |
| `Windows.Media.Ocr` (WinRT) | **Excluded** | **Not used** | Documented desktop usage requires MSIX package identity (`R-11`); excluded to preserve unpackaged portability |

---

## 4. Built-In Zero-Dependency Managed Modules (MIT, Written From Scratch)

To keep Core Eccentric self-contained in a single EXE without pulling third-party NuGet dependency trees into the core build, the following engines are designed as zero-dependency pure C# modules authored from scratch under MIT:

| Module | Target Milestone | Edition Scope | Responsibility |
|---|---|---|---|
| `StrictJson` | M2 | Common (Basic + Eccentric) | Bounded UTF-8 JSON parser/writer enforcing max size (`1 MiB`), max depth (`32`), duplicate-key rejection, strict integer/number typing, and newline-delimited machine responses (no `JavaScriptSerializer` ambiguity or external JSON NuGet dependencies) |
| `Gif89aCodec` | M7 | Eccentric Core | Pure managed GIF89a encoder/decoder with monotonic frame delays, local/global palette quantization, and bounded memory/file-size caps (`REC-01`, `REC-06`) |
| `ScrollStitchEngine` | M5 | Eccentric Core | Deterministic frame overlap detector, stationary header/footer/sidebar exclusion, seam MAE scorer (`<= 2.0` on clean synthetic fixtures), and ambiguity abstention (`CAP-08/09/10`) |
| `GaussianBlur` | M3 | Eccentric Core | Separable integer/float Gaussian blur pass for cosmetic `ANN-05` (explicitly distinguished from opaque `ANN-04` redaction) |
| `BeautifyComposeEngine` | M4 | Eccentric Core | Deterministic compositor implementing exact order (`crop -> marks -> opaque redaction -> rounded corners/shadow/padding/background/aspect/watermark -> side-by-side/vertical/grid collage`) with output-space transform reporting (`EXP-01..11`) |
| `StructuredOcrPostProcessor` | M6 | Eccentric Core | Pure deterministic layout unwrap (`OCR-04/05`), grid/table reconstruction (`OCR-06`), escaped Markdown (`OCR-07`), safe/raw TSV export (`OCR-08`), and local sensitive-box pattern candidates (`OCR-09`) operating strictly on reviewed OCR bounding boxes |

---

## 5. Optional Vetted Offline Provider Packs (Eccentric Only)

Optional packs are **never** required to launch or run Basic or Eccentric Core, are **never** auto-downloaded at runtime, and are distributed/provisioned independently offline under `P-04`.

| Pack ID | Capability | Upstream Engine / Model | License | Transitive / Runtime Audit Status | Size / Architecture Constraints |
|---|---|---|---|---|---|
| `ocr-tesseract` | `OCR-01..05` (and `OCR-06..10` input) | **Tesseract OCR** + `tessdata_fast` per-language traineddata | **Apache-2.0** (Tesseract & `tessdata_fast`) | **Pending M0/M6 Windows audit.** Must inventory exact Windows native DLLs (Leptonica, libpng, libtiff, zlib, MSVC CRT) and verify each transitive license is permissive | x64 isolated child worker EXE + explicit per-language `.traineddata` files; lazy-loaded only on OCR command |
| `barcode-zxing` | `OCR-12` (QR & 1D/2D barcodes) | **ZXing.Net** (`.NET Framework 4.x` build) | **Apache-2.0** | **Pending M0/M6 audit.** Verify pinned release commit/package and zero network or non-Apache transitives | Small managed assembly + thin Eccentric worker wrapper (`< 1 MiB` target); preferred over `ZBar` (`LGPL-2.1`) to avoid LGPL relinking obligations |
| `barcode-zbar` *(fallback only)* | `OCR-12` | ZBar | **LGPL-2.1** | Only consider if `ZXing.Net` fails fixture targets; requires strict LGPL-2.1 dynamic-link + source-offer notice compliance | Native x64 DLL + wrapper |
| `ocr-formula` | `OCR-11` (Math-to-LaTeX) | TBD (M0/M6 feasibility spike) | Must be **MIT / Apache-2.0 / BSD** (no GPL/AGPL/noncommercial weights) | **High risk / Unselected.** Must prove offline CPU execution, bounded size, explicit supported LaTeX subset, and abstention behavior without Python/PyTorch/Conda runtime bloat | Escalate as `blocked` if no compliant lightweight offline pack exists |
| `media-ffmpeg` *(fallback only)* | `REC-02/05/06` | **FFmpeg** (**LGPL-2.1-only build**) | **LGPL-2.1** (`--disable-gpl`, no `libx264`/GPL filters) | Only if Windows native Media Foundation (`mfplat`) is insufficient; **GPL FFmpeg builds are strictly prohibited** | Large binary footprint (`> 20 MiB`); separate optional pack with full LGPL notices & source offer |

---

## 6. Offline Pack Manifest Schema & Verification Rules (`P-04`)

Every optional provider pack must live in an explicit, app-rooted pack directory (e.g., `<EccentricRoot>\packs\<packId>\`) and include a signed-off `pack.manifest.json` verified **before** process launch.

### 6.1 Required `pack.manifest.json` Schema

```json
{
  "manifestVersion": "1.0",
  "packId": "ocr-tesseract-eng",
  "packVersion": "0.1.0",
  "protocolVersion": "1.0",
  "capability": "ocr.text",
  "architecture": "x64",
  "entryExecutable": {
    "relativePath": "DisplayShot.Worker.Tesseract.exe",
    "sha256": "<64-hex-lowercase>"
  },
  "dependencies": [
    {
      "relativePath": "tesseract54.dll",
      "sha256": "<64-hex-lowercase>",
      "license": "Apache-2.0"
    }
  ],
  "modelFiles": [
    {
      "relativePath": "tessdata/eng.traineddata",
      "language": "eng",
      "sha256": "<64-hex-lowercase>",
      "license": "Apache-2.0",
      "sourceOrigin": "tesseract-ocr/tessdata_fast@<pinned-commit>"
    }
  ],
  "noticesFile": "THIRD_PARTY_NOTICES.txt",
  "totalBytes": 0
}
```

### 6.2 Mandatory Verification & Execution Rules (`P-04`, `R-13`, `R-15`)

1. **No `PATH` Search or Arbitrary Plugins:** DisplayShot never searches `%PATH%`, registry app-paths, or arbitrary user scripts. Only files declared in `pack.manifest.json` inside the approved pack directory are eligible.
2. **Pre-Launch Integrity Check:** Before spawning a worker, Eccentric verifies canonical path containment (rejecting `..`, junctions/symlinks escaping the pack directory, and UNC/remote paths), matching CPU architecture, compatible `protocolVersion`, and exact `SHA-256` digests for `entryExecutable`, every declared dependency, and active model files. Hash mismatch or missing manifest returns `not_provisioned` / `UNSUPPORTED_FEATURE`.
3. **Zero Network & Bounded Worker Isolation:** Workers receive only approved artifact paths/bytes via bounded stdin/pipe or approved temp files, never full desktop handles, clipboard access, or network configuration. Workers run under finite CPU/memory/timeout budgets and terminate cleanly on cancel or idle timeout.
4. **No Automatic Provisioning:** Absent packs never trigger background downloads, Store prompts, or winget/pip/choco invocations; `system.capabilities` / `doctor` reports `not_provisioned` with offline setup instructions.
