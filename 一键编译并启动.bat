@echo off
setlocal
set "ROOT=%~dp0"
set "PROJ=%ROOT%yolotest\yolotest.csproj"
set "MSB=C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe"

if not exist "%MSB%" (
    echo [ERROR] MSBuild not found.
    pause
    exit /b 1
)

echo Building latest yolotest.exe ...
"%MSB%" "%PROJ%" /p:Configuration=Debug /t:Build /p:OutputPath=bin\Latest\ /v:minimal /nologo
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. See messages above.
    pause
    exit /b 1
)

echo.
echo Build OK. Starting latest yolotest.exe ...
start "YOLO POC" "%ROOT%yolotest\bin\Latest\yolotest.exe"
timeout /t 3 >nul