#!/usr/bin/env python3
"""
DisplayShot Offline Provider Pack Builder & Verifier (P-04, R-15).

Builds, verifies, and inspects vetted offline provider packs containing
`pack.manifest.json` compatible with `DisplayShot.Eccentric.Core.OfflineProviderPack`.

Strict invariants:
- No network access, no arbitrary PATH search, no plugin scripts.
- Executable, data directory, data files, and license/notice files MUST reside
  strictly inside `pack_dir` (no `..` traversal, no symlink escape).
- Exact lowercase hex SHA-256 hashes recorded and verified for executable and
  every declared data file.
- Strict duplicate-key JSON rejection on verification.
"""

import argparse
import hashlib
import json
import os
import shutil
import sys

ALLOWED_CAPABILITIES = ("ocr_text", "barcode", "ocr_formula", "media_mp4", "translate")
ALLOWED_ARCHITECTURES = ("x64", "x86", "anycpu")


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def resolve_contained(pack_root_real, rel_path):
    if not rel_path or os.path.isabs(rel_path):
        raise ValueError("Path must be relative and non-empty: %r" % (rel_path,))
    norm_rel = rel_path.replace("\\", "/")
    parts = [p for p in norm_rel.split("/") if p not in ("", ".")]
    if ".." in parts:
        raise ValueError("Path traversal '..' is forbidden: %r" % (rel_path,))
    joined = os.path.join(pack_root_real, *parts)
    resolved = os.path.realpath(joined)
    try:
        common = os.path.commonpath([pack_root_real, resolved])
    except ValueError:
        raise ValueError("Path escapes pack root: %r" % (rel_path,))
    if common != pack_root_real:
        raise ValueError("Path escapes pack root (symlink or boundary): %r" % (rel_path,))
    return resolved, "/".join(parts)


def strict_json_loads(raw_text):
    def no_dups(pairs):
        obj = {}
        for k, v in pairs:
            if k in obj:
                raise ValueError("Duplicate JSON key: %r" % (k,))
            obj[k] = v
        return obj

    return json.loads(raw_text, object_pairs_hook=no_dups)


def find_default_notice_file(pack_root_real):
    for name in ("LICENSE", "LICENSE.txt", "LICENSE.md", "NOTICE", "NOTICE.txt", "COPYING"):
        p = os.path.join(pack_root_real, name)
        if os.path.isfile(p) and not os.path.islink(p):
            return name
    return None


def cmd_build(args):
    pack_root_real = os.path.realpath(args.pack_dir)
    if not os.path.isdir(pack_root_real):
        print(json.dumps({"ok": False, "error": "Pack directory does not exist: %s" % args.pack_dir}))
        return 2

    if args.capability not in ALLOWED_CAPABILITIES:
        print(json.dumps({"ok": False, "error": "Unsupported capability %r (allowed: %s)" % (args.capability, ", ".join(ALLOWED_CAPABILITIES))}))
        return 2
    if args.architecture not in ALLOWED_ARCHITECTURES:
        print(json.dumps({"ok": False, "error": "Unsupported architecture %r (allowed: %s)" % (args.architecture, ", ".join(ALLOWED_ARCHITECTURES))}))
        return 2
    if not args.license or not args.license.strip():
        print(json.dumps({"ok": False, "error": "Non-empty --license SPDX identifier is required."}))
        return 2

    try:
        exe_abs, exe_rel = resolve_contained(pack_root_real, args.executable)
    except ValueError as e:
        print(json.dumps({"ok": False, "error": str(e)}))
        return 2

    if args.copy_exe:
        src_exe = os.path.realpath(args.copy_exe)
        if not os.path.isfile(src_exe):
            print(json.dumps({"ok": False, "error": "--copy-exe source not found: %s" % args.copy_exe}))
            return 2
        os.makedirs(os.path.dirname(exe_abs), exist_ok=True)
        shutil.copy2(src_exe, exe_abs)

    if not os.path.isfile(exe_abs):
        print(json.dumps({"ok": False, "error": "Executable file not found inside pack root: %s" % exe_rel}))
        return 2

    data_dir_rel = None
    data_dir_abs = None
    if args.data_dir:
        try:
            data_dir_abs, data_dir_rel = resolve_contained(pack_root_real, args.data_dir)
        except ValueError as e:
            print(json.dumps({"ok": False, "error": str(e)}))
            return 2
        if not os.path.isdir(data_dir_abs):
            print(json.dumps({"ok": False, "error": "Data directory not found inside pack root: %s" % data_dir_rel}))
            return 2

    # Verify license / notice file presence inside pack root
    notice_rel = args.license_file or find_default_notice_file(pack_root_real)
    if not notice_rel:
        print(json.dumps({"ok": False, "error": "Missing LICENSE/NOTICE file inside pack root (pass --license-file or add LICENSE/NOTICE)."}))
        return 2
    try:
        notice_abs, notice_rel = resolve_contained(pack_root_real, notice_rel)
    except ValueError as e:
        print(json.dumps({"ok": False, "error": str(e)}))
        return 2
    if not os.path.isfile(notice_abs):
        print(json.dumps({"ok": False, "error": "License/notice file not found inside pack root: %s" % notice_rel}))
        return 2

    # Collect unique data files (including notice file so runtime OfflineProviderPack verifies it too)
    rel_data_files = []
    seen = set()

    def add_rel_file(rpath):
        abs_p, norm_r = resolve_contained(pack_root_real, rpath)
        if not os.path.isfile(abs_p):
            raise ValueError("Data file not found inside pack root: %s" % norm_r)
        if norm_r not in seen:
            seen.add(norm_r)
            rel_data_files.append((norm_r, abs_p))

    try:
        add_rel_file(notice_rel)
        for df in (args.data_file or []):
            add_rel_file(df)
        if args.hash_all_data and data_dir_abs:
            for dirpath, dirnames, filenames in os.walk(data_dir_abs):
                dirnames.sort()
                for fn in sorted(filenames):
                    full = os.path.join(dirpath, fn)
                    rel = os.path.relpath(full, pack_root_real).replace("\\", "/")
                    add_rel_file(rel)
    except ValueError as e:
        print(json.dumps({"ok": False, "error": str(e)}))
        return 2

    data_entries = []
    for norm_r, abs_p in rel_data_files:
        data_entries.append({
            "path": norm_r,
            "sha256": sha256_file(abs_p),
            "bytes": os.path.getsize(abs_p),
        })

    manifest = {
        "schemaVersion": "1.0",
        "protocolMajor": 1,
        "packId": args.pack_id,
        "capability": args.capability,
        "engine": args.engine,
        "version": args.version,
        "architecture": args.architecture,
        "license": args.license.strip(),
        "noticeFile": notice_rel,
        "executable": exe_rel,
        "executableSha256": sha256_file(exe_abs),
        "executableBytes": os.path.getsize(exe_abs),
    }
    if data_dir_rel:
        manifest["dataDir"] = data_dir_rel
    if args.language:
        manifest["languages"] = list(args.language)
    manifest["dataFiles"] = data_entries

    manifest_path = os.path.join(pack_root_real, "pack.manifest.json")
    tmp_path = manifest_path + ".tmp"
    with open(tmp_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, indent=2)
        f.write("\n")
    os.replace(tmp_path, manifest_path)

    print(json.dumps({
        "ok": True,
        "manifestPath": manifest_path,
        "packId": manifest["packId"],
        "capability": manifest["capability"],
        "executableSha256": manifest["executableSha256"],
        "dataFileCount": len(data_entries),
    }))
    return 0


