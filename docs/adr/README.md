# Architecture Decision Records (ADRs)

**Project:** DisplayShot (Basic & Eccentric)  
**Milestone:** M0 — Baseline, Feasibility, and Architectural Lock  
**Date:** 2026-12-23  
**Normative Specification:** `DisplayShot_Basic_and_Eccentric_Implementation_Specification.md` (Rev. 2)  
**Baseline Release:** `v1.0.1` (commit `8712afa36d951c40429177f2ce0bc0fbedfc372a`, `DisplayShot.exe`, `168,960` bytes, SHA-256 `e43f38b39eb6ca2542322febe8458c439e401f5a7f23810c79c999d8e2123669`)

These ADRs establish the binding architectural decisions required by Specification §8.2 before implementation milestones M1–M8 proceed.

## ADR Index

| ID | Title | Status | Spec Coverage | Gates |
|---|---|---|---|---|
| [ADR-001](ADR-001-compile-time-edition-split-and-anti-drift.md) | Compile-Time Edition Split and Anti-Drift Controls | Accepted | §0.1, §1, §2.1–2.2, E-01–E-06, R-01–R-03, R-08 | G0, G1, G3, G11 |
| [ADR-002](ADR-002-source-and-build-graph.md) | Source Directory Split and Build Graph | Accepted | §2.2–2.3, E-01–E-04, P-03, R-02, R-09 | G1, G2, G11 |
| [ADR-003](ADR-003-identity-startup-profile-and-capture-lease.md) | Edition Identity, Startup, Profiles, and Cooperative Capture Lease | Accepted | §2.4, §5.3, CAP-04–05, CFG-01, R-04–R-07 | G1, G3, G5, G6 |
| [ADR-004](ADR-004-coordinates-and-deterministic-rendering.md) | Coordinate Contract and Deterministic Rendering Pipeline | Accepted | §1.4, §2.5, §3.1–3.2, §3.7, §5.5, EXP-01–11, R-03, R-32 | G3, G4, G8, G9, G11 |
| [ADR-005](ADR-005-stateless-projects-vs-live-sessions.md) | Stateless File Transforms, Explicit `.dsproj.json` Projects, and Eccentric Live Sessions | Accepted | §5.1, §5.4–5.5, A-01, A-15–A-16, R-18, R-27 | G4, G6, G8 |
| [ADR-006](ADR-006-cli-console-and-local-ipc-transport.md) | Console CLI Subsystems and Local Same-User Named-Pipe IPC | Accepted | §2.2, §2.4, §5.3–5.5, A-07–A-10, CLP-07, R-17, R-21 | G4, G6 |
| [ADR-007](ADR-007-grants-ownership-jobs-and-artifact-leases.md) | Practical Trust Boundaries, Grants, Ownership, Jobs, and Artifact Leases | Accepted | §5.2, §5.5–5.6, A-02–A-06, A-12–A-23, PIN-01–11, R-19–R-30 | G5, G6, G7, G8 |
| [ADR-008](ADR-008-mcp-stdio-vs-acp-rejection.md) | Optional Local MCP Stdio Adapter and Rejection of ACP | Accepted | §1, §4, §5.7, A-24, R-37 | G4, G6, G12 |
| [ADR-009](ADR-009-offline-providers-capture-scroll-ocr-media.md) | Offline Providers, Capture Engines, Scroll Stitching, OCR, and Media Encoding | Accepted | §1, §2.3, §3.1, §3.5, §3.8, P-01, P-04–P-06, R-10–R-12, R-15, R-35–R-36 | G2, G9, G10, G12 |
| [ADR-010](ADR-010-privacy-redaction-and-retention.md) | Privacy, Irreversible Redaction, Retention Quotas, and Untrusted Input Handling | Accepted | §1, §3.2, §3.4–3.5, §5.6, §5.8, ANN-04–05, HIS-01–09, OCR-09, R-13, R-24, R-31, R-34 | G2, G7, G8, G9 |

## Cross-Cutting Architectural Invariants

1. **Historical baseline preservation:** `v1.0.1` (`8712afa`) remains untouched as the rollback artifact; maintained Basic (`DisplayShot.exe`) preserves legacy UX while adhering to a strict regression budget (`<= 1.25x` of `168,960` bytes and `<= 1.10x` cold/ordinary capture latency without owner exception).
2. **Offline guarantee:** Zero app-initiated network traffic (no sockets, DNS, HTTP/TCP loopback listeners, telemetry, or dynamic downloads) across GUI cores, CLI frontends, MCP adapter, and optional packs.
3. **Truthful capability reporting:** Every command and capability uses the canonical six-state taxonomy (`not_in_edition`, `unavailable_on_this_host`, `not_provisioned`, `available`, `temporarily_busy`, `blocked_unimplemented`) defined in [ADR-009](ADR-009-offline-providers-capture-scroll-ocr-media.md).
4. **No secret or raw-capture leakage:** Full virtual desktop bitmaps are transient overlay-only buffers; automation receives only explicitly approved cropped/rendered outputs or redacted derivatives.
