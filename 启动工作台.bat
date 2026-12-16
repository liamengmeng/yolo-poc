@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%yolotest\bin\Debug\yolotest.exe"

if not exist "%EXE%" (
    echo [ERROR] Not found: %EXE%
    echo Please run the build script first.
    pause
    exit /b 1
)

start "YOLO POC" "%EXE%"
