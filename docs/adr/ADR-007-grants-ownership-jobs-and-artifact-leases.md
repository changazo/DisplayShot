# ADR-007: Practical Trust Boundaries, Grants, Ownership, Jobs, and Artifact Leases

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §5.2, §5.5–5.6, A-02–A-06, A-12–A-23, PIN-01–11, R-19–R-30
- **Verification Gates:** G5, G6, G7, G8

## Context

DisplayShot runs in the same interactive Windows user account as the calling agent harness (Codex, Claude Code, Antigravity). It is **not** an OS security sandbox against arbitrary same-user code. However, without explicit app-enforced consent, scope limits, revision/ownership checks, and artifact leases, routine automation fails in critical ways:
- An agent could capture unselected desktop content, steal focus, overwrite user files, or hijack human-created pins.
- A one-shot interactive `DisplayShot.exe` capture exits when the user clicks Confirm, which would destroy any temporary output file before the caller reads it (R-19).
- Client timeouts or crashes during `document.apply` or `image.export` could cause blind retries that duplicate output or corrupt clipboard state (R-28).

## Decision

### 1. Three Practical Authorization Boundaries (A-02–A-06)

1. **File-Only CLI Boundary:** Caller provides explicit `--workspace` and explicit `--input` / `--plan` / `--output` paths. Authorization is established by the user/harness invoking the CLI on those paths. DisplayShot validates path containment and rejects scope escapes, never pops up modal prompts on file transforms, and never enumerates arbitrary directories.
2. **One-Shot Interactive Desktop Capture Boundary:** Caller cannot self-certify screen capture via CLI flags (`--auto-approve` is invalid). DisplayShot displays a visible selection/confirmation UI; the user chooses the region/window, optionally redacts before handoff, and confirms destination/lease. Only the selected crop is returned; full-desktop snapshots are discarded immediately.
3. **Stateful Eccentric Companion Session Boundary:** Caller requests a visible session (`session.request`) with untrusted descriptive label, workspace, and requested scope. User approves **once** in a visible Eccentric consent card showing:
   - Source scope (selected image/project, region, or explicitly shared window)
   - Approved writable root
   - Allowed operations (default: edits/render/session-owned pins/workspace export; optional scoped refresh or recording must be explicitly enabled)
   - Finite TTL and quotas (provisional M0 defaults: consent prompt timeout `60 s`, session TTL `15 min`, max `12` explicit refreshes, max `8` agent-owned pins, `1` active desktop lease, max `1` pending prompt per session).
   - **Invariant:** Grants are verified **both on command invocation and before commit/disclosure**. Polling `status` never extends TTL. Session expiry, Windows session lock, or app restart invalidates all grants (`SESSION_EXPIRED`, exit `9`).

### 2. Scoped Refresh Rules

- Scoped refresh (`capture.repeat` / session refresh) is **explicitly caller-requested within an active grant**, never a background timer or ambient watcher.
- Displays persistent visible session indication and immediate Stop/Revoke control.
- Before acquiring a refreshed frame from a shared window/region, DisplayShot verifies monitor topology and window identity/geometry; if minimized, protected, occluded/ambiguous, or topology changed, it pauses and requires fresh user selection (`TOPOLOGY_CHANGED` / `TARGET_AMBIGUOUS` / `PROTECTED_UNAVAILABLE`).

### 3. Job Lifecycle, Cancellation, and Idempotency (A-12–A-18)

- **Job states:** `queued` (only if bounded slot available; desktop capture itself returns `BUSY` rather than queueing) -> `awaiting_user` -> `running` -> `finalizing` -> terminal (`completed`, `failed`, `cancelled`, `partial`).
  - Note: Stopping a manual scroll or recording is an intentional finish producing `completed` or reviewed `partial`, never treated as `cancelled`.
