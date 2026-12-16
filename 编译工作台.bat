@echo off
setlocal
set "ROOT=%~dp0"
set "PROJ=%ROOT%yolotest\yolotest.csproj"
set "MSB=C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe"

if not exist "%MSB%" (
    echo [ERROR] MSBuild not found.
    echo Open yolotest\yolotest.csproj in Visual Studio and rebuild manually.
    pause
    exit /b 1
)

echo Building YOLO POC workbench...
"%MSB%" "%PROJ%" /p:Configuration=Debug /t:Build /v:minimal /nologo
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. See messages above.
    pause
    exit /b 1
)

echo.
echo Build OK: yolotest\bin\Debug\yolotest.exe
echo Close the running workbench window first, then start it again.
pause
