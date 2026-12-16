@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%YoloTrainer\bin\Debug\YoloTrainer.exe"

if not exist "%EXE%" (
    echo [错误] 未找到 YoloTrainer.exe，请先运行 编译训练工具.bat 完成编译。
    pause
    exit /b 1
)

start "YoloTrainer" "%EXE%"
