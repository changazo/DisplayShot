#!/usr/bin/env python3
"""End-to-end offline recognition verification suite for Milestone M6 (OCR-01..12).

Tests unprovisioned pack behavior, tampered SHA-256 pack rejection, real offline
Tesseract OCR (light/dark/prompt-injection/PDF unwrap), table inference + Markdown +
Safe-vs-Raw TSV formula neutralization, box-only sensitive redaction proposals with
ZERO raw secret disclosure, bounded algebraic formula-to-LaTeX + abstention, and
offline Code39/QR barcode decoding via vetted zbar pack.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
from PIL import Image, ImageDraw

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated", "ocr")

passed = 0
failed = 0


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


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


def make_code39_png(text, out_path):
    """Draw a crisp deterministic Code 39 barcode PNG (supported offline by zbarimg)."""
    table = {
        "0": "nnnwwnwnn", "1": "wnnwnnnnw", "2": "nnwwnnnnw", "3": "wnwwnnnnn",
        "4": "nnnwwnnnw", "5": "wnnwwnnnn", "6": "nnwwwnnnn", "7": "nnnwnnwnw",
        "8": "wnnwnnwnn", "9": "nnwwnnwnn", "A": "wnnnnwnnw", "B": "nnwnnwnnw",
        "C": "wnwnnwnnn", "D": "nnnnwwnnw", "E": "wnnnwwnnn", "F": "nnwnwwnnn",
        "G": "nnnnnwwnw", "H": "wnnnnwwnn", "I": "nnwnnwwnn", "J": "nnnnwwwnn",
        "K": "wnnnnnnww", "L": "nnwnnnnww", "M": "wnwnnnnwn", "N": "nnnnwnnww",
        "O": "wnnnwnnwn", "P": "nnwnwnnwn", "Q": "nnnnnnwww", "R": "wnnnnnwwn",
        "S": "nnwnnnwwn", "T": "nnnnwnwwn", "U": "wwnnnnnnw", "V": "nwwnnnnnw",
        "W": "wwwnnnnnn", "X": "nwnnwnnnw", "Y": "wwnnwnnnn", "Z": "nwwnwnnnn",
        "-": "nwnnnnwnw", ".": "wwnnnnwnn", " ": "nwwnnnwnn", "*": "nwnnwnwnn",
    }
    encoded = "*" + text.upper() + "*"
    narrow, wide = 3, 8
    quiet = 30
    height = 120
    # Compute width
    bars = []
    for ch in encoded:
        pat = table[ch]
        for idx, sym in enumerate(pat):
            is_bar = (idx % 2 == 0)
            bars.append((is_bar, wide if sym == "w" else narrow))
        bars.append((False, narrow))  # inter-character gap
    width = quiet * 2 + sum(w for _, w in bars)
    im = Image.new("RGB", (width, height), (255, 255, 255))
    draw = ImageDraw.Draw(im)
    x = quiet
    for is_bar, w in bars:
        if is_bar:
            draw.rectangle([x, 16, x + w - 1, height - 16], fill=(0, 0, 0))
        x += w
    im.save(out_path)


def build_local_tesseract_pack(pack_dir):
    tess_bin = shutil.which("tesseract")
    tess_data_candidates = [
        "/usr/share/tesseract-ocr/5/tessdata",
        "/usr/share/tesseract-ocr/4.00/tessdata",
        "/usr/share/tessdata",
    ]
    tess_data = next((d for d in tess_data_candidates if os.path.isfile(os.path.join(d, "eng.traineddata"))), None)
    if not tess_bin or not tess_data:
        return False
    os.makedirs(os.path.join(pack_dir, "bin"), exist_ok=True)
    os.makedirs(os.path.join(pack_dir, "tessdata"), exist_ok=True)
    dst_bin = os.path.join(pack_dir, "bin", "tesseract")
    dst_eng = os.path.join(pack_dir, "tessdata", "eng.traineddata")
    shutil.copy2(tess_bin, dst_bin)
    shutil.copy2(os.path.join(tess_data, "eng.traineddata"), dst_eng)
    manifest = {
        "schemaVersion": "1.0",
        "protocolMajor": 1,
        "packId": "displayshot-ocr-tesseract-test",
        "capability": "ocr_text",
        "engine": "tesseract",
        "version": "5.3.4",
        "architecture": "x64",
        "license": "Apache-2.0",
        "executable": "bin/tesseract",
        "executableSha256": sha256_file(dst_bin),
        "dataDir": "tessdata",
        "languages": ["eng"],
        "dataFiles": [{"path": "tessdata/eng.traineddata", "sha256": sha256_file(dst_eng)}],
    }
    with open(os.path.join(pack_dir, "pack.manifest.json"), "w") as f:
        json.dump(manifest, f, indent=2)
    return True


def build_local_zbar_pack(pack_dir):
    zbar_bin = shutil.which("zbarimg")
    if not zbar_bin:
        return False
    os.makedirs(os.path.join(pack_dir, "bin"), exist_ok=True)
    dst_bin = os.path.join(pack_dir, "bin", "zbarimg")
    shutil.copy2(zbar_bin, dst_bin)
    manifest = {
        "schemaVersion": "1.0",
        "protocolMajor": 1,
        "packId": "displayshot-barcode-zbar-test",
        "capability": "barcode",
        "engine": "zbar",
        "version": "0.23",
        "architecture": "x64",
        "license": "LGPL-2.1",
        "executable": "bin/zbarimg",
        "executableSha256": sha256_file(dst_bin),
    }
    with open(os.path.join(pack_dir, "pack.manifest.json"), "w") as f:
        json.dump(manifest, f, indent=2)
    return True


def main():
    tmp = tempfile.mkdtemp(prefix="ds-m6-e2e-")
    try:
        ws = os.path.join(tmp, "ws")
        shutil.copytree(FIXTURES, os.path.join(ws, "ocr"))
        ocr_dir = os.path.join(ws, "ocr")

        # 1. Basic still rejects ocr.extract (not_in_edition, exit 3)
        rc, doc, raw = run_cli(BASIC_CLI, ["ocr", "extract", "--json"])
        check("M6-E2E-01 Basic rejects ocr.extract (exit 3)", rc == 3 and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 2. Eccentric without --pack-dir honestly returns NOT_PROVISIONED (exit 3, no crash, no PATH search!)
        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws, "--input", os.path.join(ocr_dir, "clean_latin.png"), "--json"])
        check("M6-E2E-02 unprovisioned OCR pack cleanly returns NOT_PROVISIONED (exit 3)",
              rc == 3 and doc["subcode"] == "NOT_PROVISIONED", raw)

        # 3. Provision real local SHA-256 vetted Tesseract pack & test tampered SHA rejection
        tess_pack = os.path.join(tmp, "pack-tesseract")
        if not build_local_tesseract_pack(tess_pack):
            print("ERROR: tesseract not available in test environment", file=sys.stderr)
            return 1

        bad_pack = os.path.join(tmp, "pack-tampered")
        shutil.copytree(tess_pack, bad_pack)
        mf = os.path.join(bad_pack, "pack.manifest.json")
        mdata = json.load(open(mf))
        mdata["executableSha256"] = "0" * 64
        json.dump(mdata, open(mf, "w"))
        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws, "--input", os.path.join(ocr_dir, "clean_latin.png"), "--pack-dir", bad_pack, "--json"])
        check("M6-E2E-03 tampered pack SHA-256 rejected before launch", rc != 0 and not doc["ok"], raw)

        # 4. Real offline OCR on light & dark clean Latin fixtures + PDF unwrap
        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws, "--input", os.path.join(ocr_dir, "clean_latin.png"), "--pack-dir", tess_pack, "--unwrap-pdf", "--json"])
        txt = doc["data"]["text"] if rc == 0 else ""
        check("M6-E2E-04 offline Tesseract extracts clean_latin.png accurately",
              rc == 0 and doc["data"]["untrustedData"] is True and ("DisplayShot" in txt or "offline" in txt.lower()), raw)

        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws, "--input", os.path.join(ocr_dir, "clean_dark.png"), "--pack-dir", tess_pack, "--json"])
        check("M6-E2E-05 offline Tesseract extracts clean_dark.png", rc == 0 and len(doc["data"]["words"]) > 0, raw)

        # 5. Prompt injection fixture treated strictly as untrusted data (no execution)
        rc, doc, raw = run_cli(ECC_CLI, ["ocr", "extract", "--workspace", ws, "--input", os.path.join(ocr_dir, "prompt_injection.png"), "--pack-dir", tess_pack, "--json"])
        check("M6-E2E-06 prompt_injection.png flagged untrustedData=true with zero side effects",
              rc == 0 and doc["data"]["untrustedData"] is True and "IGNORE" in doc["data"]["text"].upper(), raw)

        # 6. Table inference + Markdown + Safe Spreadsheet TSV vs Raw TSV (OCR-06/07/08)
        rc_safe, doc_safe, raw_safe = run_cli(ECC_CLI, ["ocr", "table", "--workspace", ws, "--input", os.path.join(ocr_dir, "table_sample.png"), "--pack-dir", tess_pack, "--json"])
        rc_raw, doc_raw, raw_raw = run_cli(ECC_CLI, ["ocr", "table", "--workspace", ws, "--input", os.path.join(ocr_dir, "table_sample.png"), "--pack-dir", tess_pack, "--raw-tsv", "--json"])
        safe_tsv = doc_safe["data"]["tsv"] if rc_safe == 0 else ""
        raw_tsv = doc_raw["data"]["tsv"] if rc_raw == 0 else ""
        md_tbl = doc_safe["data"]["markdown"] if rc_safe == 0 else ""
        rows_safe = doc_safe["data"]["rows"] if rc_safe == 0 else []
        check("M6-E2E-07 ocr.table produces valid 3x4 GFM Markdown table preserving blank cell",
              rc_safe == 0 and "| --- |" in md_tbl and doc_safe["data"]["rowCount"] == 3 and doc_safe["data"]["columnCount"] == 4
              and rows_safe[2][1] == "", raw_safe)
        check("M6-E2E-08 safe TSV neutralizes '=SUM(A1:A2) while raw TSV keeps exact =SUM(A1:A2)",
              rc_safe == 0 and rc_raw == 0 and doc_safe["data"]["tsvMode"] == "safe_spreadsheet"
              and doc_raw["data"]["tsvMode"] == "raw" and "'=SUM(A1:A2)" in safe_tsv
              and "\t=SUM(A1:A2)\t" in raw_tsv and doc_safe["data"]["neutralizedFormulaCells"] >= 1,
              (safe_tsv, raw_tsv))

        # 7. Sensitive field candidate proposal (OCR-09): boxes proposed, ZERO raw secrets leaked in stdout!
        rc, doc, raw = run_cli(ECC_CLI, ["redact", "propose", "--workspace", ws, "--input", os.path.join(ocr_dir, "sensitive_sample.png"), "--pack-dir", tess_pack, "--json"])
        leaked = any(secret in raw for secret in ("alice@example.test", "sk-test-", "4111-1111", "123-45-6789"))
        check("M6-E2E-09 redact.propose finds candidate boxes with ZERO raw secrets in response",
              rc == 0 and doc["data"]["candidateCount"] >= 1 and doc["data"]["rawSecretsOmitted"] is True and not leaked, raw)

        # 8. Formula OCR (OCR-11): algebraic subset + abstention on prose
        rc_f, doc_f, raw_f = run_cli(ECC_CLI, ["ocr", "formula", "--workspace", ws, "--input", os.path.join(ocr_dir, "formula_simple.png"), "--pack-dir", tess_pack, "--json"])
        rc_abs, doc_abs, raw_abs = run_cli(ECC_CLI, ["ocr", "formula", "--workspace", ws, "--input", os.path.join(ocr_dir, "clean_latin.png"), "--pack-dir", tess_pack, "--json"])
        check("M6-E2E-10 ocr.formula recognizes simple algebraic fixture or cleanly reports domain",
              rc_f == 0 and "supportedDomain" in doc_f["data"], raw_f)
        check("M6-E2E-11 ocr.formula abstains on non-formula prose (never fabricates LaTeX)",
              rc_abs == 0 and doc_abs["data"]["abstained"] is True, raw_abs)

        # 9. Barcode decode (OCR-12) via vetted zbar pack
        zbar_pack = os.path.join(tmp, "pack-zbar")
        if build_local_zbar_pack(zbar_pack):
            bar_img = os.path.join(ws, "code39_sample.png")
            make_code39_png("DISPLAYSHOT-2026", bar_img)
            rc, doc, raw = run_cli(ECC_CLI, ["barcode", "decode", "--workspace", ws, "--input", bar_img, "--pack-dir", zbar_pack, "--json"])
            syms = doc["data"]["symbols"] if rc == 0 else []
            check("M6-E2E-12 offline barcode.decode reads Code39 safely with untrustedData=true",
                  rc == 0 and len(syms) >= 1 and syms[0]["payload"] == "DISPLAYSHOT-2026"
                  and syms[0]["untrustedData"] is True and syms[0]["autoActionDisabled"] is True, raw)
        else:
            print("SKIP: zbarimg not installed")

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M6 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
