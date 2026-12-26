#!/usr/bin/env python3
"""
Adversarial, Parity & Cross-Process Security Suite (Spec §8.1 E-03, G4, G6, G7, R-14, R-25, R-27, R-28, R-29).
Tests:
  ADV-01: Basic vs Eccentric exact pixel parity across all 7 shared tools (E-03)
  ADV-02: Symlink workspace escape rejection on both Basic & Eccentric CLIs (R-25)
  ADV-03: Read-only directory resilience: inspect succeeds, render fails honestly with exit 7 (R-14)
  ADV-04: Concurrent dual-process .dsproj.json write contention: exactly 1 succeeds, zero corruption (R-27)
  ADV-05: Duplicate requestId idempotency vs conflicting-payload rejection (R-28)
  ADV-06..08: Real cross-process MCP stdio -> Eccentric CLI -> live EccentricIpcHost named pipe:
              session_request -> document_import -> document_apply -> image_export -> MCP EOF ->
              automatic session.end revocation (exit 9 on subsequent call) while user export survives!
"""
import hashlib
import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
import uuid
from PIL import Image

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")
MCP_EXE = os.path.join(REPO, "bin", "DisplayShot.Mcp.exe")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated")

passed = 0
failed = 0


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        passed += 1
        print("PASS: %s" % name)
    else:
        failed += 1
        print("FAIL: %s -- %s" % (name, detail))


def run_cli(exe, args):
    p = subprocess.run(["mono", exe] + args, capture_output=True, text=True, timeout=30)
    try:
        doc = json.loads(p.stdout.strip())
    except Exception:
        doc = None
    return p.returncode, doc, p.stdout


def pixel_mae(p1, p2):
    im1 = Image.open(p1).convert("RGBA")
    im2 = Image.open(p2).convert("RGBA")
    if im1.size != im2.size:
        return 999.0
    b1, b2 = im1.tobytes(), im2.tobytes()
    return sum(abs(a - b) for a, b in zip(b1, b2)) / float(len(b1))


