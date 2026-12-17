# -*- coding: utf-8 -*-
"""YOLO-POC 账号与推理服务端（本地开发版，仅用标准库 + FastAPI）。

启动：
    .venv\\Scripts\\python.exe -m uvicorn server.app:app --host 127.0.0.1 --port 8000

流程（设备码登录，客户端无需内置浏览器）：
    1. 客户端 POST /api/device/start  -> device_code + user_code + verification_uri
    2. 客户端用系统浏览器打开 verification_uri -> 登录/注册 -> 确认授权
    3. 客户端轮询 GET /api/device/token?device_code=... -> 拿到 Bearer token
    4. 之后所有 API 请求带 Authorization: Bearer <token>
"""
import hashlib
import html
import json
import os
import secrets
import sqlite3
import threading
import time
import uuid
from datetime import datetime, timedelta

from fastapi import Depends, FastAPI, File, Form, HTTPException, Request, UploadFile
from fastapi.responses import FileResponse, HTMLResponse, JSONResponse, RedirectResponse

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
DATA_DIR = os.path.join(HERE, "data")
DB_PATH = os.path.join(DATA_DIR, "app.db")
INVITE_CODE = "yolo-poc"          # 注册邀请码；正式上线请修改并放到环境变量/配置文件
DEVICE_TTL = 600                  # 设备码有效期（秒）
TOKEN_TTL_DAYS = 30

import bcrypt  # noqa: E402  (放在路径常量后保持可读)

_lock = threading.Lock()
_gpu_lock = threading.Lock()
_state = {"model": None, "device": None, "weights": None}


def now_iso():
    return datetime.now().isoformat(timespec="seconds")


def future_iso(seconds=0, days=0):
    return (datetime.now() + timedelta(seconds=seconds, days=days)).isoformat(timespec="seconds")


def db():
    os.makedirs(DATA_DIR, exist_ok=True)
    conn = sqlite3.connect(DB_PATH, timeout=15, check_same_thread=False)
    conn.row_factory = sqlite3.Row
    return conn


def init_db():
    with _lock, db() as conn:
        conn.executescript(
            """
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT UNIQUE NOT NULL,
                pwd_hash TEXT NOT NULL,
                role TEXT NOT NULL DEFAULT 'user',
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS sessions (
                token TEXT PRIMARY KEY,
                user_id INTEGER NOT NULL,
                expires_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS api_tokens (
                token TEXT PRIMARY KEY,
                user_id INTEGER NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS device_codes (
                device_code TEXT PRIMARY KEY,
                user_code TEXT UNIQUE NOT NULL,
                user_id INTEGER,
                status TEXT NOT NULL DEFAULT 'pending',
                token TEXT,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS detections (
                id TEXT PRIMARY KEY,
                user_id INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                out_dir TEXT NOT NULL,
                images INTEGER NOT NULL DEFAULT 0,
                seconds REAL NOT NULL DEFAULT 0,
                summary TEXT NOT NULL DEFAULT '[]'
            );
            """
        )


init_db()

app = FastAPI(title="YOLO POC Server", docs_url="/docs")


def get_model():
    """延迟加载模型；GPU 推理与 detect.py 共用同一套逻辑。"""
    if _state["model"] is None:
        import sys

        sys.path.insert(0, ROOT)
        import detect as D

        w = D.pick_weights()
        m = D.YOLO(w)
        _state["model"] = m
        _state["weights"] = w
        _state["device"] = D.pick_device(m)
    return _state["model"], _state["device"]


def current_session(request: Request):
    tok = request.cookies.get("sid")
    if not tok:
        return None
    with _lock, db() as conn:
        row = conn.execute("SELECT s.user_id, s.expires_at, u.username, u.role FROM sessions s JOIN users u ON u.id=s.user_id WHERE s.token=?", (tok,)).fetchone()
    if not row or row["expires_at"] < now_iso():
        return None
    return {"id": row["user_id"], "username": row["username"], "role": row["role"]}


