@echo off
chcp 65001 >nul
cd /d "%~dp0"
title YOLO 缺陷检测
if "%~1"=="" (
  set /p TARGET=把图片文件或文件夹路径粘贴到这里（不要带引号），回车: 
  set ARGS="%TARGET%"
) else (
  set ARGS=%*
)
echo.
.venv\Scripts\python.exe -B detect.py %ARGS% --open
echo.
pause