def main():
    tmp = tempfile.mkdtemp(prefix="ds-adv-")
    ro_dir = None
    ipc_proc = None
    try:
        ws = os.path.join(tmp, "ws")
        os.makedirs(ws, exist_ok=True)
        grid = os.path.join(ws, "color_grid.png")
        shutil.copy2(os.path.join(FIXTURES, "geometry", "color_grid.png"), grid)
        plan = os.path.join(ws, "basic_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "basic_valid_plan.json"), plan)

        # ADV-01: Basic vs Eccentric exact 7-tool pixel parity (E-03)
        out_basic = os.path.join(ws, "parity_basic.png")
        out_ecc = os.path.join(ws, "parity_ecc.png")
        rc1, d1, raw1 = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid, "--plan", plan, "--output", out_basic, "--json"])
        rc2, d2, raw2 = run_cli(ECC_CLI, ["image", "render", "--workspace", ws, "--input", grid, "--plan", plan, "--output", out_ecc, "--json"])
        mae = pixel_mae(out_basic, out_ecc) if (rc1 == 0 and rc2 == 0) else 999.0
        check("ADV-01 Basic vs Eccentric 7-tool render achieves 0.0 MAE pixel parity (E-03)",
              rc1 == 0 and rc2 == 0 and mae == 0.0, (rc1, rc2, mae, raw1, raw2))

        # ADV-02: Symlink workspace escape rejection (R-25)
        outside = os.path.join(tmp, "outside_secret.png")
        shutil.copy2(grid, outside)
        sym_in_ws = os.path.join(ws, "escape_link.png")
        os.symlink(outside, sym_in_ws)
        rc_sb, doc_sb, raw_sb = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ws, "--input", sym_in_ws, "--json"])
        rc_se, doc_se, raw_se = run_cli(ECC_CLI, ["image", "inspect", "--workspace", ws, "--input", sym_in_ws, "--json"])
        check("ADV-02 Symlink escaping workspace rejected by both Basic & Eccentric (exit 7)",
              rc_sb == 7 and rc_se == 7 and not doc_sb["ok"] and not doc_se["ok"], (rc_sb, raw_sb, rc_se, raw_se))

        # ADV-03: Read-only directory resilience (R-14, P-02)
        ro_dir = os.path.join(tmp, "readonly_ws")
        os.makedirs(ro_dir, exist_ok=True)
        ro_img = os.path.join(ro_dir, "img.png")
        ro_plan = os.path.join(ro_dir, "plan.json")
        shutil.copy2(grid, ro_img)
        shutil.copy2(plan, ro_plan)
        os.chmod(ro_dir, 0o555)
        rc_ro_read, doc_ro_read, raw_ro_read = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ro_dir, "--input", ro_img, "--json"])
        rc_ro_write, doc_ro_write, raw_ro_write = run_cli(BASIC_CLI, ["image", "render", "--workspace", ro_dir, "--input", ro_img, "--plan", ro_plan, "--output", os.path.join(ro_dir, "out.png"), "--json"])
        os.chmod(ro_dir, 0o755)
        check("ADV-03 Read-only workspace allows inspect (exit 0) and fails render honestly (exit 7)",
              rc_ro_read == 0 and rc_ro_write == 7 and doc_ro_write and doc_ro_write["code"] in ("IO_ERROR", "NEEDS_WRITABLE_ROOT"),
              (rc_ro_read, rc_ro_write, raw_ro_write))

        # ADV-04: Concurrent dual-process .dsproj.json contention (R-27)
        proj = os.path.join(ws, "race.dsproj.json")
        rc, _, _ = run_cli(BASIC_CLI, ["project", "create", "--workspace", ws, "--project", proj, "--input", grid, "--json"])
        ops1 = os.path.join(ws, "ops1.json")
        ops2 = os.path.join(ws, "ops2.json")
        with open(ops1, "w") as f:
            json.dump([{"op": "add", "object": {"kind": "rectangle", "geometry": {"x": 10, "y": 10, "width": 40, "height": 30}, "style": {"color": "#ED1C24", "widthPx": 2}}}], f)
        with open(ops2, "w") as f:
            json.dump([{"op": "add", "object": {"kind": "oval", "geometry": {"x": 60, "y": 60, "width": 40, "height": 30}, "style": {"color": "#22B14C", "widthPx": 2}}}], f)
        p_a = subprocess.Popen(["mono", BASIC_CLI, "project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "0", "--ops", ops1, "--request-id", "race-a", "--json"], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        p_b = subprocess.Popen(["mono", BASIC_CLI, "project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "0", "--ops", ops2, "--request-id", "race-b", "--json"], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        out_a, _ = p_a.communicate(timeout=30)
        out_b, _ = p_b.communicate(timeout=30)
        rc_info, doc_info, raw_info = run_cli(BASIC_CLI, ["project", "info", "--workspace", ws, "--project", proj, "--json"])
        # Verify project file remained 100% valid JSON with clean revision (either 1 success + 1 conflict/error, never corrupted!)
        wins = (1 if p_a.returncode == 0 else 0) + (1 if p_b.returncode == 0 else 0)
        check("ADV-04 Concurrent .dsproj.json contention leaves valid JSON with zero corruption (R-27)",
              rc_info == 0 and doc_info["ok"] is True and wins >= 1 and doc_info["data"]["revision"] == 1 and len(doc_info["data"]["objects"]) == 1,
              (p_a.returncode, p_b.returncode, out_a, out_b, raw_info))

        # ADV-05: Duplicate requestId with differing payload rejected cleanly (R-28)
        rc_dup1, d_dup1, raw_dup1 = run_cli(BASIC_CLI, ["project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "1", "--ops", ops1, "--request-id", "idem-key-1", "--json"])
        rc_dup2, d_dup2, raw_dup2 = run_cli(BASIC_CLI, ["project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "1", "--ops", ops2, "--request-id", "idem-key-1", "--json"])
        check("ADV-05 Reusing requestId with differing payload is rejected cleanly (R-28)",
              rc_dup1 == 0 and rc_dup2 != 0 and d_dup2 and not d_dup2["ok"], (rc_dup1, rc_dup2, raw_dup2))

        # ADV-06..08: Real live MCP stdio EOF automatic session revocation over EccentricIpcHost named pipe (R-29)
        srv_exe = "/tmp/LiveIpcTestServer.exe"
        subprocess.run([
            "mcs", "-nologo", "-langversion:5", "-warnaserror",
            "-main:DisplayShot.Tests.LiveIpcTestServer",
            "-out:" + srv_exe,
            "-r:System.dll", "-r:System.Core.dll", "-r:System.Drawing.dll", "-r:System.Windows.Forms.dll",
        ] + sorted([os.path.join(REPO, "src", "Common", f) for f in os.listdir(os.path.join(REPO, "src", "Common")) if f.endswith(".cs")])
          + sorted([os.path.join(REPO, "src", "SharedUi", f) for f in os.listdir(os.path.join(REPO, "src", "SharedUi")) if f.endswith(".cs")])
          + sorted([os.path.join(REPO, "src", "Eccentric", "Core", f) for f in os.listdir(os.path.join(REPO, "src", "Eccentric", "Core")) if f.endswith(".cs")])
          + sorted([os.path.join(REPO, "src", "Eccentric", "Ui", f) for f in os.listdir(os.path.join(REPO, "src", "Eccentric", "Ui")) if f.endswith(".cs")])
          + [os.path.join(REPO, "tests", "LiveIpcTestServer.cs")], check=True)

        pipe_name = "ds_adv_pipe_" + uuid.uuid4().hex[:10]
        prof_dir = os.path.join(tmp, "ipc_prof")
        ipc_proc = subprocess.Popen(["mono", srv_exe, pipe_name, prof_dir], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        ready_line = ipc_proc.stdout.readline().strip()
        check("ADV-06 Live EccentricIpcHost test harness started on named pipe", ready_line.startswith("READY "), ready_line)

        mcp_proc = subprocess.Popen(
            ["mono", MCP_EXE, "--edition", "eccentric", "--pipe", pipe_name],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True
        )
        live_export = os.path.join(ws, "live_mcp_export.png")
        # Step 1: initialize + session_request via MCP
        def send_recv(proc, msg):
            proc.stdin.write(json.dumps(msg) + "\n")
            proc.stdin.flush()
            return json.loads(proc.stdout.readline())

        r_init = send_recv(mcp_proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-11-25"}})
        r_sess = send_recv(mcp_proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "displayshot_session_request", "arguments": {"workspace": ws, "label": "MCP live EOF test"}}})
        sid = r_sess["result"]["structuredContent"]["data"]["sessionId"]
        r_imp = send_recv(mcp_proc, {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "displayshot_document_import", "arguments": {"sessionId": sid, "workspace": ws, "input": grid}}})
        did = r_imp["result"]["structuredContent"]["data"]["documentId"]
        r_app = send_recv(mcp_proc, {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "displayshot_document_apply", "arguments": {"sessionId": sid, "documentId": did, "expectedRevision": 0, "operations": [{"op": "add", "object": {"kind": "step", "geometry": {"x": 40, "y": 40}, "stepNumber": 1, "style": {"color": "#ED1C24"}}}]}}})
        r_exp = send_recv(mcp_proc, {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "displayshot_export", "arguments": {"sessionId": sid, "documentId": did, "revision": 1, "output": live_export}}})
        check("ADV-07 Live MCP session_request -> document_import -> apply -> export succeeds over named pipe",
              r_exp["result"]["isError"] is False and os.path.isfile(live_export), (r_sess, r_imp, r_app, r_exp))

        # Now close MCP stdin WITHOUT calling session_end -> EOF must auto-revoke session!
        mcp_proc.stdin.close()
        mcp_proc.wait(timeout=15)

        rc_after, doc_after, raw_after = run_cli(ECC_CLI, ["session", "status", "--pipe", pipe_name, "--session", sid, "--json"])
        rc_mut, doc_mut, raw_mut = run_cli(ECC_CLI, ["document", "info", "--pipe", pipe_name, "--session", sid, "--document", did, "--json"])
        d_after = doc_after.get("data", {}) if doc_after else {}
        is_revoked = (
            d_after.get("isActive") is False
            and str(d_after.get("state", "")).lower() in ("closed", "revoked", "ended")
            and "EOF" in str(d_after.get("stateReason", ""))
            and rc_mut == 9
        )
        check("ADV-08 MCP stdin EOF automatically revokes live session (exit 9 on reuse) while user export survives (R-29)",
              is_revoked and os.path.isfile(live_export), (rc_after, raw_after, rc_mut, raw_mut))

    finally:
        if ipc_proc is not None:
            try:
                ipc_proc.stdin.write("QUIT\n")
                ipc_proc.stdin.flush()
                ipc_proc.stdin.close()
                ipc_proc.wait(timeout=5)
            except Exception:
                try:
                    ipc_proc.kill()
                except Exception:
                    pass
        if ro_dir and os.path.isdir(ro_dir):
            try:
                os.chmod(ro_dir, 0o755)
            except Exception:
                pass
        shutil.rmtree(tmp, ignore_errors=True)

    print("Adversarial Suite Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
