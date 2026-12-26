# DisplayShot Local Automation & MCP Guide (Protocol v1.0)

DisplayShot exposes a **CLI-first, offline, local** automation interface for its two **`v0.1.0`** products (**DisplayShot Basic** and **DisplayShot Eccentric**), plus an optional protocol-only **MCP stdio adapter** (`DisplayShot.Mcp.exe`). **DisplayShot Classic (`v1.0.1` · `DisplayShot.Classic.exe`)** is intentionally standalone GUI-only with zero CLI, IPC, or MCP code. DisplayShot is a local tool invoked by external agent harnesses (Codex, Claude Code, Antigravity, or shell scripts); it does **not** embed an LLM, run an agent runtime, open HTTP/TCP/loopback ports, or implement ACP (see [ADR-008](../adr/ADR-008-mcp-stdio-vs-acp-rejection.md)).

## 1. Deliverables and Product Separation

| Binary | Subsystem | Product & Version | Purpose |
|---|---|---|---|
| `DisplayShot.Classic.exe` | GUI (`/target:winexe`) | Classic `v1.0.1` | Simplest standalone screenshot app (`133,632` B MS `csc.exe 4.8` / `135,168` B Mono); zero CLI, IPC, or agent code by design. |
| `DisplayShot.exe` | GUI (`/target:winexe`) | Basic `v0.1.0` | Portable minimal screenshot app (`166,400` B MS `csc.exe 4.8` / `168,960` B Mono; gated `<= 1.25×` of `v1.0.1`), familiar 7-tool UX + optional one-shot `--capture-request` approval handoff. |
| `DisplayShot.Basic.Cli.exe` | Console (`/target:exe`) | Basic `v0.1.0` | Stateless file inspection/render/export (Basic 7 tools), `.dsproj.json` projects, leases, and Basic one-shot capture. Rejects Eccentric commands (`exit 3`, `not_in_edition`). |
| `DisplayShot.Eccentric.exe` | GUI (`/target:winexe`) | Eccentric `v0.1.0` | Full power-user visual workstation (`848,384` B MS `csc.exe 4.8`, < 1 MB single portable EXE) with 14 annotation tools, live Dark/Light/System themes, pins, history/shelf, beautify/compose, scroll capture, offline OCR/QR/translate/redaction review, GIF/MP4 recording, transient pointing, and same-user named-pipe session host. |
| `DisplayShot.Eccentric.Cli.exe` | Console (`/target:exe`) | Eccentric `v0.1.0` | Full canonical CLI covering stateless file ops, compose, projects, live named-pipe companion sessions, documents, pins, scroll stitching (incl. bidirectional), vetted offline OCR/table/formula/QR/translate packs, GIF/MP4 encoding/trim/crop/conversion, and appearance/pointing status. |
| `DisplayShot.Mcp.exe` | Console (`/target:exe`) | Basic & Eccentric `v0.1.0` (explicit `--edition`) | Optional protocol-only MCP stdio adapter (`98,304` B MS `csc.exe 4.8`) with strict typed JSON Schemas (`additionalProperties: false`), full **51-tool** Eccentric / **17-tool** Basic CLI parity, `notifications/cancelled` forwarding, and automatic live session revocation on EOF. Zero independent render engine, zero sockets. |

## 2. Canonical Machine Output & Exit Codes

Every CLI invocation emits **exactly one newline-terminated UTF-8 JSON object** on `stdout` (`schemaVersion: "1.0"`). Diagnostics/logs never pollute `stdout`. Use `--help` or `<group> <action> --help` (without `--json`) on either CLI for quick flags and copy-pasteable JSON snippets, or see [DISPLAYSHOT_AGENT_SKILL.md](DISPLAYSHOT_AGENT_SKILL.md) for minimal working recipes. Full Draft 2020-12 schemas live in [schema/v1/](schema/v1/) and are verified by [`tests/run_schema_conformance.py`](../../tests/run_schema_conformance.py).

