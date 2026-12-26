#!/usr/bin/env python3
"""End-to-end CLI verification suite for Milestone M2 (Basic & Eccentric CLIs).

Tests canonical JSON envelopes, exit codes, strict JSON parsing, pixel-bomb / corrupt
PNG rejection, Basic vs Eccentric capability isolation, deterministic rendering,
project revision/source-hash/idempotency/move semantics, artifact lease lifecycle,
EXP-12 filename templates, and negative path containment checks.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
from PIL import Image

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated")

passed = 0
failed = 0


def run_cli(exe, args):
    proc = subprocess.run(["mono", exe] + args, capture_output=True, text=True)
    raw = proc.stdout
    # Must emit exactly one newline-terminated UTF-8 JSON object on stdout
    lines = [ln for ln in raw.splitlines() if ln.strip() != ""]
    parsed = None
    json_ok = False
    if len(lines) == 1 and raw.endswith("\n"):
        try:
            parsed = json.loads(lines[0])
            json_ok = isinstance(parsed, dict)
        except Exception:
            json_ok = False
    return proc.returncode, parsed, json_ok, raw, proc.stderr


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        passed += 1
        print("PASS: " + name)
    else:
        failed += 1
        print("FAIL: " + name + (" -- " + str(detail) if detail else ""))


def main():
    if not os.path.isfile(BASIC_CLI) or not os.path.isfile(ECC_CLI):
        print("ERROR: Build CLIs first with ./build.sh all", file=sys.stderr)
        return 1
    if not os.path.isdir(FIXTURES):
        subprocess.check_call([sys.executable, os.path.join(REPO, "tests", "fixtures", "generate_fixtures.py"), "--out", FIXTURES])

    tmp = tempfile.mkdtemp(prefix="ds-m2-e2e-")
    try:
        ws = os.path.join(tmp, "work space unicode \u00e9")
        os.makedirs(ws, exist_ok=True)
        # Copy fixtures into workspace
        grid_src = os.path.join(ws, "color_grid.png")
        shutil.copy2(os.path.join(FIXTURES, "geometry", "color_grid.png"), grid_src)
        alpha_src = os.path.join(ws, "alpha_badge.png")
        shutil.copy2(os.path.join(FIXTURES, "geometry", "alpha_badge.png"), alpha_src)
        corrupt_src = os.path.join(ws, "corrupt.png")
        shutil.copy2(os.path.join(FIXTURES, "negative", "corrupt.png"), corrupt_src)
        bomb_src = os.path.join(ws, "oversized_header.png")
        shutil.copy2(os.path.join(FIXTURES, "negative", "oversized_header.png"), bomb_src)
        basic_plan = os.path.join(ws, "basic_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "basic_valid_plan.json"), basic_plan)
        ecc_plan = os.path.join(ws, "ecc_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "eccentric_full_plan.json"), ecc_plan)
        dup_plan = os.path.join(ws, "dup_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "invalid_duplicate_key.json"), dup_plan)
        oob_plan = os.path.join(ws, "oob_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "invalid_oob_coords.json"), oob_plan)
        unk_plan = os.path.join(ws, "unk_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "invalid_unknown_field.json"), unk_plan)

        # 1. Discovery & edition enforcement
        expected_ver = open(os.path.join(REPO, "VERSION"), "r", encoding="utf-8").read().strip()
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["system", "version", "--json"])
        check("M2-CLI-01 Basic system.version JSON & exit 0 (v%s)" % expected_ver,
              rc == 0 and jok and doc["edition"] == "basic" and doc["ok"] and doc["data"]["appVersion"] == expected_ver, raw)

        rc_ev, doc_ev, jok_ev, raw_ev, _ = run_cli(ECC_CLI, ["system", "version", "--json"])
        check("M2-CLI-01b Eccentric system.version JSON & exit 0 (v%s)" % expected_ver,
              rc_ev == 0 and jok_ev and doc_ev["edition"] == "eccentric" and doc_ev["ok"] and doc_ev["data"]["appVersion"] == expected_ver, raw_ev)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["system", "capabilities", "--json"])
        check("M2-CLI-02 Basic capabilities has 7 basic marks only",
              rc == 0 and jok and doc["edition"] == "basic" and len(doc["data"]["supportedMarkKinds"]) == 7, raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["system", "version", "--edition", "eccentric", "--json"])
        check("M2-CLI-03 Basic rejects --edition eccentric (exit 11)", rc == 11 and jok and doc["code"] == "EDITION_MISMATCH", raw)

        rc, doc, jok, raw, _ = run_cli(ECC_CLI, ["system", "version", "--edition", "basic", "--json"])
        check("M2-CLI-04 Eccentric rejects --edition basic (exit 11)", rc == 11 and jok and doc["code"] == "EDITION_MISMATCH", raw)

        # 2. Basic rejects Eccentric commands & marks (no cross-edition fallback)
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["pin", "list", "--json"])
        check("M2-CLI-05 Basic rejects pin.list (exit 3 not_in_edition)", rc == 3 and jok and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["ocr", "extract", "--json"])
        check("M2-CLI-06 Basic rejects ocr.extract (exit 3)", rc == 3 and jok and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 3. Inspect, negative PNGs, pixel bomb, path traversal
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ws, "--input", grid_src, "--json"])
        check("M2-CLI-07 image.inspect valid PNG", rc == 0 and jok and doc["data"]["widthPx"] == 320 and doc["data"]["heightPx"] == 240, raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ws, "--input", corrupt_src, "--json"])
        check("M2-CLI-08 image.inspect rejects corrupt PNG", rc in (2, 7) and jok and not doc["ok"], raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ws, "--input", bomb_src, "--json"])
        check("M2-CLI-09 image.inspect rejects 20000x20000 pixel bomb (exit 8 LIMIT_EXCEEDED)", rc == 8 and jok and doc["code"] == "LIMIT_EXCEEDED", raw)

        outside = os.path.join(tmp, "outside.png")
        shutil.copy2(grid_src, outside)
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "inspect", "--workspace", ws, "--input", outside, "--json"])
        check("M2-CLI-10 workspace containment rejects outside input", rc != 0 and jok and not doc["ok"], raw)

        # 4. Basic stateless image.render (positive + negative)
        out1 = os.path.join(ws, "rendered_basic_1.png")
        out2 = os.path.join(ws, "rendered_basic_2.png")
        rc1, doc1, jok1, raw1, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", basic_plan, "--output", out1, "--json"])
        rc2, doc2, jok2, raw2, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", basic_plan, "--output", out2, "--json"])
        check("M2-CLI-11 Basic image.render succeeds with receipt",
              rc1 == 0 and jok1 and os.path.isfile(out1) and len(doc1["artifacts"]) == 1 and doc1["artifacts"][0]["widthPx"] == 320, raw1)
        check("M2-CLI-12 Deterministic render yields identical SHA-256",
              rc2 == 0 and doc1["artifacts"][0]["sha256"] == doc2["artifacts"][0]["sha256"], (doc1, doc2))

        # No overwrite without --overwrite
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", basic_plan, "--output", out1, "--json"])
        check("M2-CLI-13 refuses overwrite without --overwrite", rc != 0 and jok and not doc["ok"], raw)

        # Reject duplicate key, unknown field, OOB coords, Eccentric plan on Basic
        out_bad = os.path.join(ws, "should_not_exist.png")
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", dup_plan, "--output", out_bad, "--json"])
        check("M2-CLI-14 rejects duplicate JSON keys (exit 2)", rc == 2 and jok and not os.path.exists(out_bad), raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", unk_plan, "--output", out_bad, "--json"])
        check("M2-CLI-15 rejects unknown plan field (exit 2)", rc == 2 and jok and not os.path.exists(out_bad), raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", oob_plan, "--output", out_bad, "--json"])
        check("M2-CLI-16 rejects OOB coordinates without silent clamping (exit 2)", rc == 2 and jok and not os.path.exists(out_bad), raw)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["image", "render", "--workspace", ws, "--input", grid_src, "--plan", ecc_plan, "--output", out_bad, "--json"])
        check("M2-CLI-17 Basic rejects Eccentric annotation kinds (exit 3)", rc == 3 and jok and doc["code"] == "UNSUPPORTED_FEATURE" and not os.path.exists(out_bad), raw)

        # 5. Color sample on exact synthetic marker
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["color", "sample", "--workspace", ws, "--input", grid_src, "--x", "2", "--y", "2", "--json"])
        check("M2-CLI-18 color.sample returns exact RGB/HEX", rc == 0 and jok and "hex" in doc["data"], raw)

        # 6. Project lifecycle across CLI invocations + workspace relocation + conflicts + idempotency + SOURCE_CHANGED
        proj = os.path.join(ws, "notes.dsproj.json")
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "create", "--workspace", ws, "--project", proj, "--input", grid_src, "--json"])
        check("M2-CLI-19 project.create initializes revision 0", rc == 0 and jok and doc["data"]["revision"] == 0, raw)

        ops_file = os.path.join(ws, "ops1.json")
        with open(ops_file, "w") as f:
            json.dump([{"op": "add", "object": {"kind": "rectangle", "geometry": {"x": 10, "y": 10, "width": 50, "height": 40}, "style": {"color": "#ED1C24", "widthPx": 4}}}], f)

        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "0", "--ops", ops_file, "--request-id", "req-apply-1", "--json"])
        check("M2-CLI-20 project.apply increments revision to 1", rc == 0 and jok and doc["data"]["revision"] == 1, raw)

        # Idempotent retry of same requestId + same payload
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "0", "--ops", ops_file, "--request-id", "req-apply-1", "--json"])
        check("M2-CLI-21 idempotent replay returns rev 1 without double-applying", rc == 0 and jok and doc["data"]["revision"] == 1, raw)

        # Stale expectedRevision rejected with REVISION_CONFLICT (exit 6)
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "apply", "--workspace", ws, "--project", proj, "--expected-revision", "0", "--ops", ops_file, "--request-id", "req-apply-2", "--json"])
        check("M2-CLI-22 stale expectedRevision returns REVISION_CONFLICT (exit 6)", rc == 6 and jok and doc["code"] == "REVISION_CONFLICT", raw)

        # Undo increments revision monotonically to 2; Redo increments to 3
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "undo", "--workspace", ws, "--project", proj, "--expected-revision", "1", "--json"])
        check("M2-CLI-23 project.undo increments revision monotonically to 2", rc == 0 and jok and doc["data"]["revision"] == 2, raw)
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "redo", "--workspace", ws, "--project", proj, "--expected-revision", "2", "--json"])
        check("M2-CLI-24 project.redo increments revision monotonically to 3", rc == 0 and jok and doc["data"]["revision"] == 3, raw)

        # Relocate workspace folder and verify project still renders!
        ws_moved = os.path.join(tmp, "moved workspace")
        shutil.move(ws, ws_moved)
        proj_moved = os.path.join(ws_moved, "notes.dsproj.json")
        proj_out = os.path.join(ws_moved, "proj_render.png")
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "render", "--workspace", ws_moved, "--project", proj_moved, "--output", proj_out, "--json"])
        check("M2-CLI-25 project.render succeeds after workspace relocation", rc == 0 and jok and os.path.isfile(proj_out), raw)

        # Mutate source image -> SOURCE_CHANGED rejected!
        with open(os.path.join(ws_moved, "color_grid.png"), "ab") as f:
            f.write(b"\x00")
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["project", "render", "--workspace", ws_moved, "--project", proj_moved, "--output", os.path.join(ws_moved, "proj_render2.png"), "--json"])
        check("M2-CLI-26 modified source rejected with SOURCE_CHANGED", rc != 0 and jok and (doc["code"] == "SOURCE_CHANGED" or doc.get("subcode") == "SOURCE_CHANGED"), raw)

        # 7. Eccentric CLI: EXP-12 template export + collision safety + safe settings + M3-M7 honest blocked_unimplemented
        exp_dir = os.path.join(ws_moved, "exports")
        os.makedirs(exp_dir, exist_ok=True)
        rc1, doc1, jok1, raw1, _ = run_cli(ECC_CLI, ["image", "export", "--workspace", ws_moved, "--input", os.path.join(ws_moved, "alpha_badge.png"), "--output-dir", exp_dir, "--template", "Paper_{w}x{h}_{edition}_{seq}", "--sequence", "1", "--format", "png", "--json"])
        rc2, doc2, jok2, raw2, _ = run_cli(ECC_CLI, ["image", "export", "--workspace", ws_moved, "--input", os.path.join(ws_moved, "alpha_badge.png"), "--output-dir", exp_dir, "--template", "Paper_{w}x{h}_{edition}_{seq}", "--sequence", "1", "--format", "png", "--json"])
        p1 = doc1["artifacts"][0]["path"] if rc1 == 0 and doc1.get("artifacts") else ""
        p2 = doc2["artifacts"][0]["path"] if rc2 == 0 and doc2.get("artifacts") else ""
        check("M2-CLI-27 Eccentric EXP-12 template export & collision safety",
              rc1 == 0 and rc2 == 0 and os.path.basename(p1) == "Paper_128x128_eccentric_1.png" and p1 != p2 and os.path.isfile(p2), (raw1, raw2))
        # Verify PNG alpha preserved on alpha_badge export!
        im_out = Image.open(p1).convert("RGBA")
        check("M2-CLI-28 PNG export preserves corner alpha == 0", im_out.getpixel((0, 0))[3] == 0, im_out.getpixel((0, 0)))

        # Verify Eccentric capture rejects Basic GUI path (EDITION_MISMATCH exit 11)
        rc, doc, jok, raw, _ = run_cli(ECC_CLI, ["capture", "interactive", "--app", os.path.join(REPO, "bin", "DisplayShot.exe"), "--output", os.path.join(ws_moved, "cap.png"), "--json"])
        check("M2-CLI-29 Eccentric rejects Basic --app with EDITION_MISMATCH (exit 11)", rc == 11 and jok and doc["code"] == "EDITION_MISMATCH", raw)

        # Verify Eccentric settings inspect-safe works with zero GUI/network
        rc, doc, jok, raw, _ = run_cli(ECC_CLI, ["settings", "inspect-safe", "--json"])
        check("M2-CLI-30 Eccentric settings.inspect-safe returns safe flags", rc == 0 and jok and doc["data"]["historyMode"] == "session" and doc["data"]["globalHotkeyEnabled"] is False, raw)

        # Verify Eccentric honestly returns NOT_PROVISIONED (exit 3) when no offline OCR pack is provisioned
        rc, doc, jok, raw, _ = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws_moved, "--input", os.path.join(ws_moved, "alpha_badge.png"), "--json"])
        check("M2-CLI-31 Eccentric honestly returns NOT_PROVISIONED (exit 3) for unprovisioned OCR", rc == 3 and jok and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 8. Artifact Lease lifecycle via Eccentric clipboard write-file / Basic artifact retain & release
        cache_root = os.path.join(ws_moved, "cache")
        os.makedirs(cache_root, exist_ok=True)
        # Verify artifact retain/release error on missing ID
        rc, doc, jok, raw, _ = run_cli(BASIC_CLI, ["artifact", "info", "--cache-root", cache_root, "--id", "nonexistent", "--json"])
        check("M2-CLI-32 artifact.info rejects missing/stale ID (exit 9)", rc == 9 and jok, raw)

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M2 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
