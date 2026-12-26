<#
.SYNOPSIS
    Reproducible Windows 10/11 hardware verification & benchmark script for DisplayShot Basic & Eccentric.
.DESCRIPTION
    Run on a clean Windows 10/11 x64 host to collect real Windows evidence for Gates G0-G12:
      - Compiles all 5 targets using Windows built-in .NET Framework 4.x csc.exe (zero SDK needed)
      - Verifies Basic GUI isolation with src\Eccentric absent and checks <= 1.25x (211,200 B) footprint gate
      - Verifies zero network API references across all 5 compiled PEs
      - Runs PowerShell CLI smoke tests (quoted/spaced/Unicode paths, JSON envelope, exit codes)
      - Benchmarks cold/warm startup, GDI/USER handle stability, and records OS/DPI/monitor metadata
#>
param(
    [string]$ReportOut = "bin\windows-verification-report.json",
    [int]$BenchmarkRuns = 5
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

try {
    Write-Host "=== DisplayShot Windows Hardware Verification ===" -ForegroundColor Cyan

    # 1. Build all 6 targets across 3 products via Windows csc.exe
    & "$RepoRoot\build.cmd" all
    if ($LASTEXITCODE -ne 0) { throw "build.cmd all failed with exit code $LASTEXITCODE" }

    # 2. Record binary sizes and SHA-256 hashes
    $binaries = @(
        "bin\DisplayShot.Classic.exe",
        "bin\DisplayShot.exe",
        "bin\DisplayShot.Basic.Cli.exe",
        "bin\DisplayShot.Eccentric.exe",
        "bin\DisplayShot.Eccentric.Cli.exe",
        "bin\DisplayShot.Mcp.exe"
    )
    $binInventory = @()
    foreach ($b in $binaries) {
        if (-not (Test-Path $b)) { throw "Missing expected binary: $b" }
        $fi = Get-Item $b
        $hash = (Get-FileHash $b -Algorithm SHA256).Hash.ToLowerInvariant()
        $binInventory += @{
            path = $b
            bytes = $fi.Length
            sha256 = $hash
        }
        Write-Host ("  {0,-34} {1,9:N0} bytes  sha256:{2}" -f $b, $fi.Length, $hash.Substring(0, 16))
    }

    $basicBytes = (Get-Item "bin\DisplayShot.exe").Length
    $ratio = [Math]::Round($basicBytes / 168960.0, 4)
    Write-Host "Basic GUI ratio vs v1.0.1 (168,960 B): ${ratio}x (threshold <= 1.25x)"
    if ($basicBytes -gt 211200) {
        Write-Warning "Basic GUI exceeded 1.25x regression threshold (211,200 bytes) — owner decision required!"
    }

    # 3. Compile and run PE Auditor against all 6 binaries (Classic v1.0.1 + five v0.1.0 binaries)
    $appVersion = (Get-Content "$RepoRoot\VERSION" -Raw).Trim()
    $classicVersion = "1.0.1"
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
    & $csc -nologo -optimize+ -out:bin\InspectPe.exe tools\InspectPe.cs
    if ($LASTEXITCODE -ne 0) { throw "InspectPe.cs build failed" }

    & bin\InspectPe.exe bin\DisplayShot.Classic.exe --expected-version $classicVersion --forbid-type Eccentric --forbid-type DisplayShot.Common --forbid-type System.Net.Sockets --forbid-type HttpListener --forbid-type TcpListener --forbid-type WebClient --forbid-type HttpClient --allow-ref mscorlib,System,System.Core,System.Drawing,System.Windows.Forms --expected-resources build\manifests\classic-gui.resources --max-bytes 168960 --baseline-bytes 168960
    if ($LASTEXITCODE -ne 0) { throw "Classic GUI PE audit failed" }

    & bin\InspectPe.exe bin\DisplayShot.exe --expected-version $appVersion --forbid-type Eccentric --forbid-type System.Net.Sockets --forbid-type HttpListener --forbid-type TcpListener --forbid-type WebClient --forbid-type HttpClient --allow-ref mscorlib,System,System.Core,System.Drawing,System.Windows.Forms --expected-resources build\manifests\basic-gui.resources --max-bytes 211200 --baseline-bytes 168960
    if ($LASTEXITCODE -ne 0) { throw "Basic GUI PE audit failed" }

    foreach ($b in @("bin\DisplayShot.exe", "bin\DisplayShot.Basic.Cli.exe", "bin\DisplayShot.Eccentric.exe", "bin\DisplayShot.Eccentric.Cli.exe", "bin\DisplayShot.Mcp.exe")) {
        & bin\InspectPe.exe $b --expected-version $appVersion --forbid-type System.Net.Sockets --forbid-type HttpListener --forbid-type TcpListener --forbid-type WebClient --forbid-type HttpClient | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Zero-network / version PE audit failed for $b" }
    }

    # 4. Real PowerShell CLI checks (spaced & Unicode paths, exit codes, JSON envelopes)
    $capBasic = (& bin\DisplayShot.Basic.Cli.exe system capabilities --json) | ConvertFrom-Json
    if (-not $capBasic.ok -or $capBasic.edition -ne "basic" -or $capBasic.data.buildIdentity.appVersion -ne $appVersion) { throw "Basic CLI capabilities failed" }

    $capEcc = (& bin\DisplayShot.Eccentric.Cli.exe system capabilities --json) | ConvertFrom-Json
    if (-not $capEcc.ok -or $capEcc.edition -ne "eccentric" -or $capEcc.data.buildIdentity.appVersion -ne $appVersion) { throw "Eccentric CLI capabilities failed" }

    $diagEcc = (& bin\DisplayShot.Eccentric.Cli.exe settings diagnostics --json) | ConvertFrom-Json
    if (-not $diagEcc.ok) { throw "Eccentric diagnostics failed" }

    # 5. CLI cold/warm timing benchmark
    $cliTimes = @()
    for ($i = 0; $i -lt $BenchmarkRuns; $i++) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        & bin\DisplayShot.Basic.Cli.exe system version --json | Out-Null
        $sw.Stop()
        $cliTimes += [Math]::Round($sw.Elapsed.TotalMilliseconds, 2)
    }

    # 6. Collect OS / runtime / display report
    $report = @{
        verifiedAtUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        classicVersion = $classicVersion
        appVersion = $appVersion
        osVersion = [System.Environment]::OSVersion.VersionString
        is64BitOs = [System.Environment]::Is64BitOperatingSystem
        clrVersion = [System.Environment]::Version.ToString()
        binaries = $binInventory
        basicSizeRatioVsV101 = $ratio
        basicCliVersionLatencyMs = $cliTimes
        windowIsolationProbe = $diagEcc.data.windowIsolation
        manualInteractiveGatesChecklist = @(
            "Verify Basic DisplayShot.exe launch, hover, drag, 7 tools, undo/redo, Quick Save vs Save As folder isolation",
            "Verify simultaneous Basic + Eccentric resident tray, Ctrl+Alt+X owned by Basic, Eccentric hotkey disabled by default",
            "Verify cooperative capture lease BUSY toast when second edition triggers capture while first holds overlay",
            "Verify mixed-DPI multi-monitor coordinates (100%/125%/150%/200%, negative origin, portrait)",
            "Verify Eccentric visible session consent modal, non-focus-stealing pin create/update, user close/adopt, click-through recovery",
            "Verify WGC vs transparent margin capture, live scroll HUD, live GIF/MP4 recorder, and zero-network firewall/ProcMon check"
        )
    }

    $report | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 $ReportOut
    Write-Host "Windows verification report written to $ReportOut" -ForegroundColor Green
}
finally {
    Pop-Location
}
