#!/usr/bin/env python3
"""End-to-end verification suite for Milestone M5 (CAP-08, CAP-09, CAP-10 scrolling stitcher)."""
import json
import os
import shutil
import subprocess
import sys
import tempfile

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated", "scroll")

passed = 0
failed = 0


def run_cli(exe, args):
    p = subprocess.run(["mono", exe] + args, capture_output=True, text=True)
    doc = json.loads(p.stdout.strip()) if p.stdout.strip() else None
    return p.returncode, doc, p.stdout


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        passed += 1
        print("PASS: " + name)
    else:
        failed += 1
        print("FAIL: " + name + (" -- " + str(detail) if detail else ""))


def main():
    tmp = tempfile.mkdtemp(prefix="ds-m5-e2e-")
    try:
        ws = os.path.join(tmp, "ws")
        shutil.copytree(FIXTURES, os.path.join(ws, "scroll"))

        # 1. Basic still rejects capture.scroll (exit 3)
        rc, doc, raw = run_cli(BASIC_CLI, ["capture", "scroll", "--json"])
        check("M5-E2E-01 Basic rejects capture.scroll (exit 3)", rc == 3 and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 2. Vertical clean corpus (5 frames, 80px shift each -> expected 180 + 4*80 = 500 px height, MAE <= 2.0)
        v_dir = os.path.join(ws, "scroll", "vertical_clean")
        v_manifest = json.load(open(os.path.join(v_dir, "manifest.json")))
        v_out = os.path.join(ws, "stitched_vertical.png")
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--workspace", ws, "--frames-dir", v_dir, "--axis", "vertical", "--output", v_out, "--json"])
        d = doc["data"] if doc else {}
        check("M5-E2E-02 vertical_clean stitches exact expected height with seam MAE <= 2.0",
              rc == 0 and d.get("stitchStatus") == "completed" and d.get("acceptedFrames") == 5
              and abs(d.get("outputHeightPx", 0) - v_manifest.get("expectedHeightPx", 500)) <= 2
              and d.get("meanSeamMae", 99) <= 2.0 and os.path.isfile(v_out), raw)

        # 3. Vertical sticky header corpus (detects sticky lead band, zero duplicate header!)
        sh_dir = os.path.join(ws, "scroll", "vertical_sticky_header")
        sh_out = os.path.join(ws, "stitched_sticky.png")
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--workspace", ws, "--frames-dir", sh_dir, "--axis", "vertical", "--output", sh_out, "--json"])
        d = doc["data"] if doc else {}
        check("M5-E2E-03 vertical_sticky_header detects sticky header & stitches cleanly",
              rc == 0 and d.get("stitchStatus") == "completed" and d.get("stickyLeadPx", 0) >= 24
              and d.get("meanSeamMae", 99) <= 2.0 and os.path.isfile(sh_out), raw)

        # 4. Horizontal clean corpus (CAP-09)
        h_dir = os.path.join(ws, "scroll", "horizontal_clean")
        h_manifest = json.load(open(os.path.join(h_dir, "manifest.json")))
        h_out = os.path.join(ws, "stitched_horiz.png")
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--workspace", ws, "--frames-dir", h_dir, "--axis", "horizontal", "--output", h_out, "--json"])
        d = doc["data"] if doc else {}
        check("M5-E2E-04 horizontal_clean stitches exact expected width with seam MAE <= 2.0",
              rc == 0 and d.get("stitchStatus") == "completed" and d.get("axis") == "horizontal"
              and abs(d.get("outputWidthPx", 0) - h_manifest.get("expectedWidthPx", 450)) <= 2
              and d.get("meanSeamMae", 99) <= 2.0 and os.path.isfile(h_out), raw)

        # 5. Negative: disjoint no-overlap frames MUST abstain (never fabricate seam!)
        no_dir = os.path.join(ws, "scroll", "negative_no_overlap")
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--workspace", ws, "--frames-dir", no_dir, "--axis", "vertical", "--output", os.path.join(ws, "no.png"), "--json"])
        check("M5-E2E-05 negative_no_overlap abstains cleanly (TARGET_AMBIGUOUS)",
              rc != 0 and doc["data"]["abstained"] is True and not os.path.exists(os.path.join(ws, "no.png")), raw)

        # 6. Negative: repeating identical stripes MUST abstain due to ambiguity!
        rep_dir = os.path.join(ws, "scroll", "negative_repeating_rows")
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--workspace", ws, "--frames-dir", rep_dir, "--axis", "vertical", "--output", os.path.join(ws, "rep.png"), "--json"])
        check("M5-E2E-06 negative_repeating_rows abstains on repeating pattern ambiguity",
              rc != 0 and doc["data"]["abstained"] is True and not os.path.exists(os.path.join(ws, "rep.png")), raw)

        # 7. Live scroll without frames refuses autonomous scrolling (requires interactive UI)
        rc, doc, raw = run_cli(ECC_CLI, ["capture", "scroll", "--axis", "vertical", "--json"])
        check("M5-E2E-07 live scroll CLI without frames does not autonomously scroll", rc in (3, 5) and not doc["ok"], raw)

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M5 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
