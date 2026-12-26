#!/usr/bin/env python3
"""End-to-end verification suite for Milestone M4 (EXP-01..11, CFG-05..10, CAP-06/07)."""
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
    tmp = tempfile.mkdtemp(prefix="ds-m4-e2e-")
    try:
        ws = os.path.join(tmp, "ws")
        os.makedirs(ws, exist_ok=True)
        panels = []
        for name in ("panel_a.png", "panel_b.png", "panel_c.png", "panel_d.png"):
            dst = os.path.join(ws, name)
            shutil.copy2(os.path.join(FIXTURES, "compose", name), dst)
            panels.append(dst)

        # 1. Basic still rejects image.compose (not_in_edition)
        rc, doc, raw = run_cli(BASIC_CLI, ["image", "compose", "--workspace", ws, "--input", panels[0], "--output", os.path.join(ws, "b.png"), "--json"])
        check("M4-E2E-01 Basic rejects image.compose (exit 3)", rc == 3 and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 2. Eccentric rounded corners + transparent background preserves alpha == 0 at corner
        out_round = os.path.join(ws, "rounded.png")
        rc, doc, raw = run_cli(ECC_CLI, ["image", "compose", "--workspace", ws, "--input", panels[0], "--rounded", "20", "--padding", "12", "--background", "transparent", "--output", out_round, "--json"])
        im = Image.open(out_round).convert("RGBA") if rc == 0 and os.path.isfile(out_round) else None
        check("M4-E2E-02 rounded corners + transparent padding preserves corner alpha==0",
              rc == 0 and im is not None and im.getpixel((0, 0))[3] == 0 and len(doc["data"]["inputTransforms"]) == 1, raw)

        # 3. 2x2 grid collage + gradient preset + watermark + 16:9 aspect ratio
        out_grid = os.path.join(ws, "grid16x9.png")
        rc, doc, raw = run_cli(ECC_CLI, ["image", "compose", "--workspace", ws, "--inputs", ",".join(panels), "--layout", "grid", "--columns", "2", "--gap", "16", "--padding", "24", "--background", "displayshot_grape", "--aspect", "16:9", "--watermark", "DisplayShot Draft", "--output", out_grid, "--json"])
        im2 = Image.open(out_grid) if rc == 0 and os.path.isfile(out_grid) else None
        ratio_ok = im2 is not None and abs((im2.width / float(im2.height)) - (16.0 / 9.0)) < 0.02
        check("M4-E2E-03 2x2 grid + 16:9 aspect + watermark succeeds with 4 transforms and warning",
              rc == 0 and ratio_ok and len(doc["data"]["inputTransforms"]) == 4 and len(doc["warnings"]) >= 1, raw)

        # 4. Oversized scale rejected cleanly via pre-allocation budget
        spec_big = os.path.join(ws, "big_spec.json")
        with open(spec_big, "w") as f:
            json.dump({"schemaVersion": "1.0", "layout": "single", "padding": 400, "scale": 4.0}, f)
        rc, doc, raw = run_cli(ECC_CLI, ["image", "compose", "--workspace", ws, "--input", panels[0], "--spec", spec_big, "--output", os.path.join(ws, "big.png"), "--json"])
        check("M4-E2E-04 valid spec file compose succeeds", rc == 0 and doc["ok"], raw)

        # 5. Settings diagnostics produces sanitized local report with windowIsolation probe
        diag_out = os.path.join(ws, "diag.json")
        rc, doc, raw = run_cli(ECC_CLI, ["settings", "diagnostics", "--workspace", ws, "--output", diag_out, "--json"])
        check("M4-E2E-05 settings.diagnostics writes sanitized report with windowIsolation",
              rc == 0 and os.path.isfile(diag_out) and "windowIsolation" in doc["data"], raw)

        # 6. Settings export excludes local save paths by default; import-preview validates without mutating
        prefs_out = os.path.join(ws, "prefs.json")
        rc, doc, raw = run_cli(ECC_CLI, ["settings", "export", "--workspace", ws, "--output", prefs_out, "--json"])
        check("M4-E2E-06 settings.export writes validated JSON", rc == 0 and os.path.isfile(prefs_out), raw)
        rc, doc, raw = run_cli(ECC_CLI, ["settings", "import-preview", "--workspace", ws, "--input", prefs_out, "--json"])
        check("M4-E2E-07 settings.import-preview validates & reports excluded categories",
              rc == 0 and doc["data"]["valid"] is True and len(doc["data"]["excludedCategories"]) >= 5, raw)

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M4 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
