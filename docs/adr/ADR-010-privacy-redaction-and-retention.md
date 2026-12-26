# ADR-010: Privacy, Irreversible Redaction, Retention Quotas, and Untrusted Input Handling

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §1, §3.2, §3.4–3.5, §5.6, §5.8, ANN-04–05, HIS-01–09, OCR-09, R-13, R-24, R-31, R-34
- **Verification Gates:** G2, G7, G8, G9

## Context

Screenshot tools routinely handle passwords, tokens, PII, and unpublished documents. DisplayShot faces four acute privacy risks if handled carelessly:
1. Holding or persisting the full virtual-desktop capture buffer beyond interactive overlay selection exposes unselected monitors/windows to automation or disk residue (R-24).
2. Treating cosmetic blur or pixelation ([OverlayForm.Tools.cs](file:///home/antigravity/changazo/DisplayShot/src/OverlayForm.Tools.cs#L412))—or unflattened vector masks—as redaction can leave recoverable pixels or hidden raw layers/thumbnails/EXIF metadata in exported files or history (R-31).
3. Unlimited or default-persistent screenshot history silently accumulates sensitive captures on disk.
4. Feeding OCR text, QR payloads, or window titles into logs, shells, or agent prompts without marking them untrusted data enables prompt injection or command/URI execution (R-34).

## Decision

### 1. Transient Full-Desktop Buffer Isolation

- Both Basic and Eccentric acquire the full virtual-desktop snapshot (`Capture.VirtualDesktop`) **only** during an active interactive overlay (`OverlayForm`).
- Immediately upon user crop confirmation (or cancellation), the full-desktop `Bitmap` and `GdiSurface` buffers (`pristine`, `dimmed`) are disposed and released; **only** the selected cropped rectangle enters the post-capture surface, handoff lease, or Eccentric document.
- Full-desktop snapshots are **never** written to disk, history, temp cache, or returned to any CLI/MCP caller.

### 2. Eccentric History Modes & Kept-Item Quota Behavior (HIS-01–09)

- **Basic:** Has **no** screenshot history store.
- **Eccentric History Modes:**
  1. `session-only` (**default**): Bounded in-memory/explicit-spool ring buffer scoped strictly to the running Eccentric instance; cleared on exit with best-effort cleanup of app-owned spool files.
  2. `off`: Zero history entries recorded.
  3. `durable` (**explicit opt-in only**): Stored in the user-approved Eccentric data root with explicit count, total byte, and max age quotas.
- **Quota & User-Kept Entries (`HIS-08`):**
  - User-marked "Keep" items reside in a distinct user-owned persistent store/flag and are **never auto-evicted** by ring rotation.
  - If user-kept items exhaust the configured quota, DisplayShot stops adding new kept/history items and prompts the user to free space or adjust retention rather than silently deleting kept items or expanding disk usage unboundedly.
- **No silent global agent disclosure:** Automation callers cannot list or dump global screenshot history (`history.*` requires explicit user selection/approval).

### 3. Irreversible Redaction Lifecycle & Derivative Separation (ANN-04, ANN-05, OCR-09)

- **Cosmetic vs. Secure Redaction:**
  - `pixelate` (Basic & Eccentric) and `gaussian_blur` (`ANN-05`, Eccentric) are explicitly labeled **cosmetic only** and never advertised as secure redaction.
  - **Irreversible Opaque Redaction (`ANN-04`):** Uses solid opaque vector masks flattened directly onto output derivative pixels.
- **Raw vs. Redacted Derivative Separation:**
  - In a redact-before-handoff workflow, the session raw source (`rawRef`) and the redacted derivative (`redactedRef`) maintain separate identities, revisions, and disclosure classes.
  - Automation handoff, normal Eccentric history (`HIS-01`), thumbnails (`HIS-02`), and post-capture preview (`HIS-04`) receive **only the flattened redacted derivative**; the raw source is quarantined from ordinary agent disclosure and purged on workflow completion/close.
  - Explicitly saved `.dsproj.json` projects that reference an unredacted raw source are explicitly flagged `sensitiveOriginal: true` and warn the user before export or sharing.
- **Post-Transform Pixel & Metadata Verification:**
  - During export/render ([ADR-004](ADR-004-coordinates-and-deterministic-rendering.md)), opaque redaction masks are enforced *after* cosmetic annotations and re-verified after any crop, scaling, rounded-corner, or alpha compositing step so anti-aliasing or clipping cannot bleed underlying pixels along mask edges.
  - Output encoders strip embedded thumbnails, camera/EXIF/XMP blocks, and raw source path metadata.
- **Candidate PII Detection (`OCR-09`):**
  - Local pattern/OCR detection returns **bounding boxes and category labels only** (e.g., `candidate_secret_box`), requiring human review before applying opaque redaction in a single undoable transaction.
  - Detected raw secret substrings must **never** be written to diagnostic logs, `doctor` reports, history indexes, or error messages.
  - UI clearly warns that automated detection has false negatives and misses non-text secrets.

### 4. Honest Non-Erasure & External Sync/Harness Caveats

DisplayShot commits strictly to honest privacy claims (§1.2, §1.7–1.8, P-07):
- **No forensic erasure claim:** Best-effort `File.Delete` of app-owned temp/spool files does not claim secure SSD/filesystem wiping, nor can DisplayShot retract previously written user exports, OS clipboard payloads copied by other apps, or screenshots already read by an external agent/model. If a user redacts an image whose unredacted original was already exported or copied, DisplayShot warns explicitly.
- **External sync & harness disclosure:** DisplayShot initiates zero network traffic itself, but if a user saves or sets their data root inside a cloud-synced folder (OneDrive, Dropbox, iCloud) or grants an external agent harness read access to an artifact, external software may sync or transmit those bytes outside DisplayShot's control. Default ephemeral temp caches avoid known synced folder defaults when detectable locally (without network probing).

### 5. Untrusted Input & Prompt-Injection Hygiene (§5.8, R-34)

- Text extracted via OCR, QR/barcode payloads (`OCR-12`), window titles, and `.dsproj.json` / `--plan` data are strictly **untrusted data**, never commands, shell arguments, URIs to auto-open, or authorization scopes.
- `ZXing.Net` / OCR UI displays decoded URLs/Wi-Fi strings as selectable plain text only—never auto-navigating, connecting, or executing.
- Clipboard writes (`CLP-01..06`) occur only on explicit user/approved request on an STA thread with contention checks and never silently read/exfiltrate unrelated prior clipboard contents.

## Alternatives Considered

- **Retaining reversible unflattened redaction layers inside exported PNG/project thumbnails:** Rejected. Leaks redacted pixels (R-31).
- **Persistent on-disk history enabled by default:** Rejected. Silently accumulates sensitive desktop data on portable drives.

## Consequences

- **Positive:** Eliminates accidental raw-desktop or pre-redaction pixel leaks; keeps disk footprint bounded and predictable; establishes honest security and privacy boundaries for users and agents.
- **Negative:** Requires maintaining dual raw/redacted derivative tracking in Eccentric's session/redaction pipeline and explicit post-transform mask validation tests in M3/M6.
