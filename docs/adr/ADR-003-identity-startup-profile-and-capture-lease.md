# ADR-003: Edition Identity, Startup, Profiles, and Cooperative Capture Lease

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §2.4, §5.3, CAP-04–05, CFG-01, R-04–R-07
- **Verification Gates:** G1, G3, G5, G6

## Context

In `v1.0.1`, identity and single-instance coordination rely on unprefixed global names in [Program.cs](file:///home/antigravity/changazo/DisplayShot/src/Program.cs), [Background.cs](file:///home/antigravity/changazo/DisplayShot/src/Background.cs), and [Settings.cs](file:///home/antigravity/changazo/DisplayShot/src/Settings.cs):
- Overlay window title: `"DisplayShot.Overlay"`
- Resident message window title: `"DisplayShot.Background"`
- Mutexes: `"DisplayShot.SingleInstance"` and `"DisplayShot.Background"`
- Legacy messages: `WM_CAPTURE = 0x8001`, `WM_QUIT_BACKGROUND = 0x8002`
- INI file: `DisplayShot.ini` beside the executable
- Registry Run value: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` -> `"DisplayShot"`
- Hotkey: `Ctrl+Alt+X`

If maintained Basic and Eccentric share any of these identifiers, running both simultaneously will collide on mutexes, route `FindWindow` / `WM_CAPTURE` to the wrong edition, overwrite each other's INI or startup registration, steal `Ctrl+Alt+X`, or allow two overlays to capture each other's chrome.

## Decision

### 1. Strict Per-Edition Identity Isolation

All identifiers are separated by edition and scoped to the interactive Windows user session (`Local\...` kernel namespace plus session-scoped IPC endpoints):

| Surface | Maintained Basic (`DisplayShot.exe`) | DisplayShot Eccentric (`DisplayShot.Eccentric.exe`) |
|---|---|---|
| Assembly / Product | `DisplayShot` | `DisplayShot Eccentric` |
| Resident Mutex | `Local\DisplayShot.Basic.Background` (plus legacy compat check; see §2) | `Local\DisplayShot.Eccentric.Background` |
| One-shot Mutex | `Local\DisplayShot.Basic.SingleInstance` | `Local\DisplayShot.Eccentric.SingleInstance` |
| Resident Message Window | `"DisplayShot.Background"` (legacy Basic UX preserved) | `"DisplayShot.Eccentric.Background"` |
| Overlay Window Caption | `"DisplayShot.Overlay"` | `"DisplayShot.Eccentric.Overlay"` |
| Tray Tooltip | `"DisplayShot (Ctrl+Alt+X)"` | `"DisplayShot Eccentric"` (plus configured shortcut if enabled) |
| Primary Settings INI | `<exe_dir>\DisplayShot.ini` | `<exe_dir>\DisplayShot.Eccentric.ini` |
| Writable Data Root | `<exe_dir>` (INI only; temp cache explicit/approved) | `<exe_dir>` or user-approved local data root |
| `HKCU\...\Run` Value | `"DisplayShot"` (`"<exe>" --background`) | `"DisplayShot.Eccentric"` (`"<exe>" --background`) |
| Default Global Hotkey | `Ctrl+Alt+X` (always preserved) | **Disabled by default** (user-configurable; never claims `Ctrl+Alt+X` silently) |

### 2. One Resident Instance Per Edition Per Session & `INSTANCE_CONFLICT`

- Each interactive Windows logon session allows at most **one resident instance of Basic** and **one resident instance of Eccentric** simultaneously.
- When a resident instance starts, it publishes an instance identity record (executable canonical path, profile/data root, PID, edition, protocol version) in a session-local discovery file/pipe metadata.
- **Same-edition mismatch handling:** If a second launch or CLI invocation targets an executable path or `--profile` / `--data-root` that differs from the already-running resident of the **same edition** in that session:
  - Do **not** silently forward commands or share state across installations.
  - CLI/automation returns exit code `6` (`INSTANCE_CONFLICT`) identifying the mismatch (expected vs active executable/profile path) without leaking private session data.
  - Interactive user launch surfaces a clear prompt offering to switch/close the active instance or cancel.
- **Historical `v1.0.1` caveat:** `v1.0.1` uses unprefixed `"DisplayShot.Background"` and does not participate in the maintained capture lease or identity metadata. Running historical `v1.0.1` concurrently with maintained Basic is explicitly unsupported and documented as such.

### 3. Cooperative Exclusive Desktop Capture Lease

Maintained Basic and maintained Eccentric may both be resident in the tray simultaneously, but **only one foreground interactive capture, scroll selection, or region recording session may own the desktop capture UI at a time** (R-05, §2.4):

- **Mechanism:** A session-local named kernel mutex `Local\DisplayShot.DesktopCaptureLease` paired with a small atomic lease-owner metadata file (recording `edition`, `pid`, `mode`, `acquiredUtc`) in the session's local runtime directory (or held via a non-blocking `WaitOne(0)` mutex acquisition).
- **Acquire semantics:** Before entering countdown, screen freeze, scroll selection, or region recording, the edition attempts a non-blocking acquire (`WaitOne(0)`).
  - If acquired: the process holds the lease until the overlay/selection/recording closes (`finally` block releases and disposes).
  - If held by the other edition (or another active capture in the same edition): **do not** force-foreground, steal focus, terminate the other process, or silently queue behind it. Surface a non-intrusive user notification or return CLI exit code `6` (`BUSY`, subcode `CAPTURE_LEASE_HELD`).
- **Crash recovery:** Because the lease is backed by a OS kernel `Mutex`, if the owning process crashes or is terminated, Windows signals `AbandonedMutexException` on the next `WaitOne(0)`. The acquiring edition catches `AbandonedMutexException`, treats the lease as cleanly reclaimed, overwrites stale lease metadata, and proceeds normally.
- **Chrome isolation:** When an edition holds the capture lease for a user capture, it hides its own visible toasts/previews (and optionally user-configured pins per policy) and calls `DwmFlush()` before `VirtualDesktop` acquisition. It never forcibly hides or kills the other edition's windows.

### 4. Copy-Only Settings Migration & Hotkey/Startup Rules

- Eccentric never reads or writes `DisplayShot.ini` automatically and never imports Basic settings on first run.
- Explicit user-initiated migration ("Import from DisplayShot Basic") is **copy-only with preview and schema validation**:
  - Reads `DisplayShot.ini` read-only; never modifies the source file.
  - Copies safe compatible preferences (`SaveFolder`, `CopyOnSave`, compatible toolbar visibility IDs).
  - **Excludes** machine/edition-sensitive state: global hotkeys, `Start with Windows` registry state, history, provider paths, and automation grants/consents.
- Unknown INI keys are preserved/ignored safely; malformed entries fall back to defaults without wiping valid settings.
- Agent packs and CLI invocations **never** register global hotkeys or modify `HKCU\...\Run`. Only explicit user actions in GUI settings toggle startup or hotkeys. Hotkey registration failures report unavailability clearly without guessing which third-party process holds the shortcut (CAP-05).

## Alternatives Considered

- **Sharing `DisplayShot.ini` with edition-prefixed sections:** Rejected. Risks corrupting Basic settings on downgrade/uninstall and violates P-02 and R-06.
- **Cross-edition `WM_COPYDATA` / `FindWindow` takeover:** Rejected. Creates focus-stealing races and blurs trust boundaries (R-04).

## Consequences

- **Positive:** Basic and Eccentric run side-by-side cleanly in the same user session; zero risk of Basic hotkey/INI corruption; deterministic crash-safe capture arbitration.
- **Negative:** Users switching from Basic to Eccentric must explicitly opt into migration and configure an Eccentric hotkey if desired.