def require_api_user(request: Request):
    auth = request.headers.get("authorization") or ""
    tok = auth[7:].strip() if auth.lower().startswith("bearer ") else ""
    if not tok:
        tok = request.query_params.get("token") or ""
    if not tok:
        raise HTTPException(status_code=401, detail="需要登录令牌")
    with _lock, db() as conn:
        row = conn.execute("SELECT u.id, u.username, u.role FROM api_tokens t JOIN users u ON u.id=t.user_id WHERE t.token=?", (tok,)).fetchone()
    if not row:
        raise HTTPException(status_code=401, detail="令牌无效")
    return {"id": row["id"], "username": row["username"], "role": row["role"]}


# ------------------------------------------------------------------ HTML 页面

PAGE_CSS = """
body{font-family:'Segoe UI',system-ui,sans-serif;background:#0f1418;color:#e6edf3;margin:0;display:flex;min-height:100vh;align-items:center;justify-content:center}
.card{background:#161d24;border:1px solid #2a3441;border-radius:14px;padding:30px 32px;width:360px;box-shadow:0 12px 40px rgba(0,0,0,.45)}
h1{font-size:20px;margin:0 0 6px}p.sub{color:#8b98a9;font-size:13px;margin:0 0 20px}
label{display:block;font-size:13px;color:#aeb9c7;margin:12px 0 5px}
input{width:100%;box-sizing:border-box;background:#0f1418;border:1px solid #2a3441;border-radius:8px;color:#e6edf3;padding:9px 11px;font-size:14px}
button{margin-top:18px;width:100%;background:#2f81f7;color:#fff;border:0;border-radius:8px;padding:10px;font-size:15px;cursor:pointer}
button:hover{background:#418bef}.msg{padding:9px 12px;border-radius:8px;font-size:13px;margin-bottom:12px}
.err{background:#3d1c1f;color:#ffb4bb;border:1px solid #6e2a31}.ok{background:#12301f;color:#9be7b6;border:1px solid #1f5a37}
a{color:#6cb6ff;text-decoration:none}.row{display:flex;justify-content:space-between;margin-top:16px;font-size:13px;color:#8b98a9}
code{background:#0f1418;border:1px solid #2a3441;padding:2px 6px;border-radius:5px;letter-spacing:1px}
"""


def page(title, body):
    return HTMLResponse(
        "<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>"
        "<meta name='viewport' content='width=device-width,initial-scale=1'>"
        f"<title>{html.escape(title)} · YOLO POC</title><style>{PAGE_CSS}</style></head>"
        f"<body><div class='card'>{body}</div></body></html>"
    )


def clean_next(nxt):
    if nxt and nxt.startswith("/") and not nxt.startswith("//"):
        return nxt
    return "/"


@app.get("/", response_class=HTMLResponse)
def home(request: Request):
    u = current_session(request)
    if not u:
        return RedirectResponse("/login", status_code=302)
    return page(
        "已登录",
        f"<h1>YOLO POC 服务</h1><p class='sub'>当前账号：{html.escape(u['username'])}（{u['role']}）</p>"
        "<p class='sub'>这是本地开发服务。请在客户端里点击「用浏览器登录」完成设备授权。</p>"
        "<div class='row'><span>API 文档：<a href='/docs'>/docs</a></span><a href='/logout'>退出登录</a></div>",
    )


@app.get("/register", response_class=HTMLResponse)
def register_page(request: Request, msg: str = ""):
    err = f"<div class='msg err'>{html.escape(msg)}</div>" if msg else ""
    nxt = clean_next(request.query_params.get("next", "/"))
    return page(
        "注册",
        f"<h1>注册账号</h1><p class='sub'>需要邀请码；注册后请让管理员审核（本地开发版直接可用）。</p>{err}"
        "<form method='post' action='/register'>"
        f"<input type='hidden' name='next' value='{html.escape(nxt)}'>"
        "<label>用户名（3~20 位字母/数字/下划线）</label><input name='username' autocomplete='username' required>"
        "<label>密码（至少 6 位）</label><input name='password' type='password' autocomplete='new-password' required>"
        "<label>确认密码</label><input name='password2' type='password' autocomplete='new-password' required>"
        "<label>邀请码</label><input name='invite' required>"
        "<button type='submit'>注册</button></form>"
        "<div class='row'><span>已有账号？</span>"
        f"<a href='/login?next={html.escape(nxt)}'>去登录</a></div>",
    )


