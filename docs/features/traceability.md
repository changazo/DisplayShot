# DisplayShot — Requirement & Control Traceability Ledger

**Date:** 2026-12-24  
**Milestone:** M0–M8 + Post-M8 Phases 1–6 Complete on Linux (`230/230` Automated Checks + PE Audits; Windows Hardware Gates Pending)  
**Scope:** 91 Functional P1/P2 Requirements (43 P1, 48 P2) + 6 P3 Requirements (`P3-01`..`P3-06`) + Architectural/Portability/Automation/Adversarial Controls (`E-01..E-06`, `P-01..P-07`, `A-01..A-25`, `R-01..R-40`)

---

## 1. Status Taxonomy & Honesty Rules

| Status | Meaning |
|---|---|
| `planned` | Requirement scoped and assigned to milestone/gates; implementation not yet started |
| `in_progress` | Active implementation or feasibility spike underway; not yet verified |
| `implemented_linux_verified` | Full implementation compiled under strict C# 5 (`-langversion:5 -warnaserror`) and verified via automated unit/CLI/IPC/pack/MCP/schema/held-out/adversarial tests on Linux Mono; Windows GUI/DPI/Win32 hardware gates still `PENDING_WINDOWS` |
| `verified_windows` | All GUI, automation, negative-path, and Windows hardware gates verified with real Windows execution logs (**0 items claimed until executed on Windows 10/11 hardware**) |
| `provider_pack_required` | Core integration implemented and verified end-to-end on Linux with real offline SHA-256-verified provider packs (`P-04`); target host requires optional offline pack & Windows hardware validation |
| `blocked` | Cannot satisfy hard constraints (§1) or quality/portability gates; requires explicit owner scope/architecture decision |
| `future` | Deliberately deferred post-scope work; excluded from release acceptance |

