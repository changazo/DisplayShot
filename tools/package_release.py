#!/usr/bin/env python3
"""
DisplayShot Release Manifest & 6-Tier Portable Packager (E-03, P-04, G12).

Stages 6 separate portable deliverables across the 3 DisplayShot products into `--out` (default: `dist/`):
  1. DisplayShot-Classic.zip              (DisplayShot.Classic.exe v1.0.1 + LICENSE + README.md)
  2. DisplayShot-Basic-Core.zip           (DisplayShot.exe v0.1.0 + LICENSE + README.md)
  3. DisplayShot-Basic-Agent-Pack.zip     (DisplayShot.Basic.Cli.exe + DisplayShot.exe + automation docs/schemas + LICENSE)
  4. DisplayShot-Eccentric-Core.zip       (DisplayShot.Eccentric.exe v0.1.0 + LICENSE + README.md)
  5. DisplayShot-Eccentric-Agent-Pack.zip (DisplayShot.Eccentric.Cli.exe + DisplayShot.Eccentric.exe + automation docs/schemas + LICENSE)
  6. DisplayShot-Optional-Mcp.zip         (DisplayShot.Mcp.exe + automation docs + LICENSE)

Emits canonical `release-manifest.json` recording:
- Source commit SHA, pinned v1.0.1 commit SHA, dirty-tree flag
- Build toolchain, target arch, protocol version (`1.0`), `classicVersion` (`1.0.1`), `appVersion` (from `VERSION`), and HONEST build kind
  (`linux_mono_cross_build` with `windowsHardwareVerified: false` on Linux;
   never misrepresents Linux cross-builds as Windows-verified releases)
- PE isolation & zero-network audit results across all 6 EXEs
- Exact byte sizes & SHA-256 hashes of all 6 EXEs and all 6 portable ZIP tiers
- Live `system capabilities --json` outputs from Basic & Eccentric CLIs
- Optional vetted offline pack inventory (verified via `tools/pack_tool.py`)
"""

import argparse
import datetime
import hashlib
import json
import os
import platform
import shutil
import subprocess
import sys
import zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))
import pack_tool  # noqa: E402

CLASSIC_VERSION = "1.0.1"
V101_BASELINE_BYTES = 168960
BASIC_MAX_BYTES = 211200  # 1.25x gate
FORBIDDEN_NETWORK_TYPES = (
    "System.Net.Sockets",
    "HttpListener",
    "TcpListener",
    "WebClient",
    "HttpClient",
)