def verify_pack_dir(pack_dir, expected_capability=None, expected_arch=None):
    errors = []
    pack_root_real = os.path.realpath(pack_dir)
    if not os.path.isdir(pack_root_real):
        return False, None, ["Pack directory does not exist: %s" % pack_dir]

    manifest_path = os.path.join(pack_root_real, "pack.manifest.json")
    if not os.path.isfile(manifest_path):
        return False, None, ["Missing pack.manifest.json in %s" % pack_root_real]

    try:
        with open(manifest_path, "r", encoding="utf-8") as f:
            doc = strict_json_loads(f.read())
    except Exception as e:
        return False, None, ["Failed to parse pack.manifest.json strictly: %s" % e]

    if not isinstance(doc, dict):
        return False, None, ["pack.manifest.json root must be a JSON object."]

    if doc.get("schemaVersion") != "1.0" or doc.get("protocolMajor") != 1:
        errors.append("Unsupported schemaVersion/protocolMajor (expected 1.0 / 1).")

    cap = doc.get("capability", "")
    if cap not in ALLOWED_CAPABILITIES:
        errors.append("Unsupported capability: %r" % (cap,))
    if expected_capability and cap != expected_capability:
        errors.append("Capability mismatch: got %r, expected %r." % (cap, expected_capability))

    arch = doc.get("architecture", "")
    if arch not in ALLOWED_ARCHITECTURES:
        errors.append("Unsupported architecture: %r" % (arch,))
    if expected_arch and arch != "anycpu" and arch != expected_arch:
        errors.append("Architecture mismatch: got %r, expected %r." % (arch, expected_arch))

    lic = doc.get("license", "")
    if not isinstance(lic, str) or not lic.strip():
        errors.append("Missing or empty 'license' field.")

    notice_rel = doc.get("noticeFile") or find_default_notice_file(pack_root_real)
    if not notice_rel:
        errors.append("No LICENSE/NOTICE file present inside pack root.")
    else:
        try:
            notice_abs, _ = resolve_contained(pack_root_real, notice_rel)
            if not os.path.isfile(notice_abs):
                errors.append("Declared noticeFile missing: %s" % notice_rel)
        except ValueError as e:
            errors.append("Invalid noticeFile: %s" % e)

    exe_rel = doc.get("executable", "")
    exe_sha = doc.get("executableSha256", "")
    if not exe_rel or not exe_sha:
        errors.append("Missing 'executable' or 'executableSha256'.")
    else:
        try:
            exe_abs, _ = resolve_contained(pack_root_real, exe_rel)
            if not os.path.isfile(exe_abs):
                errors.append("Executable file missing: %s" % exe_rel)
            else:
                got = sha256_file(exe_abs)
                if got.lower() != exe_sha.strip().lower():
                    errors.append("Executable SHA-256 mismatch (expected %s, got %s)." % (exe_sha, got))
        except ValueError as e:
            errors.append("Executable path rejected: %s" % e)

    data_dir = doc.get("dataDir")
    if data_dir:
        try:
            dd_abs, _ = resolve_contained(pack_root_real, data_dir)
            if not os.path.isdir(dd_abs):
                errors.append("Declared dataDir missing: %s" % data_dir)
        except ValueError as e:
            errors.append("dataDir rejected: %s" % e)

    data_files = doc.get("dataFiles", [])
    if not isinstance(data_files, list):
        errors.append("'dataFiles' must be a list.")
    else:
        for idx, entry in enumerate(data_files):
            if not isinstance(entry, dict):
                errors.append("dataFiles[%d] is not an object." % idx)
                continue
            rel = entry.get("path", "")
            exp_sha = entry.get("sha256", "")
            if not rel or not exp_sha:
                errors.append("dataFiles[%d] missing path or sha256." % idx)
                continue
            try:
                f_abs, _ = resolve_contained(pack_root_real, rel)
                if not os.path.isfile(f_abs):
                    errors.append("Declared data file missing: %s" % rel)
                else:
                    got = sha256_file(f_abs)
                    if got.lower() != exp_sha.strip().lower():
                        errors.append("Data file SHA-256 mismatch for %s (expected %s, got %s)." % (rel, exp_sha, got))
            except ValueError as e:
                errors.append("Data file path rejected (%s): %s" % (rel, e))

    return len(errors) == 0, doc, errors


