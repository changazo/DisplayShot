#!/usr/bin/env python3
"""End-to-end verification for P3-01, P3-03, P3-04, P3-05, and P3-06 CLI commands."""
import hashlib
import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
from PIL import Image, ImageDraw

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")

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
    p = subprocess.run(["mono", exe] + args, capture_output=True, text=True, timeout=45)
    try:
        doc = json.loads(p.stdout.strip())
    except Exception:
        doc = None
    return p.returncode, doc, p.stdout


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def make_bidirectional_vertical_frames(out_dir):
    # Master canvas 220x600 with distinct textured rows (unique color + shapes at every y)
    w, h = 220, 600
    master = Image.new("RGB", (w, h), (245, 246, 250))
    d = ImageDraw.Draw(master)
    for idx in range(0, 30):
        y0 = idx * 20
        col = ((37 * idx + 40) % 200 + 30, (71 * idx + 60) % 180 + 40, (113 * idx + 20) % 190 + 30)
        d.rectangle([10, y0 + 2, 10 + ((idx * 29) % 160) + 30, y0 + 16], fill=col)
        d.line([0, y0, w, y0], fill=(120, 120, 140), width=1)
        d.ellipse([180 - (idx * 13) % 140, y0 + 3, 194 - (idx * 13) % 140, y0 + 17], fill=(20, 20, 40))

    # Bidirectional scroll sequence:
    # Frame 0: y=[200..400) (anchor in middle!)
    # Frame 1: y=[280..480) (scroll down +80)
    # Frame 2: y=[360..560) (scroll down +80 -> maxPos=360)
    # Frame 3: y=[280..480) (scroll back up -80 -> revisited overlap! zero duplication!)
    # Frame 4: y=[200..400) (scroll back up -80 -> revisited overlap! zero duplication!)
    # Frame 5: y=[120..320) (scroll up past top anchor -80 -> extends backward!)
    # Frame 6: y=[40..240)  (scroll up past top anchor -80 -> extends backward!)
    # Expected stitched exact height = 560 - 40 = 520 px!
    offsets = [200, 280, 360, 280, 200, 120, 40]
    os.makedirs(out_dir, exist_ok=True)
    for i, y in enumerate(offsets):
        master.crop((0, y, w, y + 200)).save(os.path.join(out_dir, "f_%02d.png" % i))
    return 520


