@echo off
setlocal
cd /d "%~dp0"

if not exist ".venv\Scripts\python.exe" (
  echo [ERROR] Python venv not found. Run install.cmd first.
  pause
  exit /b 1
)

rem No hand model needed here: the pictures come from the two UVC cameras
rem (OpenCV), not from the bridge - the Astra SDK only serves one colour stream
rem at a time. The bridge is not started by default, so this is safe to run
rem before, during or after a match; add --start-bridge if you also want the
rem body stream running.
".venv\Scripts\python.exe" dual_preview.py %*

set RC=%errorlevel%
if not "%RC%"=="0" (
  echo.
  echo [ERROR] dual_preview.py exited with code %RC%
  pause
)
exit /b %RC%
