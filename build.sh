#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT_DIR"

TARGET="${1:-basic}"
MCS_FLAGS=(-nologo -langversion:5 -warnaserror -platform:anycpu -optimize+ -utf8output)

read_manifest() {
    local manifest_file="$1"
    if [[ ! -f "$manifest_file" ]]; then
        echo "ERROR: Missing manifest: $manifest_file" >&2
        exit 1
    fi
    while IFS= read -r line || [[ -n "$line" ]]; do
        line="${line%$'\r'}"
        [[ -z "$line" || "$line" == \#* ]] && continue
        printf '%s\n' "$line"
    done < "$manifest_file"
}

build_gui_target() {
    local manifest_name="$1"
    local out_exe="$2"
    local src_manifest="build/manifests/${manifest_name}.sources"
    local res_manifest="build/manifests/${manifest_name}.resources"
    local rsp_file="bin/${manifest_name}.mono.rsp"

    mkdir -p "$(dirname "$out_exe")"

    {
        printf '%s\n' "${MCS_FLAGS[@]}"
        printf '%s\n' "-target:winexe"
        printf '%s\n' "-win32icon:assets/app.ico"
        printf '%s\n' "-r:System.dll" "-r:System.Core.dll" "-r:System.Drawing.dll" "-r:System.Windows.Forms.dll"
        printf '"-out:%s"\n' "$out_exe"

        while IFS= read -r res_path; do
            if [[ ! -f "$res_path" ]]; then
                echo "ERROR: Missing resource listed in $res_manifest: $res_path" >&2
                exit 1
            fi
            local base_name
            base_name="$(basename "$res_path")"
            printf '"-resource:%s,%s"\n' "$res_path" "$base_name"
        done < <(read_manifest "$res_manifest")

        while IFS= read -r src_path; do
            if [[ ! -f "$src_path" ]]; then
                echo "ERROR: Missing source listed in $src_manifest: $src_path" >&2
                exit 1
            fi
            printf '"%s"\n' "$src_path"
        done < <(read_manifest "$src_manifest")
    } > "$rsp_file"

    mcs @"$rsp_file"
    echo "Built $out_exe"
}

build_cli_target() {
    local manifest_name="$1"
    local out_exe="$2"
    local src_manifest="build/manifests/${manifest_name}.sources"
    local rsp_file="bin/${manifest_name}.mono.rsp"

    mkdir -p "$(dirname "$out_exe")"

    {
        printf '%s\n' "${MCS_FLAGS[@]}"
        printf '%s\n' "-target:exe"
        printf '%s\n' "-r:System.dll" "-r:System.Core.dll" "-r:System.Drawing.dll" "-r:System.Windows.Forms.dll"
        printf '"-out:%s"\n' "$out_exe"

        while IFS= read -r src_path; do
            if [[ ! -f "$src_path" ]]; then
                echo "ERROR: Missing source listed in $src_manifest: $src_path" >&2
                exit 1
            fi
            printf '"%s"\n' "$src_path"
        done < <(read_manifest "$src_manifest")
    } > "$rsp_file"

    mcs @"$rsp_file"
    echo "Built $out_exe"
}

audit_isolation() {
    local stage_dir="/tmp/ds-isolation-audit"
    rm -rf "$stage_dir"
    mkdir -p "$stage_dir/src" "$stage_dir/build/manifests" "$stage_dir/bin"

    cp -R "$ROOT_DIR/src/Common" "$stage_dir/src/Common"
    cp -R "$ROOT_DIR/src/SharedUi" "$stage_dir/src/SharedUi"
    cp -R "$ROOT_DIR/src/Basic" "$stage_dir/src/Basic"
    cp -R "$ROOT_DIR/src/BasicCli" "$stage_dir/src/BasicCli"
    cp -R "$ROOT_DIR/assets" "$stage_dir/assets"
    cp "$ROOT_DIR/build/manifests/basic-gui.sources" "$stage_dir/build/manifests/basic-gui.sources"
    cp "$ROOT_DIR/build/manifests/basic-gui.resources" "$stage_dir/build/manifests/basic-gui.resources"
    cp "$ROOT_DIR/build/manifests/basic-cli.sources" "$stage_dir/build/manifests/basic-cli.sources"

    if [[ -e "$stage_dir/src/Eccentric" || -e "$stage_dir/src/EccentricCli" ]]; then
        echo "ERROR: Eccentric sources must be absent from isolation audit tree" >&2
        exit 1
    fi

    (
        cd "$stage_dir"
        local rsp="$stage_dir/bin/basic-gui.mono.rsp"
        {
            printf '%s\n' "${MCS_FLAGS[@]}"
            printf '%s\n' "-target:winexe"
            printf '%s\n' "-win32icon:assets/app.ico"
            printf '%s\n' "-r:System.dll" "-r:System.Core.dll" "-r:System.Drawing.dll" "-r:System.Windows.Forms.dll"
            printf '"-out:%s"\n' "$stage_dir/bin/DisplayShot.exe"

            while IFS= read -r res_path; do
                local base_name
                base_name="$(basename "$res_path")"
                printf '"-resource:%s,%s"\n' "$res_path" "$base_name"
            done < <(read_manifest "build/manifests/basic-gui.resources")

            while IFS= read -r src_path; do
                printf '"%s"\n' "$src_path"
            done < <(read_manifest "build/manifests/basic-gui.sources")
        } > "$rsp"
        mcs @"$rsp"

        local rsp_cli="$stage_dir/bin/basic-cli.mono.rsp"
        {
            printf '%s\n' "${MCS_FLAGS[@]}"
            printf '%s\n' "-target:exe"
            printf '%s\n' "-r:System.dll" "-r:System.Core.dll" "-r:System.Drawing.dll" "-r:System.Windows.Forms.dll"
            printf '"-out:%s"\n' "$stage_dir/bin/DisplayShot.Basic.Cli.exe"
            while IFS= read -r src_path; do
                printf '"%s"\n' "$src_path"
            done < <(read_manifest "build/manifests/basic-cli.sources")
        } > "$rsp_cli"
        mcs @"$rsp_cli"
    )

    mcs -nologo -langversion:5 -platform:anycpu -optimize+ -utf8output \
        "-out:$stage_dir/InspectPe.exe" "$ROOT_DIR/tools/InspectPe.cs"

    local app_ver
    app_ver="$(tr -d '[:space:]' < "$ROOT_DIR/VERSION")"

    echo "=== Basic GUI Isolation Audit ==="
    mono "$stage_dir/InspectPe.exe" "$stage_dir/bin/DisplayShot.exe" \
        --forbid-type Eccentric \
        --forbid-type System.Net.Sockets \
        --forbid-type HttpListener \
        --forbid-type TcpListener \
        --forbid-type WebClient \
        --forbid-type HttpClient \
        --allow-ref mscorlib,System,System.Core,System.Drawing,System.Windows.Forms \
        --expected-resources "$stage_dir/build/manifests/basic-gui.resources" \
        --expected-version "$app_ver" \
        --max-bytes 211200 \
        --baseline-bytes 168960

    echo "=== Basic CLI Isolation Audit ==="
    mono "$stage_dir/InspectPe.exe" "$stage_dir/bin/DisplayShot.Basic.Cli.exe" \
        --forbid-type Eccentric \
        --forbid-type System.Net.Sockets \
        --forbid-type HttpListener \
        --forbid-type TcpListener \
        --forbid-type WebClient \
        --forbid-type HttpClient \
        --allow-ref mscorlib,System,System.Core,System.Drawing,System.Windows.Forms \
        --expected-version "$app_ver"

    local classic_stage="/tmp/ds-classic-isolation-audit"
    rm -rf "$classic_stage"
    mkdir -p "$classic_stage/src" "$classic_stage/build/manifests" "$classic_stage/bin"
    cp -R "$ROOT_DIR/src/Classic" "$classic_stage/src/Classic"
    cp -R "$ROOT_DIR/assets" "$classic_stage/assets"
    cp "$ROOT_DIR/build/manifests/classic-gui.sources" "$classic_stage/build/manifests/classic-gui.sources"
    cp "$ROOT_DIR/build/manifests/classic-gui.resources" "$classic_stage/build/manifests/classic-gui.resources"

    (
        cd "$classic_stage"
        local rsp_c="$classic_stage/bin/classic-gui.mono.rsp"
        {
            printf '%s\n' "${MCS_FLAGS[@]}"
            printf '%s\n' "-target:winexe"
            printf '%s\n' "-win32icon:assets/app.ico"
            printf '%s\n' "-r:System.dll" "-r:System.Drawing.dll" "-r:System.Windows.Forms.dll"
            printf '"-out:%s"\n' "$classic_stage/bin/DisplayShot.Classic.exe"
            while IFS= read -r res_path; do
                local base_name
                base_name="$(basename "$res_path")"
                printf '"-resource:%s,%s"\n' "$res_path" "$base_name"
            done < <(read_manifest "build/manifests/classic-gui.resources")
            while IFS= read -r src_path; do
                printf '"%s"\n' "$src_path"
            done < <(read_manifest "build/manifests/classic-gui.sources")
        } > "$rsp_c"
        mcs @"$rsp_c"
    )

    echo "=== Classic GUI (v1.0.1) Standalone Isolation Audit ==="
    mono "$stage_dir/InspectPe.exe" "$classic_stage/bin/DisplayShot.Classic.exe" \
        --forbid-type Eccentric \
        --forbid-type DisplayShot.Common \
        --forbid-type BasicCaptureHandoff \
        --forbid-type System.Net.Sockets \
        --forbid-type HttpListener \
        --forbid-type TcpListener \
        --forbid-type WebClient \
        --forbid-type HttpClient \
        --allow-ref mscorlib,System,System.Core,System.Drawing,System.Windows.Forms \
        --expected-resources "$classic_stage/build/manifests/classic-gui.resources" \
        --expected-version "1.0.1" \
        --max-bytes 168960 \
        --baseline-bytes 168960
}

case "$TARGET" in
    classic)
        build_gui_target "classic-gui" "bin/DisplayShot.Classic.exe"
        ;;
    basic)
        build_gui_target "basic-gui" "bin/DisplayShot.exe"
        ;;
    eccentric)
        build_gui_target "eccentric-gui" "bin/DisplayShot.Eccentric.exe"
        ;;
    basic-cli)
        build_cli_target "basic-cli" "bin/DisplayShot.Basic.Cli.exe"
        ;;
    eccentric-cli)
        build_cli_target "eccentric-cli" "bin/DisplayShot.Eccentric.Cli.exe"
        ;;
    mcp)
        build_cli_target "mcp" "bin/DisplayShot.Mcp.exe"
        ;;
    agent)
        build_cli_target "basic-cli" "bin/DisplayShot.Basic.Cli.exe"
        build_cli_target "eccentric-cli" "bin/DisplayShot.Eccentric.Cli.exe"
        if [[ -f "build/manifests/mcp.sources" ]]; then
            build_cli_target "mcp" "bin/DisplayShot.Mcp.exe"
        fi
        ;;
    all)
        build_gui_target "classic-gui" "bin/DisplayShot.Classic.exe"
        build_gui_target "basic-gui" "bin/DisplayShot.exe"
        build_gui_target "eccentric-gui" "bin/DisplayShot.Eccentric.exe"
        build_cli_target "basic-cli" "bin/DisplayShot.Basic.Cli.exe"
        build_cli_target "eccentric-cli" "bin/DisplayShot.Eccentric.Cli.exe"
        if [[ -f "build/manifests/mcp.sources" ]]; then
            build_cli_target "mcp" "bin/DisplayShot.Mcp.exe"
        fi
        ;;
    audit-isolation)
        audit_isolation
        ;;
    *)
        echo "Unknown target: $TARGET" >&2
        echo "Usage: ./build.sh [classic|basic|eccentric|basic-cli|eccentric-cli|mcp|agent|all|audit-isolation]" >&2
        exit 1
        ;;
esac
