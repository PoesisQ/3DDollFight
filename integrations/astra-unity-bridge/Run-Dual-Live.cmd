@echo off
setlocal
cd /d "%~dp0build\bin\Release" || exit /b 1
if not exist "AstraUnityBridge.exe" (
    echo Run Build-Bridge.cmd first. See README.md for ASTRA_LAB_ENV.
    pause
    exit /b 1
)
rem Two processes, one camera each. A single "--dual" process opens both stream
rem sets, but the body tracker binds to one device per process: both feeds then
rem report an empty body list while frames keep flowing, which looks exactly
rem like "the camera sees nobody". Two single-camera processes do not have that
rem problem, and each one can be diagnosed on its own.
set "LIC_ARGS="
if defined ASTRA_BODY_LICENSE set LIC_ARGS=--license "%ASTRA_BODY_LICENSE%"
if not defined LIC_ARGS if defined ASTRA_LAB_ENV if exist "%ASTRA_LAB_ENV%\astra-body-license.txt" set LIC_ARGS=--license "%ASTRA_LAB_ENV%\astra-body-license.txt"
rem No --color-port here on purpose. The SDK's colour stream is raw RGB24,
rem ~16 MB/s per camera; two of them plus two depth streams do not fit on one
rem USB 2.0 hub, and the stream that loses reports 29 fps of pure black. The
rem previews below read MJPG from each camera's own UVC interface instead
rem (~3 MB/s, same picture), so the depth streams keep their bandwidth.
start "Astra P1" cmd /k AstraUnityBridge.exe --device device/sensor0 --port 7001 --mirror-port 7012 --label P1 --log P1.log %LIC_ARGS% %*
rem Stagger the second camera: two SDKs enumerating and opening at the same
rem instant fight over the USB controller, and the loser reports "Failed to
rem send a USB control request" - which looks exactly like a dead camera.
start "Astra P2" cmd /k AstraUnityBridge.exe --device device/sensor1 --port 7002 --mirror-port 7022 --label P2 --start-delay 1500 --log P2.log %LIC_ARGS% %*
rem Both cameras need a look at them and the skeleton has to be drawn somewhere.
rem One run.py per camera, the same program the single-camera game runs - two
rem windows, each with the picture, the body joints and the hand landmarks.
rem Wait for both bridges to actually start streaming before touching the UVC
rem interfaces. Opening a UVC camera while the depth stream is still coming up
rem resets the composite device: both bridges then sit at "Frame 0" and publish
rem nothing, with no error in the log. 12 s covers SDK init + stream start.
timeout /t 12 /nobreak >nul
start "P1 预览" cmd /k call "%~dp0..\..\tools\hand_tracking\run.cmd" --uvc-ordinal 1 --hand-port 7011 --body-port 7012 --label P1 --preview
rem One camera at a time: two UVC opens in the same instant break the depth
rem streams as well.
timeout /t 3 /nobreak >nul
start "P2 预览" cmd /k call "%~dp0..\..\tools\hand_tracking\run.cmd" --uvc-ordinal 2 --hand-port 7021 --body-port 7022 --label P2 --preview
echo.
echo Opened four windows:
echo   Astra P1  sensor0 -^> body 7001 / mirror 7012
echo   Astra P2  sensor1 -^> body 7002 / mirror 7022
echo   P1 预览   UVC camera 1 + skeleton + hands, hands -^> UDP 7011
echo   P2 预览   UVC camera 2 + skeleton + hands, hands -^> UDP 7021
echo Colour comes from UVC, not from the SDK, so both windows keep a picture.
echo Close them (or press Ctrl+C in each) to release the cameras.
echo Do NOT end them from Task Manager: a killed bridge leaves the camera
echo streaming and the next run needs a physical unplug.
pause
