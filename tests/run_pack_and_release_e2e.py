#!/usr/bin/env python3
"""
Phase 6 E2E Tests: Offline Pack Tool (P-04) & 6-Tier Release Packager (E-03, 3 Products).
"""

import json
import os
import shutil
import subprocess
import sys
import tempfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
PACK_TOOL = os.path.join(ROOT, "tools", "pack_tool.py")
PKG_TOOL = os.path.join(ROOT, "tools", "package_release.py")
ECC_CLI = os.path.join(ROOT, "bin", "DisplayShot.Eccentric.Cli.exe")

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


def run_py(script, args):
    p = subprocess.run([sys.executable, script] + args, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    doc = None
    try:
        doc = json.loads(p.stdout.strip())
    except Exception:
        pass
    return p.returncode, doc, p.stdout + p.stderr


def main():
    with tempfile.TemporaryDirectory(prefix="ds_pack_rel_") as tmp:
        # 1. Build a real offline translate pack using pack_tool.py (P-04)
        pdir = os.path.join(tmp, "translate_pack")
        os.makedirs(os.path.join(pdir, "data"), exist_ok=True)
        worker_py = os.path.join(pdir, "worker.sh")
        with open(worker_py, "w", encoding="utf-8") as f:
            f.write("#!/usr/bin/env bash\nprintf 'Hola mundo\\n'\n")
        os.chmod(worker_py, 0o755)
        with open(os.path.join(pdir, "LICENSE"), "w", encoding="utf-8") as f:
            f.write("MIT License\n")
        with open(os.path.join(pdir, "data", "en-es.dict"), "w", encoding="utf-8") as f:
            f.write("Hello world=Hola mundo\n")

        rc, doc, raw = run_py(PACK_TOOL, [
            "build",
            "--pack-dir", pdir,
            "--pack-id", "local-translate-test",
            "--capability", "translate",
            "--engine", "offline-dict",
            "--version", "1.0.0",
            "--architecture", "anycpu",
            "--license", "MIT",
            "--executable", "worker.sh",
            "--data-dir", "data",
            "--hash-all-data",
            "--language", "en",
            "--language", "es",
        ])
        check("PK-01 pack_tool.py build generates canonical SHA-256 pack.manifest.json", rc == 0 and doc and doc.get("ok") is True and doc.get("dataFileCount") == 2, raw)

        # 2. Verify via pack_tool.py AND live Eccentric CLI OfflineProviderPack interoperability!
        rc, doc, raw = run_py(PACK_TOOL, ["verify", "--pack-dir", pdir, "--expected-capability", "translate", "--json"])
        cli_p = subprocess.run(
            ["mono", ECC_CLI, "ocr", "translate", "--text", "Hello world", "--to", "es", "--pack-dir", pdir, "--json"],
            cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True
        )
        cli_doc = json.loads(cli_p.stdout.strip()) if cli_p.stdout.strip().startswith("{") else None
        check(
            "PK-02 pack_tool.py verify passes AND Eccentric CLI accepts pack_tool-built manifest live",
            rc == 0 and doc and doc.get("ok") is True and cli_p.returncode == 0 and cli_doc and cli_doc["data"]["translatedText"].strip() == "Hola mundo",
            (raw, cli_p.stdout + cli_p.stderr),
        )

        # 3. Tamper detection (modify data file by 1 byte -> verify must fail)
        with open(os.path.join(pdir, "data", "en-es.dict"), "a", encoding="utf-8") as f:
            f.write("X")
        rc_t, doc_t, raw_t = run_py(PACK_TOOL, ["verify", "--pack-dir", pdir, "--json"])
        check("PK-03 pack_tool.py verify rejects tampered data file SHA-256", rc_t != 0 and doc_t and doc_t.get("ok") is False, raw_t)

        # Restore data file and test path traversal / symlink escape rejection
        with open(os.path.join(pdir, "data", "en-es.dict"), "w", encoding="utf-8") as f:
            f.write("Hello world=Hola mundo\n")
        outside = os.path.join(tmp, "outside.txt")
        with open(outside, "w", encoding="utf-8") as f:
            f.write("escape")
        sym_escape = os.path.join(pdir, "data", "escape_link.txt")
        os.symlink(outside, sym_escape)
        rc_esc, doc_esc, raw_esc = run_py(PACK_TOOL, [
            "build", "--pack-dir", pdir, "--pack-id", "esc", "--capability", "translate",
            "--engine", "e", "--version", "1", "--license", "MIT",
            "--executable", "../outside.txt",
        ])
        rc_sym, doc_sym, raw_sym = run_py(PACK_TOOL, [
            "build", "--pack-dir", pdir, "--pack-id", "esc", "--capability", "translate",
            "--engine", "e", "--version", "1", "--license", "MIT",
            "--executable", "worker.sh", "--data-file", "data/escape_link.txt",
        ])
        check("PK-04 pack_tool.py build rejects '../' traversal and symlink escaping pack root", rc_esc != 0 and rc_sym != 0, (raw_esc, raw_sym))
        os.unlink(sym_escape)

        # 5. Missing LICENSE/NOTICE rejection
        pdir_nolic = os.path.join(tmp, "nolic_pack")
        os.makedirs(pdir_nolic, exist_ok=True)
        shutil.copy2(worker_py, os.path.join(pdir_nolic, "worker.sh"))
        rc_nl, doc_nl, raw_nl = run_py(PACK_TOOL, [
            "build", "--pack-dir", pdir_nolic, "--pack-id", "nolic", "--capability", "translate",
            "--engine", "e", "--version", "1", "--license", "MIT", "--executable", "worker.sh",
        ])
        check("PK-05 pack_tool.py build refuses pack without LICENSE/NOTICE file", rc_nl != 0 and doc_nl and doc_nl.get("ok") is False, raw_nl)

        # 6. Rebuild clean pack, then run package_release.py staging all 6 portable tiers (3 products) + optional pack inventory
        run_py(PACK_TOOL, [
            "build", "--pack-dir", pdir, "--pack-id", "local-translate-test",
            "--capability", "translate", "--engine", "offline-dict", "--version", "1.0.0",
            "--architecture", "anycpu", "--license", "MIT", "--executable", "worker.sh",
            "--data-dir", "data", "--hash-all-data",
        ])
        dist_dir = os.path.join(tmp, "dist_stage")
        rc_pkg, doc_pkg, raw_pkg = run_py(PKG_TOOL, ["--out", dist_dir, "--pack-dir", pdir])
        manifest_file = os.path.join(dist_dir, "release-manifest.json")
        manifest = json.load(open(manifest_file, "r", encoding="utf-8")) if os.path.isfile(manifest_file) else {}
        expected_ver = open(os.path.join(ROOT, "VERSION"), "r", encoding="utf-8").read().strip()
        expected_quad = expected_ver + ".0" if len(expected_ver.split(".")) == 3 else expected_ver
        classic_bin = manifest.get("binaries", {}).get("DisplayShot.Classic.exe", {})
        nextgen_bins = {k: v for k, v in manifest.get("binaries", {}).items() if k != "DisplayShot.Classic.exe"}
        check(
            "REL-01 package_release.py builds 6 portable ZIP tiers (Classic v1.0.1 + Basic/Eccentric v%s) + release-manifest.json" % expected_ver,
            rc_pkg == 0
            and doc_pkg
            and doc_pkg.get("ok") is True
            and doc_pkg.get("classicVersion") == "1.0.1"
            and doc_pkg.get("appVersion") == expected_ver
            and doc_pkg.get("tierCount") == 6
            and manifest.get("classicVersion") == "1.0.1"
            and manifest.get("appVersion") == expected_ver
            and len(manifest.get("tiers", [])) == 6
            and len(manifest.get("binaries", {})) == 6
            and classic_bin.get("assemblyVersion") == "1.0.1.0"
            and classic_bin.get("informationalVersion") == "1.0.1"
            and classic_bin.get("bytes", 999999) <= 168960
            and len(nextgen_bins) == 5
            and all(b.get("assemblyVersion") == expected_quad and b.get("informationalVersion") == expected_ver for b in nextgen_bins.values())
            and manifest.get("capabilityManifests", {}).get("basic", {}).get("edition") == "basic"
            and manifest.get("capabilityManifests", {}).get("basic", {}).get("buildIdentity", {}).get("appVersion") == expected_ver
            and manifest.get("capabilityManifests", {}).get("eccentric", {}).get("edition") == "eccentric"
            and manifest.get("capabilityManifests", {}).get("eccentric", {}).get("buildIdentity", {}).get("appVersion") == expected_ver
            and len(manifest.get("optionalPacks", [])) == 1,
            raw_pkg,
        )

        # 7. Verify staged dist/ directory (Classic & Basic isolation, size gates, honest Linux cross-build flag)
        rc_v, doc_v, raw_v = run_py(PKG_TOOL, ["--verify", "--out", dist_dir])
        be = manifest.get("buildEnvironment", {})
        check(
            "REL-02 package_release.py --verify validates all 6 tiers, Classic/Basic isolation, size gates, and honest Linux cross-build metadata",
            rc_v == 0
            and doc_v
            and doc_v.get("ok") is True
            and doc_v.get("verifiedTiers") == 6
            and be.get("buildKind") == "linux_mono_cross_build"
            and be.get("windowsHardwareVerified") is False
            and classic_bin.get("bytes", 999999) <= 168960
            and manifest.get("binaries", {}).get("DisplayShot.exe", {}).get("bytes", 999999) <= 211200,
            raw_v,
        )

        # 8. Tamper one archive -> package_release.py --verify must fail closed
        basic_zip = os.path.join(dist_dir, "DisplayShot-Basic-Core.zip")
        with open(basic_zip, "ab") as f:
            f.write(b"\x00")
        rc_vt, doc_vt, raw_vt = run_py(PKG_TOOL, ["--verify", "--out", dist_dir])
        check("REL-03 package_release.py --verify rejects tampered tier archive", rc_vt != 0 and doc_vt and doc_vt.get("ok") is False, raw_vt)

        # 9. Cross-check Classic v1.0.1 and all 5 v0.1.0 AssemblyInfo.cs + all 3 Win32 app.manifest files
        ver_mismatches = []
        classic_ai = open(os.path.join(ROOT, "src/Classic/AssemblyInfo.cs"), "r", encoding="utf-8").read()
        if 'AssemblyVersion("1.0.1.0")' not in classic_ai:
            ver_mismatches.append("src/Classic/AssemblyInfo.cs:AssemblyVersion")
        if 'AssemblyFileVersion("1.0.1.0")' not in classic_ai:
            ver_mismatches.append("src/Classic/AssemblyInfo.cs:AssemblyFileVersion")
        if 'AssemblyInformationalVersion("1.0.1")' not in classic_ai:
            ver_mismatches.append("src/Classic/AssemblyInfo.cs:AssemblyInformationalVersion")
        classic_mf = open(os.path.join(ROOT, "src/Classic/app.manifest"), "r", encoding="utf-8").read()
        if 'version="1.0.1.0"' not in classic_mf:
            ver_mismatches.append("src/Classic/app.manifest")

        for rel in (
            "src/Basic/AssemblyInfo.cs",
            "src/BasicCli/AssemblyInfo.cs",
            "src/Eccentric/AssemblyInfo.cs",
            "src/EccentricCli/AssemblyInfo.cs",
            "src/Mcp/AssemblyInfo.cs",
        ):
            txt = open(os.path.join(ROOT, rel), "r", encoding="utf-8").read()
            if ('AssemblyVersion("%s")' % expected_quad) not in txt:
                ver_mismatches.append(rel + ":AssemblyVersion")
            if ('AssemblyFileVersion("%s")' % expected_quad) not in txt:
                ver_mismatches.append(rel + ":AssemblyFileVersion")
            if ('AssemblyInformationalVersion("%s")' % expected_ver) not in txt:
                ver_mismatches.append(rel + ":AssemblyInformationalVersion")
        for rel in ("src/Basic/app.manifest", "src/Eccentric/app.manifest"):
            txt = open(os.path.join(ROOT, rel), "r", encoding="utf-8").read()
            if ('version="%s"' % expected_quad) not in txt:
                ver_mismatches.append(rel)
        check("REL-04 Classic v1.0.1 + canonical VERSION (%s) match all 6 AssemblyInfo.cs & all 3 Win32 app.manifest files" % expected_ver, len(ver_mismatches) == 0, ver_mismatches)

    print("Pack & Release Summary: %d passed, %d failed" % (passed, failed))
    sys.exit(0 if failed == 0 else 1)


if __name__ == "__main__":
    main()
