@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Starting YOLO POC server on http://127.0.0.1:8000 ...
echo 本地开发用；公网请配合 Cloudflare Tunnel / frp，并设置 YOLO_INVITE_CODE 与 YOLO_COOKIE_SECURE=1。
if "%YOLO_INVITE_CODE%"=="" echo [提示] 未设置 YOLO_INVITE_CODE，服务启动时将自动生成临时随机邀请码并打印在下方。
.venv\Scripts\python.exe -m uvicorn server.app:app --host 127.0.0.1 --port 8000
pause
