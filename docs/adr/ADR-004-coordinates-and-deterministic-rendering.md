# ADR-004: Coordinate Contract and Deterministic Rendering Pipeline

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §1.4, §2.5, §3.1–3.2, §3.7, §5.5, EXP-01–11, R-03, R-32
- **Verification Gates:** G3, G4, G8, G9, G11

## Context

DisplayShot's core value proposition is pixel-accurate capture across heterogeneous multi-monitor setups (mixed DPI 100%–200%, negative virtual-desktop origins, portrait orientations, and monitor layout gaps). Currently:
- [Native.cs](file:///home/antigravity/changazo/DisplayShot/src/Native.cs) and [app.manifest](file:///home/antigravity/changazo/DisplayShot/src/app.manifest) enforce `PerMonitorV2, PerMonitor` DPI awareness and expose `VirtualScreen` in signed physical pixels.
- [Capture.cs](file:///home/antigravity/changazo/DisplayShot/src/Capture.cs) acquires `PixelFormat.Format32bppRgb` via GDI `BitBlt(..., SRCCOPY | CAPTUREBLT)`.
- [OverlayForm.Tools.cs](file:///home/antigravity/changazo/DisplayShot/src/OverlayForm.Tools.cs) and [GdiSurface.cs](file:///home/antigravity/changazo/DisplayShot/src/GdiSurface.cs) draw annotations using raw Win32 GDI calls (`CreatePen`, `Rectangle`, `Ellipse`, `LineTo`, `Polygon`, `StretchBlt` pixelation, and `RichTextBox` `EM_FORMATRANGE` for text) on 32-bpp DIB sections.

Reproducing Win32 GDI's exact pixel rasterization (1-px line endpoints, `Ellipse` rasterization, `RichTextBox` text layout) in a headless CLI or Eccentric translucent/composited pipeline without breaking Basic's golden pixels requires an explicit dual-contract strategy rather than a premature rewrite.

## Decision

### 1. Canonical Coordinate Spaces

1. **Desktop Screen Space (`desktop-physical-pixels`):**
   - Signed 32-bit integers `(x, y)` relative to the primary monitor's top-left `(0, 0)`.
   - Supports negative origins (monitors left/above primary), non-rectangular virtual desktops with dead-space gaps, and mixed DPI/rotation.
   - UI chrome (toolbars, magnifier, pins) sizes itself in logical design units scaled by `Native.MonitorScale(point)`, while capture geometry and selections remain exact physical pixels.
2. **Image-Local Space (`image-local-physical-pixels`):**
   - Origin `(0, 0)` at top-left of the image/document; integer coordinates only in v1 schemas.
   - Bounding boxes are **half-open rectangles** `[x, x + width) × [y, y + height)` with `width >= 1`, `height >= 1`.
   - Points outside `[0, width) × [0, height)` or invalid dimensions are rejected with `INVALID_ARGUMENT` rather than silently clamped (except explicit interactive mouse clamping during GUI drag).
3. **Transform Reporting:**
   - Any operation altering geometry or canvas bounds (crop, padding/margins, aspect framing, resampling, side-by-side/vertical/grid composition) returns explicit `sourceToOutputTransform` metadata (`scaleX`, `scaleY`, `offsetX`, `offsetY`, `cropRect`, `outputDimensions`) in the automation receipt so callers and OCR overlays map coordinates without guessing.

### 2. Pixel, Color, and HDR Contract

- **Supported Baseline Format:** 32-bpp sRGB (`Format32bppRgb` for opaque captures/Basic exports; `Format32bppArgb` for Eccentric alpha-preserving exports such as rounded corners, drop shadows, transparent padding, or isolated window margins).
- **Capture Validation:** [Capture.cs](file:///home/antigravity/changazo/DisplayShot/src/Capture.cs) and new capture backends must validate non-empty bounds, valid `CreateDIBSection` / `BitBlt` return values, and handle allocation failures cleanly; failed or protected acquisitions never emit fake blank images.
- **Colorspace & DPI Metadata:** Standard PNG exports preserve 1:1 physical pixels without silent downsampling; sRGB 8-bit/channel semantics apply. Source DPI metadata is recorded accurately if emitted, never triggering WinForms rescaling on reload.
- **Unsupported HDR Disclosure:** Wide-gamut / HDR (scRGB/10-bit/HDR10) displays captured via GDI `BitBlt` undergo OS tone-mapping/clipping; DisplayShot does not claim HDR color fidelity, discloses `hdrSupported: false` in capabilities, and avoids promising bit-exact HDR preservation.

### 3. Renderer Separation: Basic Preservation vs. Eccentric/Headless Engine

- **Basic GUI Renderer (Preserved):** `DisplayShot.exe` retains its existing `GdiSurface` + Win32 GDI + `AnnotationTextBox` (`RichTextBox`) rendering path inside `src/Basic/` until/unless future extracted code proves 100% pixel equivalence against v1.0.1 goldens (R-03).
- **Shared Common File-Mode & Geometry (`src/Common/`):**
  - Pure geometry, rect normalization, half-open intersection, monitor/gap validation, and declarative plan validation live in `src/Common/`.
  - For Basic's 7 tool kinds (`rectangle`, `oval`, `line`, `arrow`, `brush`, `text`, `pixelate`) in headless file-mode CLI (`image.render` / `project.render`), `src/Common/` uses a deterministic GDI/GDI+ headless renderer matching Basic's style restrictions (opaque RGB, Basic pen widths `{1, 4, 8}`, pixel blocks `{6, 10, 16}`, no Eccentric opacity/spotlight/rounded-corner features). Note: text rasterization depends on installed system fonts (e.g., `Segoe UI`) and is documented as deterministic per host font environment rather than bit-identical across different OS font versions.
- **Eccentric Composition Pipeline (`src/Eccentric/`):**
  - Deterministic ordered compositor:
    1. Immutable source image (validated dimensions & format)
    2. Geometry crop (if any)
    3. Ordered vector/brush/highlighter/step/blur/pixelate/text annotations
    4. **Irreversible opaque redaction masks** (enforced *after* cosmetic layers and re-verified after any subsequent transform/crop/resample per [ADR-010](ADR-010-privacy-redaction-and-retention.md))
    5. EXP canvas effects (aspect framing, padding, rounded corners, drop shadow, solid/gradient background, watermark)
    6. Explicit export scaling / format encoding (PNG, JPEG with quality, BMP, GIF, TIFF)
  - Preview rendering scales down for UI responsiveness (default max side `1600 px`); final exports always render once directly from the immutable full-resolution source.

### 4. Checked Pixel and Memory Budgets

All image allocations in automation and Eccentric pipelines perform checked 64-bit arithmetic (`(long)width * height * 4`) before allocating `Bitmap` or `GdiSurface` objects:
- Default automation limits (calibrated in M0): max compressed input `64 MiB`, max decoded pixels `64,000,000 px` per artifact (~244 MiB RGBA), max mark operations `500` per batch.
- Exceeding limits fails fast with exit code `8` (`LIMIT_EXCEEDED`) before allocating memory.
- Long scrolling captures and video buffers maintain separate explicit budgets defined in [ADR-009](ADR-009-offline-providers-capture-scroll-ocr-media.md).

## Alternatives Considered

- **Rewriting Basic's overlay immediately onto GDI+ / Skia / Direct2D:** Rejected. Risks regressing Basic's v1.0.1 pixel goldens, memory footprint, and 50 ms hover/paint responsiveness (R-03, §2.2).
- **Allowing headless CLI to spawn a hidden WinForms form just to reuse `OverlayForm.Tools.cs`:** Rejected. Violates A-01/A-07 (headless file-only commands must not launch GUI or depend on an interactive desktop session).

## Consequences

- **Positive:** Zero risk to Basic v1.0.1 interactive pixel fidelity; headless file transforms work cleanly in non-interactive shells; clear transform metadata eliminates coordinate mismatch bugs for agents and OCR overlays.
- **Negative:** Two rendering implementations exist for Basic's 7 tools (interactive GDI `OverlayForm` vs headless deterministic renderer), requiring golden parity tests in M2 to minimize visual divergence.