@app.post("/register")
def register_submit(request: Request, username: str = Form(...), password: str = Form(...), password2: str = Form(...), invite: str = Form(...), next: str = Form("/")):
    username = username.strip()
    nxt = clean_next(next)
    def fail(m):
        return register_page(request, msg=m)
    if not (3 <= len(username) <= 20) or not all(c.isalnum() or c == "_" for c in username):
        return fail("用户名需为 3~20 位字母、数字或下划线")
    if len(password) < 6:
        return fail("密码至少 6 位")
    if password != password2:
        return fail("两次输入的密码不一致")
    if invite.strip() != INVITE_CODE:
        return fail("邀请码不正确")
    pwd_hash = bcrypt.hashpw(password.encode("utf-8"), bcrypt.gensalt()).decode("ascii")
    try:
        with _lock, db() as conn:
            conn.execute("INSERT INTO users(username, pwd_hash, role, created_at) VALUES(?,?,?,?)", (username, pwd_hash, "user", now_iso()))
            uid = conn.execute("SELECT id FROM users WHERE username=?", (username,)).fetchone()["id"]
            tok = secrets.token_urlsafe(32)
            conn.execute("INSERT INTO sessions(token, user_id, expires_at) VALUES(?,?,?)", (tok, uid, future_iso(days=7)))
    except sqlite3.IntegrityError:
        return fail("用户名已被占用")
    resp = RedirectResponse(nxt, status_code=302)
    resp.set_cookie("sid", tok, httponly=True, samesite="lax", max_age=7 * 86400)
    return resp


@app.get("/login", response_class=HTMLResponse)
def login_page(request: Request, msg: str = ""):
    err = f"<div class='msg err'>{html.escape(msg)}</div>" if msg else ""
    nxt = clean_next(request.query_params.get("next", "/"))
    return page(
        "登录",
        f"<h1>登录 YOLO POC</h1><p class='sub'>登录后返回客户端授权页。</p>{err}"
        "<form method='post' action='/login'>"
        f"<input type='hidden' name='next' value='{html.escape(nxt)}'>"
        "<label>用户名</label><input name='username' autocomplete='username' required>"
        "<label>密码</label><input name='password' type='password' autocomplete='current-password' required>"
        "<button type='submit'>登录</button></form>"
        f"<div class='row'><span>没有账号？</span><a href='/register?next={html.escape(nxt)}'>注册</a></div>",
    )


@app.post("/login")
def login_submit(request: Request, username: str = Form(...), password: str = Form(...), next: str = Form("/")):
    nxt = clean_next(next)
    with _lock, db() as conn:
        row = conn.execute("SELECT id, pwd_hash FROM users WHERE username=?", (username.strip(),)).fetchone()
    if not row or not bcrypt.checkpw(password.encode("utf-8"), row["pwd_hash"].encode("ascii")):
        return login_page(request, msg="用户名或密码错误")
    tok = secrets.token_urlsafe(32)
    with _lock, db() as conn:
        conn.execute("INSERT INTO sessions(token, user_id, expires_at) VALUES(?,?,?)", (tok, row["id"], future_iso(days=7)))
    resp = RedirectResponse(nxt, status_code=302)
    resp.set_cookie("sid", tok, httponly=True, samesite="lax", max_age=7 * 86400)
    return resp


@app.get("/logout")
def logout(request: Request):
    tok = request.cookies.get("sid")
    if tok:
        with _lock, db() as conn:
            conn.execute("DELETE FROM sessions WHERE token=?", (tok,))
    resp = RedirectResponse("/login", status_code=302)
    resp.delete_cookie("sid")
    return resp


