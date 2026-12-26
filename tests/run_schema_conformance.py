#!/usr/bin/env python3
"""
Zero-dependency JSON Schema Draft 2020-12 conformance validator (G4, Section 5.5).
Validates live outputs of DisplayShot.Basic.Cli.exe, DisplayShot.Eccentric.Cli.exe,
saved .dsproj.json manifests, capabilities manifests, artifact receipts, and plan/spec fixtures
directly against docs/automation/schema/v1/*.json.
"""
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SCHEMA_DIR = os.path.join(REPO, "docs", "automation", "schema", "v1")
FIXTURES = os.path.join(REPO, "tests", "fixtures", "generated")
BASIC_CLI = os.path.join(REPO, "bin", "DisplayShot.Basic.Cli.exe")
ECC_CLI = os.path.join(REPO, "bin", "DisplayShot.Eccentric.Cli.exe")

passed = 0
failed = 0
_SCHEMA_CACHE = {}


def check(name, cond, detail=""):
    global passed, failed
    if cond:
        passed += 1
        print("PASS: %s" % name)
    else:
        failed += 1
        print("FAIL: %s -- %s" % (name, detail))


def load_schema(filename):
    if filename not in _SCHEMA_CACHE:
        with open(os.path.join(SCHEMA_DIR, filename), "r", encoding="utf-8") as f:
            _SCHEMA_CACHE[filename] = json.load(f)
    return _SCHEMA_CACHE[filename]


def resolve_ref(ref, root_schema, current_file):
    if "#" in ref:
        file_part, ptr_part = ref.split("#", 1)
    else:
        file_part, ptr_part = ref, ""
    target_file = file_part if file_part else current_file
    target_root = load_schema(target_file) if file_part else root_schema
    node = target_root
    if ptr_part:
        for seg in ptr_part.lstrip("/").split("/"):
            seg = seg.replace("~1", "/").replace("~0", "~")
            node = node[seg]
    return node, target_root, target_file


def check_json_type(val, expected):
    if isinstance(expected, list):
        return any(check_json_type(val, t) for t in expected)
    if expected == "null":
        return val is None
    if expected == "boolean":
        return isinstance(val, bool)
    if expected == "integer":
        return isinstance(val, int) and not isinstance(val, bool)
    if expected == "number":
        return (isinstance(val, (int, float)) and not isinstance(val, bool))
    if expected == "string":
        return isinstance(val, str)
    if expected == "array":
        return isinstance(val, list)
    if expected == "object":
        return isinstance(val, dict)
    return True


