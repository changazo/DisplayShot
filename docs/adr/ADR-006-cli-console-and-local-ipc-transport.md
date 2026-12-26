# ADR-006: Console CLI Subsystems and Local Same-User Named-Pipe IPC

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §2.2, §2.4, §5.3–5.5, A-07–A-10, CLP-07, R-17, R-21
- **Verification Gates:** G4, G6

## Context

`DisplayShot.exe` is compiled with `-target:winexe` ([build.cmd](file:///home/antigravity/changazo/DisplayShot/build.cmd#L11)). On Windows, GUI-subsystem executables do not attach cleanly to parent console stdout/stderr streams for piped JSON, PowerShell `$()`, or exit-code waiting; relying on `AttachConsole(ATTACH_PARENT_PROCESS)` breaks redirected pipes (`> out.json`), fails in non-console spawners (MCP hosts, `CreateProcess` with `CREATE_NO_WINDOW`), and corrupts shell prompt synchronization.

Simultaneously, [Background.cs](file:///home/antigravity/changazo/DisplayShot/src/Background.cs) currently forwards a second launch using `FindWindow(null, "DisplayShot.Background")` + `PostMessage(w, WM_CAPTURE, ...)`, which provides no request payload, no result receipt, and no edition/profile validation.

## Decision

### 1. Preserved `/target:winexe` GUI Cores + Dedicated `/target:exe` Console Frontends

- **GUI cores stay `/target:winexe`:** `DisplayShot.exe` and `DisplayShot.Eccentric.exe` remain pure Windows GUI-subsystem binaries preserving zero-console-flash double-click and `--background` launch.
- **Edition-specific console frontends (`/target:exe`):**
  - `DisplayShot.Basic.Cli.exe`
  - `DisplayShot.Eccentric.Cli.exe`
  - No `DisplayShot.Cli.exe` alias in standard GUI bundles; if an alias is ever shipped, it must require explicit `--edition` when ambiguous rather than guessing.
- **Canonical CLI grammar & stdout contract:**
  - Both console binaries implement the same canonical verb/noun grammar (`capabilities`, `version`, `doctor`, `image inspect|render|export|compose`, `project ...`, `capture interactive|...`, `session request|status|end`, `document ...`, `pin ...`, `ocr ...`, `recording ...`, `job ...`) and accept `--request <file.json>` + `--json`.
  - When `--json` (machine mode) is active, **stdout emits exactly one UTF-8 JSON object followed by `\n`** and nothing else; diagnostic logs are forbidden on stdout (and disabled or routed strictly to sanitized stderr when explicitly requested).
  - Bounded JSON parser in `src/Common/`: max request size `1 MiB`, max nesting depth `32`, strict duplicate-key rejection, unknown-property rejection, explicit integer vs string type enforcement, finite numbers only, and zero shell interpolation.

### 2. Normative Exit Code Table

| Exit Code | Canonical Meaning / Codes |
|---|---|
| `0` | Success (`OK`), async job accepted (`accepted`), or successful `job.status` / `job.wait` query (even if the queried job's nested terminal state is failed/cancelled) |
| `2` | `INVALID_ARGUMENT`, schema error, duplicate JSON key, unknown command/property |
| `3` | `UNSUPPORTED_FEATURE` (`not_in_edition`, `unavailable_on_this_host`, `not_provisioned`, `blocked_unimplemented`) |
| `4` | `CANCELLED` (user or caller cancelled capture/approval/job) |
| `5` | `APPROVAL_REQUIRED` / `APPROVAL_DENIED` |
| `6` | `BUSY`, `REVISION_CONFLICT`, `INSTANCE_CONFLICT`, `CAPTURE_LEASE_HELD`, `CLIPBOARD_BUSY`, `SOURCE_CHANGED`, `TARGET_AMBIGUOUS` |
| `7` | `IO_ERROR`, `NEEDS_WRITABLE_ROOT`, `PATH_OUT_OF_SCOPE`, `DISK_FULL` |
| `8` | `LIMIT_EXCEEDED` (pixel/dimension/batch/quota/timeout budget exceeded) |
| `9` | `SESSION_EXPIRED`, `STALE_HANDLE`, `PIN_CLOSED`, `NOT_OWNER` |
| `10` | `INTERNAL_ERROR`, `OUTCOME_UNKNOWN`, `GUI_NOT_FOUND`, `PROTECTED_UNAVAILABLE` |
| `11` | `VERSION_MISMATCH`, `EDITION_MISMATCH` |

### 3. Transport Topology (File-Only, One-Shot Interactive, and Named-Pipe IPC)

1. **Pure file commands & discovery (`capabilities`, `version`, `doctor`, `image.*`, `project.*`):**
   - Execute synchronously inside the console binary with **zero GUI launch** and **zero IPC**.
2. **GUI discovery & strict binary matching:**
   - Console binaries locate the compatible GUI executable either adjacent to themselves (`Path.GetDirectoryName(exe)`) or via an explicit user-configured absolute `--app <path>` verified against compiled edition, signature/identity manifest, and protocol version.
   - **Never** search `PATH`, scan arbitrary folders, or fall back to the other edition.
3. **One-shot interactive capture handoff (Both Editions, especially Basic):**
   - When `DisplayShot.Basic.Cli.exe capture interactive` runs (with no active resident or routing via resident UI):
     - If Basic resident is active and matches installation/profile, request capture via private request/result handoff; otherwise spawn adjacent `DisplayShot.exe` in explicit one-shot automation mode (`--agent-request <request_file> --agent-result <result_file>`).
     - Request and result files reside in an owner-only temporary handoff directory with cryptographic/random correlation nonce, bounded deadline, and atomic result write (`tmp` -> `replace`).
     - No raw image paths or secrets are passed on the process command line; the user still selects and confirms the crop in the visible UI. Once published, the one-shot GUI exits while the committed output or leased artifact remains readable ([ADR-007](ADR-007-grants-ownership-jobs-and-artifact-leases.md)).
4. **Local Same-User Named-Pipe IPC (Eccentric Live Sessions & Resident Coordination):**
   - When `DisplayShot.Eccentric.exe` has an active user-enabled automation session (or resident listener for user-approved capture requests), it exposes a **local Windows Named Pipe** (`\\.\pipe\DisplayShot.Eccentric.<SessionId>.<InstanceHash>`):
     - **ACL:** `PipeSecurity` restricted exclusively to the current interactive user's SID (`WindowsIdentity.GetCurrent().User`) plus `SYSTEM` only if required by OS handle creation (no `Everyone`, no `Authenticated Users`, no network access). `PipeOptions` explicitly disables remote access (`FILE_FLAG_FIRST_PIPE_INSTANCE`, local-only).
     - **Zero TCP/HTTP/Loopback:** No sockets, no `http://127.0.0.1`, no `HttpListener`.
     - **Bounded framing:** Length-prefixed UTF-8 JSON frames capped at `1 MiB`, read/write deadlines, and protocol/edition handshake on connect.
     - **Not an authorization bypass:** Connecting to the named pipe proves only same-user local caller reachability; all privileged operations (capture, session creation, pin mutations, OCR/recording triggers) still require a valid app-owned user grant ([ADR-007](ADR-007-grants-ownership-jobs-and-artifact-leases.md)).
5. **Deprecation of legacy `WM_CAPTURE` as an automation path:**
   - `WM_CAPTURE` (`0x8001`) and `WM_QUIT_BACKGROUND` (`0x8002`) in [Background.cs](file:///home/antigravity/changazo/DisplayShot/src/Background.cs#L15) remain **exclusively** for Basic's legacy human double-click forwarding (`DisplayShot.exe` -> running `DisplayShot.exe --background`).
   - Window captions (`FindWindow`) and window messages are **never** used to authorize or transport automation commands, results, or parameters (A-08, R-04).
6. **Non-stealing UI behavior:**
   - Discovery, status, file transforms, background job completion, and `pin.update` never call `ForceForeground` ([Program.cs](file:///home/antigravity/changazo/DisplayShot/src/Program.cs#L68)) or steal focus from the user's reader/editor. Only explicit user-approved interactive capture/selection activates the overlay.

## Alternatives Considered

- **Making `DisplayShot.exe` a `/target:exe` hybrid or using `AttachConsole`:** Rejected. Launches a flashing console window on double-click or breaks redirected PowerShell/`cmd`/stdio pipes (R-17).
- **Localhost HTTP REST server (`127.0.0.1:<port>`):** Rejected. Violates §1.2 ("No HTTP/TCP listener (including loopback)") and opens port-conflict and cross-process local-loopback hazards.
- **Passing JSON payloads via `WM_COPYDATA` to `DisplayShot.Background`:** Rejected. Fails in UIPI/mixed-elevation scenarios, lacks bidirectional bounded framing, and couples automation to hidden Win32 window discovery.

## Consequences

- **Positive:** Reliable machine-readable CLI across `cmd`, PowerShell, and agent subprocesses; zero network ports; clean single-process file mode; safe named-pipe ACLs for Eccentric live sessions.
- **Negative:** Requires two small console executables alongside the GUI executables when the optional Agent Pack is deployed.
