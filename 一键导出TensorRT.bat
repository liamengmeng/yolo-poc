@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo ====================================================================
echo   YOLO-POC 一键导出 TensorRT FP16 动态 Batch 加速引擎 (.engine)
echo ====================================================================
echo 将自动检查本机 NVIDIA GPU / TensorRT，导出 best.engine 并部署到检测页。
echo 若缺少 tensorrt，会优先走国内阿里云/清华镜像尝试安装，失败时输出离线 ZIP 指引。
echo.
if exist ".venv\Scripts\python.exe" (
    .venv\Scripts\python.exe export_tensorrt.py --batch 32 --deploy --verify %*
) else (
    python export_tensorrt.py --batch 32 --deploy --verify %*
)
echo.
pause