@app.get("/device", response_class=HTMLResponse)
def device_page(request: Request, code: str = ""):
    u = current_session(request)
    if not u:
        return RedirectResponse(f"/login?next=/device?code={code}", status_code=302)
    body = "<h1>设备登录授权</h1>"
    if not code:
        body += "<div class='msg err'>缺少设备码</div>"
        return page("设备授权", body)
    with _lock, db() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE user_code=?", (code.strip().upper(),)).fetchone()
    if not row:
        body += "<div class='msg err'>设备码不存在，请回到客户端重新点击登录。</div>"
        return page("设备授权", body)
    if row["expires_at"] < now_iso():
        body += "<div class='msg err'>设备码已过期，请回到客户端重新点击登录。</div>"
        return page("设备授权", body)
    if row["status"] == "approved":
        body += f"<div class='msg ok'>此设备已授权（账号 {html.escape(u['username'])}）。可以回到客户端继续了。</div>"
        return page("设备授权", body)
    body += (
        f"<p class='sub'>客户端请求以你的账号 <b>{html.escape(u['username'])}</b> 登录。</p>"
        f"<p style='font-size:13px;color:#8b98a9'>请确认设备码：<code>{html.escape(row['user_code'])}</code></p>"
        "<form method='post' action='/device/approve'>"
        f"<input type='hidden' name='code' value='{html.escape(row['user_code'])}'>"
        "<button type='submit'>确认授权登录</button></form>"
        "<div class='row'><a href='/logout'>切换账号</a></div>"
    )
    return page("设备授权", body)


@app.post("/device/approve", response_class=HTMLResponse)
def device_approve(request: Request, code: str = Form(...)):
    u = current_session(request)
    if not u:
        return RedirectResponse(f"/login?next=/device?code={code}", status_code=302)
    with _lock, db() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE user_code=?", (code.strip().upper(),)).fetchone()
        if not row:
            return page("设备授权", "<h1>设备登录授权</h1><div class='msg err'>设备码不存在</div>")
        if row["expires_at"] < now_iso():
            return page("设备授权", "<h1>设备登录授权</h1><div class='msg err'>设备码已过期</div>")
        if row["status"] != "approved":
            tok = secrets.token_urlsafe(32)
            conn.execute("INSERT INTO api_tokens(token, user_id, created_at) VALUES(?,?,?)", (tok, u["id"], now_iso()))
            conn.execute("UPDATE device_codes SET status='approved', user_id=?, token=? WHERE device_code=?", (u["id"], tok, row["device_code"]))
    return page(
        "授权成功",
        f"<h1>授权成功</h1><div class='msg ok'>已授权账号 <b>{html.escape(u['username'])}</b>。可以关闭此页面，回到客户端继续使用。</div>",
    )


# ------------------------------------------------------------------ API

@app.post("/api/device/start")
def device_start(request: Request, payload: dict = None):
    payload = payload or {}
    device_code = secrets.token_urlsafe(32)
    alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"
    user_code = "-".join("".join(secrets.choice(alphabet) for _ in range(4)) for _ in range(2))
    with _lock, db() as conn:
        conn.execute(
            "INSERT INTO device_codes(device_code, user_code, status, created_at, expires_at) VALUES(?,?,?,?,?)",
            (device_code, user_code, "pending", now_iso(), future_iso(seconds=DEVICE_TTL)),
        )
    base = str(request.base_url).rstrip("/")
    return {
        "device_code": device_code,
        "user_code": user_code,
        "verification_uri": f"{base}/device?code={user_code}",
        "interval": 2,
        "expires_in": DEVICE_TTL,
    }


@app.get("/api/device/token")
def device_token(device_code: str):
    with _lock, db() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE device_code=?", (device_code,)).fetchone()
    if not row:
        raise HTTPException(status_code=404, detail="device_code 不存在")
    if row["status"] == "approved":
        with _lock, db() as conn:
            u = conn.execute("SELECT id, username, role FROM users WHERE id=?", (row["user_id"],)).fetchone()
        return {"status": "approved", "token": row["token"], "user": {"id": u["id"], "username": u["username"], "role": u["role"]}}
    if row["expires_at"] < now_iso():
        return {"status": "expired"}
    return {"status": "pending"}


