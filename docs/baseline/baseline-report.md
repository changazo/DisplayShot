# DisplayShot Milestone M0 — Baseline & Feasibility Report

**Date:** 2026-12-23  
**Milestone:** M0 (Governance, Baseline Pinning & Feasibility)  
**Target Repository:** `/home/antigravity/changazo/DisplayShot`  
**Specification Reference:** `DisplayShot_Basic_and_Eccentric_Implementation_Specification.md` (Rev 2, 2026-12-22)

---

## 1. Pinned Release & Local Repository Reconciliation

The public `v1.0.1` release is preserved unchanged as the immutable historical rollback baseline. Local `HEAD` was inspected and reconciled prior to creating any governance or implementation artifacts.

| Attribute | Verified Value |
|---|---|
| Historical Release Tag | `v1.0.1` ([GitHub Release](https://github.com/changazo/DisplayShot/releases/tag/v1.0.1)) |
| Prior Release Tag | `v1.0.0` (`eb692ac`) |
| Pinned Commit SHA-1 | `8712afa36d951c40429177f2ce0bc0fbedfc372a` (`Bump version to 1.0.1`) |
| Local `HEAD` | `8712afa36d951c40429177f2ce0bc0fbedfc372a` (`HEAD -> main, tag: v1.0.1, origin/main, origin/HEAD`) |
| Working Tree State | Clean at M0 start (`git status`: no uncommitted changes) |
| Release Artifact (`DisplayShot.exe`) | `168,960` bytes (README describes `~168 KB`; published on GitHub Releases, not committed to git) |
| Release Artifact SHA-256 | `e43f38b39eb6ca2542322febe8458c439e401f5a7f23810c79c999d8e2123669` |
| License | MIT (`LICENSE`, © 2026 Juan Cruz Changazo) |

**Preservation Rule:** `v1.0.1` binaries and tag are never replaced or advertised as agent-compatible. Maintained Basic (`DisplayShot.exe`) and Eccentric (`DisplayShot.Eccentric.exe`) will be compiled and released as separate artifacts under strict edition-isolation gates (E-01–E-06).

---

## 2. Complete Baseline Source, Build & Asset Inventory

At commit `8712afa36d951c40429177f2ce0bc0fbedfc372a`, the baseline codebase consists of 22 C# source files (`src/*.cs`, 4,071 lines total), 1 Win32 application manifest (`src/app.manifest`), 1 Windows build script (`build.cmd`), 1 Python asset generator (`tools/make_assets.py`), and 18 asset files (`assets/`).

### 2.1 Source & Build Files

| Path | Lines | Bytes | SHA-256 | Baseline Role |
|---|---:|---:|---|---|
| `src/AnnotationTextBox.cs` | 133 | 5,495 | `564d332a47ce12252ff2be618acd8e965afa0af78ec874b5667903bfebecbe61` | Transparent RichEdit (`RICHEDIT50W` / `msftedit.dll`) inline text annotation editor |
| `src/AssemblyInfo.cs` | 10 | 489 | `075fc99479e0b1b30b31bc977dc867d18aa611526a54065cf639f4bbaa2a38bb` | Assembly metadata and `1.0.1.0` file/assembly version |
| `src/Assets.cs` | 52 | 2,148 | `98ecbea1647b64937d11e7e4e5eebc7cf82c4c884bf26ccada9f4fa36b3d77f2` | Embedded PNG loader (`Assembly.GetManifestResourceStream`) and bicubic DPI glyph scaler |
| `src/Background.cs` | 207 | 9,354 | `e8125704d6c825fd39cb9e5edbe610c9c415a1735f01fcffa79a160123638e93` | `--background` tray resident context, `Ctrl+Alt+X` hotkey, `HKCU\...\Run` toggle, `WM_CAPTURE`/`WM_QUIT_BACKGROUND` IPC |
| `src/Capture.cs` | 33 | 1,163 | `efbd4003ff56404988ddc8289aac78bd78151e1ce2ba34634bdc87d0118b6c3c` | Virtual desktop `BitBlt` (`SRCCOPY \| CAPTUREBLT`) physical-pixel snapshot |
| `src/CopiedForm.cs` | 147 | 5,784 | `8a1046939a3d3d013a16001e07213e0c3ec2bb375b9d29afd44d470483144923` | Post-copy confirmation dialog with "Don't show this again" checkbox |
| `src/FolderPicker.cs` | 100 | 4,716 | `4d06f27e0e37438c0d9c64f6db87d9bd90d40e9db48fc544c5a3e6cb3bbecd66` | COM `FileOpenDialog` (`FOS_PICKFOLDERS`) wrapper for Quick Save folder selection |
| `src/GdiSurface.cs` | 170 | 8,022 | `20cb0881f0d6283c7050421f7d5b5b71ace45f1b23f6c5d8f0441f3050fe3c71` | 32bpp DIB section wrapper and GDI32 vector/pixelation drawing primitives |
| `src/HintForm.cs` | 117 | 4,451 | `55310243eb8fcbee553c6662eb255db763afe56396d00f8b18cf06f43e4e4433` | First-run selection instruction toast |
| `src/ImageButton.cs` | 108 | 5,023 | `d188cfabefbf31691fd9b043228d20d0927a63ec2360a33acaf7618073ecf756` | DPI-scaled toolbar icon button with hover/active state |
| `src/Native.cs` | 105 | 6,297 | `379db290639da6c9d41cce0e151198ba29f302bafcc458cb9759f44a7e2a005f` | Win32 P/Invoke declarations (`user32`, `gdi32`, `dwmapi`, `shcore`) & monitor geometry helpers |
| `src/OverlayForm.cs` | 282 | 12,408 | `bf2a886769062322e6762de764541c5330129ef198948a784ffa5554c6aa7e48` | Full-virtual-desktop topmost overlay window, dimming (`AlphaBlend`), DPI & lifecycle |
| `src/OverlayForm.Selection.cs` | 460 | 19,765 | `8369ada8cda79b3916878d9641ce0cb6a560e1e8f1f9f8a3d5b65a47439baec5` | Window/child hover selection, drag/resize handles, keyboard nudge, magnifier |
| `src/OverlayForm.Toolbar.cs` | 465 | 20,983 | `be5c505fe466a7146e281fae3a4b8565c78d4399e44a304ded41dd94fb34a063` | Floating toolbar, sub-panel, gear menu, Copy, Quick Save, Save As, `SaveImage` |
| `src/OverlayForm.Tools.cs` | 672 | 29,096 | `14501b302d83028a4c6240285aec7888cfc9e3bd325405a2c48498e5093da089` | 7 annotation tools (rect, oval, line, arrow, brush, text, pixelate), undo/redo, text re-edit |
| `src/Program.cs` | 96 | 4,154 | `bd432a2387e84a7b82a38436c8a9476f7ff1c40b9107a9228d27c4bbef68f1ce` | Entry point, single-instance/background mutexes, `CreateOverlay()`, `ForceForeground()` |
| `src/SaveButton.cs` | 142 | 5,874 | `02295bec7b8b78697209590532237c5116ef66195081da901d89a5133ccd4d72` | Quick Save button with corner folder-picker badge |
| `src/Settings.cs` | 87 | 3,571 | `63a680a76da4658687fec89fa37048e5ecc85cfa69265cb09ee1094d38b6a558` | Portable `DisplayShot.ini` reader/writer (`GetPrivateProfileString` / `WritePrivateProfileString`) |
| `src/SizePicker.cs` | 77 | 3,221 | `858b9f8ffaacd6c999f78942ad56321f6bc96113328d6dfd90174aed24c6be30` | Three-dot stroke/block size selector widget |
| `src/Theme.cs` | 125 | 6,508 | `072ef3d455e2dd12a1c5e4582d44ec20f7b8ee92d40e76f64a76592be1dcba94` | Palette, custom dark `ToolStrip` renderer, 16-color annotation palette, DPI font scaling |
| `src/TrayToast.cs` | 81 | 3,252 | `6a143ebcc05f7635bdbe3f9dadf404e895a9f341c9849c465af9cb9639bb2ff3` | Non-focus-stealing transient tray notification window |
| `src/WindowList.cs` | 130 | 5,804 | `04ae437484db158427ae4c481d138f03c21492b13064154f7437bea4bb0b4fb7` | Z-ordered visible window & child-control enumeration with occlusion pruning |
| `src/app.manifest` | 11 | 936 | `ad91e06ad5a3fe6b523b555185dab7a8b070f513bb846ca2ac9c15cd986714d6` | `asInvoker`, `true/pm` + `PerMonitorV2, PerMonitor`, Common Controls v6 |
| `build.cmd` | 20 | 919 | `454cba10c353b5381732f724083adea737e40001a304c9e8453ef6d168c2e6eb` | Windows Framework 4.x `csc.exe` batch build (`src\*.cs`, `assets\*.png`) |
| `tools/make_assets.py` | 272 | 11,482 | `5485a0a4bf801588cba1bc1ccc3d3b0c8af64a6b3ef30f31e977f087394167c5` | Pillow-based offline asset generator (reads Windows `palab.ttf` and `seguisb.ttf`) |

### 2.2 Embedded Assets (`assets/`, 18 files)

All 17 PNG files are embedded as manifest resources in `DisplayShot.exe` via `build.cmd` (`-resource:assets\*.png`), and `assets/app.ico` is embedded via `-win32icon:assets\app.ico`. Total raw asset payload: `74,361` bytes.

| Asset File | Bytes | SHA-256 | Purpose |
|---|---:|---|---|
| `assets/app.ico` | 35,963 | `0e0054449b3e99febe841607a83a66c15f3cb8f258af0441f4016545da3438b7` | Multi-resolution Win32 application & tray icon |
| `assets/logo.png` | 5,476 | `4396d1fd95cbbd0de9efb8b7bd75c48584c32994b07bdb2a406107171603bc6a` | Camera silhouette monogram |
| `assets/action-close.png` | 2,000 | `8bf885e36a3123b5cfddf4db7a6eb124b4ae33642ada39e7a143fc50fd394803` | Toolbar Close glyph (4x = 128 px) |
| `assets/action-copy.png` | 2,074 | `21c12204dbd3b038ecfceee7c175108ed7fe9b79813972f9b30b26e6548f5b9d` | Toolbar Copy glyph |
| `assets/action-gear.png` | 5,197 | `893327e5da4e5c55440d47009c938be1142ce730c96f773685fc27e1d8267d68` | Toolbar Gear menu glyph |
| `assets/action-save.png` | 2,448 | `8e0df42a025936b3f9a5cef0974ff0fe98bfb406f63d48e54cbdbcf922a25d80` | Toolbar Quick Save glyph |
| `assets/action-saveas.png` | 1,911 | `d28c78066ada29539a76945fcc42d037377c9a71401562d552f54b2cc6a69fe0` | Toolbar Save As glyph |
| `assets/action-undo.png` | 3,555 | `42417a4e32a363c9fa0251e69470024070a82d439465cde3db833abcdd54cc5c` | Toolbar Undo glyph |
| `assets/pen-1.png` | 735 | `f522b4198931fb08fadb7bcfd9f6f82b535a014cfa4fac8b3f88b3ada99caf72` | Small pen/block size dot |
| `assets/pen-2.png` | 1,388 | `1053021d3a8e03a65e520354500a406c933f3c302e50c3696f6bc280f32dd600` | Medium pen/block size dot |
| `assets/pen-3.png` | 2,112 | `52b0b2f90ee93c6c55cb0f8828dd78a17b53171e2ff978a282b19b74d1e78f1f` | Large pen/block size dot |
| `assets/tool-arrow.png` | 2,225 | `6bc35c0b3205fd6d0894fba2049113d8eebbb6d236cc8c4067e4aa4fb47cae56` | Arrow annotation tool glyph |
| `assets/tool-brush.png` | 2,248 | `928961a53e29f723349066c35e10445ab5a31afcc2181408af12b7563eec8573` | Freehand brush annotation tool glyph |
| `assets/tool-line.png` | 1,055 | `7d9087490c81a2a7ae80f360b6ca6df4d24e62dd3fb62d29367bd6b2a8ca221d` | Straight line annotation tool glyph |
| `assets/tool-oval.png` | 4,688 | `6d9343234cbfea94d2c510718e27a8337ccd2eda468dd030078a57a9e6b0ce5e` | Oval annotation tool glyph |
| `assets/tool-pixelate.png` | 2,139 | `bd4f4639d753801215b74d2e1a3468fe4cfd2b2ee4f66730984010fb12ef9c13` | Pixelate (cosmetic) tool glyph |
| `assets/tool-rect.png` | 1,422 | `1c8a93f701a0829fe60098656614d8e98b06d62e6e6673444dd6fe82e4b24f99` | Rectangle annotation tool glyph |
| `assets/tool-text.png` | 2,469 | `fb79eb19846f1b1c9a6240285aec7888cfc9e3bd325405a2c48498e5093da089` | Text annotation tool glyph |

Non-embedded repository files: `LICENSE` (1,075 bytes), `README.md` (9,536 bytes), `docs/images/logo.png`, `docs/images/logo-dark.png`, `docs/images/wordmark.png`, `docs/media/displayshot.gif`, `docs/media/displayshot.mp4`. Note that `README.md` describes pixel-comparison E2E scripts used during `v1.0.0`/`v1.0.1` development, but those scripts are not present in the public repository.

---

## 3. Environment & OS Support Matrix (P-01)

A strict boundary is enforced between what can be built/tested on this Linux devbox and what requires real Windows hardware execution.

### 3.1 Current Linux Devbox (Build / Pure-Logic / Fixture Environment)

| Component | Verified Version / Details | Scope on Linux |
|---|---|---|
| OS / Kernel | Ubuntu 24.04.5 LTS (`Noble Numbat`), Linux `6.18.65` x86_64 | Pure managed C# compilation, deterministic geometry/JSON/render/stitch unit tests, offline fixture tests |
| Mono C# Compiler (`mcs`) | `6.8.0.105` (C# 5 compatible) | Compiles `src/*.cs` with `-target:winexe -platform:anycpu -optimize+` (`0` errors, `1` pre-existing warning `CS0414` in `src/SizePicker.cs(11,24)`) |
| Mono Runtime & `libgdiplus` | `mono` `6.8.0.105`, `libgdiplus` `6.1+dfsg-1build3` | Runs pure managed / `System.Drawing` headless tests; `libgdiplus` rasterization differs from Windows GDI+ and cannot substitute for Windows pixel goldens |
| `.NET` SDKs (devbox only) | `8.0.134`, `10.0.115` | Available for isolated developer tooling/benchmarks only; **not** a runtime requirement for DisplayShot Basic or Eccentric Core |
| Python | Python `3.12` | Fixture generators and schema validation scripts |

*Baseline Linux compile check observed:* `mcs` compiling all 22 `src/*.cs` files with 17 embedded `assets/*.png` resources (excluding Win32 `-win32icon`/`-win32manifest`) succeeded with exit code `0`, 1 warning (`CS0414`), producing a `134,144`-byte managed PE (smaller than `168,960` bytes primarily because Win32 `app.ico` [35,963 bytes] and `app.manifest` were not embedded by `mcs`).

### 3.2 Target Windows Runtime & Hardware Test Matrix (P-01)

| Target Tier | OS Build / Edition | Architecture & CLR | Required Test Coverage |
|---|---|---|---|
| Primary Target A | Windows 10 x64 (22H2 / 1903+ minimum for WGC interop) | x64 / AnyCPU on OS `.NET Framework 4.x` (4.7.2 / 4.8+) | Cold/warm latency, GDI capture, mixed-DPI (`100%`/`125%`/`150%`/`200%`), portrait/negative virtual origins, WinForms/STA clipboard, `csc.exe` build |
| Primary Target B | Windows 11 x64 (23H2 / 24H2) | x64 / AnyCPU on OS `.NET Framework 4.8.x` | Same as Target A + PerMonitorV2 behavior, WGC window isolation probe, Media Foundation Sink Writer MP4 encode probe |
| Negative-Path Target C | Windows 10/11 **N Edition** (missing Media Feature Pack) | x64 | Verify graceful `unavailable_on_this_host` for MP4 encoding (`REC-02/05/06`) while Core capture/GIF/annotation remain fully operational |
| Constrained / Portable Target D | Clean offline VM (no SDK, no network, read-only & spaced/non-ASCII paths) | x64 | Verify zero network traffic (P-07), `NEEDS_WRITABLE_ROOT` / read-only resilience (P-02), and absent optional pack behavior (P-06) |
| Secondary Architectures | x86, ARM64 | x86 / ARM64 emulation or native | Explicitly **not claimed** until verified on actual Windows x86/ARM64 test systems |

> [!IMPORTANT]
> **Explicit Linux Environment Blocker Statement:** Real Windows UI, WinForms message-loop behavior, mixed-DPI scaling (`GetDpiForMonitor` / `PerMonitorV2`), GDI `BitBlt` desktop capture, `RICHEDIT50W` text editing, `COM` STA clipboard/Shell `FileOpenDialog`, `Windows.Graphics.Capture` (`WGC`), `Media Foundation` Sink Writer encoding, and Windows `.NET Framework 4.x` `csc.exe` binary/performance benchmarks are **environment-blocked on Linux**. They MUST NOT be simulated, approximated with `libgdiplus`/X11 mocks, or marked passed without real Windows execution logs using the repository's Windows verification scripts.

---

## 4. Pre-Evaluation Calibrated Default Limits & Quality Thresholds (Gate G0)

These limits and thresholds are calibrated in M0 prior to any held-out evaluation. Provisional automation caps apply to **new automation interfaces** and **live capture/recording pipelines**, not artificial restrictions on ordinary legacy Basic captures.

### 4.1 Resource, Concurrency & Session Default Limits

| Category | Parameter | Default Limit | Failure / Handling Policy |
|---|---|---|---|
| Machine Request Envelope | Max JSON request size | `1 MiB` (`1,048,576` bytes) | Reject with `LIMIT_EXCEEDED` (exit `8`) / schema error |
| Machine Request Envelope | Max JSON nesting depth | `32` levels | Reject with `INVALID_ARGUMENT` / `LIMIT_EXCEEDED` before parse completion |
| Annotation Batch | Max mark operations per batch | `500` ops | Atomic rejection (`LIMIT_EXCEEDED`); zero partial mutations |
| Image Input / Artifact | Max compressed input size | `64 MiB` (`67,108,864` bytes) | Checked pre-decode; reject with `LIMIT_EXCEEDED` |
| Image Input / Artifact | Max decoded pixels per artifact | `64,000,000` px (`64M px`) | Checked `(long)width * height` pre-allocation; reject with `LIMIT_EXCEEDED` |
| Preview Rendering | Preview max side length | `1600 px` | Downscaled UI/review preview only; raw export remains exact source pixels |
| Handoff Temp Artifact | Default temp artifact lease | `20 min` (`1200 s`) | Survives one-shot CLI/GUI exit; best-effort cleanup on expiry |
| Companion Session | Session lifetime | `15 min` (`900 s`) | Fixed expiry (not extended by polling); revocable immediately by user |
| Companion Session | Max explicitly requested refreshes | `12` refreshes | Requires new explicit grant on exhaustion |
| Companion Session | Max agent-owned pins | `8` pins | Reject new pin creation with `LIMIT_EXCEEDED`; human pins unaffected |
| Companion Session | Consent prompt timeout | `60 s` | Auto-cancel (`CANCELLED` / `TIMEOUT`); never auto-approve |
| Scroll Capture (`CAP-08/09/10`) | Max captured frames | `64` frames | Stop/pause cleanly; offer reviewed partial artifact |
| Scroll Capture (`CAP-08/09/10`) | Max stitched output length | `24,000 px` | Stop/pause before overflow; never silent crop |
| Scroll Capture (`CAP-08/09/10`) | Max backing store memory | `128 MiB` | Checked pixel-byte budget; explicit partial-result prompt |
| Recording (`REC-01..06`) | Max duration | `60 s` | Auto-finalize at cap with visible indication |
| Recording (`REC-01..06`) | Max frame rate | `30 fps` | Monotonic timestamps; bounded queue drops logged |
| Recording (`REC-01..06`) | Max region resolution | `1920 × 1080` (`2,073,600` px) | Reject/cap region before start with clear message |
| Recording (`REC-01..06`) | Max recorded artifact size | `64 MiB` | Clean stop/finalize before exceeding cap |

### 4.2 Regression & Supported-Domain Quality Thresholds

| Domain | Metric / Threshold | Supported Domain & Abstention Rules |
|---|---|---|
| Basic Footprint Regression | `<= 211,200` bytes (`1.25 × 168,960` bytes) | Any shared change pushing maintained `DisplayShot.exe` above `211,200` bytes requires owner escalation |
| Basic Performance Regression | Cold start & ordinary capture median/p95 `<= 1.10 ×` pinned `v1.0.1` baseline | Measured on identical Windows 10/11 hardware over reproducible warm/cold runs |
| Plain Text OCR (`OCR-01..05`) | Character Error Rate (`CER`) `<= 5%` | Clean Latin UI fixtures (standard DPI, light/dark themes, sans/monospace UI fonts); uncertain tokens flagged |
| Table Extraction (`OCR-06..08`) | Cell structure exactness `>= 90%` | Clean grid/bordered/aligned table fixtures; blanks preserved, merged/ambiguous cells marked, no invented values |
| Formula OCR (`OCR-11`) | Exact match on explicitly documented supported LaTeX subset + **mandatory abstention** | Supported subset: inline/display algebraic fractions, sub/superscripts, Greek symbols, basic integrals/sums; unsupported/ambiguous equations MUST abstain rather than hallucinate |
| QR / Barcode (`OCR-12`) | `100%` decode accuracy | Clean QR fixtures (single and multi-box); payloads returned strictly as untrusted data (no auto-open/URL launch) |
| Scroll Stitching (`CAP-08/09`) | Seam Mean Absolute Error (`MAE`) `<= 2.0` (8-bit channel scale) | Synthetic clean scroll fixtures with deterministic overlap; **mandatory abstention/pause** on zero-overlap, repeating-row ambiguity, or target topology change |

---

## 5. Summary of Adversarial Baseline Observations (Spec §0.2 & §11)

Inspection of the `v1.0.1` source confirms six structural constraints that directly govern M1–M8 architecture:

1. **Glob Compilation Risk (`build.cmd`):** Currently compiles `src\*.cs` and embeds every `assets\*.png`. Adding Eccentric modules into `src/` without replacing the glob with explicit per-edition compile manifests will bloat Basic and leak Eccentric dependencies/assets (`R-02`).
2. **One-Shot Process Lifetime (`src/Program.cs`):** Closing `OverlayForm` exits a one-shot process (`Application.Run(overlay)`), and `CreateOverlay()` captures the entire virtual desktop upfront (`Capture.VirtualDesktop`). Automation sessions/documents cannot assume a one-shot process stays resident (`R-18`), and non-selected desktop pixels must be released immediately after selection (`R-24`).
3. **Caption/Mutex Coordination Is Not Authorization (`src/Background.cs`, `src/Program.cs`):** Discovery and forwarding currently rely on hardcoded captions (`"DisplayShot.Overlay"`, `"DisplayShot.Background"`), mutexes (`"DisplayShot.SingleInstance"`, `"DisplayShot.Background"`), `WM_CAPTURE`/`WM_QUIT_BACKGROUND`, and `HKCU\...\Run`. Legacy UX must be preserved for human users, while edition isolation, cooperative capture leases, and explicit app-side consent replace window titles as trust boundaries (`R-04`, `R-05`, `R-21`).
4. **Silent INI Failure Handling (`src/Settings.cs`):** `WriteInt` and `SaveFolder` swallow exceptions on read-only paths (`// read-only folder: settings just aren't remembered`). Legacy human UX may keep this behavior, whereas new automation and Eccentric explicit saves must surface `IO_ERROR` / `NEEDS_WRITABLE_ROOT` (`R-14`).
5. **GDI Surface Validation & Manifest Preservation (`src/Capture.cs`, `src/app.manifest`):** `Capture.VirtualDesktop` must validate non-empty virtual desktop bounds and `BitBlt` return values before producing automation artifacts. Existing `PerMonitorV2` DPI awareness and `asInvoker` execution level must be preserved without elevation (`R-12`, `R-32`).
6. **Foreground Activation Guard (`src/Program.cs`):** `ForceForeground()` uses `AttachThreadInput` to bring the overlay forward when the user launches a capture. This must remain strictly confined to user-initiated interactive capture and never fire during agent discovery, file rendering, status polling, or pin updates (`R-33`).

---

## 6. Feasibility Assessment of Optional Offline Providers & APIs

| Capability Area | Candidate / API | Feasibility Assessment (M0) | Disposition / Blocker Status |
|---|---|---|---|
| Desktop OCR (`OCR-01..05`) | `Windows.Media.Ocr` (WinRT) | Documented desktop usage requires MSIX package identity; portable unpackaged EXEs are unsupported without bypassing identity rules | **Rejected as mandatory provider (`R-11`)**. Do not convert portable Core to MSIX |
| Desktop OCR (`OCR-01..05`) | `Tesseract OCR` + `tessdata_fast` (`Apache-2.0`) | Viable as an **optional, separately packaged Eccentric worker** with per-language `tessdata_fast` packs and SHA-256 manifest verification (`P-04`) | **Recommended candidate for M6 spike**; benchmark size, CRT transitives, and CER on Windows |
| Barcode / QR (`OCR-12`) | `ZXing.Net` (`Apache-2.0`) vs `ZBar` (`LGPL-2.1`) | `ZXing.Net` supports `.NET Framework 4.x` cleanly under `Apache-2.0` with no native LGPL linking obligations | **Recommended candidate (`ZXing.Net`, Apache-2.0)** for isolated Eccentric pack; verify exact NuGet/build transitives |
| Formula OCR (`OCR-11`) | Local lightweight math recognizer | Plain text OCR cannot parse 2D equation structure; offline neural/ONNX math models often exceed tens/hundreds of MiB or require heavy runtimes | **High-risk spike (`M0`/`M6`)**. Enforce strict supported LaTeX subset + abstention; mark `blocked` and escalate to owner if no compliant lightweight offline pack fits |
| Window Isolation (`CAP-07`) | `Windows.Graphics.Capture` (`CreateForWindow`) | Requires Win10 1903+ (`18362`) and runtime COM interop check; protected/DRM/minimized windows fail or return blank; alpha varies by DWM surface | **Runtime-probed optional provider** in Eccentric (`M4`); GDI frozen capture remains Core baseline (`R-12`) |
| Animated GIF (`REC-01`) | Zero-dependency managed `GIF89a` encoder | Fully feasible in pure C# 5 / `.NET Framework 4.x` under MIT with bounded color quantization and frame-delay control | **In-house MIT module** (`M7`); avoids external GPL/LGPL codec dependencies |
| MP4 Recording / Trim (`REC-02/05/06`) | Native Windows `Media Foundation` Sink Writer vs `FFmpeg` (`LGPL-2.1`-only) | Media Foundation Sink Writer ships on standard Win10/11 (absent on N editions); FFmpeg requires strict `--disable-gpl` LGPL-2.1 build + compliance notices | **Native Media Foundation primary (runtime-probed)**; FFmpeg strictly optional LGPL-2.1 fallback pack only if MF fails validation (`R-36`) |
