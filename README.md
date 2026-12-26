<p align="center"><img src="docs/images/wordmark.png" alt="DisplayShot" width="480"></p>

<p align="center"><b>Region capture for Windows that works on any display setup.</b><br>
Three standalone portable products · <b>Classic <code>v1.0.1</code></b> (~134 KB) · <b>Basic <code>v0.1.0</code></b> (~166 KB) · <b>Eccentric <code>v0.1.0</code></b> (~848 KB) · 100% offline · MIT licensed</p>

DisplayShot is based on **ScreenShot**, the region-capture tool that shipped with IObit Advanced
SystemCare. It keeps that tool's fast workflow (the screen freezes, you pick a window or drag an area,
mark it up, copy or save) and rebuilds it from scratch so it works on every monitor, at every
resolution, scaling and orientation, always in real pixels.

<p align="center">
  <img src="docs/media/displayshot.gif" alt="DisplayShot in action: one selection fitting every screen, a capture marked up and saved, and a selection crossing three monitors" width="880"><br>
  <sub>The first 44 seconds of the film · <a href="docs/media/displayshot.mp4">full film with sound (1:29, MP4)</a></sub>
</p>

---

## Three Products — Which One Should I Choose?

This repository builds **three separate portable Windows products**. Each product is compiled from explicit source manifests into its own standalone executable so you only take what you need:

1. **DisplayShot Classic (`v1.0.1` · `DisplayShot.Classic.exe`) — The simplest standalone tool.**
   If you just want a tiny, instant screenshot-and-markup app with zero CLIs, zero project files, and zero automation plumbing, pick **Classic**. It is the original `v1.0.1` standalone desktop app (`133,632 B` / ~134 KB single EXE) — nothing more, nothing less.
2. **DisplayShot Basic (`v0.1.0` · `DisplayShot.exe` + `DisplayShot.Basic.Cli.exe`) — Simple capture + local automation.**
   Keeps the exact same minimal 7-tool desktop UI (`166,400 B` / ~166 KB single EXE, strictly isolated from Eccentric) while adding the new-generation local automation stack: stateless file-mode CLI, saved `.dsproj.json` projects, one-shot user-approved capture handoff, and optional `DisplayShot.Mcp.exe --edition basic` (**17** isolated tools).
3. **DisplayShot Eccentric (`v0.1.0` · `DisplayShot.Eccentric.exe` + `DisplayShot.Eccentric.Cli.exe`) — Full offline visual workstation.**
   Still a single sub-1 MB portable EXE (`848,384 B` / ~848 KB), built for power users and co-reading workflows: 14 annotation tools (including verified irreversible opaque redaction), always-on-top pins with selectable OCR, Beautify & Compose collages, sticky-band & bidirectional scroll stitching, pure-MIT GIF89a & MP4 recording, vetted offline OCR/table/formula/QR/translate packs, Dark/Light themes, live visible-consent companion sessions, and optional `DisplayShot.Mcp.exe --edition eccentric` (**51** strict-schema tools).