def validate(instance, schema, root_schema=None, current_file="", path="$"):
    if root_schema is None:
        root_schema = schema
    errors = []

    if "$ref" in schema:
        ref_node, ref_root, ref_file = resolve_ref(schema["$ref"], root_schema, current_file)
        errors.extend(validate(instance, ref_node, ref_root, ref_file, path))

    if "allOf" in schema:
        for sub in schema["allOf"]:
            errors.extend(validate(instance, sub, root_schema, current_file, path))

    if "oneOf" in schema:
        matches = 0
        sub_errs = []
        for sub in schema["oneOf"]:
            e = validate(instance, sub, root_schema, current_file, path)
            if not e:
                matches += 1
            else:
                sub_errs.append(e[0])
        if matches != 1:
            errors.append("%s: expected exactly 1 oneOf match, got %d (%s)" % (path, matches, "; ".join(sub_errs[:2])))

    if "anyOf" in schema:
        ok_any = False
        for sub in schema["anyOf"]:
            if not validate(instance, sub, root_schema, current_file, path):
                ok_any = True
                break
        if not ok_any:
            errors.append("%s: failed anyOf constraint" % path)

    if "const" in schema:
        if instance != schema["const"] or type(instance) is not type(schema["const"]):
            errors.append("%s: expected const %r, got %r" % (path, schema["const"], instance))

    if "enum" in schema:
        if instance not in schema["enum"]:
            errors.append("%s: value %r not in enum %r" % (path, instance, schema["enum"]))

    if "type" in schema:
        if not check_json_type(instance, schema["type"]):
            errors.append("%s: expected type %r, got %s (%r)" % (path, schema["type"], type(instance).__name__, instance))
            return errors

    if isinstance(instance, str):
        if "minLength" in schema and len(instance) < schema["minLength"]:
            errors.append("%s: string shorter than minLength %d" % (path, schema["minLength"]))
        if "maxLength" in schema and len(instance) > schema["maxLength"]:
            errors.append("%s: string longer than maxLength %d" % (path, schema["maxLength"]))
        if "pattern" in schema:
            if re.search(schema["pattern"], instance) is None:
                errors.append("%s: string %r does not match pattern %r" % (path, instance, schema["pattern"]))

    if isinstance(instance, (int, float)) and not isinstance(instance, bool):
        if "minimum" in schema and instance < schema["minimum"]:
            errors.append("%s: %r < minimum %r" % (path, instance, schema["minimum"]))
        if "maximum" in schema and instance > schema["maximum"]:
            errors.append("%s: %r > maximum %r" % (path, instance, schema["maximum"]))
        if "exclusiveMinimum" in schema and instance <= schema["exclusiveMinimum"]:
            errors.append("%s: %r <= exclusiveMinimum %r" % (path, instance, schema["exclusiveMinimum"]))

    if isinstance(instance, list):
        if "minItems" in schema and len(instance) < schema["minItems"]:
            errors.append("%s: len %d < minItems %d" % (path, len(instance), schema["minItems"]))
        if "maxItems" in schema and len(instance) > schema["maxItems"]:
            errors.append("%s: len %d > maxItems %d" % (path, len(instance), schema["maxItems"]))
        if schema.get("uniqueItems"):
            seen = set()
            for item in instance:
                key = json.dumps(item, sort_keys=True)
                if key in seen:
                    errors.append("%s: duplicate item in uniqueItems array" % path)
                    break
                seen.add(key)
        if "items" in schema and isinstance(schema["items"], dict):
            for idx, item in enumerate(instance):
                errors.extend(validate(item, schema["items"], root_schema, current_file, "%s[%d]" % (path, idx)))

    if isinstance(instance, dict):
        for req in schema.get("required", []):
            if req not in instance:
                errors.append("%s: missing required property %r" % (path, req))
        props = schema.get("properties", {})
        addl = schema.get("additionalProperties", True)
        for k, v in instance.items():
            if k in props:
                errors.extend(validate(v, props[k], root_schema, current_file, "%s.%s" % (path, k)))
            elif addl is False:
                errors.append("%s: unexpected additionalProperty %r" % (path, k))
            elif isinstance(addl, dict):
                errors.extend(validate(v, addl, root_schema, current_file, "%s.%s" % (path, k)))

    return errors


def run_cli(exe, args):
    p = subprocess.run(["mono", exe] + args, capture_output=True, text=True, timeout=30)
    return p.returncode, json.loads(p.stdout.strip())


