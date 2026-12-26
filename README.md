<p align="center"><img src="docs/images/wordmark.png" alt="DisplayShot" width="480"></p>

<p align="center"><b>Region capture for Windows that works on any display setup.</b><br>
v0.1.0 · Portable dual-edition executables (~166 KB Basic · ~848 KB Eccentric) · 100% offline · MIT licensed</p>

DisplayShot is based on **ScreenShot**, the region-capture tool that shipped with IObit Advanced
SystemCare. It keeps that tool's fast workflow (the screen freezes, you pick a window or drag an area,
mark it up, copy or save) and rebuilds it from scratch so it works on every monitor, at every
resolution, scaling and orientation, always in real pixels.

<p align="center">
  <img src="docs/media/displayshot.gif" alt="DisplayShot in action: one selection fitting every screen, a capture marked up and saved, and a selection crossing three monitors" width="880"><br>
  <sub>The first 44 seconds of the film · <a href="docs/media/displayshot.mp4">full film with sound (1:29, MP4)</a></sub>
</p>

---

## What it does

Launch `DisplayShot.exe`, or press **Ctrl+Alt+X** when it runs in the background (see below). The
screen freezes and dims:

* **Hover** a window to highlight it; **click** (or press **Enter**) to select it, or **drag** to
  select any area. The magnifier shows the size and the colour under the cursor.
* **Move** the selection by dragging inside it or with the arrow keys (Shift for 10 px steps);
  **resize** it with the eight small handles. The handles and arrow keys keep working while you
  draw, and your marks stay exactly where you put them.
* **Annotate** with rectangle, oval, straight line, arrow (hold Shift for 45° steps), brush and
  text, in 16 colours and three pen sizes. **Pixelate** applies cosmetic mosaic obscuring in three
  block sizes (for irreversible flattened redaction, use **Solid Redact** in DisplayShot Eccentric).
  **Undo** with Ctrl+Z, **redo** with Ctrl+Y.
* **Copy** to the clipboard.
* **Save** (the floppy button) writes a PNG straight into your save folder, no dialog.
  To change that folder, click the small folder badge on its corner, or right-click Save.
  Until you choose one it's `Pictures\Screenshots`, the same folder Windows uses for Win+PrtScn.
* **Save as** (the folder button) opens the usual dialog to choose any folder and format (PNG,
  JPEG, BMP, GIF, TIFF). This does not change Save's folder.
* **Gear button**: choose which toolbar buttons to show; the toolbar shrinks to fit and remembers
  your choice. Keyboard shortcuts keep working for hidden buttons. **Also copy when saving** makes
  Save and Save as put the image on the clipboard too, so one key both files and copies it.
* **Right-click** goes back to window selection (or exits when nothing is selected); **Esc** exits.

The toolbar, magnifier and handles follow the scaling of the monitor they are on, so they look the
same size on a 150 % laptop screen and on a 100 % monitor next to it.

### Keyboard

| Keys | Action |
|---|---|
| Enter | Select the hovered window; with a selection, Save |
| Ctrl+S | Save to the save folder |
| Ctrl+Shift+S | Save as… |
| Ctrl+C | Copy |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Arrow keys, Shift+arrows | Move the selection 1 px / 10 px |
| Esc | Exit |

### Background mode

In the gear menu, tick **Run in the background (Ctrl+Alt+X)**. DisplayShot then stays in the
notification area and opens a capture instantly with **Ctrl+Alt+X** (Win+Shift+S stays free for the
Windows tool) or with a click on its tray icon. Launching `DisplayShot.exe` while it runs also hands
the capture to it. **Start with Windows** (gear or tray menu) starts it at sign-in; untick it, or
choose **Exit** in the tray menu, to stop.

### Settings

`DisplayShot.ini`, next to the exe, remembers the save folder, "Also copy when saving", the hidden
toolbar buttons and two "don't show again" choices. The only thing stored elsewhere is **Start with
Windows**: a value named `DisplayShot` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
Nothing is installed; to remove DisplayShot, untick Start with Windows and delete its folder.

