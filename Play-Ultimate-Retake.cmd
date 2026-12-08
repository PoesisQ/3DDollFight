@echo off
setlocal
set "player=%~dp0outputs\ultimate-retake\DollFight.exe"
if not exist "%player%" set "player=%~dp0outputs\arcade-select\DollFight.exe"
if not exist "%player%" (
    echo Build the Windows player with the DollFight - Build Windows Demo menu first.
    pause
    exit /b 1
)
start "" /D "%~dp0." "%player%" -dollfightDualCamera -force-d3d12 -screen-fullscreen 0 -screen-width 1440 -screen-height 900 %*
