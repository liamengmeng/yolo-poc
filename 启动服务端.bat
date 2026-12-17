@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Starting YOLO POC server on http://127.0.0.1:8000 ...
echo 本地开发用；公网请配合 Cloudflare Tunnel / frp。
.venv\Scripts\python.exe -m uvicorn server.app:app --host 127.0.0.1 --port 8000
pause
