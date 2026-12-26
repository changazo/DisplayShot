# ADR-005: Stateless File Transforms, Explicit `.dsproj.json` Projects, and Eccentric Live Sessions

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §5.1, §5.4–5.5, A-01, A-15–A-16, R-18, R-27
- **Verification Gates:** G4, G6, G8

## Context

In `v1.0.1`, closing `OverlayForm` exits a one-shot `DisplayShot.exe` process ([Program.cs](file:///home/antigravity/changazo/DisplayShot/src/Program.cs#L48-L51)). An agent CLI invocation also exits immediately after printing a result. Designing automation around an assumption that CLI-created in-memory `documentId` handles survive across separate CLI invocations would force DisplayShot Basic to run a hidden resident document daemon, violating §1.9 and A-01 ("design separate state models rather than pretending every CLI process lives forever").

## Decision

DisplayShot separates automation into **three distinct state models** matching edition capabilities:

### 1. Stateless File Transforms (Both Editions, No GUI/Broker)

- Commands `image.inspect`, `image.render`, and `image.export` (plus `image.compose` in Eccentric) execute completely inside the invoking console process (`DisplayShot.Basic.Cli.exe` or `DisplayShot.Eccentric.Cli.exe`).
- **Inputs/outputs:** Caller passes explicit `--workspace`, `--input`, declarative `--plan`, and `--output`.
- **Zero daemon/GUI:** Never launches `DisplayShot.exe`, never connects to a resident tray, never acquires a desktop capture lease, and leaves zero in-memory document state after exit.
- **Edition boundary:** `DisplayShot.Basic.Cli.exe` accepts only Basic's 7 mark kinds (`rectangle`, `oval`, `line`, `arrow`, `brush`, `text`, `pixelate`) and Basic-compatible export formats; incompatible Eccentric mark kinds or effects fail with exit code `3` (`UNSUPPORTED_FEATURE` / `not_in_edition`) rather than silently approximating.

### 2. Explicit User-Owned `.dsproj.json` Project Manifests (Both Editions, Multi-Step Persistence)

To enable multi-invocation iterative editing without a background daemon (especially for Basic MVP and portable shell pipelines):
- Commands `project.create`, `project.info`, `project.apply`, `project.undo`, `project.redo`, `project.render`, and `project.close` operate on an explicit user-chosen `.dsproj.json` file on disk.
- **Manifest contract:**
  - `schemaVersion`: `"1.0"`
  - `editionScope`: `"basic"` or `"eccentric"` (Eccentric can open Basic projects compatibly; Basic rejects projects containing Eccentric-only object kinds with `not_in_edition`)
  - `revision`: monotonic integer (`>= 1`); every committed `apply`, `undo`, and `redo` increments `revision` by 1 (`undo` creates a new higher revision, never reuses old revision numbers).
  - `sources[]`: relative (or workspace-contained) path(s) to immutable user-owned source image(s), `widthPx`, `heightPx`, and `sha256` fingerprint.
  - `objects[]`: ordered annotation records with stable `id`s (`ann_...`), geometry in `image-local-physical-pixels`, style, and bounded undo/redo history stacks.
  - `sensitiveOriginal`: boolean flag (true when referencing an unredacted raw source in a redaction workflow; see [ADR-010](ADR-010-privacy-redaction-and-retention.md)).
- **Concurrency and integrity invariants:**
  - **Fingerprint verification:** On every `project.*` command, the engine re-hashes/verifies the referenced source file(s). If the source file is missing, escaped scope, or its SHA-256/dimensions changed, fail closed with `SOURCE_CHANGED` (exit `6` or `7` per error table) instead of rendering marks onto altered pixels.
  - **Optimistic concurrency (`expectedRevision`):** All mutating commands (`apply`, `undo`, `redo`) require `expectedRevision`. Mismatches return exit code `6` (`REVISION_CONFLICT`) with zero partial mutation.
  - **Atomic commit:** Writes serialize to a temporary sibling file (`<name>.tmp.<pid>`) and commit via atomic replace (`File.Replace` / `MoveFileExW`), with no silent auto-rebase.
  - **Zero embedded secrets/grants:** `.dsproj.json` never stores session grants, HWNDs, credentials, or executable commands.

### 3. Visible App-Owned Live Working Sessions (Eccentric Full; Basic Capture-Job Only)

- **Eccentric (`DisplayShot.Eccentric.exe`):** Hosts an in-memory `DocumentManager` + `PinManager` tied strictly to a **visible, user-approved working session** (tray indicator / session HUD).
  - Commands `session.request`, `document.info/apply/undo/redo/render/close`, `pin.*`, `capture.*`, `recording.*` operate over local named-pipe IPC ([ADR-006](ADR-006-cli-console-and-local-ipc-transport.md)).
  - Live `documentId` handles (`doc_...`) exist **only** while that visible Eccentric session is active. App restart, user revocation, or session expiry invalidates all live `doc_*` IDs (`SESSION_EXPIRED` / `STALE_HANDLE`, exit `9`); explicitly exported files and saved `.dsproj.json` projects remain intact on disk.
  - Live documents also enforce `expectedRevision` and serialize agent mutations against concurrent human GUI edits (human edits win; stale agent transactions receive `REVISION_CONFLICT`).
- **Basic (`DisplayShot.exe`):** Has **no** `DocumentManager`, no `document.*` commands, and no resident document broker. `DisplayShot.Basic.Cli.exe` supports only stateless file transforms, `.dsproj.json` projects, and one-shot interactive `capture.interactive` / `session.request` (narrow capture-job grant only).

## Alternatives Considered

- **Hidden background document broker for Basic:** Rejected. Violates §1.9 ("No ... always-running agent broker"), increases Basic footprint, and leaves orphaned state when shells exit.
- **Embedding base64 raw images inside `.dsproj.json`:** Rejected. Bloats project manifests, creates hidden raw copies when redacting, and duplicates user files.

## Consequences

- **Positive:** File-mode pipelines and multi-step Basic edits work across arbitrary shell invocations with zero background processes; Eccentric live co-reading sessions get fast low-latency `document.*` and `pin.*` mutations without polluting Basic.
- **Negative:** Callers must understand the distinction between durable `.dsproj.json` files and ephemeral live `documentId` handles.