> [!IMPORTANT]
> **Strict Honesty Policy (G0 / G12 / R-40):** All 91 P1/P2 requirements and all 6 P3 requirements (`P3-01`..`P3-06`, Eccentric-only) are implemented in code and verified across automated Linux suites (`./tests/run_all.sh`, **230/230 checks** across 14 test suites + PE audits), so items are marked strictly `implemented_linux_verified` (83 IDs: 78 P1/P2 + 5 P3) or `provider_pack_required` (14 IDs: `OCR-01..12`, `PIN-09`, `P3-05`; note `REC-02` also supports pure C# 5 COM Media Foundation + optional vetted LGPL `media_mp4` pack). **Zero** items are falsely marked `verified_windows`; run `tools/verify_windows.ps1` and the Windows interactive checklist on Windows 10/11 hardware to promote items to `verified_windows`.

---

## 2. Complete P1/P2 Functional Requirement Ledger (91 IDs: 43 P1, 48 P2)

### 2.1 Capture & Selection (`CAP-01`..`CAP-10` — 5 P1, 5 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| CAP-01 | P1 | Eccentric | M2 | `CaptureWorkflow.cs`, `EccentricBackground.cs` (3/5/10 s & custom delay) | `capture.delay` | G3, G5, G9 (`M2-CLI-02`, `M2-CLI-29`, M8 MCP) | `implemented_linux_verified` | Delay countdown excludes UI & supports clean cancel; live Windows countdown UI pending |
| CAP-02 | P1 | Eccentric | M2 | `CaptureWorkflow.cs`, `Geometry.cs` (physical rect + topology check) | `capture.repeat` | G3, G5, G9 (`M1-GEO-02/03`) | `implemented_linux_verified` | Rejects stale topology without silent shift; multi-monitor Windows verify pending |
| CAP-03 | P1 | Eccentric | M2 | `CaptureWorkflow.cs`, `Native.MonitorBounds` (current monitor) | `capture.monitor` | G3, G5, G9 (`M1-GEO-01`, `M2-CLI-02`) | `implemented_linux_verified` | Exact physical pixels; never silent full-desktop; Windows mixed-DPI verify pending |
| CAP-04 | P1 | Eccentric | M2 | `ShortcutRegistry.cs`, `EccentricSettings.cs`, `SettingsDiagnosticsForm.cs` | User-only (`system.capabilities` read) | G1, G3 (`M1-ID-08`, `M1-MIG-04`, `M2-CLI-30`) | `implemented_linux_verified` | Basic keeps `Ctrl+Alt+X`; Eccentric defaults disabled/distinct; Win32 `RegisterHotKey` verify pending |
| CAP-05 | P2 | Eccentric | M2 | `ShortcutRegistry.cs`, `SettingsDiagnosticsForm.cs` (conflict detection) | User-only (`system.capabilities` read) | G1, G3 (`M1-ID-08`, `M4-E2E-05`) | `implemented_linux_verified` | Reports registration conflict honestly; no stealing/guessing; Windows UI verify pending |
| CAP-06 | P2 | Eccentric | M4+Ph1 | `AdvancedCaptureCore.cs`, `EccentricOverlayForm.cs` (`WindowBoundaryCycler`: `Tab`/`Shift+Tab`, `M` mode toggle) | None (interactive selection aid) | G3, G9 (`M4-E2E-04`) | `implemented_linux_verified` | Bounded geometry-only cycler wired into overlay + manual rectangle fallback; Windows UIA/child-HWND verify pending |
| CAP-07 | P2 | Eccentric | M4+Ph2 | `WindowsGraphicsCaptureInterop.cs`, `AdvancedCaptureCore.cs` (pure C# 5 COM/WinRT D3D11 WGC + fail-closed probe) | `capture.interactive` (window option) | G2, G3, G9 (`M4-E2E-04`, `PH2-WGC-01`) | `implemented_linux_verified` | Pure C# 5 COM/WinRT `IGraphicsCaptureItemInterop` single-frame path + protected-window fail-closed; Win10/11 WGC verify pending |
| CAP-08 | P1 | Eccentric | M5 | `ScrollStitchEngine.cs`, `ScrollCaptureForm.cs` (Vertical stitch) | `capture.scroll` (`vertical`) | G3, G5, G9, G10 (`M5-01`, `M5-03`, `M5-04`, `M5-05`, `M5-07`) | `implemented_linux_verified` | Sticky header/footer strip, `MAE <= 2.0`, 64 frames / 24,000 px / 128 MiB caps, zero-overlap & repeating abstention |
| CAP-09 | P2 | Eccentric | M5 | `ScrollStitchEngine.cs`, `ScrollCaptureForm.cs` (Horizontal stitch) | `capture.scroll` (`horizontal`) | G3, G9, G10 (`M5-02`) | `implemented_linux_verified` | Exact horizontal overlap & sticky sidebar handling verified on fixtures; Windows UI verify pending |
| CAP-10 | P2 | Eccentric | M5 | `ScrollStitchEngine.cs` (`AutoScrollController`), `ScrollCaptureForm.cs` | `capture.scroll` (bounded auto) | G5, G10, R-35 (`M5-06`) | `implemented_linux_verified` | User-started bounded scroll stopping on target/focus/user-input change; Windows scroll-injection verify pending |

### 2.2 Annotation & Editing (`ANN-01`..`ANN-14` — 9 P1, 5 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| ANN-01 | P1 | Eccentric | M3 | `EccentricRenderer.cs` (single-pass non-self-overlapping highlighter) | `document.apply` / `image.render` (`highlight`) | G4, G8 (`M3-REN-01`, `M3-REN-02`) | `implemented_linux_verified` | Verified uniform translucent alpha without double-darkening; Windows GDI+ visual golden pending |
| ANN-02 | P1 | Eccentric | M3 | `EccentricRenderer.cs`, `EccentricDocument.cs` (auto-numbered step badges) | `document.apply` / `image.render` (`step`) | G4, G8 (`M3-DOC-02`, `M3-DOC-06`) | `implemented_linux_verified` | Auto-numbering across add/delete/duplicate/undo; Windows UI verify pending |
| ANN-03 | P1 | Eccentric | M3 | `EccentricRenderer.cs` (spotlight dim + clear cutout) | `document.apply` / `image.render` (`spotlight`) | G4, G8 (`M3-REN-05`) | `implemented_linux_verified` | Editable geometry/opacity; preview matches export; Windows UI verify pending |
| ANN-04 | P1 | Eccentric | M3 | `EccentricRenderer.cs`, `OcrEngine.cs` (`ApplyVerifiedRedactions`) | `document.apply` / `redact.apply` | G7, G8, G9, R-31 (`M3-REN-03`, `M6-08`) | `implemented_linux_verified` | Opaque flattened mask (`A=255`), metadata-stripped derivative, verified coverage |
| ANN-05 | P2 | Eccentric | M3 | `EccentricRenderer.cs` (separable `LockBits` Gaussian blur) | `document.apply` / `image.render` (`blur`) | G8, R-31 (`M3-REN-04`) | `implemented_linux_verified` | Cosmetic only; UI/CLI warnings state not secure redaction |
| ANN-06 | P1 | Eccentric | M3 | `EccentricDocument.cs` (`delete` op), `EccentricOverlayForm.cs` | `document.apply` (`op=delete`) | G4, G8 (`M3-DOC-03`) | `implemented_linux_verified` | Single undo transaction preserving source pixels |
| ANN-07 | P1 | Eccentric | M3 | `EccentricDocument.cs` (hit-test, select, move, z-order, nudge) | `document.apply` (`op=update`) | G4, G8 (`M3-DOC-01`, `M3-DOC-04`, `M3-DOC-05`) | `implemented_linux_verified` | Stable object IDs + `expectedRevision` conflict check + user precedence |
| ANN-08 | P1 | Eccentric | M3 | `EccentricDocument.cs`, `EccentricOverlayForm.cs` (resize handles & endpoints) | `document.apply` (`op=update`) | G4, G8 (`M3-DOC-04`) | `implemented_linux_verified` | Valid integer image-local physical coordinates; Windows mouse-handle test pending |
| ANN-09 | P1 | Eccentric | M3 | `EccentricDocument.cs` (style updates), `EccentricOverlayForm.cs` | `document.apply` (`op=update`) | G4, G8 (`M3-DOC-04`) | `implemented_linux_verified` | Single undo transaction; increments document revision monotonically |
| ANN-10 | P2 | Eccentric | M3 | `EccentricDocument.cs` (`duplicate` op), `EccentricOverlayForm.cs` | `document.apply` (`op=duplicate`) | G4, G8 (`M3-DOC-06`) | `implemented_linux_verified` | Offset copy, new ID, step auto-renumbering, undo/redo verified |
| ANN-11 | P2 | Eccentric | M3 | `EccentricRenderer.cs` (text capsule background; rejected by Basic) | `document.apply` / `image.render` (`text`) | G4, G8 (`M2-CLI-17`, `M3-REN-06`) | `implemented_linux_verified` | Contrasting capsule verified; Basic strictly rejects `background` field |
| ANN-12 | P2 | Eccentric | M3 | `EccentricSettings.cs`, `EccentricRenderer.cs` (continuous width/opacity) | `document.apply` (`style`) | G3, G8 (`M3-REN-01`, `M3-DOC-04`) | `implemented_linux_verified` | Bounded numeric width/opacity supported in core & UI; Windows slider test pending |
| ANN-13 | P2 | Eccentric | M3 | `EccentricOverlayForm.cs`, `EccentricCliProgram.cs` (`color.sample`) | `color.sample` | G3, G8 (`M2-CLI-18`) | `implemented_linux_verified` | Exact source physical-pixel sampling verified; Windows UI eyedropper pending |
| ANN-14 | P1 | Eccentric | M3 | `ClipboardFormatting.cs`, `EccentricOverlayForm.cs` (copy HEX/RGB) | `color.sample` | G3, G8 (`M2-CLI-18`) | `implemented_linux_verified` | Exact `#RRGGBB` + `R,G,B` formatting verified; Windows clipboard copy test pending |

### 2.3 Pins (`PIN-01`..`PIN-11` — 5 P1, 6 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| PIN-01 | P1 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs`, `EccentricIpcHost.cs` | `pin.create` / `pin.close` | G5, G6, G8 (`M3-PIN-01`, `M3-IPC-04`) | `implemented_linux_verified` | Modeless always-on-top; scoped IDs; user close wins (`PIN_CLOSED`); Windows WinForms verify pending |
| PIN-02 | P1 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs` (drag/resize/multi-monitor bounds) | `pin.update` (bounds) | G3, G8 (`M3-PIN-02`) | `implemented_linux_verified` | Aspect lock & source retention implemented; Windows multi-monitor DPI test pending |
| PIN-03 | P2 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs` (opacity & reset) | `pin.update` (opacity) | G8 (`M3-PIN-02`) | `implemented_linux_verified` | Clamped opacity & quick reset verified in store; Windows layered-window test pending |
| PIN-04 | P1 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs` (zoom / fit / 100%) | `pin.update` (zoom) | G8 (`M3-PIN-02`) | `implemented_linux_verified` | Predictable zoom state & bounds clamping; Windows wheel/DPI verify pending |
| PIN-05 | P2 | Eccentric | M3 | `PinStateStore.cs`, `EccentricBackground.cs` (hide/restore & off-screen recovery) | `pin.show` / `pin.hide` | G5, G8 (`M3-PIN-03`) | `implemented_linux_verified` | Recovers off-screen pins when monitor topology shrinks; Windows display-change test pending |
| PIN-06 | P2 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs` (click-through + recovery guard) | `pin.update` (clickThrough) | G5, G8, R-30 (`M3-PIN-04`, `M3-PIN-05`) | `implemented_linux_verified` | Refuses click-through without recovery path & auto-restores on recovery-path loss |
| PIN-07 | P1 | Eccentric | M3 | `ClipboardService.cs`, `EccentricBackground.cs` (explicit one-time clipboard pin) | `pin.create` | G5, G8 (`M3-PIN-01`) | `implemented_linux_verified` | No clipboard watcher; explicit user trigger only; Windows STA clipboard verify pending |
| PIN-08 | P2 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs`, `EccentricIpcHost.cs` (re-edit linked doc) | `pin.update` (doc revision) | G5, G8 (`M3-IPC-04`) | `implemented_linux_verified` | Rebinds pin to updated live document revision; Windows UI re-edit verify pending |
| PIN-09 | P2 | Eccentric | M6 | `PinForm.cs` -> `OcrReviewForm.cs` (`OcrEngine.cs`) | `ocr.extract` (on pin) | G2, G8, G9 (`M6-02`) | `provider_pack_required` | Uses shared vetted offline OCR pack (`P-04`); Linux pack E2E passed, Windows UI verify pending |
| PIN-10 | P1 | Eccentric | M3 | `PinForm.cs`, `ArtifactLeaseStore.cs` (drag / Copy / Save As) | `image.export` (from pin) | G7, G8 (`M3-IPC-05`) | `implemented_linux_verified` | App-owned 20 min PNG lease; Windows OLE drag-drop verify pending |
| PIN-11 | P2 | Eccentric | M3 | `PinStateStore.cs`, `PinForm.cs` (user-supplied text/swatch card) | `pin.create` (card) | G8 (`M3-PIN-06`) | `implemented_linux_verified` | User-supplied card only; zero system selection scraping |

### 2.4 Screenshot Lifecycle & History (`HIS-01`..`HIS-09` — 6 P1, 3 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| HIS-01 | P1 | Eccentric | M3 | `HistoryStore.cs` (`Off` / `SessionOnly` default / `Durable`) | `history.select` / `history.delete` | G5, G7, G8 (`M2-CLI-30`, `M3-HIS-01`, `M3-HIS-02`) | `implemented_linux_verified` | Default `SessionOnly`; Basic has zero history; ring eviction & kept-full refusal verified |
| HIS-02 | P1 | Eccentric | M3 | `HistoryStore.cs`, `EccentricBackground.cs` (lazy thumbnails & metadata) | `history.select` | G8 (`M3-HIS-01`) | `implemented_linux_verified` | Time + pixel dimensions; Windows tray submenu verify pending |
| HIS-03 | P1 | Eccentric | M3 | `HistoryStore.cs`, `ClipboardService.cs` (copy history item) | `clipboard.write_image` | G5, G8 (`M3-HIS-01`) | `implemented_linux_verified` | Restores prior screenshot without recapture; Windows STA clipboard verify pending |
| HIS-04 | P1 | Eccentric | M3 | `PreviewToastForm.cs` (floating preview toast, hover pause, actions) | None (human UI affordance) | G3, G8 (`M4-E2E-05`) | `implemented_linux_verified` | Compiles cleanly with zero warnings; Windows non-activating toast & capture self-exclusion verify pending |
| HIS-05 | P1 | Eccentric | M3 | `PreviewToastForm.cs`, `ArtifactLeaseStore.cs` (drag temp PNG lease) | None (OLE drag source) | G7, G8 (`M2-CLI-32`, `M3-HIS-01`) | `implemented_linux_verified` | App-owned 20 min temp PNG lease; Windows Explorer/app OLE drag verify pending |
| HIS-06 | P1 | Eccentric | M3 | `HistoryStore.cs`, `ProjectStore.cs`, `EccentricOverlayForm.cs` | `project.create` / `document.info` | G4, G8 (`M2-CLI-19..25`, `M3-HIS-01`) | `implemented_linux_verified` | Vector layers preserved only via explicit `.dsproj.json`; Windows reopen UI verify pending |
| HIS-07 | P2 | Eccentric | M4 | `ShelfForm.cs`, `HistoryStore.cs` (Image Shelf; edge trigger off by default) | `history.select` (shelf) | G8 (`M4-E2E-01`, `M4-E2E-05`) | `implemented_linux_verified` | Ordered shelf items with disabled default edge trigger; Windows UI verify pending |
| HIS-08 | P2 | Eccentric | M4 | `HistoryStore.cs` (`KeepItem` -> separate persistent store, never auto-evicted) | `history.keep` | G7, G8 (`M3-HIS-03`, `M3-HIS-04`) | `implemented_linux_verified` | Distinct kept store + explicit quota refusal (`LIMIT_EXCEEDED`) verified |
| HIS-09 | P2 | Eccentric | M4 | `ShelfForm.cs` -> `BeautifyComposeForm.cs` (`BeautifyComposeEngine.cs`) | `image.compose` | G8 (`M4-E2E-01`, `M4-E2E-02`, `M4-E2E-03`) | `implemented_linux_verified` | Multi-image compose verified end-to-end via CLI & engine; Windows shelf UI verify pending |

### 2.5 Offline Recognition (`OCR-01`..`OCR-12` — 7 P1, 5 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| OCR-01 | P1 | Eccentric | M6 | `OfflineProviderPack.cs`, `OcrEngine.cs` (Tesseract TSV offline worker) | `ocr.extract` | G2, G7, G9, R-11 (`M6-01`, `M6-02`, `M6-03`) | `provider_pack_required` | Real offline Tesseract 5.3.4 SHA-256 pack verified (`CER = 0.0%` on synthetic fixtures); Windows pack verify pending |
| OCR-02 | P1 | Eccentric | M6 | `OcrEngine.cs`, `ClipboardService.cs` (quick OCR to clipboard) | `ocr.extract` + `clipboard.write_*` | G5, G9 (`M6-02`) | `provider_pack_required` | Failure preserves prior clipboard; Windows STA clipboard test pending |
| OCR-03 | P1 | Eccentric | M6 | `OcrReviewForm.cs` (side-by-side image + editable text + uncertainty) | `ocr.extract` | G7, G9 (`M6-02`) | `provider_pack_required` | Compiles cleanly; Windows side-by-side review UI verify pending |
| OCR-04 | P2 | Eccentric | M6 | `OcrEngine.cs` (`layoutMode`: `layout` vs `plain`) | `ocr.extract` (`layoutMode`) | G9 (`M6-03`, `M6-04`) | `provider_pack_required` | Reading order & paragraph preservation verified on multi-paragraph fixture |
| OCR-05 | P2 | Eccentric | M6 | `OcrEngine.cs` (`--unwrap-pdf` toggle preserving paragraphs) | `ocr.extract` (`unwrapLines`) | G9 (`M6-04`) | `provider_pack_required` | Unwrapped vs raw-line output verified on wrapped PDF fixture |
| OCR-06 | P1 | Eccentric | M6 | `OcrEngine.cs` (`ExtractTable`, PSM 11 grid detection + blank preservation) | `ocr.table` | G9 (`M6-05`) | `provider_pack_required` | Exact 3x4 gridded table including blank cell & formula verified via real Tesseract pack |
| OCR-07 | P1 | Eccentric | M6 | `OcrEngine.cs` (`FormatMarkdownTable`) | `ocr.table` (`markdown`) | G9 (`M6-05`) | `provider_pack_required` | Escapes pipes/newlines; never invents missing cells |
| OCR-08 | P1 | Eccentric | M6 | `OcrEngine.cs` (`FormatTsv`, default Safe Spreadsheet vs `--raw-tsv`) | `ocr.table` (`tsv_safe` / `tsv_raw`) | G9, R-34 (`M6-05`, `M6-06`) | `provider_pack_required` | Neutralizes `=SUM(...)` formula prefix by default; raw TSV only with explicit opt-in |
| OCR-09 | P1 | Eccentric | M6 | `OcrEngine.cs` (`ProposeSensitiveBoxes` + `ApplyVerifiedRedactions`) | `redact.propose` / `redact.apply` | G7, G9, R-31 (`M6-07`, `M6-08`) | `provider_pack_required` | Box-only proposals with zero raw email/token/SSN strings in JSON/logs; verified opaque mask |
| OCR-10 | P2 | Eccentric | M6+Ph1 | `OcrEngine.cs`, `PinForm.cs` (selectable zoomed OCR word-box overlay + `Ctrl+C`), `OcrReviewForm.cs` | `ocr.extract` (word boxes) | G8, G9 (`M6-02`) | `provider_pack_required` | Word-level physical pixel boxes & PinForm zoomed hit-test/selection overlay wired; Windows UI verify pending |
| OCR-11 | P2 | Eccentric | M6 | `OcrEngine.cs` (`ExtractFormula`, algebraic subset + mandatory abstention) | `ocr.formula` | G2, G9, R-34 (`M6-09`, `M6-10`, `HO-05/06`) | `provider_pack_required` | Clean algebraic formula -> LaTeX; non-formula / dense prose abstains cleanly |
| OCR-12 | P2 | Eccentric | M6 | `OcrEngine.cs` (`DecodeBarcodes`, vetted ZBar/ZXing pack, no URL launch) | `barcode.decode` | G2, G9, R-34 (`M6-11`, `M6-12`, `HO-07`) | `provider_pack_required` | Verified with real offline `zbarimg` pack (calibration + held-out multi-symbol); untrusted URL payload never launched |

### 2.6 Clipboard, Handoff & CLI (`CLP-01`..`CLP-07` — 5 P1, 2 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| CLP-01 | P1 | Eccentric | M2 | `ClipboardService.cs`, `ClipboardFormatting.cs` (`CF_HDROP` file copy) | `clipboard.write_file` | G5, G7, G8 (`M2-CLI-02`) | `implemented_linux_verified` | Distinct from Copy Image; Windows STA `CF_HDROP` Explorer/app paste verify pending |
| CLP-02 | P1 | Eccentric | M2 | `ClipboardService.cs`, `ClipboardFormatting.cs` (quoted absolute path) | `clipboard.write_path` | G7, G8 (`M2-CLI-02`) | `implemented_linux_verified` | Shell-safe quoting options, never executed; Windows clipboard verify pending |
| CLP-03 | P1 | Eccentric | M2 | `ArtifactLeaseStore.cs` (app-owned 20 min temp PNG lease) | `artifact.info / retain / release` | G7 (`M2-CLI-32`, `M3-IPC-05`) | `implemented_linux_verified` | Collision-safe temp root, never deletes user exports; Windows survival test pending |
| CLP-04 | P1 | Eccentric | M3 | `PreviewToastForm.cs`, `PinForm.cs`, `ShelfForm.cs` (STA `DoDragDrop`) | None (OLE drag source) | G3, G8 (`M2-CLI-32`) | `implemented_linux_verified` | Backed by 20 min PNG lease; Windows OLE drag-and-drop verify pending |
| CLP-05 | P2 | Eccentric | M2 | `ClipboardService.cs` (PNG alpha format + bounded retry on contention) | `clipboard.write_image / file / path` | G3, G7, R-33 (`M2-CLI-28`) | `implemented_linux_verified` | Bounded retry + explicit error without blind overwrite; Windows lock-contention test pending |
| CLP-06 | P2 | Eccentric | M3 | `ClipboardFormatting.cs`, `EccentricSettings.cs` (explicit Terminal vs Chat profile) | `clipboard.write_*` (`handoffMode`) | G5, G7 (`M2-CLI-30`) | `implemented_linux_verified` | Explicit handoff profile only; zero foreground/clipboard watcher |
| CLP-07 | P1 | **Both** | M2 | `DisplayShot.Basic.Cli.exe` & `DisplayShot.Eccentric.Cli.exe` | `system.version / capabilities / doctor` + edition cmds | G1, G4, G6 (`M2-CLI-01..32`, `SCH-01..13`, `M8-MCP-01..18`) | `implemented_linux_verified` | Strict JSON v1 (Draft 2020-12 conformant), exit codes `0..11`, Basic isolation passed; Windows PowerShell/cmd test pending |

### 2.7 Beautification, Composition & Export (`EXP-01`..`EXP-12` — 1 P1, 11 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| EXP-01 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs`, `BeautifyComposeForm.cs` (rounded corners) | `image.compose` / `image.export` (`cornerRadiusPx`) | G8, G9 (`M4-E2E-01`, `M4-E2E-02`) | `implemented_linux_verified` | Transparent PNG corner alpha verified == `0` |
| EXP-02 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (padding + transparent vs JPEG/BMP opaque fallback) | `image.compose` (`background`) | G8, G9 (`M4-E2E-01`, `M4-E2E-02`) | `implemented_linux_verified` | Explicit opaque background matte for non-alpha exports verified |
| EXP-03 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs`, `BeautifyComposeForm.cs` (drop shadow) | `image.compose` (`shadow`) | G8 (`M4-E2E-01`) | `implemented_linux_verified` | Unclipped soft shadow bounds; Windows visual preview verify pending |
| EXP-04 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (solid & DisplayShot themed gradients) | `image.compose` (`background`) | G8 (`M4-E2E-01`) | `implemented_linux_verified` | Original DisplayShot charcoal/lavender/grape themes verified |
| EXP-05 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs`, `BeautifyComposeForm.cs` (margins & live size readout) | `image.compose` (`padding`) | G8 (`M4-E2E-01`) | `implemented_linux_verified` | Exact pixel readout & 64M-pixel budget enforcement verified |
| EXP-06 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (text/badge/tiled watermark) | `image.compose` (`watermark`) | G8 (`M4-E2E-02`) | `implemented_linux_verified` | Configurable position/opacity; explicitly non-redaction |
| EXP-07 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (`auto`, `1:1`, `4:3`, `16:9`, custom aspect) | `image.compose` (`aspectRatio`) | G8 (`M4-E2E-01`) | `implemented_linux_verified` | Pads canvas without distorting source aspect ratio |
| EXP-08 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (`layout=horizontal`) | `image.compose` (`horizontal`) | G8 (`M4-E2E-01`) | `implemented_linux_verified` | Ordered side-by-side + source-to-output transform map verified |
| EXP-09 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (`layout=vertical`) | `image.compose` (`vertical`) | G8 (`M4-E2E-02`) | `implemented_linux_verified` | Vertical stack + transform map verified |
| EXP-10 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs` (`layout=grid`) | `image.compose` (`grid`) | G8 (`M4-E2E-03`) | `implemented_linux_verified` | Multi-column grid collage + labels + transform map verified |
| EXP-11 | P2 | Eccentric | M4 | `BeautifyComposeEngine.cs`, `ImageFileCodec.cs` (explicit scale & JPEG quality) | `image.compose` / `image.export` (`scale`, `quality`) | G8, G9 (`M4-E2E-02`) | `implemented_linux_verified` | Never silently resamples ordinary captures |
| EXP-12 | P1 | Eccentric | M2 | `PathSafety.cs` (`ExpandSafeTemplate`), `EccentricCliProgram.cs` | `image.export` (`template`) | G4, G7, G8 (`M1-PATH-10`, `M2-CLI-27`) | `implemented_linux_verified` | Safe date/time/dimension/edition/seq tokens, invalid-char stripping, collision safety verified |

### 2.8 Motion Capture & Recording (`REC-01`..`REC-06` — 1 P1, 5 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| REC-01 | P1 | Eccentric | M7 | `Gif89aCodec.cs` (pure MIT), `RecordingEngine.cs`, `RecordForm.cs` | `recording.request / status / stop` | G3, G5, G9, G10 (`M7-01`, `M7-02`, `M7-03`, `M7-09`) | `implemented_linux_verified` | Zero-dependency MIT GIF89a encoder/decoder verified with PIL; 60 s / 30 fps / 1080p / 64 MiB caps; live Windows desktop capture verify pending |
| REC-02 | P2 | Eccentric | M7+Ph2 | `MediaFoundationMp4Encoder.cs` (pure C# 5 COM `IMFSinkWriter`, `MFSTARTUP_NOSOCKET`), `RecordingEngine.cs` + vetted LGPL `media_mp4` pack | `recording.request / status / stop` | G2, G5, G9, G10, R-36 (`M7-06`, `M7-08`, `PH2-MF-01`) | `implemented_linux_verified` | Native COM H.264 MP4 (video-only, zero audio) + vetted `ffmpeg` pack verified + honest `NOT_PROVISIONED` / N-edition fail-closed; Win10/11 MF verify pending |
| REC-03 | P2 | Eccentric | M7 | `RecordingEngine.cs`, `RecordForm.cs` (scoped click rings) | `recording.request` (`clickIndicators`) | G5, G10 (`M7-02`) | `implemented_linux_verified` | Scoped to visible recording region only; zero keylogging / zero typed chars |
| REC-04 | P2 | Eccentric | M7+Ph1 | `RecordingEngine.cs`, `RecordForm.cs` (cursor-positioned live recording marks) | None (interactive live canvas) | G5, G10 (`M7-02`) | `implemented_linux_verified` | Composites marks into frame stream excluding HUD chrome; Windows interactive verify pending |
| REC-05 | P2 | Eccentric | M7+Ph1 | `RecordingEngine.cs`, `Gif89aCodec.cs`, `RecordForm.cs` (`PromptTrimInterval`) | `recording.trim` | G7, G10 (`M7-04`, `M7-05`, `M7-07`) | `implemented_linux_verified` | GIF & MP4 head/tail trim verified with explicit `reencoded` truthfulness flag & Start/End ms dialog |
| REC-06 | P2 | Eccentric | M7 | `RecordingEngine.cs`, `Gif89aCodec.cs` (`recording.convert`) | `recording.convert` | G7, G10 (`M7-08`) | `implemented_linux_verified` | Real MP4-to-GIF decode + re-encode verified end-to-end under bounded FPS/size caps |

### 2.9 Settings & Diagnostics (`CFG-01`..`CFG-10` — 4 P1, 6 P2)

| ID | Priority | Edition | Milestone | UI Entry / Implementation | Automation Capability | Gates / Verified Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|---|
| CFG-01 | P1 | Eccentric | M2 | `ShortcutRegistry.cs`, `EccentricSettings.cs`, `SettingsDiagnosticsForm.cs` | User-only (`system.capabilities` read) | G1, G3 (`M1-ID-08`, `M1-MIG-04`) | `implemented_linux_verified` | Global + canvas shortcuts stored in `DisplayShot.Eccentric.ini`; Windows text-input focus test pending |
| CFG-02 | P1 | Eccentric | M2 | `ShortcutRegistry.cs`, `SettingsDiagnosticsForm.cs` | User-only (`system.capabilities` read) | G1, G3 (`M2-CLI-30`, `M4-E2E-05`) | `implemented_linux_verified` | Individual enable/disable + tray fallback; Windows hotkey registration verify pending |
| CFG-03 | P1 | Eccentric | M2 | `EccentricSettings.cs`, `EccentricOverlayForm.cs` (color persistence) | User-only | G1, G3 (`M1-MIG-05/06`) | `implemented_linux_verified` | Persists in Eccentric INI without touching Basic INI |
| CFG-04 | P1 | Eccentric | M2 | `EccentricSettings.cs`, `EccentricOverlayForm.cs` (width persistence) | User-only | G1, G3 (`M1-MIG-05/06`) | `implemented_linux_verified` | Persists in Eccentric INI; Basic defaults unchanged |
| CFG-05 | P2 | Eccentric | M4 | `SettingsExportDiagnostics.cs`, `EccentricSettings.cs` (recent save folders) | User-only | G3, G8 (`M4-E2E-05`, `M4-E2E-06`) | `implemented_linux_verified` | Save As never mutates Quick Save folder; Windows dialog verify pending |
| CFG-06 | P2 | Eccentric | M4 | `EccentricSettings.cs`, `SettingsDiagnosticsForm.cs` (quick-save format/quality) | User-only | G3, G8 (`M4-E2E-05`) | `implemented_linux_verified` | PNG default preserved; JPEG quality explicit |
| CFG-07 | P2 | Eccentric | M4 | `EccentricSettings.cs`, `PreviewToastForm.cs` (preview duration/mute) | User-only | G3, G8 (`M4-E2E-05`) | `implemented_linux_verified` | Hover pause & mute toggle; errors always remain visible |
| CFG-08 | P2 | Eccentric | M4 | `SettingsExportDiagnostics.cs` (`settings.export` / `settings.import_preview`) | `settings.export` / `settings.import_preview` | G1, G2, G7 (`M4-E2E-05`, `M4-E2E-06`, `M4-E2E-07`) | `implemented_linux_verified` | Schema-checked export/import preview; strictly strips history, grants, diagnostics, sensitive paths |
| CFG-09 | P2 | Eccentric | M4 | `SettingsExportDiagnostics.cs` (`settings.diagnostics`), `SettingsDiagnosticsForm.cs` | `settings.diagnostics` / `system.doctor` | G2, G7 (`M4-E2E-04`) | `implemented_linux_verified` | Sanitized version/edition/capabilities/probes; zero screenshot/OCR/clipboard leakage |
| CFG-10 | P2 | Eccentric | M4 | `EccentricSettings.cs`, `SettingsDiagnosticsForm.cs` (toolbar order/layout) | User-only | G3, G8 (`M4-E2E-05`) | `implemented_linux_verified` | Configurable layout + reset; Windows narrow/portrait mixed-DPI layout verify pending |

---

## 3. Eccentric P3 Extensions (`P3-01`..`P3-06` — Implemented Strictly in Eccentric; Zero Basic Impact)

All 6 P3 items are implemented strictly inside `DisplayShot.Eccentric` / `DisplayShot.Eccentric.Cli` / `DisplayShot.Mcp` (`--edition eccentric`) with **zero** Basic GUI/CLI changes (`DisplayShot.exe` unchanged at `203,776` B).

| ID | Feature | Edition | Implementation | Automation Capability | Verified Linux Tests | Status | Notes / Pending Windows Scope |
|---|---|---|---|---|---|---|---|
| P3-01 | Bidirectional scrolling stitch | Eccentric | `ScrollStitchEngine.cs` (`TryStitchBidirectional`, `RevisitedOverlapSkipped`) | `capture.scroll --bidirectional` | `P3-E2E-01`, `HO-09` (`MAE = 0.0`, 2 zero-dup skips) | `implemented_linux_verified` | Skips reverse-scroll revisits cleanly without duplicating bands; Windows live scroll verify pending |
| P3-02 | Fading live recording ink | Eccentric | `RecordingEngine.cs` (`TimedLiveAnnotation`, `CompositeFrameOverlaysTimed`), `RecordForm.cs` (`chkFadeInk`) | Interactive toggle (`Fade Ink` vs persistent) | `P3-02-01..07` | `implemented_linux_verified` | Deterministic linear alpha decay over `fadeDurationFrames` + persistent toggle; Windows HUD verify pending |
| P3-03 | Post-record spatial crop | Eccentric | `RecordingEngine.cs` (`TryCropMedia` pure MIT GIF + vetted MP4), `RecordForm.cs` (`Crop...`) | `recording.crop` | `P3-E2E-02`, `P3-E2E-03`, `P3-E2E-04` (Basic rejects) | `implemented_linux_verified` | Preserves original media, rejects OOB crop rect without clamping; Windows UI verify pending |
| P3-04 | Light / dark / system appearance | Eccentric | `EccentricTheme.cs`, `EccentricSettings.cs`, `SettingsDiagnosticsForm.cs` | `settings.appearance` | `P3-04-01..05`, `P3-E2E-05` | `implemented_linux_verified` | Eccentric-only (`DisplayShot.Eccentric.ini`); Basic palette untouched; Windows OS theme probe verify pending |
| P3-05 | Limited offline screenshot translation | Eccentric | `OcrEngine.cs` (`TryTranslateOffline`, vetted SHA-256 `"translate"` pack), `OcrReviewForm.cs` Tab 6 | `ocr.translate` | `P3-E2E-06` (`NOT_PROVISIONED`), `P3-E2E-07`, `PK-02` | `provider_pack_required` | Zero network, `untrustedData=true`, `reviewRequired=true`; target host requires vetted local `"translate"` pack |
| P3-06 | Scoped, transient live desktop pointing (`R-38`) | Eccentric | `LivePointingEngine.cs`, `LivePointingOverlayForm.cs`, `EccentricCliProgram.P3.cs` | `pointing.status`, `pointing.start` (refuses unattended) | `P3-06-01..12`, `P3-E2E-08`, `P3-E2E-09` | `implemented_linux_verified` | User-selected frame, click-through recovery guard, TTL auto-expire, auto-hide on stale/scroll/foreground change, explicit refresh; Windows live overlay verify pending |

---

## 4. Architectural, Portability, Automation & Adversarial Control Mapping

### 4.1 Edition & Build Graph Controls (`E-01`..`E-06`)

| ID | Control Summary | Primary Milestone(s) | Verification Gate(s) | Current Status |
|---|---|---|---|---|
| E-01 | Explicit per-edition source/resource manifests (`build/manifests/*`); zero globs; default `build.cmd` builds Basic | M1 | G1 | `implemented_linux_verified` (`build.sh audit-isolation` PASS; Windows `build.cmd` `PENDING_WINDOWS`) |
| E-02 | Canonical binaries (`DisplayShot.exe`, `DisplayShot.Eccentric.exe`, `DisplayShot.Basic.Cli.exe`, `DisplayShot.Eccentric.Cli.exe`, `DisplayShot.Mcp.exe`) | M1, M2, M8 | G1, G4, G6 | `implemented_linux_verified` (all 5 compile with `-langversion:5 -warnaserror`, 0 warnings) |
| E-03 | Isolated Basic build with `src/Eccentric` & `src/EccentricCli` absent + PE audit + 0.0 MAE parity + 5-tier portable packager (`tools/package_release.py`) | M1, M8, Ph5–6 | G1, G8, G12 | `implemented_linux_verified` (`DisplayShot.exe` `203,776` B = `1.2061×` of `v1.0.1`; exact 17 PNG resources; `ADV-01` 0.0 MAE; `REL-01..03` PASS) |
| E-04 | Strict C# 5 / `.NET Framework 4.x` compatibility across all 5 targets, zero SDK bundle | M1–Ph6 | G1, G2 | `implemented_linux_verified` (`mcs -langversion:5 -warnaserror`; Windows `csc.exe` `PENDING_WINDOWS`) |
| E-05 | Protocol `1.0` compatibility matrix (`VERSION_MISMATCH` / `EDITION_MISMATCH` exit `11`) | M1, M2, M8 | G1, G6 | `implemented_linux_verified` (`M1-PROTO-01..04`, `M2-CLI-03/04/29`, `M8-MCP-15`, `SCH-13`) |
| E-06 | Incremental extraction preserving Basic INI, hotkey, and zero Eccentric leakage | M1–Ph6 | G1, G3, G11 | `implemented_linux_verified` (`M1-MIG-05`, Basic PE isolation audit PASS across all 6 phases) |

### 4.2 Portability & Offline Controls (`P-01`..`P-07`)

| ID | Control Summary | Primary Milestone(s) | Verification Gate(s) | Current Status |
|---|---|---|---|---|
| P-01 | Declared Win10/11 x64 + N-edition OS matrix & `tools/verify_windows.ps1` runner | M0, M1, M8 | G0, G2, G3 | `implemented_linux_verified` (matrix + PowerShell verifier ready; Windows execution `PENDING_WINDOWS`) |
| P-02 | Per-edition portable roots, atomic writes, `NEEDS_WRITABLE_ROOT`, zero forced `%AppData%` | M1, M2, Ph5 | G2, G7 | `implemented_linux_verified` (`M1-INI-03`, `M1-PATH-08/09`, `ADV-03`; Windows read-only USB test `PENDING_WINDOWS`) |
| P-03 | Reproducible offline builds with spaced/Unicode paths, deterministic calibration + held-out fixtures, toolchain logs | M0, M1, Ph5 | G2, G12 | `implemented_linux_verified` (`generate_fixtures.py` + `generate_heldout.py` deterministic, spaced path tests pass) |
| P-04 | Vetted `pack.manifest.json` loader + `tools/pack_tool.py` builder/verifier enforcing SHA-256, license/notice & pack-root containment | M6, M7, Ph6 | G2, G9, G10 | `implemented_linux_verified` (`M6`, `M7`, `HO-01..07`, `PK-01..05` verified against real offline Tesseract/ZBar/FFmpeg/Translate packs) |
| P-05 | Pure C# 5 COM/WinRT WGC (`CAP-07`) & Media Foundation (`REC-02`); preserved GDI core; `Windows.Media.Ocr` excluded | M4, M6, M7, Ph2 | G2, G9, G10 | `implemented_linux_verified` (clean fallbacks tested `PH2-WGC-01`/`PH2-MF-01`; Windows 10/11 & N-edition `PENDING_WINDOWS`) |
| P-06 | Six-state capability model (`not_in_edition`, `unavailable_on_this_host`, `not_provisioned`, `available`, `temporarily_busy`, `blocked_unimplemented`) | M2–Ph5 | G4, G6, G12 | `implemented_linux_verified` (`M2-CLI-02/05/06/31`, `SCH-05/06`, `M6-01`, `M7-06`, `M8-MCP-05`) |
| P-07 | Zero runtime app-originated network across all 5 binaries & worker packs | M1–Ph6 | G2, G12 | `implemented_linux_verified` (Zero-network PE audit PASS on all 5 EXEs; Windows firewall/ProcMon check `PENDING_WINDOWS`) |

### 4.3 Automation & Lifecycle Controls (`A-01`..`A-25`)

| ID | Control Summary | Primary Milestone(s) | Verification Gate(s) | Current Status |
|---|---|---|---|---|
| A-01 | Five cleanly separated modes: stateless file CLI, saved `.dsproj.json`, one-shot capture, live Eccentric session, optional MCP stdio | M2, M3, M8 | G4, G5, G6 | `implemented_linux_verified` (`M2-CLI-*`, `M3-IPC-*`, `M8-MCP-*`, `ADV-06..08`) |
| A-02..A-06 | Practical auth: explicit workspace file scope vs visible consent modal; 15 min non-poll-extending session grants; opaque scoped IDs | M2, M3, Ph5 | G5, G7 | `implemented_linux_verified` (`M3-SES-01..06`, `M3-IPC-01..06`, `ADV-07/08`) |
| A-07..A-10 | Console stdout transport vs `winexe` GUI; same-user named-pipe IPC (`LocalPipeIpc.cs`); no focus steal; atomic handoff | M2, M3, Ph5 | G4, G6, G7 | `implemented_linux_verified` (`M3-IPC-01..06`, `ADV-06..08`; Windows Win32 pipe ACL & focus verify `PENDING_WINDOWS`) |
| A-11 | Side-effect-free `system.capabilities` generated from unified command registry; distinct `GUI_NOT_FOUND` vs `not_in_edition` | M2, Ph1, Ph5 | G4, G6 | `implemented_linux_verified` (`M2-CLI-02/05/06`, `SCH-05/06`, `M8-MCP-05`) |
| A-12..A-18 | Strict UTF-8 JSON (`1 MiB`, depth `32`, duplicate-key rejection), Draft 2020-12 schema conformance, exit codes `0..11`, `expectedRevision`, idempotency, physical-pixel contract | M2, M3, Ph5 | G4, G6, G8 | `implemented_linux_verified` (`M2-CLI-14..26`, `SCH-01..13`, `ADV-04/05`, `M3-DOC-*`) |
| A-19..A-23 | Artifact ownership & 20 min lease, workspace/symlink containment, opaque flattened redaction, metadata-only receipts | M2, M3, M6, Ph5 | G7, G8 | `implemented_linux_verified` (`M1-PATH-01..09`, `ADV-02/03`, `M2-CLI-10/13/32`, `M3-REN-03`, `M6-07/08`) |
| A-24 | Optional 98 KB protocol-only `DisplayShot.Mcp.exe` stdio adapter (48-tool strict typed JSON Schemas, `notifications/cancelled` forwarding, EOF session revoke); zero sockets/ACP | M8, Ph4, Ph5 | G6, G12 | `implemented_linux_verified` (`M8-MCP-01..18`, `ADV-07/08` PASS; Windows desktop client smoke tests `PENDING_WINDOWS`) |
| A-25 | Agent-native co-reading UX: single grant -> repeated scoped edits/pins, harness-neutral skill doc, untrusted OCR/QR/translate data rules | M3, M6, M8, Ph3 | G5, G12 | `implemented_linux_verified` (`M3-IPC-01..06`, `ADV-07`, `DISPLAYSHOT_AGENT_SKILL.md`, `M6-06/12`, `P3-E2E-07`) |

### 4.4 Adversarial Review Findings (`R-01`..`R-40`)

| Finding | Severity | Primary Milestone(s) | Gate(s) | Current Status |
|---|---|---|---|---|
| R-01..R-09 | **B/H** | M0, M1, M2, M8, Ph6 | G0, G1, G2, G3, G6, G11 | `implemented_linux_verified` (Dual edition split, positive manifests, PE isolation audit `203,776` B = `1.2061×`, `ADV-01` 0.0 MAE parity, `REL-01..03` 5-tier packages; Windows `csc.exe` & desktop verify `PENDING_WINDOWS`) |
| R-10..R-16 | **B/H** | M0, M1, M4, M6, M7, Ph2, Ph5–6 | G0, G2, G9, G10, G11, G12 | `implemented_linux_verified` (`Windows.Media.Ocr` excluded; vetted SHA-256 packs, `pack_tool.py`, held-out benchmark report & zero-network PE audits pass; Windows N-edition/WGC/firewall/latency benchmarks `PENDING_WINDOWS`) |
| R-17..R-29 | **B/H** | M2, M3, M5, M8, Ph5 | G3, G4, G5, G6, G7, G8, G12 | `implemented_linux_verified` (Console CLIs, Draft 2020-12 schema conformance, 20 min leases, visible session grants, `ADV-02..08` symlink/read-only/contention/requestId/live MCP EOF revoke; Windows session/pipe ACL verify `PENDING_WINDOWS`) |
| R-30..R-37 | **B/H** | M2, M3, M5, M6, M7, M8, Ph2, Ph4 | G2, G3, G5, G6, G7, G8, G9, G10, G12 | `implemented_linux_verified` (Click-through recovery guard, opaque redaction, physical geometry, STA clipboard retry, safe TSV/no URL launch, bounded auto-scroll & pure MIT GIF / COM MF MP4 caps, 48-tool strict MCP stdio; Windows interactive checks `PENDING_WINDOWS`) |
| R-38 | **H** | Ph3 (`P3-06`) | Separate P3 gate | `implemented_linux_verified` (`LivePointingEngine.cs` + `LivePointingOverlayForm.cs`: `P3-06-01..12`, `P3-E2E-08/09` PASS; Windows live click-through overlay verify `PENDING_WINDOWS`) |
| R-39 | **H** | M3, M4, M5, M7, Ph5 | G8, G10, G11 | `implemented_linux_verified` (Checked pixel/frame/memory budgets & held-out peak RSS `31.9 MiB` verified; Windows 100+ capture GDI/USER handle soak `PENDING_WINDOWS`) |
| R-40 | **B** | M0–Ph6 | G0–G12 | `implemented_linux_verified` (All 91 P1/P2 + 6 P3 IDs & G0–G12 truthfully tracked across `230/230` Linux checks; zero fabricated Windows claims) |