### Get it & Build

DisplayShot targets Windows 10 or 11 (`.NET Framework 4.x` ships with Windows — no SDK or Visual Studio needed). Both editions are **100% offline at runtime** (zero sockets, telemetry, downloads, or cloud fallbacks).

* **Build Basic (default):** run `build.cmd` (or `build.cmd basic`) -> writes `bin\DisplayShot.exe` using Windows' built-in C# 5 compiler (`csc.exe`) and explicit positive source/resource manifests (`build\manifests\basic-gui.*`).
* **Build Eccentric:** run `build.cmd eccentric` -> writes `bin\DisplayShot.Eccentric.exe`.
* **Build Local CLIs & Optional MCP Adapter:** run `build.cmd agent` or `build.cmd all` -> writes `bin\DisplayShot.Basic.Cli.exe`, `bin\DisplayShot.Eccentric.Cli.exe`, and `bin\DisplayShot.Mcp.exe`.
* **Linux cross-compile & automated verification:** run `./build.sh all`, `./build.sh audit-isolation`, or `./tests/run_all.sh` (requires Mono `mcs`/`mono`).
* **Windows 10/11 hardware verification & benchmarks:** run `powershell -ExecutionPolicy Bypass -File tools\verify_windows.ps1` on a Windows 10/11 host to collect `csc.exe` sizes, SHA-256 hashes, PowerShell CLI results, and hardware telemetry.

---

## Two Editions: Basic vs Eccentric

DisplayShot is compiled into two strictly isolated portable editions so Basic stays tiny, fast, and familiar while Eccentric provides power-user workflows and co-reading automation:

| Capability | DisplayShot **Basic** (`DisplayShot.exe`) | DisplayShot **Eccentric** (`DisplayShot.Eccentric.exe`) |
|---|---|---|
| Goal & footprint | Minimal single portable EXE (**`166 KB`** MS `csc.exe 4.8` / `169 KB` Linux Mono — **smaller than `v1.0.1`** `168,960 B`, gated `<= 1.25×`), zero Eccentric code/assets | Full offline visual workstation (**`848 KB` / `0.81 MiB`** MS `csc.exe 4.8` / `874 KB` Linux Mono, < 1 MB single portable EXE) |
| Settings & coexistence | `DisplayShot.ini`, `Ctrl+Alt+X` default hotkey, own mutex/Run key | `DisplayShot.Eccentric.ini`, live Dark/Light/System themes (`P3-04`, WCAG AA/AAA), hotkey disabled by default, own mutex/Run key, cooperative capture lease (`BUSY`) |
| Capture | Frozen desktop, window hover, drag, mixed-DPI physical pixels | Adds delay (`CAP-01`), repeat last region (`CAP-02`), current monitor (`CAP-03`), custom shortcuts (`CAP-04/05`), control hover (`CAP-06`), native COM/WinRT WGC isolated window (`CAP-07`), vertical/horizontal/bidirectional sticky-band scroll stitching & bounded auto-scroll (`CAP-08..10`, `P3-01`) |
| Annotation | 7 tools: rectangle, oval, line, arrow, brush, text, pixelate (cosmetic); undo/redo | Adds highlighter, auto-numbered step markers, spotlight, irreversible opaque solid redaction, cosmetic Gaussian blur, eraser, selection/handles/nudge/duplicate, text capsule, continuous width/opacity, eyedropper HEX/RGB (`ANN-01..14`), and scoped transient live desktop pointing (`P3-06`) |
| Pins, History & Shelf | None (zero background history) | Always-on-top pins with zoom/opacity/click-through recovery & selectable OCR overlay (`PIN-01..11`, `OCR-10`), session-only default history + explicit Kept store (`HIS-01..09`), floating preview toast, Image Shelf |
| Beautify & Compose | Direct PNG / Save As | Rounded corners, shadows, backgrounds (`displayshot_grape` etc.), watermarks, aspect ratios, side-by-side/vertical/grid collage, filename templates (`EXP-01..12`) |
| Offline Recognition | Not included | Optional SHA-256-verified local packs (`P-04`, built/verified via `tools/pack_tool.py`, auto-discovered via `DISPLAYSHOT_PACKS_DIR`): Tesseract OCR, PDF unwrap, Markdown + Safe/Raw TSV tables, box-only sensitive redaction proposals, bounded formula-to-LaTeX, QR/barcode decode (`OCR-01..12`), offline translation (`P3-05`) |
| Motion Recording | Not included | Built-in zero-dependency pure MIT GIF89a recorder (`REC-01`), native COM Media Foundation / vetted LGPL MP4 (`REC-02`), scoped click rings, persistent/fading live marks (`REC-04`, `P3-02`), trim, spatial crop (`P3-03`), MP4-to-GIF (`REC-03..06`, zero audio) |
| Local CLI & Optional MCP | `DisplayShot.Basic.Cli.exe` (file inspect/render/export, `.dsproj.json` projects, Basic one-shot capture, built-in `--help`) + `DisplayShot.Mcp.exe --edition basic` (**17** strictly isolated tools) | `DisplayShot.Eccentric.Cli.exe` (all 69 file/compose/scroll/OCR/recording/P3 ops + live visible-consent named-pipe companion sessions & pins, built-in `--help`) + `DisplayShot.Mcp.exe --edition eccentric` (**51** strict-schema tools) |

