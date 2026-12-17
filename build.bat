@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0"
set "NO_PAUSE=0"
set "EXTRA_ARGS="

:parse_args
if "%~1"=="" goto done_args
if /I "%~1"=="--no-pause" (
    set "NO_PAUSE=1"
) else if /I "%~1"=="--no-restore" (
    set "EXTRA_ARGS=%EXTRA_ARGS% -NoRestore"
) else if /I "%~1"=="--skip-tests" (
    set "EXTRA_ARGS=%EXTRA_ARGS% -SkipTests"
)
shift
goto parse_args
:done_args

echo ============================================================
echo  MuGenAI-CEF Portable Builder ^(Single-File App, On-Demand CEF^)
echo ============================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%scripts\publish.ps1"%EXTRA_ARGS%
if errorlevel 1 (
    echo.
    echo [ERROR] Build or tests failed! Check the messages above.
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

echo.
echo [OK] MuGenAI-CEF single-file portable build is ready in dist\
echo      ^(CEF runtime is downloaded on-demand to data\cef\ on first run.^)
if "%NO_PAUSE%"=="0" pause
exit /b 0