def main():
    tmp = tempfile.mkdtemp(prefix="ds-schema-conf-")
    try:
        # 1. Verify all 8 schema files parse cleanly as JSON
        schema_files = [
            "annotation-plan.schema.json",
            "artifact-receipt.schema.json",
            "capabilities.schema.json",
            "compose-spec.schema.json",
            "envelope-request.schema.json",
            "envelope-response.schema.json",
            "project-manifest.schema.json",
            "exit-codes.json",
        ]
        all_loaded = all(isinstance(load_schema(sf), dict) for sf in schema_files)
        check("SCH-01 all 8 v1 schema/contract files parse cleanly", all_loaded)

        env_schema = load_schema("envelope-response.schema.json")
        cap_schema = load_schema("capabilities.schema.json")
        plan_schema = load_schema("annotation-plan.schema.json")
        comp_schema = load_schema("compose-spec.schema.json")
        proj_schema = load_schema("project-manifest.schema.json")
        exit_codes = load_schema("exit-codes.json")

        # 2. Validate generated plan & compose fixtures against schemas
        for fn, sc, label in [
            (os.path.join(FIXTURES, "plans", "basic_valid_plan.json"), plan_schema, "SCH-02 basic_valid_plan conforms to annotation-plan.schema.json"),
            (os.path.join(FIXTURES, "plans", "eccentric_valid_plan.json"), plan_schema, "SCH-03 eccentric_valid_plan conforms to annotation-plan.schema.json"),
            (os.path.join(FIXTURES, "plans", "compose_valid_spec.json"), comp_schema, "SCH-04 compose_valid_spec conforms to compose-spec.schema.json"),
        ]:
            if os.path.isfile(fn):
                with open(fn, "r", encoding="utf-8") as f:
                    obj = json.load(f)
                errs = validate(obj, sc, sc, os.path.basename(fn))
                check(label, len(errs) == 0, "; ".join(errs[:5]))

        # 3. Validate live Basic CLI capabilities & envelope
        rc, basic_cap = run_cli(BASIC_CLI, ["system", "capabilities", "--json"])
        e1 = validate(basic_cap, env_schema, env_schema, "envelope-response.schema.json")
        e2 = validate(basic_cap["data"], cap_schema, cap_schema, "capabilities.schema.json")
        check("SCH-05 Basic CLI system.capabilities conforms to envelope-response & capabilities schemas",
              rc == 0 and not e1 and not e2, "; ".join((e1 + e2)[:5]))

        # 4. Validate live Eccentric CLI capabilities & envelope
        rc, ecc_cap = run_cli(ECC_CLI, ["system", "capabilities", "--json"])
        e1 = validate(ecc_cap, env_schema, env_schema, "envelope-response.schema.json")
        e2 = validate(ecc_cap["data"], cap_schema, cap_schema, "capabilities.schema.json")
        check("SCH-06 Eccentric CLI system.capabilities conforms to envelope-response & capabilities schemas",
              rc == 0 and not e1 and not e2, "; ".join((e1 + e2)[:5]))

        # 5. Validate live image.render envelope + artifact receipt
        grid = os.path.join(tmp, "color_grid.png")
        shutil.copy2(os.path.join(FIXTURES, "geometry", "color_grid.png"), grid)
        plan = os.path.join(tmp, "basic_plan.json")
        shutil.copy2(os.path.join(FIXTURES, "plans", "basic_valid_plan.json"), plan)
        out_png = os.path.join(tmp, "rendered.png")
        rc, ren_resp = run_cli(BASIC_CLI, ["image", "render", "--workspace", tmp, "--input", grid, "--plan", plan, "--output", out_png, "--json"])
        errs = validate(ren_resp, env_schema, env_schema, "envelope-response.schema.json")
        check("SCH-07 Basic image.render response & artifact receipt conform to v1 schemas",
              rc == 0 and len(ren_resp["artifacts"]) == 1 and not errs, "; ".join(errs[:5]))

        # 6. Validate Eccentric image.compose response & artifact receipt
        comp_out = os.path.join(tmp, "composed.png")
        rc, comp_resp = run_cli(ECC_CLI, ["image", "compose", "--workspace", tmp, "--input", grid, "--rounded", "12", "--padding", "16", "--background", "displayshot_grape", "--output", comp_out, "--json"])
        errs = validate(comp_resp, env_schema, env_schema, "envelope-response.schema.json")
        check("SCH-08 Eccentric image.compose response & artifact receipt conform to v1 schemas",
              rc == 0 and len(comp_resp["artifacts"]) == 1 and not errs, "; ".join(errs[:5]))

        # 7. Validate saved .dsproj.json project manifest created by CLI
        proj_path = os.path.join(tmp, "schema_test.dsproj.json")
        rc, p_resp = run_cli(BASIC_CLI, ["project", "create", "--workspace", tmp, "--project", proj_path, "--input", grid, "--json"])
        with open(proj_path, "r", encoding="utf-8") as f:
            proj_obj = json.load(f)
        errs_env = validate(p_resp, env_schema, env_schema, "envelope-response.schema.json")
        errs_proj = validate(proj_obj, proj_schema, proj_schema, "project-manifest.schema.json")
        check("SCH-09 Saved .dsproj.json conforms strictly to project-manifest.schema.json",
              rc == 0 and not errs_env and not errs_proj, "; ".join((errs_env + errs_proj)[:5]))

        # 8. Validate error envelopes & exit code table alignment (exit 2, 3, 7, 11)
        code_map = {str(e["exitCode"]): e["aliases"] for e in exit_codes["exitCodes"]}
        error_cases = [
            ("SCH-10 exit 2 INVALID_ARGUMENT envelope conforms", BASIC_CLI, ["unknown", "cmd", "--json"], 2),
            ("SCH-11 exit 3 UNSUPPORTED_FEATURE envelope conforms", BASIC_CLI, ["ocr", "extract", "--json"], 3),
            ("SCH-12 exit 7 IO_ERROR envelope conforms", BASIC_CLI, ["image", "inspect", "--workspace", tmp, "--input", os.path.join(tmp, "missing.png"), "--json"], 7),
            ("SCH-13 exit 11 EDITION_MISMATCH envelope conforms", BASIC_CLI, ["--edition", "eccentric", "system", "version", "--json"], 11),
        ]
        for label, cli, args, expected_rc in error_cases:
            rc, resp = run_cli(cli, args)
            errs = validate(resp, env_schema, env_schema, "envelope-response.schema.json")
            allowed = code_map.get(str(expected_rc), [])
            check(label, rc == expected_rc and resp["ok"] is False and resp["code"] in allowed and not errs,
                  (rc, resp.get("code"), allowed, errs[:3]))

    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    print("Schema Conformance Summary: %d passed, %d failed" % (passed, failed))
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
