@echo off
chcp 65001 >nul
setlocal

set "ROOT=%~dp0"
set "EXE=%ROOT%YoloTrainer\bin\Debug\YoloTrainer.exe"

if not exist "%EXE%" (
    echo [错误] 未找到：
    echo   %EXE%
    echo.
    echo 请先编译 YoloTrainer 工程：
    echo   MSBuild YoloTrainer\YoloTrainer.csproj /p:Configuration=Debug
    echo 或直接用 Visual Studio 打开 YoloTrainer.sln 编译。
    pause
    exit /b 1
)

start "YoloTrainer" "%EXE%"