def cmd_verify(args):
    ok, doc, errors = verify_pack_dir(args.pack_dir, args.expected_capability, args.expected_arch)
    out = {
        "ok": ok,
        "packDir": os.path.realpath(args.pack_dir),
        "packId": doc.get("packId") if doc else None,
        "capability": doc.get("capability") if doc else None,
        "engine": doc.get("engine") if doc else None,
        "version": doc.get("version") if doc else None,
        "architecture": doc.get("architecture") if doc else None,
        "license": doc.get("license") if doc else None,
        "dataFileCount": len(doc.get("dataFiles", [])) if doc and isinstance(doc.get("dataFiles"), list) else 0,
        "errors": errors,
    }
    print(json.dumps(out, indent=2 if not args.json else None))
    return 0 if ok else 3


def cmd_inspect(args):
    ok, doc, errors = verify_pack_dir(args.pack_dir)
    out = {
        "verified": ok,
        "manifest": doc,
        "errors": errors,
    }
    print(json.dumps(out, indent=2))
    return 0 if ok else 3


def main():
    p = argparse.ArgumentParser(description="DisplayShot offline provider pack builder & verifier (P-04).")
    sub = p.add_subparsers(dest="cmd", required=True)

    pb = sub.add_parser("build", help="Build a vetted SHA-256 pack.manifest.json inside pack-dir.")
    pb.add_argument("--pack-dir", required=True)
    pb.add_argument("--pack-id", required=True)
    pb.add_argument("--capability", required=True, choices=ALLOWED_CAPABILITIES)
    pb.add_argument("--engine", required=True)
    pb.add_argument("--version", required=True)
    pb.add_argument("--architecture", default="x64", choices=ALLOWED_ARCHITECTURES)
    pb.add_argument("--license", required=True)
    pb.add_argument("--license-file", default=None, help="Relative path to LICENSE/NOTICE inside pack-dir")
    pb.add_argument("--executable", required=True, help="Relative path to executable inside pack-dir")
    pb.add_argument("--copy-exe", default=None, help="Optional host binary to copy into --executable before hashing")
    pb.add_argument("--data-dir", default=None, help="Optional relative data directory inside pack-dir")
    pb.add_argument("--data-file", action="append", default=[], help="Relative data file(s) inside pack-dir to hash")
    pb.add_argument("--hash-all-data", action="store_true", help="Hash every file under --data-dir")
    pb.add_argument("--language", action="append", default=[], help="Language code(s) provided by the pack")
    pb.set_defaults(func=cmd_build)

    pv = sub.add_parser("verify", help="Verify pack.manifest.json schema, containment, notices, and SHA-256 hashes.")
    pv.add_argument("--pack-dir", required=True)
    pv.add_argument("--expected-capability", default=None)
    pv.add_argument("--expected-arch", default=None)
    pv.add_argument("--json", action="store_true")
    pv.set_defaults(func=cmd_verify)

    pi = sub.add_parser("inspect", help="Inspect and verify a pack manifest.")
    pi.add_argument("--pack-dir", required=True)
    pi.set_defaults(func=cmd_inspect)

    args = p.parse_args()
    sys.exit(args.func(args))


if __name__ == "__main__":
    main()
