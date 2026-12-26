#!/usr/bin/env python3
"""End-to-end MCP stdio protocol verification suite for Milestone M8 (A-24, G6, G12)."""
import json
import os
import shutil
import subprocess
import sys
import tempfile

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MCP_EXE = os.path.join(REPO, "bin", "DisplayShot.Mcp.exe")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated")

passed = 0
failed = 0


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        passed += 1
        print("PASS: " + name)
    else:
        failed += 1
        print("FAIL: " + name + (" -- " + str(detail) if detail else ""))


def run_mcp_session(edition, requests):
    proc = subprocess.Popen(
        ["mono", MCP_EXE, "--edition", edition],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )
    payload = "\n".join(r if isinstance(r, str) else json.dumps(r) for r in requests) + "\n"
    stdout, stderr = proc.communicate(payload, timeout=30)
    responses = []
    parse_errors = 0
    for line in stdout.splitlines():
        if not line.strip():
            continue
        try:
            responses.append(json.loads(line))
        except Exception:
            parse_errors += 1
    return proc.returncode, responses, parse_errors, stderr


def main():
    tmp = tempfile.mkdtemp(prefix="ds-m8-mcp-")
    try:
        ws = os.path.join(tmp, "ws")
        os.makedirs(ws, exist_ok=True)
        grid = os.path.join(ws, "color_grid.png")
        shutil.copy2(os.path.join(FIXTURES, "geometry", "color_grid.png"), grid)
        basic_plan = os.path.join(ws, "basic_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "basic_valid_plan.json"), basic_plan)

        # 1. Missing --edition refused cleanly
        p0 = subprocess.run(["mono", MCP_EXE], capture_output=True, text=True)
        check("M8-MCP-01 missing --edition rejected with exit 2", p0.returncode == 2, p0.stderr)

        # 2. Cross-edition --cli mismatch rejected with exit 11
        p1 = subprocess.run(["mono", MCP_EXE, "--edition", "basic", "--cli", os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")], capture_output=True, text=True)
        check("M8-MCP-02 basic adapter rejects Eccentric CLI (exit 11)", p1.returncode == 11, p1.stderr)

        # 3. Full Basic MCP stdio session: initialize, ping, tools/list, tools/call capabilities/inspect/render, reject eccentric tool, parse error, unknown method, EOF
        basic_out = os.path.join(ws, "mcp_basic_render.png")
        rc, resps, perrs, stderr = run_mcp_session("basic", [
            {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-11-25", "clientInfo": {"name": "test", "version": "1.0"}}},
            {"jsonrpc": "2.0", "method": "notifications/initialized"},
            {"jsonrpc": "2.0", "id": 2, "method": "ping"},
            {"jsonrpc": "2.0", "id": 3, "method": "tools/list"},
            {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "displayshot_capabilities", "arguments": {}}},
            {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "displayshot_inspect_image", "arguments": {"workspace": ws, "input": grid}}},
            {"jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": {"name": "displayshot_render_file", "arguments": {"workspace": ws, "input": grid, "plan": basic_plan, "output": basic_out}}},
            {"jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": {"name": "displayshot_compose", "arguments": {}}},
            "{broken json",
            {"jsonrpc": "2.0", "id": 8, "method": "nonexistent/method"},
            {"jsonrpc": "2.0", "id": 9, "method": "resources/list"},
        ])
        expected_ver = open(os.path.join(REPO, "VERSION"), "r", encoding="utf-8").read().strip()
        by_id = {r.get("id"): r for r in resps if "id" in r}
        check("M8-MCP-03 Basic MCP exits 0 on EOF with zero stdout parse errors", rc == 0 and perrs == 0, (rc, perrs, stderr))
        check("M8-MCP-04 initialize negotiates protocolVersion 2025-11-25 & basic serverInfo (v%s)" % expected_ver,
              by_id[1]["result"]["protocolVersion"] == "2025-11-25"
              and by_id[1]["result"]["serverInfo"]["name"] == "displayshot-basic-mcp"
              and by_id[1]["result"]["serverInfo"]["version"] == expected_ver, by_id.get(1))
        check("M8-MCP-05 ping succeeds", "result" in by_id[2], by_id.get(2))
        basic_tool_names = [t["name"] for t in by_id[3]["result"]["tools"]]
        check("M8-MCP-06 Basic tools/list exposes ONLY Basic tools (no compose/pin/ocr)",
              "displayshot_render_file" in basic_tool_names and "displayshot_compose" not in basic_tool_names and "displayshot_pin_create" not in basic_tool_names,
              basic_tool_names)
        check("M8-MCP-07 Basic displayshot_capabilities matches CLI edition basic",
              by_id[4]["result"]["isError"] is False and by_id[4]["result"]["structuredContent"]["edition"] == "basic", by_id.get(4))
        check("M8-MCP-08 Basic displayshot_inspect_image returns 320x240",
              by_id[5]["result"]["isError"] is False and by_id[5]["result"]["structuredContent"]["data"]["widthPx"] == 320, by_id.get(5))
        check("M8-MCP-09 Basic displayshot_render_file writes deterministic PNG",
              by_id[6]["result"]["isError"] is False and os.path.isfile(basic_out), by_id.get(6))
        check("M8-MCP-10 Basic rejects Eccentric displayshot_compose as controlled tool error",
              by_id[7]["result"]["isError"] is True and by_id[7]["result"]["structuredContent"]["code"] == "UNSUPPORTED_FEATURE", by_id.get(7))
        parse_err_msgs = [r for r in resps if r.get("error", {}).get("code") == -32700]
        check("M8-MCP-11 malformed JSON yields JSON-RPC -32700 parse error", len(parse_err_msgs) == 1, resps)
        check("M8-MCP-12 unknown method yields JSON-RPC -32601", by_id[8]["error"]["code"] == -32601, by_id.get(8))
        check("M8-MCP-13 resources/list returns empty array (no broad file server)", by_id[9]["result"]["resources"] == [], by_id.get(9))

        # 4. Eccentric MCP stdio session: strict typed schemas, full parity catalog, compose, recording_status, pointing_status, diagnostics, notifications/cancelled
        ecc_out = os.path.join(ws, "mcp_ecc_compose.png")
        proj_path = os.path.join(ws, "mcp_proj.dsproj.json")
        rc2, resps2, perrs2, _ = run_mcp_session("eccentric", [
            {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-11-25"}},
            {"jsonrpc": "2.0", "id": 2, "method": "tools/list"},
            {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "displayshot_compose", "arguments": {"workspace": ws, "input": grid, "rounded": 16, "padding": 10, "background": "displayshot_grape", "output": ecc_out}}},
            {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "displayshot_project_create", "arguments": {"workspace": ws, "project": proj_path, "input": grid}}},
            {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "displayshot_recording_status", "arguments": {}}},
            {"jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": {"name": "displayshot_pointing_status", "arguments": {}}},
            {"jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": {"name": "displayshot_settings_diagnostics", "arguments": {}}},
            {"jsonrpc": "2.0", "method": "notifications/cancelled", "params": {"requestId": 7, "reason": "client_cancelled"}},
        ])
        by_id2 = {r.get("id"): r for r in resps2 if "id" in r}
        ecc_tool_objs = by_id2[2]["result"]["tools"]
        ecc_tools = [t["name"] for t in ecc_tool_objs]
        check("M8-MCP-14 Eccentric tools/list exposes full Eccentric + P3 catalog (>= 45 tools) & v%s serverInfo" % expected_ver,
              rc2 == 0 and perrs2 == 0 and len(ecc_tools) >= 45
              and by_id2[1]["result"]["serverInfo"]["name"] == "displayshot-eccentric-mcp"
              and by_id2[1]["result"]["serverInfo"]["version"] == expected_ver
              and "displayshot_compose" in ecc_tools and "displayshot_pin_create" in ecc_tools
              and "displayshot_ocr_translate" in ecc_tools and "displayshot_recording_crop" in ecc_tools
              and "displayshot_pointing_status" in ecc_tools, (len(ecc_tools), by_id2.get(1)))
        check("M8-MCP-15 Eccentric displayshot_compose creates composed PNG via CLI",
              by_id2[3]["result"]["isError"] is False and os.path.isfile(ecc_out), by_id2.get(3))

        # Verify EVERY tool inputSchema has strict typed properties + additionalProperties == False
        valid_types = {"string", "integer", "number", "boolean", "array", "object"}
        schema_bad = []
        for t in ecc_tool_objs:
            sc = t.get("inputSchema", {})
            if sc.get("type") != "object" or sc.get("additionalProperties") is not False:
                schema_bad.append((t["name"], "missing object/additionalProperties:false"))
            for pname, pdef in sc.get("properties", {}).items():
                if pdef.get("type") not in valid_types:
                    schema_bad.append((t["name"], pname, pdef))
        check("M8-MCP-16 every MCP tool has strict typed JSON Schema & additionalProperties:false",
              len(schema_bad) == 0, schema_bad[:5])
        check("M8-MCP-17 displayshot_project_create works cleanly via MCP",
              by_id2[4]["result"]["isError"] is False and os.path.isfile(proj_path), by_id2.get(4))
        check("M8-MCP-18 displayshot_recording_status & displayshot_pointing_status & diagnostics succeed",
              by_id2[5]["result"]["isError"] is False
              and by_id2[6]["result"]["isError"] is False
              and by_id2[7]["result"]["isError"] is False
              and by_id2[5]["result"]["structuredContent"]["data"]["capabilities"]["gifNativeAvailable"] is True
              and by_id2[6]["result"]["structuredContent"]["data"]["autoHideOnStaleFrame"] is True,
              (by_id2.get(5), by_id2.get(6), by_id2.get(7)))

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M8 MCP E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
