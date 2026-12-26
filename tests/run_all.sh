#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/.."
cd "$ROOT_DIR"

echo "=== 1. Regenerating Deterministic Synthetic Fixtures ==="
python3 tests/fixtures/generate_fixtures.py --out tests/fixtures/generated

echo "=== 2. Building All 6 Targets Across 3 Products (strict C# 5 -langversion:5 -warnaserror) ==="
./build.sh all

echo "=== 3. Running Basic & Classic Edition Isolation Audits ==="
./build.sh audit-isolation

echo "=== 4. Running Zero-Network & Version PE Audit Across All 6 Binaries ==="
APP_VER="$(tr -d '[:space:]' < VERSION)"
mcs -nologo -langversion:5 -optimize+ -out:/tmp/InspectPe.exe tools/InspectPe.cs
echo "--- Auditing bin/DisplayShot.Classic.exe (expected v1.0.1) ---"
mono /tmp/InspectPe.exe "bin/DisplayShot.Classic.exe" \
    --expected-version "1.0.1" \
    --forbid-type Eccentric \
    --forbid-type DisplayShot.Common \
    --forbid-type System.Net.Sockets \
    --forbid-type HttpListener \
    --forbid-type TcpListener \
    --forbid-type WebClient \
    --forbid-type HttpClient
for exe in bin/DisplayShot.exe bin/DisplayShot.Basic.Cli.exe bin/DisplayShot.Eccentric.exe bin/DisplayShot.Eccentric.Cli.exe bin/DisplayShot.Mcp.exe; do
    echo "--- Auditing $exe (expected v$APP_VER) ---"
    mono /tmp/InspectPe.exe "$exe" \
        --expected-version "$APP_VER" \
        --forbid-type System.Net.Sockets \
        --forbid-type HttpListener \
        --forbid-type TcpListener \
        --forbid-type WebClient \
        --forbid-type HttpClient
done

echo "=== 5. Running M1 Unit Tests ==="
mcs -nologo -langversion:5 -warnaserror -out:/tmp/M1Tests.exe \
    -r:System.dll -r:System.Core.dll -r:System.Drawing.dll \
    src/Common/EditionIdentity.cs src/Common/Geometry.cs src/Common/IniFile.cs src/Common/PathSafety.cs \
    src/Eccentric/Core/EccentricTheme.cs src/Eccentric/Core/EccentricSettings.cs tests/M1Tests.cs
mono /tmp/M1Tests.exe

echo "=== 6. Running M2 CLI E2E Tests ==="
python3 tests/run_m2_cli_e2e.py

echo "=== 7. Running M3 Renderer / Document / Pin / History / Live Pipe Tests ==="
mcs -nologo -langversion:5 -warnaserror -main:DisplayShot.Tests.M3Tests -out:/tmp/M3Tests.exe \
    -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
    src/Common/*.cs src/SharedUi/*.cs src/Eccentric/Core/*.cs src/Eccentric/Ui/*.cs tests/M3Tests.cs
mono /tmp/M3Tests.exe "$ROOT_DIR"

echo "=== 8. Running M4 Beautify / Compose / Settings / Diagnostics E2E Tests ==="
python3 tests/run_m4_e2e.py

echo "=== 9. Running M5 Vertical / Horizontal / Sticky / Ambiguity Scroll E2E Tests ==="
python3 tests/run_m5_e2e.py

echo "=== 10. Running M6 Offline OCR / Table / Formula / Redact / Barcode E2E Tests ==="
python3 tests/run_m6_e2e.py

echo "=== 11. Running M7 Pure MIT GIF89a / MP4 / Trim / Convert E2E Tests ==="
python3 tests/run_m7_e2e.py

echo "=== 12. Running M8 Optional MCP Stdio Protocol E2E Tests ==="
python3 tests/run_m8_mcp_e2e.py

echo "=== 13. Running P3 & Native Interop Fallback Unit Tests ==="
mcs -nologo -langversion:5 -warnaserror -main:DisplayShot.Tests.P3Tests -out:/tmp/P3Tests.exe \
    -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
    src/Common/*.cs src/Eccentric/Core/*.cs tests/P3Tests.cs
mono /tmp/P3Tests.exe

echo "=== 14. Running P3-01..P3-06 End-to-End Tests ==="
python3 tests/run_p3_e2e.py

echo "=== 15. Running JSON Schema Draft 2020-12 Conformance Suite ==="
python3 tests/run_schema_conformance.py

echo "=== 16. Running Separate Held-Out Evaluation & Quantitative Benchmark Suite ==="
python3 tests/run_heldout_benchmarks.py

echo "=== 17. Running Adversarial, Basic/Eccentric Parity & Live MCP EOF Revocation Suite ==="
python3 tests/run_adversarial_suite.py

echo "=== 18. Running P-04 Offline Pack Tool & E-03 6-Tier Release Packager E2E Tests ==="
python3 tests/run_pack_and_release_e2e.py

echo "=== 19. Running Design Engineering, WCAG 2.1 AA/AAA Contrast, Asset & DPI Layout Audit ==="
python3 tests/run_design_audit.py

echo "=== ALL LINUX-EXECUTABLE VERIFICATION SUITES PASSED (0 FAILURES) ==="
echo "NOTE: Windows 10/11 hardware gates (WinForms/DPI/GDI/WGC/COM-STA/Media Foundation/csc.exe benchmarks) remain PENDING_WINDOWS; run tools/verify_windows.ps1 on Windows."