@app.get("/api/me")
def api_me(user=Depends(require_api_user)):
    return user


@app.post("/api/detect")
def api_detect(request: Request, files: list[UploadFile] = File(...), conf: float = Form(0.25), user=Depends(require_api_user)):
    import sys

    sys.path.insert(0, ROOT)
    import detect as D

    det_id = datetime.now().strftime("%Y%m%d_%H%M%S") + "_" + uuid.uuid4().hex[:6]
    out_dir = os.path.join(DATA_DIR, "users", str(user["id"]), "detections", det_id)
    up_dir = os.path.join(out_dir, "uploads")
    os.makedirs(up_dir, exist_ok=True)
    saved = []
    for uf in files:
        fname = os.path.basename(uf.filename or "image.png")
        ext = os.path.splitext(fname)[1].lower()
        if ext not in (".png", ".jpg", ".jpeg", ".bmp"):
            raise HTTPException(status_code=400, detail=f"不支持的图片类型：{fname}")
        dst = os.path.join(up_dir, fname)
        with open(dst, "wb") as fp:
            while True:
                chunk = uf.file.read(1024 * 1024)
                if not chunk:
                    break
                fp.write(chunk)
        saved.append(dst)

    model, device = get_model()
    t0 = time.time()
    with _gpu_lock:
        results = D.detect_files(saved, conf, out_dir, model=model, device=device)
    total_sec = round(time.time() - t0, 2)

    # 把本地绝对路径换成可由 API 取回的相对文件名
    summary = []
    for r in results:
        base = os.path.basename(r["overview"])
        boxes = []
        for b in r["boxes"]:
            boxes.append({
                "x1": b["x1"], "y1": b["y1"], "x2": b["x2"], "y2": b["y2"],
                "conf": b["conf"], "cls": b["cls"], "name": b["name"], "crop": os.path.basename(b["crop"]),
            })
        summary.append({"file": os.path.basename(r["file"]), "overview": base, "width": r["width"], "height": r["height"], "boxes": boxes, "seconds": r["seconds"]})
    with _lock, db() as conn:
        conn.execute(
            "INSERT INTO detections(id, user_id, created_at, out_dir, images, seconds, summary) VALUES(?,?,?,?,?,?,?)",
            (det_id, user["id"], now_iso(), out_dir, len(summary), total_sec, json.dumps(summary, ensure_ascii=False)),
        )
    return {"id": det_id, "seconds": total_sec, "results": summary,
            "device": "CPU" if str(device) == "cpu" else "GPU", "weights": _state["weights"]}


@app.get("/api/detections")
def api_detections(user=Depends(require_api_user)):
    with _lock, db() as conn:
        rows = conn.execute("SELECT id, created_at, images, seconds, summary FROM detections WHERE user_id=? ORDER BY created_at DESC LIMIT 50", (user["id"],)).fetchall()
    return [{"id": r["id"], "created_at": r["created_at"], "images": r["images"], "seconds": r["seconds"], "results": json.loads(r["summary"])} for r in rows]


@app.get("/api/detections/{det_id}/file/{name}")
def api_detection_file(det_id: str, name: str, user=Depends(require_api_user)):
    name = os.path.basename(name)
    with _lock, db() as conn:
        row = conn.execute("SELECT out_dir FROM detections WHERE id=? AND user_id=?", (det_id, user["id"])).fetchone()
    if not row:
        raise HTTPException(status_code=404, detail="记录不存在")
    p = os.path.join(row["out_dir"], name)
    if not os.path.isfile(p):
        raise HTTPException(status_code=404, detail="文件不存在")
    return FileResponse(p)


@app.get("/api/health")
def health():
    return {"ok": True, "time": now_iso()}