| Exit Code | Machine Code | Meaning |
|---|---|---|
| `0` | `OK` / `ACCEPTED` / `PENDING` | Synchronous completion, accepted async job, or successful status query (`status` field distinguishes). |
| `2` | `INVALID_ARGUMENT` | Schema violation, duplicate JSON key, unknown property/command, out-of-bounds integer coords, invalid flags, corrupt/ambiguous input. |
| `3` | `UNSUPPORTED_FEATURE` | `NOT_IN_EDITION`, `NOT_PROVISIONED` (optional offline pack absent), or `UNAVAILABLE_ON_THIS_HOST`. |
| `4` | `CANCELLED` | User cancelled interactive capture, recording, or pending operation. |
| `5` | `APPROVAL_REQUIRED` / `APPROVAL_DENIED` | Interactive UI approval required or declined by the user. |
| `6` | `BUSY` / `REVISION_CONFLICT` / `INSTANCE_CONFLICT` | Cooperative capture lease busy, stale `expectedRevision`, or portable installation path mismatch. |
| `7` | `IO_ERROR` / `NEEDS_WRITABLE_ROOT` | Path out of workspace, symlink escape, overwrite refused without `--overwrite`, or read-only directory. |
| `8` | `LIMIT_EXCEEDED` | Request > 1 MiB, JSON depth > 32, > 500 batch ops, input > 64 MiB or > 64M decoded px (checked before decode), quota exceeded. |
| `9` | `SESSION_EXPIRED` / `STALE_HANDLE` | Session expired/revoked, expired artifact lease, or `PIN_CLOSED` / `NOT_OWNER`. |
| `10` | `INTERNAL_ERROR` / `OUTCOME_UNKNOWN` | Unexpected failure or IPC disconnect mid-commit (reconcile output/revision before retrying). |
| `11` | `VERSION_MISMATCH` / `EDITION_MISMATCH` | Protocol major mismatch or cross-edition binary/flag pairing. |

## 3. Canonical CLI Examples (Windows PowerShell)

```powershell
# 1. Built-in help & side-effect-free capability discovery (starts no GUI)
.\DisplayShot.Basic.Cli.exe --help
.\DisplayShot.Eccentric.Cli.exe image compose --help
.\DisplayShot.Basic.Cli.exe system capabilities --json
.\DisplayShot.Eccentric.Cli.exe system capabilities --json

# 2. Stateless Basic file-mode render (Basic 7 tools, zero daemon)
.\DisplayShot.Basic.Cli.exe image render `
  --workspace "C:\Research" `
  --input "C:\Research\figure.png" `
  --plan "C:\Research\marks.json" `
  --output "C:\Research\notes\figure_marked.png" --json

# 3. Persistent user-owned project across CLI calls (expectedRevision + SHA-256 check)
.\DisplayShot.Basic.Cli.exe project create --workspace "C:\Research" --project "C:\Research\notes.dsproj.json" --input "C:\Research\figure.png" --json
.\DisplayShot.Basic.Cli.exe project apply  --workspace "C:\Research" --project "C:\Research\notes.dsproj.json" --expected-revision 0 --ops "C:\Research\ops.json" --request-id "edit-01" --json
.\DisplayShot.Basic.Cli.exe project render --workspace "C:\Research" --project "C:\Research\notes.dsproj.json" --output "C:\Research\out.png" --json

# 4. One-shot visible user-approved capture (returns ONLY selected crop)
.\DisplayShot.Basic.Cli.exe capture interactive --workspace "C:\Research" --output "C:\Research\notes\capture.png" --json

# 5. Eccentric visible paper-reading companion session (1 visible grant -> many edits/pins)
.\DisplayShot.Eccentric.Cli.exe session request --workspace "C:\Research\notes" --label "Paper notes" --json
.\DisplayShot.Eccentric.Cli.exe document import --session SESSION_REF --workspace "C:\Research\notes" --input "C:\Research\notes\page1.png" --json
# --request accepts either standalone '--request <file>' or matching positional tokens ('document apply --request <file>')
.\DisplayShot.Eccentric.Cli.exe --request "C:\Research\notes\edit-request.json" --json
.\DisplayShot.Eccentric.Cli.exe pin create      --session SESSION_REF --document DOC_REF --revision 1 --json
.\DisplayShot.Eccentric.Cli.exe image export    --session SESSION_REF --document DOC_REF --revision 1 --output "C:\Research\notes\annotated.png" --json
.\DisplayShot.Eccentric.Cli.exe session end     --session SESSION_REF --json

# 6. Eccentric Beautify / Collage (EXP-01..12; --shadow and named presets work both directly and in --spec)
.\DisplayShot.Eccentric.Cli.exe image compose --workspace "C:\Research" --inputs "C:\Research\a.png,C:\Research\b.png" --layout grid --columns 2 --rounded 16 --padding 24 --background displayshot_grape --shadow --aspect 16:9 --output "C:\Research\collage.png" --json

# 7. Eccentric Offline OCR / Table / Sensitive Box Proposal / Translate (set DISPLAYSHOT_PACKS_DIR or pass --pack-dir)
.\DisplayShot.Eccentric.Cli.exe ocr extract    --workspace "C:\Research" --input "C:\Research\page.png" --pack-dir "C:\DisplayShot\packs\ocr-tesseract" --unwrap-pdf --json
.\DisplayShot.Eccentric.Cli.exe ocr table      --workspace "C:\Research" --input "C:\Research\table.png" --pack-dir "C:\DisplayShot\packs\ocr-tesseract" --json
.\DisplayShot.Eccentric.Cli.exe ocr translate  --text "Hello" --from en --to es --translate-pack-dir "C:\DisplayShot\packs\translate-local" --json
.\DisplayShot.Eccentric.Cli.exe redact propose --workspace "C:\Research" --input "C:\Research\form.png" --pack-dir "C:\DisplayShot\packs\ocr-tesseract" --json
.\DisplayShot.Eccentric.Cli.exe redact apply   --workspace "C:\Research" --input "C:\Research\form.png" --boxes "C:\Research\boxes.json" --output "C:\Research\redacted.png" --json

# 8. Build & verify a vetted offline provider pack (P-04) and stage 6-tier portable packages across all 3 products (E-03)
python tools/pack_tool.py build --pack-dir "C:\DisplayShot\packs\ocr-tesseract" --pack-id "tess-5-x64" --capability ocr_text --engine tesseract --version 5.3.4 --architecture x64 --license Apache-2.0 --executable bin/tesseract.exe --data-dir tessdata --hash-all-data --language eng
python tools/pack_tool.py verify --pack-dir "C:\DisplayShot\packs\ocr-tesseract" --expected-capability ocr_text --json
python tools/package_release.py --out dist
python tools/package_release.py --verify --out dist
```

