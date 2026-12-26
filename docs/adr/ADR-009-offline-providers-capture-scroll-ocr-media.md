# ADR-009: Offline Providers, Capture Engines, Scroll Stitching, OCR, and Media Encoding

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §1, §2.3, §3.1, §3.5, §3.8, P-01, P-04–P-06, R-10–R-12, R-15, R-35–R-36
- **Verification Gates:** G2, G9, G10, G12

## Context

DisplayShot Basic relies exclusively on Win32 GDI `BitBlt(..., SRCCOPY | CAPTUREBLT)` and GDI+ image encoders (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`) shipped with Windows. Eccentric introduces requirements for isolated window capture (`CAP-07`), scrolling capture (`CAP-08..10`), offline OCR/table/formula/barcode extraction (`OCR-01..12`), and region GIF/MP4 recording (`REC-01..06`). Naive implementations risk violating portability (`Windows.Media.Ocr` requires MSIX package identity), hardware reality (Media Foundation MP4 encoders or WGC drivers absent on Windows N editions or older builds), license purity (MSnip's PolyForm Noncommercial 1.0.0 is incompatible with MIT), or honest capability reporting.

## Decision

### 1. Canonical Six-State Capability Taxonomy (P-06)

Every optional or OS-dependent feature reports its exact runtime status in `capabilities` and `doctor` without side effects or hidden downloads:

| State | Meaning |
|---|---|
| `not_in_edition` | Excluded at compile time from this edition (e.g., OCR, scroll, recording, compose in Basic). |
| `unavailable_on_this_host` | Supported in edition, but host OS build, GPU/driver, or Media Feature Pack lacks prerequisite (e.g., Windows N missing MF H.264, pre-1903 WGC). |
| `not_provisioned` | Supported in edition, requires an optional vetted offline pack that is not present or failed manifest/hash validation. |
| `available` | Verified ready for use on this host and edition. |
| `temporarily_busy` | Occupied by an active cooperative capture lease or bounded worker concurrency limit. |
| `blocked_unimplemented` | Feature blocked by architectural/technical constraint or pending M0/M6/M7 owner decision; never disguised as a stub button. |

Absent optional packs on a user machine never prevent `DisplayShot.Eccentric.exe` from launching or performing ordinary capture, annotation, pin, and export workflows.

### 2. Desktop & Isolated Window Capture Strategy (P-05, CAP-06, CAP-07)

- **Baseline frozen capture preserved:** Ordinary full-desktop overlay capture in both Basic and Eccentric remains Win32 GDI `BitBlt(..., SRCCOPY | CAPTUREBLT)` ([Capture.cs](file:///home/antigravity/changazo/DisplayShot/src/Capture.cs)), validated for non-zero dimensions and failure return values.
- **Control/nested geometry (`CAP-06`):** On-demand Win32 `EnumChildWindows` + UI Automation bounding geometry scoped only to the cursor/selected window during active hover; never scrapes unrelated text.
- **Isolated window capture (`CAP-07`):**
  - Runtime-probe `Windows.Graphics.Capture` (`IGraphicsCaptureItemInterop::CreateForWindow`, documented min Win10 1903) and driver/device creation.
  - **Strict honesty rule:** A composited desktop crop around an opaque window with added transparent padding is **not** genuine isolated window extraction with per-pixel alpha and occluded-window exclusion. `capabilities` reports `isolatedWindowCapture` and `trueWindowAlpha` as distinct booleans.
  - Protected DRM/excluded windows (`WDA_EXCLUDEFROMCAPTURE`, blank/protected frames) or minimized windows return explicit `PROTECTED_UNAVAILABLE` / unsupported rather than inferring content or bypassing OS flags.

### 3. Scrolling Capture & Bounded `CAP-10` Auto-Scroll Boundary (CAP-08–10)

- **Pure managed `ScrollStitchEngine` (`src/Eccentric/`):**
  - Deterministic frame-overlap compositor developed and calibrated first against synthetic & recorded fixture corpora (PDF, browser, terminal, sticky headers/footers, sidebars, repeating rows, zero-overlap fast scroll, dynamic content).
  - Supports vertical (`CAP-08`) and horizontal (`CAP-09`) overlap axes.
  - **Honesty & uncertainty:** Validates overlap confidence before merging; pauses for user realignment rather than fabricating missing rows, records accepted/rejected frames, and never hides seams or partial outputs.
  - Enforces separate long-image pixel/byte/frame budgets (calibrated in M0, e.g., max canvas height/bytes checked before allocation).
- **`CAP-10` User-started automatic scroll boundary:**
  - Strictly a narrow, user-initiated mode inside the visible Eccentric capture UI scoped to the selected visible scrollable region.
  - **Prohibited:** Generic agent mouse/keyboard/scroll actuation tools, scripted multi-app navigation, arbitrary clicking/typing, or focus hijacking.
  - Monitors target window identity, focus, and monitor topology; immediately pauses on any change or uncertainty, letting the user finish manually (`CAP-08`). Manual mode is never counted as evidence that `CAP-10` passed.

### 4. Offline Recognition Packs & `Windows.Media.Ocr` Blocker (P-04, P-05, OCR-01–12)

- **`Windows.Media.Ocr` rejected as mandatory provider:** Microsoft's documented desktop support for `Windows.Media.Ocr` requires MSIX package identity. Converting portable `DisplayShot.Eccentric.exe` into an MSIX package or relying on undocumented identity workarounds violates §1.3 and P-05.
- **Vetted offline pack manifest contract:**
  - Optional Eccentric recognition/media packs reside only in an explicit approved `packs/` directory beside the executable (or user-configured pack directory) with a signed/verified `pack-manifest.json` declaring: `packId`, `capability`, `protocolVersion`, `architecture` (`x64`/`x86`), exact entry executable/DLL paths, model/language files, SHA-256 checksums, and SPDX license + required third-party notices.
  - **No `PATH` search, no arbitrary plugin scripts, no runtime downloads.**
  - Lazy-spawned as isolated local worker processes on demand, receiving only the approved cropped/redacted artifact path, enforcing finite memory/CPU/timeout budgets, and idle-terminating cleanly.
- **Candidate vetted permissive backends (pending M0/M6 license/size/metric sign-off):**
  - **Plain & layout OCR (`OCR-01..05`, `OCR-10`):** Tesseract + `tessdata_fast` language packs (`Apache-2.0`), shipped as separately selectable language/engine packs.
  - **Barcode/QR (`OCR-12`):** `ZXing.Net` (`Apache-2.0`, .NET Framework 4.x compatible), small footprint, decode-only with zero URL/action execution.
  - **Table inference (`OCR-06..08`) & Candidate PII boxes (`OCR-09`):** Pure deterministic layout clustering and local regex/pattern heuristics over OCR bounding boxes in `src/Eccentric/`, never executing scripts or logging raw secrets.
  - **Formula-to-LaTeX (`OCR-11`):** Treated as a **separate backend spike** in M0/M6 (plain OCR cannot reliably parse math). Must define supported syntax domain and abstention behavior; if no compact, MIT/Apache-compatible offline pack meets size/accuracy gates, `OCR-11` remains honestly `blocked_unimplemented` for owner decision rather than faking results.

### 5. Media Recording & Encoding (P-05, REC-01–06)

- **GIF (`REC-01`):** Built-in pure-managed MIT GIF89a encoder (using NeuQuant/Octree or median-cut quantization + LZW compression in `src/Eccentric/`), eliminating external codec dependencies for baseline GIF recording.
- **MP4 (`REC-02`, `REC-05`, `REC-06`):**
  - Runtime-probe Windows Media Foundation (`IMFSinkWriter` H.264/AAC-omitted video-only) and verify actual codec/driver availability (handles Windows N editions cleanly as `unavailable_on_this_host`).
  - If Media Foundation encoding or trimming proves unreliable/unavailable on target SKUs, evaluate a vetted optional local pack (e.g., LGPL-2.1/Apache-compatible isolated CLI encoder with full source/notice compliance—no GPL contagion in MIT core), or report `unavailable_on_this_host` honestly.
- **Recording invariants:** Finite duration/FPS/pixel/queue limits, monotonic frame timestamps, explicit dropped-frame reporting, no audio capture (deferred), no keylogging (`REC-03` click indicators only within visible recorded region during active recording), and immediate visible stop on device/topology loss.

## Alternatives Considered

- **Packaging DisplayShot as MSIX to unlock `Windows.Media.Ocr`:** Rejected. Breaks single-EXE portable zero-install distribution (P-03, P-05).
- **Porting or translating MSnip Swift implementations (e.g., Apple Vision wrappers or MSnip stitcher):** Rejected. MSnip is PolyForm Noncommercial 1.0.0 and macOS-coupled; DisplayShot must remain MIT-clean.
- **Searching system `PATH` for preinstalled `tesseract.exe` / `ffmpeg.exe`:** Rejected (P-04). Arbitrary `PATH` executables lack version/hash/offline guarantees and create security/reliability hazards.

## Consequences

- **Positive:** Portable zero-install core works even on minimal offline Windows PCs; optional packs remain cleanly isolated, auditable, and bounded; unavailable features fail truthfully without UI stubs.
- **Negative:** Requires M0/M6/M7 spikes to lock exact pack manifests, sizes, and quality thresholds (especially for `OCR-11` formulas and `REC-02` MP4).
