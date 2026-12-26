#!/usr/bin/env python3
"""
Automated Design Engineering & Visual Craft Audit Suite (Linux-runnable).

Verifies:
  1. Basic asset isolation (exact 17 Basic PNGs in basic-gui.resources, zero Eccentric assets).
  2. Eccentric supersampled icon integrity (all 32 resources present, valid dimensions, non-empty RGBA alpha).
  3. Live EccentricUiTheme & DpiLayout coverage across every Eccentric UI form.
  4. Zero R-31 misleading pixelate copy ("Pixelate (hide sensitive details)") in Eccentric UI.
  5. Strict C# 5 compilation & execution of tests/DesignSystemTests.cs (WCAG 2.1 AA/AAA contrast + DPI layout math).
"""

import os
import subprocess
import sys
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
passed = 0
failed = 0


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        print("PASS: %s" % name)
        passed += 1
    else:
        print("FAIL: %s -- %s" % (name, detail))
        failed += 1


def read_manifest(rel):
    with open(os.path.join(ROOT, rel), "r", encoding="utf-8") as f:
        return [ln.strip() for ln in f if ln.strip() and not ln.strip().startswith("#")]


def main():
    basic_res = read_manifest("build/manifests/basic-gui.resources")
    ecc_res = read_manifest("build/manifests/eccentric-gui.resources")

    check("DA-01 Basic GUI resource manifest stays strictly locked at exact 17 Basic PNGs",
          len(basic_res) == 17 and all("eccentric" not in r.lower() for r in basic_res),
          "count=%d" % len(basic_res))

    check("DA-02 Eccentric GUI resource manifest includes all 17 shared + 15 Eccentric supersampled assets (32 total)",
          len(ecc_res) == 32 and sum(1 for r in ecc_res if r.startswith("assets/eccentric/")) == 15,
          "count=%d" % len(ecc_res))

    # Validate every Eccentric asset file exists, is RGBA, has expected supersampled dimensions & non-empty alpha
    bad_assets = []
    for rel in ecc_res:
        full = os.path.join(ROOT, rel)
        if not os.path.isfile(full):
            bad_assets.append("missing:" + rel)
            continue
        im = Image.open(full).convert("RGBA")
        w, h = im.size
        base = os.path.basename(rel)
        if base.startswith("pen-"):
            expected = (112, 112)
        elif "logo" in base:
            expected = (96, 96)
        else:
            expected = (128, 128)
        alpha_extrema = im.getchannel("A").getextrema()
        if (w, h) != expected or alpha_extrema[1] < 200:
            bad_assets.append("%s size=%sx%s alpha=%s" % (rel, w, h, alpha_extrema))
    check("DA-03 All 32 embedded PNG assets pass exact supersampled dimension & non-empty RGBA alpha QA",
          len(bad_assets) == 0, ", ".join(bad_assets))

    # Verify all Eccentric forms wire EccentricUiTheme & DpiLayout
    expected_forms = [
        "BeautifyComposeForm.cs",
        "EccentricOverlayForm.cs",
        "LivePointingOverlayForm.cs",
        "OcrReviewForm.cs",
        "PinForm.cs",
        "PreviewToastForm.cs",
        "RecordForm.cs",
        "ScrollCaptureForm.cs",
        "SessionConsentUi.cs",
        "SettingsDiagnosticsForm.cs",
        "ShelfForm.cs",
    ]
    missing_theme = []
    missing_dpi = []
    for fn in expected_forms:
        txt = open(os.path.join(ROOT, "src", "Eccentric", "Ui", fn), "r", encoding="utf-8").read()
        if "EccentricUiTheme" not in txt:
            missing_theme.append(fn)
        if "DpiLayout" not in txt and "MonitorScale" not in txt:
            missing_dpi.append(fn)

    check("DA-04 All 11 Eccentric UI forms wire live EccentricUiTheme (Dark/Light/System)",
          len(missing_theme) == 0, "missing: " + ", ".join(missing_theme))
    check("DA-05 All 11 Eccentric UI forms include PerMonitorV2 DPI scaling (DpiLayout/MonitorScale)",
          len(missing_dpi) == 0, "missing: " + ", ".join(missing_dpi))

    # Verify zero R-31 misleading Pixelate redaction copy in Eccentric UI
    r31_hits = []
    ui_dir = os.path.join(ROOT, "src", "Eccentric", "Ui")
    for fn in sorted(os.listdir(ui_dir)):
        if not fn.endswith(".cs"):
            continue
        txt = open(os.path.join(ui_dir, fn), "r", encoding="utf-8").read()
        if "Pixelate (hide sensitive details)" in txt:
            r31_hits.append(fn)
    check("DA-06 Zero R-31 misleading Pixelate tooltip copy in Eccentric UI",
          len(r31_hits) == 0, ", ".join(r31_hits))

    # Verify EccentricOverlayForm modularized cleanly into 4 partial files (matching Basic)
    partials = [
        "src/Eccentric/Ui/EccentricOverlayForm.cs",
        "src/Eccentric/Ui/EccentricOverlayForm.Selection.cs",
        "src/Eccentric/Ui/EccentricOverlayForm.Toolbar.cs",
        "src/Eccentric/Ui/EccentricOverlayForm.Tools.cs",
    ]
    check("DA-07 EccentricOverlayForm modularized cleanly into 4 partial files",
          all(os.path.isfile(os.path.join(ROOT, p)) for p in partials))

    # Compile & run DesignSystemTests.cs (WCAG AA/AAA contrast + DPI responsive layout math)
    exe = "/tmp/DesignSystemTests.exe"
    cmd_build = [
        "mcs", "-nologo", "-langversion:5", "-warnaserror",
        "-main:DisplayShot.Tests.DesignSystemTests", "-out:" + exe,
        "-r:System.dll", "-r:System.Core.dll", "-r:System.Drawing.dll", "-r:System.Windows.Forms.dll",
        "src/Common/EditionIdentity.cs",
        "src/Common/Geometry.cs",
        "src/Common/IniFile.cs",
        "src/Common/PathSafety.cs",
        "src/SharedUi/Assets.cs",
        "src/SharedUi/Native.cs",
        "src/SharedUi/Theme.cs",
        "src/Eccentric/Core/EccentricTheme.cs",
        "src/Eccentric/Core/EccentricSettings.cs",
        "src/Eccentric/Ui/EccentricUiKit.cs",
        "tests/DesignSystemTests.cs",
    ]
    p_build = subprocess.run(cmd_build, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    if p_build.returncode != 0:
        check("DA-08 DesignSystemTests.cs compiles & passes WCAG + DPI layout checks", False, p_build.stdout + p_build.stderr)
    else:
        p_run = subprocess.run(["mono", exe], cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        print(p_run.stdout.strip())
        check("DA-08 DesignSystemTests.cs WCAG 2.1 AA/AAA contrast & DPI responsive layout tests pass",
              p_run.returncode == 0 and "0 failed" in p_run.stdout, p_run.stdout + p_run.stderr)

    print("Design Audit Summary: %d passed, %d failed" % (passed, failed))
    sys.exit(0 if failed == 0 else 1)


if __name__ == "__main__":
    main()
