# ADR-008: Optional Local MCP Stdio Adapter and Rejection of ACP

- **Status:** Accepted
- **Date:** 2026-12-23
- **Spec References:** §1, §4, §5.7, A-24, R-37
- **Verification Gates:** G4, G6, G12

## Context

DisplayShot must interoperate cleanly with local AI harnesses (Codex, Claude Code, Antigravity) while adhering to §1 ("no app-initiated networking", "no bundled LLM/agent host", "single interactive EXE per edition"). Two integration protocols were evaluated in §4:
- **MCP (Model Context Protocol):** Tool/schema exposure over local stdio (`tools/list`, `tools/call`).
- **ACP (Agent Client Protocol):** Protocol connecting an editor/IDE host to an autonomous agent session (prompt turns, streaming agent updates, tool-call orchestration).

Implementing MCP as a standalone screenshot/annotation engine or adopting ACP would duplicate business logic, introduce network/runtime bloat, or invert DisplayShot's product role.

## Decision

### 1. CLI First and Normative

- The canonical automation surface is the edition-specific console CLI (`DisplayShot.Basic.Cli.exe` and `DisplayShot.Eccentric.Cli.exe`, [ADR-006](ADR-006-cli-console-and-local-ipc-transport.md)).
- All schemas, capability catalogs, error codes, and authorization rules are defined once for the CLI and frozen at v1 after M2 validation before broad MCP rollout.
- DisplayShot Basic and Eccentric must be 100% automatable without installing or running the MCP adapter.

### 2. Optional Minimal `DisplayShot.Mcp.exe` Stdio Adapter

- **Separate optional deliverable:** Compiled from `src/Mcp/` as a small portable executable (`DisplayShot.Mcp.exe`) launched only as a stdio child process by a user-configured MCP host (e.g., `--edition basic|eccentric`, optional explicit `--cli <path>`).
- **Zero second engine:** `DisplayShot.Mcp.exe` contains **no** screenshot capture, GDI/GDI+ renderer, OCR engine, or independent policy bypass. It translates JSON-RPC 2.0 MCP messages (`initialize`, `notifications/initialized`, `tools/list`, `tools/call`, `ping`, `notifications/cancelled`) directly into validated invocations of the selected edition's CLI (`DisplayShot.Basic.Cli.exe` or `DisplayShot.Eccentric.Cli.exe`) and maps the single-JSON-object CLI response back into MCP `CallToolResult`.
- **Zero network ports & zero auto-install:**
  - Uses standard input (`stdin`) and standard output (`stdout`) exclusively for newline-delimited JSON-RPC frames; sanitized diagnostic messages go strictly to `stderr`.
  - Never opens HTTP, SSE, Streamable HTTP, WebSocket, or TCP/loopback sockets.
  - Never edits user Codex/Claude Code/Antigravity config files automatically; manual setup examples are documented in `docs/automation/README.md` for tested client versions only.
- **Tool catalog & capability alignment:**
  - `tools/list` reflects the configured edition's capability registry (`displayshot_capabilities`, `displayshot_request_capture`, `displayshot_render_file`, `displayshot_project_apply`, `displayshot_export`, and Eccentric-only tools such as `displayshot_session_request`, `displayshot_session_status`, `displayshot_session_end`, `displayshot_document_apply`, `displayshot_document_render`, `displayshot_pin_create`, `displayshot_pin_update`, `displayshot_pin_close`, `displayshot_ocr_review`, `displayshot_job_status`, `displayshot_job_cancel`).
  - Does **not** expose an arbitrary MCP `resources/read` server over local directories or DisplayShot history.
  - Returns metadata and authorized local artifact paths by default; inline `image` / base64 payloads or OCR text in MCP results require explicit request parameter + app-side user consent.
  - Protocol errors (malformed JSON-RPC, unsupported MCP protocol version) are returned as JSON-RPC errors; command failures (`BUSY`, `REVISION_CONFLICT`, `CANCELLED`, `UNSUPPORTED_FEATURE`) are returned cleanly as structured tool error results (`isError: true`) preserving the canonical machine error code.
- **Lifecycle on EOF / disconnect:** If the parent MCP host closes `stdin` (EOF) or terminates, `DisplayShot.Mcp.exe` cancels any in-flight CLI child work and signals active Eccentric session cleanup within a bounded grace period while preserving user-adopted pins and explicitly exported user files.

### 3. Explicit Rejection of ACP (Agent Client Protocol)

ACP is **explicitly rejected** for DisplayShot v1+:
1. **Role inversion:** ACP connects a client/editor host to an interchangeable autonomous agent runtime (managing conversation turns, LLM prompts, and streaming tool calls). DisplayShot is a deterministic local screenshot/annotation **tool** invoked *by* an external agent, not an agent host or bundled LLM runtime (§0.1, §1).
2. **Disproportionate complexity:** Implementing ACP would force DisplayShot to own prompt loops, model routing, and agent session protocols unrelated to image capture or annotation.
3. **No conflation with Eccentric sessions:** Eccentric's visible co-reading working sessions (`session.request` -> `document.*` -> `pin.*` -> `session.end`) are scoped application-state leases for DisplayShot objects, not ACP agent conversations.
4. **Reconsideration trigger:** ACP would only be reconsidered if the owner explicitly reverses §0.1 and decides DisplayShot should host interchangeable AI agents natively inside the GUI.

## Alternatives Considered

- **MCP over local Streamable HTTP (`127.0.0.1`):** Rejected. Violates §1.2 (zero HTTP/TCP listeners, even loopback) and requires auth-token/CORS/port management.
- **Building a Node.js or Python MCP wrapper requiring external runtime install:** Rejected. Violates §1.3 / §5.7 portability rules; a C# 5 `.NET Framework 4.x` `DisplayShot.Mcp.exe` needs zero extra runtime on Windows 10/11.
- **Embedding MCP server directly inside `DisplayShot.Eccentric.exe`:** Rejected. Prevents clean Basic MCP support, breaks `/target:winexe` stdio reliability, and risks crashing or blocking the GUI event loop.

## Consequences

- **Positive:** One authoritative implementation behind CLI and MCP; zero network surface; zero Node/Python dependency; clean portable deployment; zero ACP bloat.
- **Negative:** Requires keeping `DisplayShot.Mcp.exe` tool schemas cross-tested against the CLI registry (G6, G12).
