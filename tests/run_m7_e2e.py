#!/usr/bin/env python3
"""End-to-end verification suite for Milestone M7 (REC-01..REC-06).

Verifies zero-dependency pure MIT GIF89a encoding & Pillow multi-frame decoding,
GIF head/tail trimming, refusal of unattended live recording, unprovisioned MP4
NOT_PROVISIONED handling, and real vetted offline media_mp4 pack MP4 encoding,
ffprobe stream validation (valid H.264 video, zero audio), MP4 trim, and MP4->GIF!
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
REC_FRAMES = os.path.join(REPO, "tests", "fixtures", "generated", "recording", "frames")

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


def build_local_ffmpeg_pack(pack_dir):
    ff = shutil.which("ffmpeg")
    if not ff:
        return False
    os.makedirs(os.path.join(pack_dir, "bin"), exist_ok=True)
    dst = os.path.join(pack_dir, "bin", "ffmpeg")
    shutil.copy2(ff, dst)
    manifest = {
        "schemaVersion": "1.0",
        "protocolMajor": 1,
        "packId": "displayshot-media-ffmpeg-test",
        "capability": "media_mp4",
        "engine": "ffmpeg",
        "version": "6.1.1",
        "architecture": "x64",
        "license": "LGPL-2.1-test-harness",
        "executable": "bin/ffmpeg",
        "executableSha256": sha256_file(dst),
    }
    with open(os.path.join(pack_dir, "pack.manifest.json"), "w") as f:
        json.dump(manifest, f, indent=2)
    return True


def main():
    tmp = tempfile.mkdtemp(prefix="ds-m7-e2e-")
    try:
        ws = os.path.join(tmp, "ws")
        frames_dir = os.path.join(ws, "frames")
        shutil.copytree(REC_FRAMES, frames_dir)

        # 1. Basic still rejects recording.request (exit 3)
        rc, doc, raw = run_cli(BASIC_CLI, ["recording", "request", "--json"])
        check("M7-E2E-01 Basic rejects recording.request (exit 3)", rc == 3 and doc["code"] == "UNSUPPORTED_FEATURE", raw)

        # 2. Unattended live desktop recording refused
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "request", "--json"])
        check("M7-E2E-02 unattended live recording refused without user UI start", rc in (3, 5) and not doc["ok"], raw)

        # 3. Pure built-in GIF89a encoding (ZERO external packs!) + Pillow multi-frame decode check
        gif_out = os.path.join(ws, "demo.gif")
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "request", "--workspace", ws, "--frames-dir", frames_dir, "--fps", "10", "--format", "gif", "--output", gif_out, "--json"])
        gif_frames = 0
        if rc == 0 and os.path.isfile(gif_out):
            im = Image.open(gif_out)
            gif_frames = getattr(im, "n_frames", 1)
            im.close()
        check("M7-E2E-03 built-in MIT GIF89a encodes playable 8-frame GIF with zero packs & zero audio",
              rc == 0 and gif_frames == 8 and doc["data"]["audioRecorded"] is False, raw)

        # 4. Pure built-in GIF head/tail trim [200, 600] ms -> 4 frames + honest re-encode warning
        gif_trim = os.path.join(ws, "demo_trimmed.gif")
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "trim", "--workspace", ws, "--input", gif_out, "--start-ms", "200", "--end-ms", "600", "--output", gif_trim, "--json"])
        trim_frames = 0
        if rc == 0 and os.path.isfile(gif_trim):
            im = Image.open(gif_trim)
            trim_frames = getattr(im, "n_frames", 1)
            im.close()
        check("M7-E2E-04 GIF trim [200,600]ms outputs exact 4-frame GIF with re-encode notice",
              rc == 0 and trim_frames == 4 and doc["data"]["reencoded"] is True and len(doc["warnings"]) >= 1, raw)

        # 5. Unprovisioned MP4 encode cleanly reports NOT_PROVISIONED (exit 3)
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "request", "--workspace", ws, "--frames-dir", frames_dir, "--fps", "10", "--format", "mp4", "--output", os.path.join(ws, "nopack.mp4"), "--json"])
        check("M7-E2E-05 unprovisioned MP4 encode returns NOT_PROVISIONED (exit 3)",
              rc == 3 and doc["subcode"] == "NOT_PROVISIONED", raw)

        # 6. Provision real vetted offline media_mp4 pack -> MP4 encode, ffprobe playable H.264 & no audio, MP4 trim, MP4->GIF!
        ff_pack = os.path.join(tmp, "pack-media")
        if build_local_ffmpeg_pack(ff_pack):
            mp4_out = os.path.join(ws, "demo.mp4")
            rc, doc, raw = run_cli(ECC_CLI, ["recording", "request", "--workspace", ws, "--frames-dir", frames_dir, "--fps", "8", "--format", "mp4", "--pack-dir", ff_pack, "--output", mp4_out, "--json"])
            probe_ok = False
            no_audio = False
            if rc == 0 and os.path.isfile(mp4_out) and shutil.which("ffprobe"):
                pr = subprocess.run(["ffprobe", "-v", "error", "-show_streams", "-of", "json", mp4_out], capture_output=True, text=True)
                if pr.returncode == 0:
                    streams = json.loads(pr.stdout).get("streams", [])
                    vstreams = [s for s in streams if s.get("codec_type") == "video"]
                    astreams = [s for s in streams if s.get("codec_type") == "audio"]
                    probe_ok = len(vstreams) == 1 and vstreams[0].get("codec_name") == "h264"
                    no_audio = len(astreams) == 0
            check("M7-E2E-06 vetted media_mp4 pack encodes playable H.264 MP4 with ZERO audio",
                  rc == 0 and probe_ok and no_audio, raw)

            mp4_trim = os.path.join(ws, "demo_trimmed.mp4")
            rc, doc, raw = run_cli(ECC_CLI, ["recording", "trim", "--workspace", ws, "--input", mp4_out, "--start-ms", "100", "--end-ms", "600", "--pack-dir", ff_pack, "--output", mp4_trim, "--json"])
            check("M7-E2E-07 MP4 trim succeeds with honest re-encode warning",
                  rc == 0 and os.path.isfile(mp4_trim) and doc["data"]["reencoded"] is True, raw)

            conv_gif = os.path.join(ws, "converted.gif")
            rc, doc, raw = run_cli(ECC_CLI, ["recording", "convert", "--workspace", ws, "--input", mp4_out, "--pack-dir", ff_pack, "--fps", "8", "--max-width", "160", "--output", conv_gif, "--json"])
            conv_frames = 0
            if rc == 0 and os.path.isfile(conv_gif):
                im = Image.open(conv_gif)
                conv_frames = getattr(im, "n_frames", 1)
                im.close()
            check("M7-E2E-08 MP4-to-GIF conversion yields playable multi-frame GIF",
                  rc == 0 and conv_frames >= 2, raw)
        else:
            print("SKIP: ffmpeg not available")

        # 7. recording.status probes media capabilities without network/recording
        rc, doc, raw = run_cli(ECC_CLI, ["recording", "status", "--json"])
        check("M7-E2E-09 recording.status reports gifNativeAvailable=true and audioSupported=false",
              rc == 0 and doc["data"]["capabilities"]["gifNativeAvailable"] is True
              and doc["data"]["capabilities"]["audioSupported"] is False, raw)

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("M7 E2E Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