### Local Automation, CLI & Optional MCP

Both editions provide deterministic, strictly typed local CLIs (`schemaVersion: "1.0"`, exit codes `0..11`, built-in per-command `--help`, zero sockets) plus an optional `98 KB` protocol-only MCP stdio adapter (`DisplayShot.Mcp.exe`) with strict typed JSON Schemas (`additionalProperties: false`) and `notifications/cancelled` forwarding that delegates 100% to the selected edition CLI. DisplayShot does **not** embed an LLM, open loopback HTTP ports, or implement ACP.

* Full CLI & manual MCP setup reference: [`docs/automation/README.md`](docs/automation/README.md)
* Harness-neutral agent guide (live-verified copy-paste recipes; never auto-installed): [`docs/automation/DISPLAYSHOT_AGENT_SKILL.md`](docs/automation/DISPLAYSHOT_AGENT_SKILL.md)
* Canonical JSON Schemas: [`docs/automation/schema/v1/`](docs/automation/schema/v1/)
* Architecture Decision Records: [`docs/adr/`](docs/adr/README.md)
* Traceability, Benchmarks, Live Agentic Evaluation & Acceptance Gate Logs: [`docs/features/traceability.md`](docs/features/traceability.md), [`docs/acceptance/heldout-benchmark-report.md`](docs/acceptance/heldout-benchmark-report.md), [`docs/acceptance/live-agentic-eval-report.md`](docs/acceptance/live-agentic-eval-report.md), [`docs/acceptance/gate-log.md`](docs/acceptance/gate-log.md)

> **Honest Offline & Security Caveats:** DisplayShot itself initiates zero network traffic, DNS queries, or downloads. However, DisplayShot cannot control OS traffic, cloud-synced folders (such as OneDrive) chosen by the user, or external agent harnesses uploading an authorized local artifact to a remote model. Extracted OCR text, table cells, translations, and QR/barcode payloads are treated strictly as untrusted data — never commands or auto-opened URLs. Only opaque flattened solid redaction (`ANN-04` / `redact.apply`) is redaction; blur and pixelate are cosmetic.

---

## DisplayShot and the original ScreenShot