def main():
    tmp = tempfile.mkdtemp(prefix="ds-p3-e2e-")
    try:
        # 1. P3-01 Bidirectional scrolling stitch (forward -> revisit -> backward extend, ZERO duplication!)
        bi_dir = os.path.join(tmp, "bi_frames")
        expected_h = make_bidirectional_vertical_frames(bi_dir)
        bi_out = os.path.join(tmp, "bi_stitched.png")
        rc, doc, raw = run_cli(ECC_CLI, [
            "capture", "scroll", "--workspace", tmp, "--frames-dir", bi_dir,
            "--axis", "vertical", "--bidirectional", "--output", bi_out, "--json"
        ])
        revisited = [r for r in (doc["data"]["frameLog"] if doc and doc.get("data") else []) if r["decision"] == "RevisitedOverlapSkipped"]
        check("P3-E2E-01 P3-01 bidirectional stitch matches exact 520px height with 2 revisited skips & MAE <= 2.0",
              rc == 0 and doc and doc["data"]["bidirectional"] is True
              and doc["data"]["outputHeightPx"] == expected_h
              and len(revisited) == 2
              and doc["data"]["meanSeamMae"] <= 2.0
              and os.path.isfile(bi_out), raw)

        # 2. P3-03 Post-record spatial crop (built-in GIF + OOB rejection + original preserved)
        rec_dir = os.path.join(tmp, "rec_frames")
        os.makedirs(rec_dir, exist_ok=True)
        for i in range(4):
            im = Image.new("RGB", (160, 120), (30 + i * 40, 60, 150))
            im.save(os.path.join(rec_dir, "f_%02d.png" % i))
        gif_orig = os.path.join(tmp, "orig.gif")
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "request", "--workspace", tmp, "--frames-dir", rec_dir, "--format", "gif", "--fps", "8", "--output", gif_orig, "--json"])
        orig_sha = sha256_file(gif_orig) if os.path.isfile(gif_orig) else ""

        gif_crop = os.path.join(tmp, "cropped.gif")
        rc, doc, raw = run_cli(ECC_CLI, [
            "recording", "crop", "--workspace", tmp, "--input", gif_orig,
            "--x", "20", "--y", "10", "--width", "80", "--height", "60",
            "--output", gif_crop, "--json"
        ])
        cropped_im = Image.open(gif_crop) if os.path.isfile(gif_crop) else None
        check("P3-E2E-02 P3-03 GIF spatial crop writes exact 80x60 GIF preserving original file",
              rc == 0 and doc and cropped_im is not None and cropped_im.size == (80, 60)
              and sha256_file(gif_orig) == orig_sha, raw)

        rc, doc, raw = run_cli(ECC_CLI, [
            "recording", "crop", "--workspace", tmp, "--input", gif_orig,
            "--x", "100", "--y", "10", "--width", "100", "--height", "60",
            "--output", os.path.join(tmp, "oob.gif"), "--json"
        ])
        check("P3-E2E-03 P3-03 spatial crop rejects out-of-bounds rectangle without silent clamping",
              rc == 2 and doc and doc["code"] == "INVALID_ARGUMENT", raw)

        # Basic rejects recording.crop (exit 3)
        rc, doc, raw = run_cli(BASIC_CLI, ["recording", "crop", "--json"])
        check("P3-E2E-04 Basic cleanly rejects P3 recording.crop (exit 3)", rc == 3 and doc, raw)

        # 3. P3-04 Eccentric appearance theme inspect (read-only)
        rc, doc, raw = run_cli(ECC_CLI, ["settings", "appearance", "--json"])
        check("P3-E2E-05 P3-04 settings.appearance reports dark default & canonical grape accent",
              rc == 0 and doc and doc["data"]["requestedTheme"] == "dark" and doc["data"]["accentHex"] == "#6B4E71", raw)

        # 4. P3-05 Offline translation (unprovisioned exit 3 + real SHA-256-verified offline worker pack)
        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "translate", "--text", "hello world", "--from", "en", "--to", "es", "--json"])
        check("P3-E2E-06 P3-05 unprovisioned ocr.translate returns NOT_PROVISIONED (exit 3)",
              rc == 3 and doc and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        tr_pack = os.path.join(tmp, "packs", "translate")
        os.makedirs(tr_pack, exist_ok=True)
        worker_script = os.path.join(tr_pack, "offline_translate.py")
        with open(worker_script, "w", encoding="utf-8") as f:
            f.write("""#!/usr/bin/env python3
import sys
args = sys.argv[1:]
in_path = args[args.index('--input') + 1]
to_lang = args[args.index('--to') + 1]
txt = open(in_path, 'r', encoding='utf-8').read().strip()
vocab = {'en->es': {'hello world': 'hola mundo', 'displayshot': 'displayshot'}}
key = 'en->' + to_lang
out = vocab.get(key, {}).get(txt.lower(), '[offline:' + to_lang + '] ' + txt)
print(out)
""")
        os.chmod(worker_script, os.stat(worker_script).st_mode | stat.S_IEXEC)
        manifest = {
            "schemaVersion": "1.0",
            "protocolMajor": 1,
            "id": "offline-lexicon-test",
            "capability": "translate",
            "engine": "offline_lexicon",
            "architecture": "anycpu",
            "license": "MIT",
            "executable": "offline_translate.py",
            "executableSha256": sha256_file(worker_script),
            "dataFiles": []
        }
        with open(os.path.join(tr_pack, "pack.manifest.json"), "w", encoding="utf-8") as f:
            json.dump(manifest, f)

        tr_out = os.path.join(tmp, "translated.txt")
        rc, doc, raw = run_cli(ECC_CLI, [
            "ocr", "translate", "--workspace", tmp, "--text", "Hello World",
            "--translate-pack-dir", tr_pack, "--from", "en", "--to", "es",
            "--output", tr_out, "--json"
        ])
        check("P3-E2E-07 P3-05 vetted offline translate pack translates & marks untrustedData/reviewRequired",
              rc == 0 and doc and doc["data"]["translatedText"] == "hola mundo"
              and doc["data"]["untrustedData"] is True and doc["data"]["reviewRequired"] is True
              and os.path.isfile(tr_out), raw)

        # 5. P3-06 Scoped transient live pointing CLI safety checks
        rc, doc, raw = run_cli(ECC_CLI, ["pointing", "status", "--json"])
        check("P3-E2E-08 P3-06 pointing.status reports inactive, autoHideOnStaleFrame=true, passive=false",
              rc == 0 and doc and doc["data"]["active"] is False
              and doc["data"]["autoHideOnStaleFrame"] is True
              and doc["data"]["passiveObservationSupported"] is False, raw)

        rc, doc, raw = run_cli(ECC_CLI, ["pointing", "start", "--json"])
        check("P3-E2E-09 P3-06 pointing.start refuses non-interactive unattended activation",
              rc in (3, 5) and doc and not doc["ok"], raw)

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("P3 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