BINARIES = [
    ("DisplayShot.Classic.exe", "classic", "DisplayShot-Classic"),
    ("DisplayShot.exe", "basic", "DisplayShot-Basic-Core"),
    ("DisplayShot.Basic.Cli.exe", "basic", "DisplayShot-Basic-Agent-Pack"),
    ("DisplayShot.Eccentric.exe", "eccentric", "DisplayShot-Eccentric-Core"),
    ("DisplayShot.Eccentric.Cli.exe", "eccentric", "DisplayShot-Eccentric-Agent-Pack"),
    ("DisplayShot.Mcp.exe", "optional_mcp", "DisplayShot-Optional-Mcp"),
]


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def run_capture(cmd, cwd=ROOT):
    p = subprocess.run(cmd, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    return p.returncode, p.stdout, p.stderr


def run_dotnet_exe(exe_path, args):
    if os.name == "nt":
        cmd = [exe_path] + args
    else:
        cmd = ["mono", exe_path] + args
    return run_capture(cmd)


def get_git_info():
    _, head, _ = run_capture(["git", "rev-parse", "HEAD"])
    _, dirty, _ = run_capture(["git", "status", "--porcelain"])
    _, v101, _ = run_capture(["git", "rev-parse", "v1.0.1^{commit}"])
    return head.strip(), bool(dirty.strip()), v101.strip()


def get_toolchain_info():
    if os.name == "nt":
        return {
            "os": platform.platform(),
            "arch": platform.machine(),
            "compiler": "csc.exe (.NET Framework 4.x)",
            "compilerVersion": "net4x",
            "targetFramework": "net4x-csharp5",
            "buildKind": "windows_net4x_native",
            "windowsHardwareVerified": False,
            "note": "Windows native build; run tools/verify_windows.ps1 and interactive checklist to verify hardware gates.",
        }
    _, mcs_ver, _ = run_capture(["mcs", "--version"])
    return {
        "os": platform.platform(),
        "arch": platform.machine(),
        "compiler": "mcs",
        "compilerVersion": mcs_ver.strip().splitlines()[0] if mcs_ver.strip() else "unknown",
        "targetFramework": "net4x-csharp5",
        "buildKind": "linux_mono_cross_build",
        "windowsHardwareVerified": False,
        "note": "Linux Mono cross-build staging artifact; Windows 10/11 csc.exe & hardware gates remain PENDING_WINDOWS.",
    }


def ensure_inspect_pe(tmp_exe):
    if os.path.isfile(tmp_exe):
        return True, ""
    if os.name == "nt":
        return False, "InspectPe.exe not prebuilt on Windows"
    rc, out, err = run_capture([
        "mcs", "-nologo", "-langversion:5", "-optimize+",
        "-out:" + tmp_exe, os.path.join(ROOT, "tools", "InspectPe.cs")
    ])
    return rc == 0, out + err


def read_repo_version():
    vpath = os.path.join(ROOT, "VERSION")
    if not os.path.isfile(vpath):
        raise RuntimeError("Missing canonical VERSION file at %s" % vpath)
    with open(vpath, "r", encoding="utf-8") as f:
        ver = f.read().strip()
    if not ver:
        raise RuntimeError("VERSION file is empty.")
    return ver


def audit_binary_pe(inspect_pe_exe, exe_path, is_classic_gui, is_basic_gui, is_basic_cli, expected_version):
    args = [exe_path, "--expected-version", expected_version]
    for t in FORBIDDEN_NETWORK_TYPES:
        args += ["--forbid-type", t]
    if is_classic_gui:
        args += [
            "--forbid-type", "DisplayShot.Eccentric",
            "--forbid-type", "DisplayShot.Common",
            "--forbid-type", "BasicCaptureHandoff",
            "--allow-ref", "mscorlib,System,System.Core,System.Drawing,System.Windows.Forms",
            "--max-bytes", str(V101_BASELINE_BYTES),
            "--expected-resources", os.path.join(ROOT, "build", "manifests", "classic-gui.resources"),
        ]
    if is_basic_gui or is_basic_cli:
        args += ["--forbid-type", "DisplayShot.Eccentric"]
    if is_basic_gui:
        args += [
            "--max-bytes", str(BASIC_MAX_BYTES),
            "--expected-resources", os.path.join(ROOT, "build", "manifests", "basic-gui.resources"),
        ]
    rc, out, err = run_dotnet_exe(inspect_pe_exe, args)
    parsed = None
    try:
        parsed = json.loads(out.strip())
    except Exception:
        pass
    return rc == 0, (out + err).strip(), parsed


def build_zip_deterministic(zip_path, file_mappings):
    """Create a deterministic ZIP with sorted entries and fixed timestamp."""
    fixed_dt = (2026, 1, 1, 0, 0, 0)
    inventory = []
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for arcname, src_path in sorted(file_mappings, key=lambda x: x[0]):
            with open(src_path, "rb") as f:
                data = f.read()
            zi = zipfile.ZipInfo(filename=arcname, date_time=fixed_dt)
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.external_attr = 0o644 << 16
            zf.writestr(zi, data)
            inventory.append({
                "path": arcname,
                "bytes": len(data),
                "sha256": hashlib.sha256(data).hexdigest(),
            })
    return inventory


def schema_v1_files():
    base = os.path.join(ROOT, "docs", "automation", "schema", "v1")
    out = []
    for fn in sorted(os.listdir(base)):
        full = os.path.join(base, fn)
        if os.path.isfile(full):
            out.append(("docs/automation/schema/v1/" + fn, full))
    return out


def cmd_package(args):
    out_dir = os.path.abspath(args.out)
    os.makedirs(out_dir, exist_ok=True)
    bin_dir = os.path.join(ROOT, "bin")
    app_version = read_repo_version()

    for name, _, _ in BINARIES:
        p = os.path.join(bin_dir, name)
        if not os.path.isfile(p):
            print(json.dumps({"ok": False, "error": "Missing compiled binary: %s (run ./build.sh all first)" % p}))
            return 2

    inspect_pe = os.path.join(out_dir, ".InspectPe.exe")
    pe_ready, pe_err = ensure_inspect_pe(inspect_pe)
    if not pe_ready:
        print(json.dumps({"ok": False, "error": "Failed to compile InspectPe.cs: %s" % pe_err}))
        return 2

    bin_records = {}
    for name, edition, tier in BINARIES:
        exe_path = os.path.join(bin_dir, name)
        size = os.path.getsize(exe_path)
        sha = sha256_file(exe_path)
        is_classic_gui = (name == "DisplayShot.Classic.exe")
        expected_ver = CLASSIC_VERSION if is_classic_gui else app_version
        pe_ok, pe_out, pe_doc = audit_binary_pe(
            inspect_pe,
            exe_path,
            is_classic_gui=is_classic_gui,
            is_basic_gui=(name == "DisplayShot.exe"),
            is_basic_cli=(name == "DisplayShot.Basic.Cli.exe"),
            expected_version=expected_ver,
        )
        if not pe_ok:
            print(json.dumps({"ok": False, "error": "PE audit failed for %s: %s" % (name, pe_out)}))
            return 3
        rec = {
            "edition": edition,
            "tier": tier,
            "file": "bin/" + name,
            "appVersion": expected_ver,
            "assemblyVersion": (pe_doc or {}).get("assemblyVersion", ""),
            "fileVersion": (pe_doc or {}).get("fileVersion", ""),
            "informationalVersion": (pe_doc or {}).get("informationalVersion", ""),
            "bytes": size,
            "sha256": sha,
            "peAuditPassed": True,
            "zeroNetworkVerified": True,
        }
        if is_classic_gui:
            rec["v101BaselineBytes"] = V101_BASELINE_BYTES
            rec["maxAllowedBytes"] = V101_BASELINE_BYTES
            rec["ratioVsV101"] = round(size / float(V101_BASELINE_BYTES), 4)
        elif name == "DisplayShot.exe":
            rec["v101BaselineBytes"] = V101_BASELINE_BYTES
            rec["maxAllowedBytes"] = BASIC_MAX_BYTES
            rec["ratioVsV101"] = round(size / float(V101_BASELINE_BYTES), 4)
        bin_records[name] = rec

    try:
        os.remove(inspect_pe)
    except OSError:
        pass

    # Query live capabilities from both CLIs and verify appVersion matches canonical VERSION
    cap_manifests = {}
    for edition, cli_name in (("basic", "DisplayShot.Basic.Cli.exe"), ("eccentric", "DisplayShot.Eccentric.Cli.exe")):
        rc, out, err = run_dotnet_exe(os.path.join(bin_dir, cli_name), ["system", "capabilities", "--json"])
        if rc != 0:
            print(json.dumps({"ok": False, "error": "Capabilities query failed for %s: %s" % (cli_name, out + err)}))
            return 3
        env = json.loads(out.strip())
        data = env.get("data", {})
        got_ver = data.get("buildIdentity", {}).get("appVersion")
        if got_ver != app_version:
            print(json.dumps({"ok": False, "error": "%s reported appVersion '%s' != canonical '%s'" % (cli_name, got_ver, app_version)}))
            return 3
        cap_manifests[edition] = data

    # Verify optional offline packs if supplied
    optional_packs = []
    for pdir in (args.pack_dir or []):
        ok, pdoc, perrs = pack_tool.verify_pack_dir(pdir)
        if not ok:
            print(json.dumps({"ok": False, "error": "Optional pack verification failed for %s: %s" % (pdir, "; ".join(perrs))}))
            return 3
        optional_packs.append({
            "packId": pdoc.get("packId"),
            "capability": pdoc.get("capability"),
            "engine": pdoc.get("engine"),
            "version": pdoc.get("version"),
            "architecture": pdoc.get("architecture"),
            "license": pdoc.get("license"),
            "executableSha256": pdoc.get("executableSha256"),
            "dataFileCount": len(pdoc.get("dataFiles", [])),
        })

    # Stage 6 separate portable ZIP tiers across the 3 DisplayShot products
    schemas = schema_v1_files()
    tier_specs = [
        (
            "DisplayShot-Classic",
            "classic",
            [
                ("DisplayShot.Classic.exe", os.path.join(bin_dir, "DisplayShot.Classic.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("README.md", os.path.join(ROOT, "README.md")),
            ],
        ),
        (
            "DisplayShot-Basic-Core",
            "basic",
            [
                ("DisplayShot.exe", os.path.join(bin_dir, "DisplayShot.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("README.md", os.path.join(ROOT, "README.md")),
            ],
        ),
        (
            "DisplayShot-Basic-Agent-Pack",
            "basic",
            [
                ("DisplayShot.Basic.Cli.exe", os.path.join(bin_dir, "DisplayShot.Basic.Cli.exe")),
                ("DisplayShot.exe", os.path.join(bin_dir, "DisplayShot.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("docs/automation/README.md", os.path.join(ROOT, "docs", "automation", "README.md")),
                ("docs/automation/DISPLAYSHOT_AGENT_SKILL.md", os.path.join(ROOT, "docs", "automation", "DISPLAYSHOT_AGENT_SKILL.md")),
            ] + schemas,
        ),
        (
            "DisplayShot-Eccentric-Core",
            "eccentric",
            [
                ("DisplayShot.Eccentric.exe", os.path.join(bin_dir, "DisplayShot.Eccentric.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("README.md", os.path.join(ROOT, "README.md")),
            ],
        ),
        (
            "DisplayShot-Eccentric-Agent-Pack",
            "eccentric",
            [
                ("DisplayShot.Eccentric.Cli.exe", os.path.join(bin_dir, "DisplayShot.Eccentric.Cli.exe")),
                ("DisplayShot.Eccentric.exe", os.path.join(bin_dir, "DisplayShot.Eccentric.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("docs/automation/README.md", os.path.join(ROOT, "docs", "automation", "README.md")),
                ("docs/automation/DISPLAYSHOT_AGENT_SKILL.md", os.path.join(ROOT, "docs", "automation", "DISPLAYSHOT_AGENT_SKILL.md")),
            ] + schemas,
        ),
        (
            "DisplayShot-Optional-Mcp",
            "optional_mcp",
            [
                ("DisplayShot.Mcp.exe", os.path.join(bin_dir, "DisplayShot.Mcp.exe")),
                ("LICENSE", os.path.join(ROOT, "LICENSE")),
                ("docs/automation/README.md", os.path.join(ROOT, "docs", "automation", "README.md")),
                ("docs/automation/DISPLAYSHOT_AGENT_SKILL.md", os.path.join(ROOT, "docs", "automation", "DISPLAYSHOT_AGENT_SKILL.md")),
            ],
        ),
    ]

    tier_records = []
    for tier_name, edition, mappings in tier_specs:
        zip_name = tier_name + ".zip"
        zip_path = os.path.join(out_dir, zip_name)
        files_inv = build_zip_deterministic(zip_path, mappings)
        tier_records.append({
            "name": tier_name,
            "edition": edition,
            "productVersion": CLASSIC_VERSION if edition == "classic" else app_version,
            "archiveFile": zip_name,
            "archiveBytes": os.path.getsize(zip_path),
            "archiveSha256": sha256_file(zip_path),
            "files": files_inv,
        })

    head_sha, is_dirty, v101_sha = get_git_info()
    manifest = {
        "schemaVersion": "1.0",
        "protocolVersion": "1.0",
        "classicVersion": CLASSIC_VERSION,
        "appVersion": app_version,
        "generatedUtc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "sourceCommit": head_sha,
        "gitDirty": is_dirty,
        "v101PinnedCommit": v101_sha,
        "license": "MIT",
        "licenseFile": "LICENSE",
        "dependenciesProvenance": "docs/provenance/dependencies-and-licenses.md",
        "buildEnvironment": get_toolchain_info(),
        "binaries": bin_records,
        "tiers": tier_records,
        "capabilityManifests": cap_manifests,
        "optionalPacks": optional_packs,
    }

    manifest_path = os.path.join(out_dir, "release-manifest.json")
    tmp_path = manifest_path + ".tmp"
    with open(tmp_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, indent=2)
        f.write("\n")
    os.replace(tmp_path, manifest_path)

    print(json.dumps({
        "ok": True,
        "classicVersion": CLASSIC_VERSION,
        "appVersion": app_version,
        "outDir": out_dir,
        "manifestPath": manifest_path,
        "sourceCommit": head_sha,
        "buildKind": manifest["buildEnvironment"]["buildKind"],
        "windowsHardwareVerified": manifest["buildEnvironment"]["windowsHardwareVerified"],
        "tierCount": len(tier_records),
        "tiers": [{"name": t["name"], "version": t["productVersion"], "bytes": t["archiveBytes"], "sha256": t["archiveSha256"]} for t in tier_records],
    }, indent=2))
    return 0


def cmd_verify(args):
    out_dir = os.path.abspath(args.out)
    manifest_path = os.path.join(out_dir, "release-manifest.json")
    if not os.path.isfile(manifest_path):
        print(json.dumps({"ok": False, "errors": ["Missing release-manifest.json in %s" % out_dir]}))
        return 3

    errors = []
    with open(manifest_path, "r", encoding="utf-8") as f:
        doc = json.load(f)

    expected_ver = read_repo_version()
    if doc.get("schemaVersion") != "1.0" or doc.get("protocolVersion") != "1.0":
        errors.append("Invalid schemaVersion or protocolVersion.")
    if doc.get("classicVersion") != CLASSIC_VERSION:
        errors.append("Manifest classicVersion '%s' does not match '%s'." % (doc.get("classicVersion"), CLASSIC_VERSION))
    if doc.get("appVersion") != expected_ver:
        errors.append("Manifest appVersion '%s' does not match canonical VERSION '%s'." % (doc.get("appVersion"), expected_ver))
    if doc.get("license") != "MIT":
        errors.append("Expected MIT license.")

    tiers = doc.get("tiers", [])
    if len(tiers) != 6:
        errors.append("Expected exactly 6 portable tiers, found %d." % len(tiers))

    for t in tiers:
        zpath = os.path.join(out_dir, t["archiveFile"])
        if not os.path.isfile(zpath):
            errors.append("Missing tier archive: %s" % t["archiveFile"])
            continue
        got_sha = sha256_file(zpath)
        got_size = os.path.getsize(zpath)
        if got_sha != t["archiveSha256"]:
            errors.append("Archive SHA-256 mismatch for %s" % t["archiveFile"])
        if got_size != t["archiveBytes"]:
            errors.append("Archive byte size mismatch for %s" % t["archiveFile"])
        with zipfile.ZipFile(zpath, "r") as zf:
            names = set(zf.namelist())
            if t["name"] == "DisplayShot-Classic":
                for forbidden in ("DisplayShot.exe", "DisplayShot.Basic.Cli.exe", "DisplayShot.Eccentric.exe", "DisplayShot.Eccentric.Cli.exe", "DisplayShot.Mcp.exe"):
                    if forbidden in names:
                        errors.append("Classic archive contains forbidden binary: %s" % forbidden)
            if t["name"] == "DisplayShot-Basic-Core":
                for forbidden in ("DisplayShot.Classic.exe", "DisplayShot.Eccentric.exe", "DisplayShot.Eccentric.Cli.exe", "DisplayShot.Basic.Cli.exe", "DisplayShot.Mcp.exe"):
                    if forbidden in names:
                        errors.append("Basic-Core archive contains forbidden binary: %s" % forbidden)
            for fentry in t.get("files", []):
                if fentry["path"] not in names:
                    errors.append("Missing inner file %s in %s" % (fentry["path"], t["archiveFile"]))
                else:
                    data = zf.read(fentry["path"])
                    if hashlib.sha256(data).hexdigest() != fentry["sha256"]:
                        errors.append("Inner file SHA-256 mismatch: %s in %s" % (fentry["path"], t["archiveFile"]))

    bins = doc.get("binaries", {})
    classic_bin = bins.get("DisplayShot.Classic.exe", {})
    if classic_bin.get("appVersion") != CLASSIC_VERSION:
        errors.append("DisplayShot.Classic.exe appVersion must be %s." % CLASSIC_VERSION)
    if classic_bin.get("bytes", 999999999) > V101_BASELINE_BYTES:
        errors.append("DisplayShot.Classic.exe exceeds 168,960 B v1.0.1 baseline gate.")
    basic_bin = bins.get("DisplayShot.exe", {})
    if basic_bin.get("bytes", 999999999) > BASIC_MAX_BYTES:
        errors.append("DisplayShot.exe exceeds 211,200 B regression gate.")
    if os.name != "nt":
        be = doc.get("buildEnvironment", {})
        if be.get("buildKind") != "linux_mono_cross_build" or be.get("windowsHardwareVerified") is not False:
            errors.append("Linux build must honestly declare buildKind='linux_mono_cross_build' and windowsHardwareVerified=false.")

    ok = len(errors) == 0
    print(json.dumps({"ok": ok, "verifiedTiers": len(tiers), "errors": errors}, indent=2))
    return 0 if ok else 3


def main():
    p = argparse.ArgumentParser(description="DisplayShot E-03 6-tier portable packager & release-manifest tool (3 products).")
    p.add_argument("--out", default=os.path.join(ROOT, "dist"), help="Staging output directory (default: dist/)")
    p.add_argument("--pack-dir", action="append", default=[], help="Optional vetted offline pack dir(s) to verify and list")
    p.add_argument("--verify", action="store_true", help="Verify an existing staged dist/ directory against release-manifest.json")
    args = p.parse_args()
    sys.exit(cmd_verify(args) if args.verify else cmd_package(args))


if __name__ == "__main__":
    main()