## 4. Optional MCP Stdio Setup (Manual Only — No Auto-Install)

DisplayShot never edits your harness config files automatically. Configure one entry per edition if you use both.

- **Tool parity & strict schemas:** `--edition basic` exposes **17** typed Basic-only tools (zero Eccentric parameter/instruction leakage); `--edition eccentric` exposes **51** typed tools covering stateless file ops, compose, projects, live named-pipe sessions, documents, pins, scroll stitching, offline OCR/table/formula/translate, redact, barcode, recording (`request`/`status`/`trim`/`crop`/`convert`), appearance/diagnostics, pointing status (`pointing.start` stays intentionally UI-only), and job cancellation. Every tool enforces `additionalProperties: false` and explicit typed/enum schemas.
- **Cancellation & EOF revocation:** `notifications/cancelled` forwards cleanly to `job.cancel`, and closing MCP `stdin` (EOF) automatically revokes active live Eccentric sessions while preserving user exports.
- **Verified transport:** JSON-RPC 2.0 over stdio (`protocolVersion` `2025-11-25`, `2025-03-26`, `2024-11-05`) verified end-to-end via [`tests/run_m8_mcp_e2e.py`](../../tests/run_m8_mcp_e2e.py) and live named-pipe EOF revocation via [`tests/run_adversarial_suite.py`](../../tests/run_adversarial_suite.py). Live GUI client smoke tests in Codex Desktop, Claude Code, and Antigravity on Windows remain **pending Windows hardware execution** (labeled honestly per §5.7).

### Codex (`~/.codex/config.toml` — example, untested on Windows desktop)
```toml
[mcp_servers.displayshot_eccentric]
command = "C:\\Tools\\DisplayShot\\DisplayShot.Mcp.exe"
args = ["--edition", "eccentric"]

[mcp_servers.displayshot_basic]
command = "C:\\Tools\\DisplayShot\\DisplayShot.Mcp.exe"
args = ["--edition", "basic"]
```

### Claude Code / Antigravity (`mcpServers` JSON — example, untested on Windows desktop)
```json
{
  "mcpServers": {
    "displayshot-eccentric": {
      "command": "C:\\Tools\\DisplayShot\\DisplayShot.Mcp.exe",
      "args": ["--edition", "eccentric"]
    }
  }
}
```

## 5. Security, Offline, and External-Client Caveats

1. **Offline scope:** DisplayShot, its CLIs, `DisplayShot.Mcp.exe`, and vetted local packs initiate **zero** network connections, sockets, DNS queries, or downloads. However, DisplayShot cannot control OS background traffic, cloud-synced folders (OneDrive/Dropbox) if explicitly chosen by the user, or an external agent harness uploading an authorized local artifact to a remote model.
2. **Same-user trust boundary:** Path containment (`--workspace`) and opaque session/document IDs are defense-in-depth scope guards, **not** an OS security sandbox against arbitrary code already running as the same Windows user.
3. **Untrusted content:** Extracted OCR text, table cells, formulas, translations, QR/barcode payloads, and untrusted caller labels are strictly **data**, never commands or scope grants.
4. **Redaction:** Only opaque solid redaction (`redact.apply` / `kind: "redact"`) flattened into a separate derivative with metadata stripped is valid redaction; blur and pixelation are cosmetic. Prior user exports, clipboard copies, or external disclosures cannot be retroactively erased.
5. **WSL / Containers / Remote VMs:** DisplayShot requires direct local Windows path visibility and an interactive Windows desktop session for capture/pins. Remote capture bridging is intentionally unsupported.
