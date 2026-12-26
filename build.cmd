@echo off
rem Builds DisplayShot editions with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No SDK or Visual Studio needed.
rem Usage:
rem   build.cmd            (default: basic -> bin\DisplayShot.exe v0.1.0)
rem   build.cmd classic    -> bin\DisplayShot.Classic.exe (v1.0.1 standalone)
rem   build.cmd basic      -> bin\DisplayShot.exe (v0.1.0)
rem   build.cmd eccentric  -> bin\DisplayShot.Eccentric.exe (v0.1.0)
rem   build.cmd all        -> classic + basic + eccentric + CLIs + MCP (all 6 binaries)
setlocal enabledelayedexpansion
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: Could not locate .NET Framework 4.x csc.exe
    exit /b 1
)
if not exist "bin" mkdir "bin"

set "TARGET=%~1"
if "%TARGET%"=="" set "TARGET=basic"

if /i "%TARGET%"=="classic" (
    call :build_gui classic-gui "src\Classic\app.manifest" "bin\DisplayShot.Classic.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="basic" (
    call :build_gui basic-gui "src\Basic\app.manifest" "bin\DisplayShot.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="eccentric" (
    call :build_gui eccentric-gui "src\Eccentric\app.manifest" "bin\DisplayShot.Eccentric.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="basic-cli" (
    call :build_cli basic-cli "bin\DisplayShot.Basic.Cli.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="eccentric-cli" (
    call :build_cli eccentric-cli "bin\DisplayShot.Eccentric.Cli.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="mcp" (
    call :build_cli mcp "bin\DisplayShot.Mcp.exe"
    exit /b !errorlevel!
)
if /i "%TARGET%"=="agent" (
    call :build_cli basic-cli "bin\DisplayShot.Basic.Cli.exe" || exit /b 1
    call :build_cli eccentric-cli "bin\DisplayShot.Eccentric.Cli.exe" || exit /b 1
    call :build_cli mcp "bin\DisplayShot.Mcp.exe" || exit /b 1
    exit /b 0
)
if /i "%TARGET%"=="all" (
    call :build_gui classic-gui "src\Classic\app.manifest" "bin\DisplayShot.Classic.exe" || exit /b 1
    call :build_gui basic-gui "src\Basic\app.manifest" "bin\DisplayShot.exe" || exit /b 1
    call :build_gui eccentric-gui "src\Eccentric\app.manifest" "bin\DisplayShot.Eccentric.exe" || exit /b 1
    if exist "build\manifests\basic-cli.sources" (
        call :build_cli basic-cli "bin\DisplayShot.Basic.Cli.exe" || exit /b 1
    )
    if exist "build\manifests\eccentric-cli.sources" (
        call :build_cli eccentric-cli "bin\DisplayShot.Eccentric.Cli.exe" || exit /b 1
    )
    if exist "build\manifests\mcp.sources" (
        call :build_cli mcp "bin\DisplayShot.Mcp.exe" || exit /b 1
    )
    exit /b 0
)

echo Unknown build target: %TARGET%
echo Valid targets: classic, basic, eccentric, all, basic-cli, eccentric-cli, mcp, agent
exit /b 1

:build_gui
set "MANIFEST_NAME=%~1"
set "WIN_MANIFEST=%~2"
set "OUT_EXE=%~3"
set "SRC_MANIFEST=build\manifests\%MANIFEST_NAME%.sources"
set "RES_MANIFEST=build\manifests\%MANIFEST_NAME%.resources"
set "RSP=bin\%MANIFEST_NAME%.rsp"

if not exist "%SRC_MANIFEST%" (
    echo ERROR: Missing source manifest "%SRC_MANIFEST%"
    exit /b 1
)
if not exist "%RES_MANIFEST%" (
    echo ERROR: Missing resource manifest "%RES_MANIFEST%"
    exit /b 1
)

> "%RSP%" echo -nologo -target:winexe -platform:anycpu -optimize+ -utf8output
>>"%RSP%" echo "-win32manifest:%WIN_MANIFEST%"
>>"%RSP%" echo "-win32icon:assets\app.ico"
>>"%RSP%" echo -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll
>>"%RSP%" echo "-out:%OUT_EXE%"

for /f "usebackq tokens=* delims=" %%f in ("%RES_MANIFEST%") do (
    set "LINE=%%f"
    if not "!LINE!"=="" if not "!LINE:~0,1!"=="#" (
        set "WINPATH=!LINE:/=\!"
        for %%a in ("!WINPATH!") do >>"%RSP%" echo "-resource:!WINPATH!,%%~nxa"
    )
)
for /f "usebackq tokens=* delims=" %%f in ("%SRC_MANIFEST%") do (
    set "LINE=%%f"
    if not "!LINE!"=="" if not "!LINE:~0,1!"=="#" (
        set "WINPATH=!LINE:/=\!"
        >>"%RSP%" echo "!WINPATH!"
    )
)

"%CSC%" @"%RSP%"
if errorlevel 1 (
    echo BUILD FAILED: %OUT_EXE%
    exit /b 1
)
echo Built %OUT_EXE%
exit /b 0

:build_cli
set "MANIFEST_NAME=%~1"
set "OUT_EXE=%~2"
set "SRC_MANIFEST=build\manifests\%MANIFEST_NAME%.sources"
set "RSP=bin\%MANIFEST_NAME%.rsp"

if not exist "%SRC_MANIFEST%" (
    echo ERROR: Target "%MANIFEST_NAME%" manifest not found ^("%SRC_MANIFEST%"^)
    exit /b 1
)

> "%RSP%" echo -nologo -target:exe -platform:anycpu -optimize+ -utf8output
>>"%RSP%" echo -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll
>>"%RSP%" echo "-out:%OUT_EXE%"

for /f "usebackq tokens=* delims=" %%f in ("%SRC_MANIFEST%") do (
    set "LINE=%%f"
    if not "!LINE!"=="" if not "!LINE:~0,1!"=="#" (
        set "WINPATH=!LINE:/=\!"
        >>"%RSP%" echo "!WINPATH!"
    )
)

"%CSC%" @"%RSP%"
if errorlevel 1 (
    echo BUILD FAILED: %OUT_EXE%
    exit /b 1
)
echo Built %OUT_EXE%
exit /b 0