- **Cancellation:** Cancel before `finalizing` commit leaves zero published output files and zero document mutations. Cancel during/after `finalizing` reports the actual committed outcome rather than pretending rollback or deleting user exports.
- **CLI disconnect vs. MCP disconnect:** Short-lived CLI processes routinely exit after receiving `accepted` for an async job; DisplayShot keeps the job alive under the active session lease. If a long-lived MCP stdio adapter disconnects (EOF), DisplayShot cancels/revokes its outstanding ephemeral jobs and session access after a bounded grace period while preserving user-adopted pins and explicitly saved exports.
- **Bounded `requestId` idempotency & `OUTCOME_UNKNOWN`:**
  - Mutating requests require a caller-supplied `requestId`. Within an active session's bounded retry window, repeating the identical `requestId` + identical payload hash returns the original receipt; repeating a `requestId` with a different payload fails (`INVALID_ARGUMENT`).
  - If the producer crashes or IPC breaks without a final response envelope, the client receives/treats the state as `OUTCOME_UNKNOWN` (exit `10`) and must inspect `project.info` / `document.info` / target path hash rather than blindly retrying mutations.

### 4. Pin Ownership and Precedence (PIN-01–PIN-11)

- Every floating pin carries `pinId`, `owner` (`user` or `agent:<sessionId>`), `sourceDocumentId`, `documentRevision`, and `mode` (`static` default; `follow` only by explicit user toggle within the session).
- **User supremacy:** The user may close, move, zoom, or click **Adopt** on any agent-created pin at any time.
  - On user close: the pin is destroyed and subsequent agent commands targeting it return `PIN_CLOSED` (exit `9`); the agent must not silently recreate it.
  - On user adoption: ownership transfers to `user`, removing it from agent mutation/close scope (`NOT_OWNER`, exit `9`); adopted pins survive session end and MCP disconnect.
  - Agent `pin.close` (including close-all) affects only `agent:<sessionId>` pins and **never** closes human pins.
- **Click-through safety (PIN-06):** Click-through mode can only be enabled when an independent visible recovery route (tray menu action + registered unconflicted shortcut) is active, and automatically disables if the recovery shortcut fails or is lost.

### 5. Artifact Leases, Crash Cleanup, and Path Containment (A-19–A-23)

- **Handoff temp artifact lease:**
  - When interactive capture or preview/render produces a temporary handoff file (rather than an explicit user-chosen export path), it is written into an app-owned cache directory inside the approved writable local root, tracked in a cache lease manifest with `artifactId`, `sha256`, `dimensions`, `sourceRevision`, `createdUtc`, and `expiresAtUtc` (default `15–30 min` finite lease).
  - **Survives one-shot exit:** The file is **not** deleted when `DisplayShot.exe` or `DisplayShot.Basic.Cli.exe` exits, ensuring external harnesses can read it cleanly.
  - **Explicit `artifact.retain` / `artifact.release`:** Caller or user may copy/move to a stable user-owned path (`retain`, removing TTL) or release early.
  - **Best-effort crash & expiry cleanup (no Basic janitor):** No background daemon runs for Basic. On the next relevant DisplayShot invocation, DisplayShot consults **only** its own cache manifest/index and best-effort deletes expired or crashed-staging entries (`locked` files are skipped safely). It **never** deletes user exports, `.dsproj.json` files, or arbitrary directories outside its manifest.
- **Path containment & TOCTOU revalidation:**
  - All automation paths must be resolved canonical local paths within explicitly declared `--workspace` or approved writable root.
  - Reject UNC (`\\server\share`), device paths (`\\.\`, `\\?\` non-standard), mapped remote/WebDAV indicators (checked locally via `GetDriveType` / volume info without network probing), `..` traversal, and directory junctions/symlinks/reparse points that resolve outside the approved root.
  - Revalidate resolved path, attributes, and non-overwrite constraints immediately at open/commit time (atomic create `FileMode.CreateNew` unless explicit overwrite flag authorized).
  - **Explicit non-sandbox disclosure:** Path validation prevents automation bugs and accidental traversal; it is not an OS sandbox and cannot prevent a user-chosen synced folder (e.g., OneDrive/Dropbox) from syncing files once written.

## Alternatives Considered

- **Deleting temp artifacts on one-shot GUI exit:** Rejected. Causes race conditions where the agent receives a path that disappears milliseconds later (R-19).
- **Running a permanent Windows service/janitor to clean Basic temp files:** Rejected. Violates §1.9 and §5.6 ("No permanent janitor/daemon for Basic").

## Consequences

- **Positive:** Smooth multi-step agent collaboration with one visible consent; zero silent focus/pin hijacking; reliable temporary artifact handoffs that survive one-shot process exit without leaking disk indefinitely.
- **Negative:** Requires maintaining a small manifest-backed cache index in the approved local data root and explicit path-revalidation utilities in `src/Common/`.