> **Why are there two version numbers (`v1.0.1` vs `v0.1.0`)?**
>
> * **DisplayShot Classic is `v1.0.1`** because the original single-purpose Windows capture app already shipped and stabilized at `v1.0.1` (git tag [`v1.0.1`](../../releases/tag/v1.0.1) remains immutable). Its standalone source tree lives in `src\Classic\` as a first-class build target (`DisplayShot.Classic.exe`) so anyone who prefers the simplest no-CLI tool always has it ready.
> * **DisplayShot Basic and DisplayShot Eccentric are `v0.1.0`** because they are the **new-generation** products introducing the shared modular engine (`src\Common\`, `src\SharedUi\`), local CLI/project Protocol `1.0`, Eccentric's power-user workstation features, and the optional MCP stdio adapter. Both start cleanly at `v0.1.0` and will advance toward `1.0.0` after bare-metal Windows 10/11 hardware verification completes.

### Product Comparison

| Capability | DisplayShot **Classic** (`v1.0.1`) | DisplayShot **Basic** (`v0.1.0`) | DisplayShot **Eccentric** (`v0.1.0`) |
|---|---|---|---|
| **Best for** | Users who want the smallest, simplest standalone GUI screenshot app | Users who want Basic's minimal GUI **plus** local CLI scripts, `.dsproj.json` projects, or agent capture | Power users, researchers, and agentic co-reading workflows needing a complete offline visual workstation |
| **GUI executable & size** *(MS `csc.exe 4.8` / Mono)* | `DisplayShot.Classic.exe`<br>**`133,632 B`** (~134 KB) / `135,168 B` | `DisplayShot.exe`<br>**`166,400 B`** (~166 KB) / `168,960 B` | `DisplayShot.Eccentric.exe`<br>**`848,384 B`** (~848 KB) / `874,496 B` |
| **CLI & optional MCP** | **None** (zero CLI, IPC, or agent code) | `DisplayShot.Basic.Cli.exe` (`180,736 B`) + optional `DisplayShot.Mcp.exe --edition basic` (**17** tools) | `DisplayShot.Eccentric.Cli.exe` (`525,824 B`) + optional `DisplayShot.Mcp.exe --edition eccentric` (**51** tools) |
| **Portable ZIP bundle(s)** | `DisplayShot-Classic.zip` | `DisplayShot-Basic-Core.zip`, `DisplayShot-Basic-Agent-Pack.zip` | `DisplayShot-Eccentric-Core.zip`, `DisplayShot-Eccentric-Agent-Pack.zip` (+ `DisplayShot-Optional-Mcp.zip`) |
| **Settings, mutex & Run key** | `DisplayShot.Classic.ini`, own mutex & Run key, `Ctrl+Alt+X` tray mode | `DisplayShot.ini`, own mutex & Run key, `Ctrl+Alt+X` tray mode, cooperative capture lease | `DisplayShot.Eccentric.ini`, live Dark/Light/System themes (`P3-04`), hotkey disabled by default, own mutex & Run key, cooperative capture lease (`BUSY`) |
| **Capture** | Frozen desktop, window hover, drag, mixed-DPI physical pixels | Same as Classic + one-shot visible `--capture-request` CLI handoff | Adds delay (`CAP-01`), repeat last region (`CAP-02`), current monitor (`CAP-03`), custom shortcuts (`CAP-04/05`), control hover (`CAP-06`), native COM/WinRT WGC isolated window (`CAP-07`), vertical/horizontal/bidirectional sticky-band scroll stitching & bounded auto-scroll (`CAP-08..10`, `P3-01`) |
| **Annotation** | 7 tools: rectangle, oval, line, arrow, brush, text, pixelate (cosmetic); undo/redo | Exact same 7 tools & pixel parity (`0.0` MAE) | 14 tools: adds highlighter, auto-numbered step markers, spotlight, **irreversible opaque solid redaction**, cosmetic Gaussian blur, eraser, selection/handles/nudge/duplicate, text capsule, continuous width/opacity, eyedropper HEX/RGB (`ANN-01..14`), and scoped transient live desktop pointing (`P3-06`) |
| **Pins, History & Shelf** | None | None (zero background history) | Always-on-top pins with zoom/opacity/click-through recovery & selectable OCR overlay (`PIN-01..11`, `OCR-10`), session-only default history + explicit Kept store (`HIS-01..09`), floating preview toast, Image Shelf |
| **Beautify & Compose** | Direct PNG / Save As | Direct PNG / Save As + headless Basic CLI render | Rounded corners, shadows, backgrounds (`displayshot_grape` etc.), watermarks, aspect ratios, side-by-side/vertical/grid collage, filename templates (`EXP-01..12`) |
| **Offline Recognition** | Not included | Not included | Optional SHA-256-verified local packs (`P-04`, `tools/pack_tool.py`, `DISPLAYSHOT_PACKS_DIR`): Tesseract OCR, PDF unwrap, Markdown + Safe/Raw TSV tables, box-only sensitive redaction proposals, bounded formula-to-LaTeX, QR/barcode decode (`OCR-01..12`), offline translation (`P3-05`) |
| **Motion Recording** | Not included | Not included | Built-in zero-dependency pure MIT GIF89a recorder (`REC-01`), native COM Media Foundation / vetted LGPL MP4 (`REC-02`), scoped click rings, persistent/fading live marks (`REC-04`, `P3-02`), trim, spatial crop (`P3-03`), MP4-to-GIF (`REC-03..06`, zero audio) |

> **Side-by-side coexistence:** All three EXEs can sit in the same folder without interfering with each other's settings (`DisplayShot.Classic.ini`, `DisplayShot.ini`, `DisplayShot.Eccentric.ini`), single-instance mutexes, or `Start with Windows` registry values. Because both **Classic** and **Basic** default to `Ctrl+Alt+X` in background mode, enable background mode in only one of them at a time if you keep both installed (Eccentric keeps its global hotkey disabled by default).

---

## Everyday Capture Workflow

Launch `DisplayShot.Classic.exe`, `DisplayShot.exe` (Basic), or `DisplayShot.Eccentric.exe`, or press **Ctrl+Alt+X** when Classic or Basic runs in the background. The screen freezes and dims:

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
Windows tool) or with a click on its tray icon. Launching the executable again while it runs also
hands the capture to it. **Start with Windows** (gear or tray menu) starts it at sign-in; untick it,
or choose **Exit** in the tray menu, to stop.

### Portable settings

Each product stores its settings in its own INI file next to its executable (`DisplayShot.Classic.ini`, `DisplayShot.ini`, or `DisplayShot.Eccentric.ini`). The only thing written elsewhere is **Start with Windows**: a per-product value (`DisplayShot.Classic`, `DisplayShot`, or `DisplayShot.Eccentric`) under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Nothing is installed; to remove any product, untick Start with Windows and delete its files.

---

## Local Automation, CLI & Optional MCP (`v0.1.0` Basic & Eccentric)

> **DisplayShot Classic (`v1.0.1`)** is intentionally standalone GUI-only and ships with zero CLI, IPC, or MCP code.

Both **`v0.1.0`** products provide deterministic, strictly typed local CLIs (`schemaVersion: "1.0"`, exit codes `0..11`, built-in per-command `--help`, zero sockets) plus an optional `98 KB` protocol-only MCP stdio adapter (`DisplayShot.Mcp.exe`) with strict typed JSON Schemas (`additionalProperties: false`) and `notifications/cancelled` forwarding that delegates 100% to the selected edition CLI. DisplayShot does **not** embed an LLM, open loopback HTTP ports, or implement ACP.

* Full CLI & manual MCP setup reference: [`docs/automation/README.md`](docs/automation/README.md)
* Harness-neutral agent guide (live-verified copy-paste recipes; never auto-installed): [`docs/automation/DISPLAYSHOT_AGENT_SKILL.md`](docs/automation/DISPLAYSHOT_AGENT_SKILL.md)
* Canonical JSON Schemas: [`docs/automation/schema/v1/`](docs/automation/schema/v1/)
* Versioning & build inventory: [`docs/provenance/version-compatibility.md`](docs/provenance/version-compatibility.md)
* Architecture Decision Records: [`docs/adr/`](docs/adr/README.md)
* Traceability, Benchmarks, Live Agentic Evaluation & Acceptance Gate Logs: [`docs/features/traceability.md`](docs/features/traceability.md), [`docs/acceptance/heldout-benchmark-report.md`](docs/acceptance/heldout-benchmark-report.md), [`docs/acceptance/live-agentic-eval-report.md`](docs/acceptance/live-agentic-eval-report.md), [`docs/acceptance/gate-log.md`](docs/acceptance/gate-log.md)

> **Honest Offline & Security Caveats:** All three DisplayShot products initiate zero network traffic, DNS queries, or downloads. However, DisplayShot cannot control OS traffic, cloud-synced folders (such as OneDrive) chosen by the user, or external agent harnesses uploading an authorized local artifact to a remote model. Extracted OCR text, table cells, translations, and QR/barcode payloads are treated strictly as untrusted data — never commands or auto-opened URLs. Only opaque flattened solid redaction (`ANN-04` / `redact.apply`) is redaction; blur and pixelate are cosmetic.

---

## Get It & Build

All three products target Windows 10 or 11 (`.NET Framework 4.x` ships with Windows — no SDK or Visual Studio needed) and compile with strict C# 5 (`-langversion:5 -warnaserror`) from explicit positive source/resource manifests under `build\manifests\`.

* **Build DisplayShot Classic (`v1.0.1`):** `build.cmd classic` -> `bin\DisplayShot.Classic.exe`
* **Build DisplayShot Basic (`v0.1.0`, default):** `build.cmd` (or `build.cmd basic`) -> `bin\DisplayShot.exe`
* **Build DisplayShot Eccentric (`v0.1.0`):** `build.cmd eccentric` -> `bin\DisplayShot.Eccentric.exe`
* **Build Local CLIs & Optional MCP Adapter (`v0.1.0`):** `build.cmd agent` -> `bin\DisplayShot.Basic.Cli.exe`, `bin\DisplayShot.Eccentric.Cli.exe`, `bin\DisplayShot.Mcp.exe`
* **Build all 6 binaries (all 3 products):** `build.cmd all`
* **Linux cross-compile & automated verification:** `./build.sh all`, `./build.sh audit-isolation`, or `./tests/run_all.sh` (requires Mono `mcs`/`mono`).
* **6-tier portable ZIP packaging:** `python3 tools/package_release.py --out dist` stages `DisplayShot-Classic.zip`, `DisplayShot-Basic-Core.zip`, `DisplayShot-Basic-Agent-Pack.zip`, `DisplayShot-Eccentric-Core.zip`, `DisplayShot-Eccentric-Agent-Pack.zip`, `DisplayShot-Optional-Mcp.zip`, and `release-manifest.json`.
* **Windows 10/11 hardware verification & benchmarks:** run `powershell -ExecutionPolicy Bypass -File tools\verify_windows.ps1` on a Windows 10/11 host to compile all 6 EXEs with `csc.exe`, audit PE versions/isolation, run PowerShell CLI checks, and collect hardware telemetry.

---

## DisplayShot and the original ScreenShot

| | ScreenShot 7.0 (IObit) | DisplayShot Classic (`v1.0.1`) | DisplayShot Basic (`v0.1.0`) | DisplayShot Eccentric (`v0.1.0`) |
|---|---|---|---|---|
| Mixed monitors (different resolutions, scaling, portrait) | Selections stop at the primary monitor's height; window detection and panels misplace on other monitors | Works on every monitor, in physical pixels | Works on every monitor, in physical pixels | Works on every monitor, in physical pixels |
| Drawing tools | Rectangle, oval, brush, text | Adds straight line, arrow and pixelate (cosmetic); redo | Exact same 7 tools + headless CLI render | 14 tools incl. highlighter, steps, spotlight, opaque redaction, blur, handles, eyedropper |
| Saving & Export | A dialog every time | One key to a default folder, or Save as; optional copy on save | Adds `.dsproj.json` projects & local CLI export | Adds templates, beautify, collages, pins, session history, scroll stitch, GIF/MP4, offline OCR packs |
| Always ready | Launch the exe each time | Optional background mode (`Ctrl+Alt+X`) | Optional background mode (`Ctrl+Alt+X`) + one-shot CLI handoff | Optional background mode with custom shortcuts & visible companion sessions |
| Files | 7: the exe and 6 Delphi runtime packages | **1** standalone portable EXE | 1 portable GUI exe (+ optional CLI/MCP) | 1 portable GUI exe (+ optional CLI/MCP & vetted offline packs) |
| Size *(MS `csc.exe 4.8`)* | 5.4 MB | **`134 KB`** (`133,632 B`, zero CLI) | **`166 KB`** (`166,400 B`) | **`848 KB`** (`848,384 B`, 32 icons included) |
| Built with | Delphi 2009 | C# 5, Windows Forms on .NET Framework 4 | C# 5, Windows Forms on .NET Framework 4 | C# 5, Windows Forms on .NET Framework 4 |
| Source | Closed | MIT | MIT | MIT |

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

1. Each GUI binary is per-monitor DPI aware (`src\Classic\app.manifest`, `src\Basic\app.manifest`, `src\Eccentric\app.manifest`), so every coordinate is a physical pixel on every monitor.
2. Before any window appears, DisplayShot lists the visible windows and their child windows for
   hover detection (skipping hidden and fully covered ones) and copies the whole virtual desktop into
   one bitmap. That's why the overlay never shows up in a capture.
3. One borderless, topmost window covers all monitors. It draws a dimmed copy of the screenshot and
   the selected area at full brightness, with GDI.
4. Annotations are drawn into the selection's bitmap. Undo and redo restore the clean selection and
   replay the list of shapes.
5. The toolbar, sub-panel, magnifier and handles read the DPI of the monitor they are on and scale
   to it; the glyphs are 128 px images resampled to size.
6. In background mode a hidden window owns the hotkey and the tray icon. All three products isolate
   their single-instance mutexes, INI files, and startup keys, while Basic and Eccentric also share a
   cooperative exclusive desktop capture lease so two overlays never collide.

### Testing & Portable Packaging

* **Automated cross-platform logic, CLI, IPC, pack, schema, held-out, adversarial, design & MCP suite:** Run `./tests/run_all.sh` to execute
  deterministic fixture generation, strict C# 5 builds across all **6 binaries** (`DisplayShot.Classic.exe` `v1.0.1` plus the five `v0.1.0` binaries), standalone Classic & Basic edition isolation
  audits, version-parity & zero-network PE metadata inspection, and 15
  automated unit/E2E/conformance/held-out/adversarial/WCAG-DPI design suites (**19 steps / 272 checks**, exit `0`),
  complemented by 24 live black-box agentic evaluation runs ([`docs/acceptance/live-agentic-eval-report.md`](docs/acceptance/live-agentic-eval-report.md))
  and Microsoft `.NET Framework 4.8` (`csc.exe 4.8.3761.0`) compilation + **132 / 132** C# unit tests & WinForms visual QA under Wine 11.0.
* **Offline pack & 6-tier portable release tooling:** Use `tools/pack_tool.py` (`P-04`) to assemble and
  SHA-256-verify offline provider packs, and `tools/package_release.py` (`E-03`) to stage all **6**
  separate portable ZIP bundles (`DisplayShot-Classic.zip` `v1.0.1` + 5 `v0.1.0` bundles) and canonical `release-manifest.json` into `dist/`.
* **Windows 10/11 hardware verification:** Run `tools\verify_windows.ps1` on Windows to compile with
  `.NET Framework 4.x csc.exe`, measure real Windows binary footprints and startup timings, run
  PowerShell CLI checks, and follow the interactive mixed-DPI / GDI / WGC / COM-STA / Media Foundation
  checklist.

### Code map

| Path | Contents |
|---|---|
| `build\manifests\*` | Explicit per-product source and resource manifests (`classic-gui.*`, `basic-gui.*`, `basic-cli.*`, `eccentric-gui.*`, `eccentric-cli.*`, `mcp.*`; zero wildcards) |
| `src\Classic\*` | **DisplayShot Classic (`v1.0.1`)** standalone Windows GUI (`DisplayShot.Classic.exe`, zero CLI/automation dependencies) |
| `src\Common\*` | Shared headless contracts for `v0.1.0`: edition identity, geometry, INI, path safety, strict JSON, codecs, Basic renderer, `.dsproj.json` store, artifact leases, capture handoff |
| `src\SharedUi\*` | Shared WinForms UI components for `v0.1.0` (capture, theme, DPI scaling, GDI surface, controls, text editor, folder picker) |
| `src\Basic\*` | **DisplayShot Basic (`v0.1.0`)** GUI core (`Program.cs`, `Background.cs`, `OverlayForm*.cs`, `BasicCaptureHandoff.cs`, `Settings.cs`) |
| `src\BasicCli\*` | `DisplayShot.Basic.Cli.exe` (`v0.1.0`) console frontend |
| `src\Eccentric\Core\*` | **DisplayShot Eccentric (`v0.1.0`)** headless engines: 14-tool renderer & live document, pins, history, session manager, named-pipe IPC, beautify/compose, scroll stitcher, vetted offline OCR/QR/translate pack engine, pure MIT GIF89a & recording engine, pure C# 5 COM WGC & Media Foundation interop, themes, transient live pointing, settings/diagnostics |
| `src\Eccentric\Ui\*` | **DisplayShot Eccentric (`v0.1.0`)** WinForms UI: modular 4-part overlay, background/IPC host, pins (incl. `OCR-10` selectable word overlay), preview toast, session consent, beautify/compose workspace, shelf, scroll HUD, OCR review, recording HUD, transient pointing overlay, settings/diagnostics, custom WCAG/DPI `EccentricUiKit` |
| `src\EccentricCli\*` | `DisplayShot.Eccentric.Cli.exe` (`v0.1.0`) console frontend |
| `src\Mcp\*` | Optional protocol-only `DisplayShot.Mcp.exe` (`v0.1.0`) JSON-RPC 2.0 stdio adapter (strict typed schemas, 51 Eccentric / 17 Basic tools, cancellation forwarding) |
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