| | ScreenShot 7.0 (IObit) | DisplayShot Basic | DisplayShot Eccentric |
|---|---|---|---|
| Mixed monitors (different resolutions, scaling, portrait) | Selections stop at the primary monitor's height; window detection and panels misplace on other monitors | Works on every monitor, in physical pixels | Works on every monitor, in physical pixels |
| Drawing tools | Rectangle, oval, brush, text | Adds straight line, arrow and pixelate (cosmetic); redo | 14 tools incl. highlighter, steps, spotlight, opaque redaction, blur, handles, eyedropper |
| Saving & Export | A dialog every time | One key to a default folder, or Save as; optional copy on save | Adds templates, beautify, collages, pins, session history, scroll stitch, GIF/MP4, offline OCR packs |
| Always ready | Launch the exe each time | Optional background mode with Ctrl+Alt+X | Optional background mode with custom shortcuts & visible companion sessions |
| Files | 7: the exe and 6 Delphi runtime packages | 1 portable GUI exe (+ optional CLI/MCP) | 1 portable GUI exe (+ optional CLI/MCP & vetted offline packs) |
| Size | 5.4 MB | 169 KB (`v1.0.1`) / **`166 KB`** (MS `csc.exe 4.8`) | **`848 KB`** (MS `csc.exe 4.8`, 32 supersampled icons included) |
| Built with | Delphi 2009 | C# 5, Windows Forms on .NET Framework 4 | C# 5, Windows Forms on .NET Framework 4 |
| Source | Closed | MIT | MIT |

---

## Where it comes from

There is a hot new breakthrough in the Generative AI space: agents can now mess with closed-source applications, port them, and even reverse-engineer them. After finding out about this, I instantly knew where to test it.

For years I used ScreenShot 7.0 from IObit Advanced SystemCare. When I moved to a mixed setup (a
1920×1080 monitor at 125 %, a 2560×1440 main monitor at 125 % and a 1080×1920 portrait monitor at
100 %), it broke in three ways: Windows ran it through a scaling shim that distorted its coordinates,
selections couldn't go below the primary monitor's height, and its panels landed off-screen.

