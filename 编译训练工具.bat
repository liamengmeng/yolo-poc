@echo off
setlocal enabledelayedexpansion
set "ROOT=%~dp0"
set "PROJ=%ROOT%YoloTrainer\YoloTrainer.csproj"
set "MSB=C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe"

if not exist "%MSB%" (
    echo [错误] 未找到 MSBuild，请用 Visual Studio 打开 YoloTrainer\YoloTrainer.csproj 手动重新生成。
    pause
    exit /b 1
)

echo 正在编译 YoloTrainer 界面...
"%MSB%" "%PROJ%" /p:Configuration=Debug /t:Build /v:minimal /nologo
if errorlevel 1 (
    echo.
    echo [错误] 编译失败，请看上面的报错信息
    pause
    exit /b 1
)

echo.
echo 编译完成: YoloTrainer\bin\Debug\YoloTrainer.exe
echo 请先关闭已打开的训练工具窗口，再重新双击「启动训练工具.bat」。
pause