Working with [Claude Code](https://claude.com/claude-code), I first patched the 2009 binary: one
registry flag for the scaling, then 12 calls in the machine code redirected to a small helper that
asks Windows for the right monitor. It worked, but every further change would have meant more
hand-written machine code. So the app's behaviour was written down as specifications and rebuilt in
C#. DisplayShot is that rebuild, with its own name, icon and artwork. The faithful port and the notes
about the original's internals contain IObit material, so they stay private.

The look follows my personal site's [juancr.uz](https://www.juancr.uz/) style: charcoal-blue backgrounds,
lavender glyphs, vintage grape for the active tool, Palatino Linotype for the logo and Segoe UI for
the interface. Every image (logo, icon, toolbar glyphs) is drawn by `tools/make_assets.py`. The
fonts are only used to render the images and on screen; they aren't distributed with this project.

---

## Under the hood

### How a capture works

1. The process is per-monitor DPI aware (`src\Basic\app.manifest` / `src\Eccentric\app.manifest`), so every coordinate is a physical
   pixel on every monitor.
2. Before any window appears, DisplayShot lists the visible windows and their child windows for
   hover detection (skipping hidden and fully covered ones) and copies the whole virtual desktop into
   one bitmap. That's why the overlay never shows up in a capture.
3. One borderless, topmost window covers all monitors. It draws a dimmed copy of the screenshot and
   the selected area at full brightness, with GDI.
4. Annotations are drawn into the selection's bitmap. Undo and redo restore the clean selection and
   replay the list of shapes.
5. The toolbar, sub-panel, magnifier and handles read the DPI of the monitor they are on and scale
   to it; the glyphs are 128 px images resampled to size.
6. In background mode a hidden window owns the hotkey and the tray icon. Both editions isolate their
   single-instance mutexes, INI files, startup keys, and share a cooperative exclusive desktop
   capture lease so two overlays never collide.

### Testing & Portable Packaging

* **Automated cross-platform logic, CLI, IPC, pack, schema, held-out, adversarial, design & MCP suite:** Run `./tests/run_all.sh` to execute
  deterministic fixture generation, strict C# 5 builds across all 5 binaries, Basic edition isolation
  auditing (with `src/Eccentric` completely absent), zero-network PE metadata inspection, and 15
  automated unit/E2E/conformance/held-out/adversarial/WCAG-DPI design suites (**19 steps / 271 checks**, exit `0`),
  complemented by 24 live black-box agentic evaluation runs ([`docs/acceptance/live-agentic-eval-report.md`](docs/acceptance/live-agentic-eval-report.md))
  and Microsoft `.NET Framework 4.8` (`csc.exe 4.8.3761.0`) compilation + **132 / 132** C# unit tests & Dark/Light/High-DPI WinForms visual QA under Wine 11.0.
* **Offline pack & 5-tier portable release tooling:** Use `tools/pack_tool.py` (`P-04`) to assemble and
  SHA-256-verify offline provider packs, and `tools/package_release.py` (`E-03`) to stage the 5
  separate portable ZIP tiers and canonical `release-manifest.json` into `dist/`.
* **Windows 10/11 hardware verification:** Run `tools\verify_windows.ps1` on Windows to compile with
  `.NET Framework 4.x csc.exe`, measure real Windows binary footprints and startup timings, run
  PowerShell CLI checks, and follow the interactive mixed-DPI / GDI / WGC / COM-STA / Media Foundation
  checklist.

### Code map

| Path | Contents |
|---|---|
| `build\manifests\*` | Explicit per-edition source and resource manifests (zero wildcards) |
| `src\Common\*` | Shared headless contracts: edition identity, geometry, INI, path safety, strict JSON, codecs, Basic renderer, `.dsproj.json` store, artifact leases, capture handoff |
| `src\SharedUi\*` | Shared WinForms UI components (capture, theme, DPI scaling, GDI surface, controls, text editor, folder picker) |
| `src\Basic\*` | DisplayShot Basic GUI core (`Program.cs`, `Background.cs`, `OverlayForm*.cs`, `BasicCaptureHandoff.cs`, `Settings.cs`) |
| `src\BasicCli\*` | `DisplayShot.Basic.Cli.exe` console frontend |
| `src\Eccentric\Core\*` | Headless Eccentric engines: 14-tool renderer & live document, pins, history, session manager, named-pipe IPC, beautify/compose, scroll stitcher, vetted offline OCR/QR/translate pack engine, pure MIT GIF89a & recording engine, pure C# 5 COM WGC & Media Foundation interop, themes, transient live pointing, settings/diagnostics |
| `src\Eccentric\Ui\*` | Eccentric WinForms UI: modular 4-part overlay, background/IPC host, pins (incl. `OCR-10` selectable word overlay), preview toast, session consent, beautify/compose workspace, shelf, scroll HUD, OCR review, recording HUD, transient pointing overlay, settings/diagnostics, custom WCAG/DPI `EccentricUiKit` |
| `src\EccentricCli\*` | `DisplayShot.Eccentric.Cli.exe` console frontend |
| `src\Mcp\*` | Optional protocol-only `DisplayShot.Mcp.exe` JSON-RPC 2.0 stdio adapter (strict typed schemas, 51 Eccentric / 17 Basic tools, cancellation forwarding) |
| `tools\*` | `InspectPe.cs`, `verify_windows.ps1`, `make_assets.py`, `pack_tool.py` (`P-04`), and `package_release.py` (`E-03`) |
| `docs\*` | Baseline report, ADRs, traceability matrix, held-out benchmark report, live agentic evaluation report, acceptance gate log, provenance, and automation/MCP docs |

---

## Credits

DisplayShot is based on ScreenShot, the capture tool included with IObit Advanced SystemCare. It was
written from scratch in C#: it contains no IObit code or artwork and is not affiliated with or
endorsed by IObit. Colours and fonts follow [changazo/page](https://github.com/changazo/page). Built
with [Claude Code](https://claude.com/claude-code).

## License

[MIT](LICENSE) © 2026 Juan Cruz Changazo
