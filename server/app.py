# -*- coding: utf-8 -*-
"""YOLO-POC 账号与推理服务端（安全加固版，仅用标准库 + FastAPI + bcrypt + Pillow）。

启动：
    .venv\\Scripts\\python.exe -m uvicorn server.app:app --host 127.0.0.1 --port 8000

常用环境变量：
    YOLO_INVITE_CODE      注册邀请码（强烈建议设置；未设置时每次启动自动生成随机码并打印到终端）
    YOLO_TOKEN_TTL_DAYS   API 令牌有效期（天，默认 30）
    YOLO_SESSION_TTL_DAYS 网页登录会话有效期（天，默认 7）
    YOLO_MAX_UPLOAD_MB    单张上传图片大小上限（MB，默认 50）
    YOLO_MAX_UPLOAD_FILES 单次请求最大图片数量（默认 20）
    YOLO_COOKIE_SECURE    是否给 Cookie 加 Secure 标志（公网 HTTPS 隧道建议设 1，本地默认 0）
    YOLO_TRUST_PROXY      是否信任 X-Forwarded-For（挂反向代理/隧道时可设 1，默认 0）

流程（设备码登录，客户端无需内置浏览器）：
    1. 客户端 POST /api/device/start  -> device_code + user_code + verification_uri
    2. 客户端用系统浏览器打开 verification_uri -> 登录/注册 -> 确认授权
    3. 客户端轮询 GET /api/device/token?device_code=... -> 一次性取回 Bearer token
    4. 之后所有 API 请求带请求头 Authorization: Bearer <token>（不再支持 URL ?token=）
"""
from collections import defaultdict, deque
import contextlib
from datetime import datetime, timedelta
import hashlib
import hmac
import html
import json
import math
import os
import re
import secrets
import shutil
import sqlite3
import sys
import threading
import time
import urllib.parse
import uuid

import bcrypt
from fastapi import Depends, FastAPI, File, Form, HTTPException, Request, UploadFile
from fastapi.responses import FileResponse, HTMLResponse, RedirectResponse
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
DATA_DIR = os.environ.get("YOLO_DATA_DIR") or os.path.join(HERE, "data")
DB_PATH = os.path.join(DATA_DIR, "app.db")


def _env_int(name, default, lo, hi):
    try:
        v = int(os.environ.get(name, "").strip() or default)
    except Exception:
        v = default
    return max(lo, min(hi, v))


def _env_bool(name, default=False):
    raw = os.environ.get(name)
    if raw is None or raw.strip() == "":
        return default
    return raw.strip().lower() in ("1", "true", "yes", "y", "on")


DEVICE_TTL = _env_int("YOLO_DEVICE_TTL", 600, 60, 3600)
TOKEN_TTL_DAYS = _env_int("YOLO_TOKEN_TTL_DAYS", 30, 1, 365)
SESSION_TTL_DAYS = _env_int("YOLO_SESSION_TTL_DAYS", 7, 1, 90)
MAX_UPLOAD_MB = _env_int("YOLO_MAX_UPLOAD_MB", 50, 1, 500)
MAX_UPLOAD_BYTES = MAX_UPLOAD_MB * 1024 * 1024
MAX_UPLOAD_FILES = _env_int("YOLO_MAX_UPLOAD_FILES", 20, 1, 200)
COOKIE_SECURE = _env_bool("YOLO_COOKIE_SECURE", False)
TRUST_PROXY = _env_bool("YOLO_TRUST_PROXY", False)
ALLOWED_IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp")


def _init_invite_code():
    env_code = (os.environ.get("YOLO_INVITE_CODE") or "").strip()
    if env_code:
        return env_code, False
    generated = secrets.token_urlsafe(12)
    sys.stderr.write(
        f"[安全提示] 未设置环境变量 YOLO_INVITE_CODE，已为本次启动自动生成随机注册邀请码：{generated}\n"
        "          如需固定邀请码，请在启动前设置环境变量 YOLO_INVITE_CODE。\n"
    )
    sys.stderr.flush()
    return generated, True


INVITE_CODE, _INVITE_AUTO_GENERATED = _init_invite_code()

_lock = threading.Lock()
_gpu_lock = threading.Lock()
_state = {"model": None, "device": None, "weights": None, "stamp": None}


class RateLimiter:
    """轻量线程安全滑动窗口限流器（内存态，自动清理过期窗口）。"""

    def __init__(self):
        self._lock = threading.Lock()
        self._buckets = defaultdict(deque)

    def check(self, key, limit, window_sec):
        now = time.monotonic()
        cutoff = now - float(window_sec)
        with self._lock:
            q = self._buckets[key]
            while q and q[0] <= cutoff:
                q.popleft()
            if len(q) >= limit:
                return False
            q.append(now)
            # 防止长期运行堆积大量冷 key
            if len(self._buckets) > 4096:
                stale = [k for k, v in self._buckets.items() if not v or v[-1] <= cutoff]
                for k in stale:
                    del self._buckets[k]
            return True

    def reset(self):
        with self._lock:
            self._buckets.clear()


_rate_limiter = RateLimiter()


def now_iso():
    return datetime.now().isoformat(timespec="seconds")


def future_iso(seconds=0, days=0):
    return (datetime.now() + timedelta(seconds=seconds, days=days)).isoformat(timespec="seconds")


def hash_token(raw_token):
    return hashlib.sha256(str(raw_token).encode("utf-8")).hexdigest()


def client_ip(request: Request):
    if TRUST_PROXY:
        xff = (request.headers.get("x-forwarded-for") or "").strip()
        if xff:
            return xff.split(",")[0].strip()
    return request.client.host if request.client else "unknown"


def enforce_rate_limit(scope, ident, limit, window_sec=60):
    if not _rate_limiter.check(f"{scope}:{ident}", limit, window_sec):
        raise HTTPException(status_code=429, detail="请求过于频繁，请稍后再试")


@contextlib.contextmanager
def db_conn():
    """带事务与自动关闭的 SQLite 连接上下文，杜绝文件句柄泄漏。"""
    os.makedirs(DATA_DIR, exist_ok=True)
    conn = sqlite3.connect(DB_PATH, timeout=15, check_same_thread=False)
    conn.row_factory = sqlite3.Row
    try:
        with conn:
            yield conn
    finally:
        conn.close()


def init_db():
    with _lock, db_conn() as conn:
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
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL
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
        # 平滑兼容旧版 app.db：若 api_tokens 缺少 expires_at 列则自动补列并填充默认有效期
        cols = {row["name"] for row in conn.execute("PRAGMA table_info(api_tokens)").fetchall()}
        if "expires_at" not in cols:
            conn.execute("ALTER TABLE api_tokens ADD COLUMN expires_at TEXT")
            conn.execute(
                "UPDATE api_tokens SET expires_at=? WHERE expires_at IS NULL OR expires_at=''",
                (future_iso(days=TOKEN_TTL_DAYS),),
            )


def _cleanup_expired_locked(conn):
    now = now_iso()
    conn.execute("DELETE FROM sessions WHERE expires_at < ?", (now,))
    conn.execute("DELETE FROM api_tokens WHERE expires_at < ?", (now,))
    conn.execute("DELETE FROM device_codes WHERE expires_at < ? AND status != 'consumed'", (now,))


init_db()

app = FastAPI(title="YOLO POC Server", docs_url="/docs")


def _weights_stamp(path):
    if not path:
        return None
    try:
        if os.path.isdir(path):
            items = []
            for fn in sorted(os.listdir(path)):
                fp = os.path.join(path, fn)
                if os.path.isfile(fp):
                    st = os.stat(fp)
                    items.append((fn, st.st_mtime_ns, st.st_size))
            return tuple(items) if items else None
        st = os.stat(path)
        return (st.st_mtime_ns, st.st_size) if st.st_size > 0 else None
    except OSError:
        return None


def _ensure_model_loaded_locked():
    """在 _gpu_lock 保护下延迟加载与热重载模型，与 detect.py 共用同一权重发现与加载逻辑。"""
    if ROOT not in sys.path:
        sys.path.insert(0, ROOT)
    import detect as D

    w = D.pick_weights()
    stamp = _weights_stamp(w)
    need_load = (
        _state["model"] is None
        or _state["weights"] != w
        or (stamp is not None and stamp != _state["stamp"])
    )
    if need_load:
        if not os.path.exists(w):
            raise HTTPException(status_code=503, detail=f"未找到可用检测模型权重：{os.path.basename(w)}")
        m = D.load_model(w)
        dev = D.pick_device(m, weights=w)
        _state["model"] = m
        _state["weights"] = w
        _state["device"] = dev
        _state["stamp"] = _weights_stamp(w) or stamp
    return _state["model"], _state["device"], _state["weights"]


def get_model():
    """线程安全地获取已加载模型（供外部直接调用或测试替换）。"""
    with _gpu_lock:
        m, dev, _ = _ensure_model_loaded_locked()
        return m, dev


def current_session(request: Request):
    tok = request.cookies.get("sid")
    if not tok:
        return None
    th = hash_token(tok)
    with _lock, db_conn() as conn:
        row = conn.execute(
            "SELECT s.user_id, s.expires_at, u.username, u.role "
            "FROM sessions s JOIN users u ON u.id=s.user_id WHERE s.token=?",
            (th,),
        ).fetchone()
        if not row:
            return None
        if row["expires_at"] < now_iso():
            conn.execute("DELETE FROM sessions WHERE token=?", (th,))
            return None
    return {"id": row["user_id"], "username": row["username"], "role": row["role"]}


def require_api_user(request: Request):
    auth = request.headers.get("authorization") or ""
    tok = auth[7:].strip() if auth.lower().startswith("bearer ") else ""
    if not tok:
        raise HTTPException(status_code=401, detail="缺少 Authorization: Bearer 登录令牌")
    th = hash_token(tok)
    with _lock, db_conn() as conn:
        row = conn.execute(
            "SELECT u.id, u.username, u.role, t.expires_at "
            "FROM api_tokens t JOIN users u ON u.id=t.user_id WHERE t.token=?",
            (th,),
        ).fetchone()
        if not row:
            raise HTTPException(status_code=401, detail="登录令牌无效或已退出")
        if row["expires_at"] and row["expires_at"] < now_iso():
            conn.execute("DELETE FROM api_tokens WHERE token=?", (th,))
            raise HTTPException(status_code=401, detail="登录令牌已过期，请重新登录")
    return {"id": row["id"], "username": row["username"], "role": row["role"], "_token_hash": th}


# ------------------------------------------------------------------ CSRF 与安全辅助

def _ensure_csrf(request: Request):
    tok = request.cookies.get("csrf")
    if tok and len(tok) >= 16:
        return tok, False
    return secrets.token_urlsafe(24), True


def _verify_csrf(request: Request, form_token: str):
    cookie_tok = request.cookies.get("csrf") or ""
    if not cookie_tok or not form_token or not hmac.compare_digest(cookie_tok, form_token):
        raise HTTPException(status_code=403, detail="安全校验失败（CSRF），请刷新页面后重试")


def _attach_csrf_cookie(resp, csrf_token, is_new):
    if is_new:
        resp.set_cookie(
            "csrf", csrf_token,
            httponly=True, samesite="lax", secure=COOKIE_SECURE, max_age=7 * 86400,
        )
    return resp


def clean_next(nxt):
    if not nxt:
        return "/"
    if not nxt.startswith("/") or nxt.startswith("//") or "\\" in nxt:
        return "/"
    if "\r" in nxt or "\n" in nxt:
        return "/"
    return nxt


def _safe_filename(raw_name, idx):
    base = os.path.basename(raw_name or f"image_{idx}.png")
    stem, ext = os.path.splitext(base)
    ext = ext.lower()
    if ext not in ALLOWED_IMG_EXTS:
        raise HTTPException(status_code=400, detail=f"不支持的图片类型：{base}（仅支持 PNG/JPG/BMP）")
    safe_stem = re.sub(r"[^0-9A-Za-z_\-\u4e00-\u9fff]+", "_", stem).strip("_") or "image"
    return f"{idx:02d}_{safe_stem[:80]}{ext}"


# ------------------------------------------------------------------ HTML 页面（白色 Fluent/HIG + 英伟达深绿）

PAGE_CSS = """
body{font-family:'Segoe UI',system-ui,-apple-system,sans-serif;background:#F4F6F8;color:#1A2229;margin:0;display:flex;min-height:100vh;align-items:center;justify-content:center}
.card{background:#FFFFFF;border:1px solid #DDE3EA;border-radius:12px;padding:30px 32px;width:368px;box-shadow:0 8px 28px rgba(15,23,42,.06)}
h1{font-size:20px;font-weight:600;margin:0 0 6px;color:#111820}p.sub{color:#5A6674;font-size:13px;margin:0 0 18px;line-height:1.5}
label{display:block;font-size:13px;color:#334150;margin:12px 0 5px;font-weight:500}
input{width:100%;box-sizing:border-box;background:#FAFBFD;border:1px solid #CFD8E3;border-radius:8px;color:#1A2229;padding:9px 11px;font-size:14px}
input:focus{outline:none;border-color:#4C7D00;box-shadow:0 0 0 2px rgba(118,185,0,.18)}
button{margin-top:18px;width:100%;background:#4C7D00;color:#fff;border:0;border-radius:8px;padding:10px;font-size:15px;font-weight:600;cursor:pointer}
button:hover{background:#3F6800}
button.link-btn{margin-top:0;width:auto;background:transparent;color:#4C7D00;padding:0;font-size:13px;font-weight:500}
button.link-btn:hover{text-decoration:underline;background:transparent}
.msg{padding:9px 12px;border-radius:8px;font-size:13px;margin-bottom:12px}
.err{background:#FEF2F2;color:#B42318;border:1px solid #FECDCA}.ok{background:#F0F9E8;color:#2F5E00;border:1px solid #B7DF85}
a{color:#4C7D00;text-decoration:none;font-weight:500}a:hover{text-decoration:underline}
.row{display:flex;justify-content:space-between;align-items:center;margin-top:16px;font-size:13px;color:#5A6674}
code{background:#F2F6EC;border:1px solid #C8E19E;color:#2F5E00;padding:2px 7px;border-radius:6px;letter-spacing:1px;font-weight:600}
"""


def page(title, body, status_code=200):
    return HTMLResponse(
        "<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>"
        "<meta name='viewport' content='width=device-width,initial-scale=1'>"
        f"<title>{html.escape(title)} · YOLO POC</title><style>{PAGE_CSS}</style></head>"
        f"<body><div class='card'>{body}</div></body></html>",
        status_code=status_code,
    )


@app.get("/", response_class=HTMLResponse)
def home(request: Request):
    u = current_session(request)
    if not u:
        return RedirectResponse("/login", status_code=302)
    csrf_tok, is_new = _ensure_csrf(request)
    resp = page(
        "已登录",
        f"<h1>YOLO POC 服务</h1><p class='sub'>当前账号：{html.escape(u['username'])}（{html.escape(u['role'])}）</p>"
        "<p class='sub'>请在工作台客户端里点击「用浏览器登录」完成设备授权。</p>"
        "<div class='row'><span>API 文档：<a href='/docs'>/docs</a></span>"
        "<form method='post' action='/logout' style='margin:0'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        "<button type='submit' class='link-btn'>退出登录</button></form></div>",
    )
    return _attach_csrf_cookie(resp, csrf_tok, is_new)


@app.get("/register", response_class=HTMLResponse)
def register_page(request: Request, msg: str = "", status_code: int = 200):
    csrf_tok, is_new = _ensure_csrf(request)
    err = f"<div class='msg err'>{html.escape(msg)}</div>" if msg else ""
    nxt = clean_next(request.query_params.get("next", "/"))
    nxt_q = urllib.parse.quote(nxt, safe="/")
    resp = page(
        "注册",
        f"<h1>注册账号</h1><p class='sub'>需要邀请码；注册完成后即可用于客户端设备授权。</p>{err}"
        "<form method='post' action='/register'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        f"<input type='hidden' name='next' value='{html.escape(nxt)}'>"
        "<label>用户名（3~20 位字母/数字/下划线）</label><input name='username' autocomplete='username' required>"
        "<label>密码（至少 6 位）</label><input name='password' type='password' autocomplete='new-password' required>"
        "<label>确认密码</label><input name='password2' type='password' autocomplete='new-password' required>"
        "<label>邀请码</label><input name='invite' required>"
        "<button type='submit'>注册</button></form>"
        "<div class='row'><span>已有账号？</span>"
        f"<a href='/login?next={html.escape(nxt_q)}'>去登录</a></div>",
        status_code=status_code,
    )
    return _attach_csrf_cookie(resp, csrf_tok, is_new)


@app.post("/register")
def register_submit(
    request: Request,
    username: str = Form(...),
    password: str = Form(...),
    password2: str = Form(...),
    invite: str = Form(...),
    csrf_token: str = Form(...),
    next: str = Form("/"),
):
    enforce_rate_limit("auth", client_ip(request), limit=15, window_sec=60)
    _verify_csrf(request, csrf_token)
    username = username.strip()
    nxt = clean_next(next)

    def fail(m):
        return register_page(request, msg=m, status_code=400)

    if not (3 <= len(username) <= 20) or not all(c.isalnum() or c == "_" for c in username):
        return fail("用户名需为 3~20 位字母、数字或下划线")
    if len(password) < 6 or len(password) > 128:
        return fail("密码长度需为 6~128 位")
    if password != password2:
        return fail("两次输入的密码不一致")
    if not hmac.compare_digest(invite.strip(), INVITE_CODE):
        return fail("邀请码不正确")
    pwd_hash = bcrypt.hashpw(password.encode("utf-8"), bcrypt.gensalt()).decode("ascii")
    tok = secrets.token_urlsafe(32)
    try:
        with _lock, db_conn() as conn:
            _cleanup_expired_locked(conn)
            conn.execute(
                "INSERT INTO users(username, pwd_hash, role, created_at) VALUES(?,?,?,?)",
                (username, pwd_hash, "user", now_iso()),
            )
            uid = conn.execute("SELECT id FROM users WHERE username=?", (username,)).fetchone()["id"]
            conn.execute(
                "INSERT INTO sessions(token, user_id, expires_at) VALUES(?,?,?)",
                (hash_token(tok), uid, future_iso(days=SESSION_TTL_DAYS)),
            )
    except sqlite3.IntegrityError:
        return fail("用户名已被占用")
    resp = RedirectResponse(nxt, status_code=302)
    resp.set_cookie(
        "sid", tok,
        httponly=True, samesite="lax", secure=COOKIE_SECURE, max_age=SESSION_TTL_DAYS * 86400,
    )
    return resp


@app.get("/login", response_class=HTMLResponse)
def login_page(request: Request, msg: str = "", status_code: int = 200):
    csrf_tok, is_new = _ensure_csrf(request)
    err = f"<div class='msg err'>{html.escape(msg)}</div>" if msg else ""
    nxt = clean_next(request.query_params.get("next", "/"))
    nxt_q = urllib.parse.quote(nxt, safe="/")
    resp = page(
        "登录",
        f"<h1>登录 YOLO POC</h1><p class='sub'>登录后返回客户端授权页。</p>{err}"
        "<form method='post' action='/login'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        f"<input type='hidden' name='next' value='{html.escape(nxt)}'>"
        "<label>用户名</label><input name='username' autocomplete='username' required>"
        "<label>密码</label><input name='password' type='password' autocomplete='current-password' required>"
        "<button type='submit'>登录</button></form>"
        f"<div class='row'><span>没有账号？</span><a href='/register?next={html.escape(nxt_q)}'>注册</a></div>",
        status_code=status_code,
    )
    return _attach_csrf_cookie(resp, csrf_tok, is_new)


@app.post("/login")
def login_submit(
    request: Request,
    username: str = Form(...),
    password: str = Form(...),
    csrf_token: str = Form(...),
    next: str = Form("/"),
):
    enforce_rate_limit("auth", client_ip(request), limit=15, window_sec=60)
    _verify_csrf(request, csrf_token)
    nxt = clean_next(next)
    with _lock, db_conn() as conn:
        row = conn.execute(
            "SELECT id, pwd_hash FROM users WHERE username=?",
            (username.strip(),),
        ).fetchone()
    if not row or not bcrypt.checkpw(password.encode("utf-8"), row["pwd_hash"].encode("ascii")):
        return login_page(request, msg="用户名或密码错误", status_code=401)
    tok = secrets.token_urlsafe(32)
    with _lock, db_conn() as conn:
        _cleanup_expired_locked(conn)
        conn.execute(
            "INSERT INTO sessions(token, user_id, expires_at) VALUES(?,?,?)",
            (hash_token(tok), row["id"], future_iso(days=SESSION_TTL_DAYS)),
        )
    resp = RedirectResponse(nxt, status_code=302)
    resp.set_cookie(
        "sid", tok,
        httponly=True, samesite="lax", secure=COOKIE_SECURE, max_age=SESSION_TTL_DAYS * 86400,
    )
    return resp


@app.post("/logout")
def logout_post(request: Request, csrf_token: str = Form(...)):
    _verify_csrf(request, csrf_token)
    tok = request.cookies.get("sid")
    if tok:
        with _lock, db_conn() as conn:
            conn.execute("DELETE FROM sessions WHERE token=?", (hash_token(tok),))
    resp = RedirectResponse("/login", status_code=302)
    resp.delete_cookie("sid")
    return resp


@app.get("/logout", response_class=HTMLResponse)
def logout_confirm_page(request: Request):
    """GET /logout 不直接执行登出（防跨站图片/链接 CSRF 强制登出），展示确认表单。"""
    csrf_tok, is_new = _ensure_csrf(request)
    resp = page(
        "退出登录",
        "<h1>退出登录</h1><p class='sub'>确认退出当前网页会话？</p>"
        "<form method='post' action='/logout'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        "<button type='submit'>确认退出</button></form>",
    )
    return _attach_csrf_cookie(resp, csrf_tok, is_new)


@app.get("/device", response_class=HTMLResponse)
def device_page(request: Request, code: str = ""):
    u = current_session(request)
    safe_code = code.strip().upper()
    if not u:
        target = f"/device?code={urllib.parse.quote(safe_code, safe='')}" if safe_code else "/device"
        return RedirectResponse(f"/login?next={urllib.parse.quote(target, safe='')}", status_code=302)
    csrf_tok, is_new = _ensure_csrf(request)
    body = "<h1>设备登录授权</h1>"
    if not safe_code:
        body += "<div class='msg err'>缺少设备码</div>"
        return _attach_csrf_cookie(page("设备授权", body), csrf_tok, is_new)
    with _lock, db_conn() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE user_code=?", (safe_code,)).fetchone()
    if not row:
        body += "<div class='msg err'>设备码不存在，请回到客户端重新点击登录。</div>"
        return _attach_csrf_cookie(page("设备授权", body), csrf_tok, is_new)
    if row["expires_at"] < now_iso():
        body += "<div class='msg err'>设备码已过期，请回到客户端重新点击登录。</div>"
        return _attach_csrf_cookie(page("设备授权", body), csrf_tok, is_new)
    if row["status"] in ("approved", "consumed"):
        body += f"<div class='msg ok'>此设备已授权（账号 {html.escape(u['username'])}）。可以回到客户端继续了。</div>"
        return _attach_csrf_cookie(page("设备授权", body), csrf_tok, is_new)
    body += (
        f"<p class='sub'>客户端请求以你的账号 <b>{html.escape(u['username'])}</b> 登录。</p>"
        f"<p style='font-size:13px;color:#5A6674'>请核对设备码：<code>{html.escape(row['user_code'])}</code></p>"
        "<form method='post' action='/device/approve'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        f"<input type='hidden' name='code' value='{html.escape(row['user_code'])}'>"
        "<button type='submit'>确认授权登录</button></form>"
        "<div class='row'><form method='post' action='/logout' style='margin:0'>"
        f"<input type='hidden' name='csrf_token' value='{html.escape(csrf_tok)}'>"
        "<button type='submit' class='link-btn'>切换账号</button></form></div>"
    )
    return _attach_csrf_cookie(page("设备授权", body), csrf_tok, is_new)


@app.post("/device/approve", response_class=HTMLResponse)
def device_approve(request: Request, code: str = Form(...), csrf_token: str = Form(...)):
    enforce_rate_limit("auth", client_ip(request), limit=15, window_sec=60)
    _verify_csrf(request, csrf_token)
    u = current_session(request)
    safe_code = code.strip().upper()
    if not u:
        target = f"/device?code={urllib.parse.quote(safe_code, safe='')}"
        return RedirectResponse(f"/login?next={urllib.parse.quote(target, safe='')}", status_code=302)
    with _lock, db_conn() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE user_code=?", (safe_code,)).fetchone()
        if not row:
            return page("设备授权", "<h1>设备登录授权</h1><div class='msg err'>设备码不存在</div>", status_code=404)
        if row["expires_at"] < now_iso():
            return page("设备授权", "<h1>设备登录授权</h1><div class='msg err'>设备码已过期</div>", status_code=400)
        if row["status"] == "pending":
            tok = secrets.token_urlsafe(32)
            conn.execute(
                "INSERT INTO api_tokens(token, user_id, created_at, expires_at) VALUES(?,?,?,?)",
                (hash_token(tok), u["id"], now_iso(), future_iso(days=TOKEN_TTL_DAYS)),
            )
            conn.execute(
                "UPDATE device_codes SET status='approved', user_id=?, token=? WHERE device_code=?",
                (u["id"], tok, row["device_code"]),
            )
    return page(
        "授权成功",
        f"<h1>授权成功</h1><div class='msg ok'>已授权账号 <b>{html.escape(u['username'])}</b>。可以关闭此页面，回到客户端继续使用。</div>",
    )


# ------------------------------------------------------------------ API

@app.post("/api/device/start")
def device_start(request: Request, payload: dict = None):
    enforce_rate_limit("device_start", client_ip(request), limit=20, window_sec=60)
    payload = payload or {}
    device_code = secrets.token_urlsafe(32)
    alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"
    user_code = "-".join("".join(secrets.choice(alphabet) for _ in range(4)) for _ in range(2))
    with _lock, db_conn() as conn:
        _cleanup_expired_locked(conn)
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
def device_token(request: Request, device_code: str):
    enforce_rate_limit("device_token", client_ip(request), limit=60, window_sec=60)
    with _lock, db_conn() as conn:
        row = conn.execute("SELECT * FROM device_codes WHERE device_code=?", (device_code,)).fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="device_code 不存在")
        if row["status"] == "consumed":
            return {"status": "consumed"}
        if row["expires_at"] < now_iso():
            return {"status": "expired"}
        if row["status"] == "approved":
            raw_tok = row["token"]
            u = conn.execute("SELECT id, username, role FROM users WHERE id=?", (row["user_id"],)).fetchone()
            # 一次性消费：令牌取走后立刻从 device_codes 抹除，防止后续轮询重放泄露
            conn.execute(
                "UPDATE device_codes SET status='consumed', token=NULL WHERE device_code=?",
                (device_code,),
            )
            if not raw_tok or not u:
                return {"status": "consumed"}
            return {
                "status": "approved",
                "token": raw_tok,
                "expires_in": TOKEN_TTL_DAYS * 86400,
                "user": {"id": u["id"], "username": u["username"], "role": u["role"]},
            }
    return {"status": "pending"}


@app.get("/api/me")
def api_me(user=Depends(require_api_user)):
    return {"id": user["id"], "username": user["username"], "role": user["role"]}


@app.post("/api/logout")
def api_logout(user=Depends(require_api_user)):
    """吊销当前 API Bearer 令牌。"""
    with _lock, db_conn() as conn:
        conn.execute("DELETE FROM api_tokens WHERE token=?", (user["_token_hash"],))
    return {"ok": True}


@app.post("/api/detect")
def api_detect(
    request: Request,
    files: list[UploadFile] = File(...),
    conf: float = Form(0.25),
    roi: str = Form(None),
    user=Depends(require_api_user),
):
    enforce_rate_limit("detect", f"u:{user['id']}", limit=10, window_sec=60)
    if not files:
        raise HTTPException(status_code=400, detail="请至少上传 1 张图片")
    if len(files) > MAX_UPLOAD_FILES:
        raise HTTPException(status_code=400, detail=f"单次最多上传 {MAX_UPLOAD_FILES} 张图片")
    if not math.isfinite(conf) or not (0.01 <= conf <= 0.99):
        raise HTTPException(status_code=400, detail="置信度阈值 conf 必须在 0.01 ~ 0.99 之间")

    if ROOT not in sys.path:
        sys.path.insert(0, ROOT)
    import detect as D

    parsed_roi = None
    if roi:
        try:
            parsed_roi = D._parse_roi_arg(roi)
        except Exception as ex:
            raise HTTPException(status_code=400, detail=str(ex))

    det_id = datetime.now().strftime("%Y%m%d_%H%M%S") + "_" + uuid.uuid4().hex[:6]
    out_dir = os.path.join(DATA_DIR, "users", str(user["id"]), "detections", det_id)
    up_dir = os.path.join(out_dir, "uploads")
    os.makedirs(up_dir, exist_ok=True)
    saved = []
    try:
        for idx, uf in enumerate(files, 1):
            fname = _safe_filename(uf.filename, idx)
            dst = os.path.join(up_dir, fname)
            written = 0
            with open(dst, "wb") as fp:
                while True:
                    chunk = uf.file.read(1024 * 1024)
                    if not chunk:
                        break
                    written += len(chunk)
                    if written > MAX_UPLOAD_BYTES:
                        raise HTTPException(
                            status_code=413,
                            detail=f"图片 {os.path.basename(uf.filename or fname)} 超过单文件上限 {MAX_UPLOAD_MB} MB",
                        )
                    fp.write(chunk)
            if written == 0:
                raise HTTPException(status_code=400, detail=f"上传的图片为空文件：{fname}")
            try:
                with Image.open(dst) as im:
                    im.verify()
            except Exception:
                raise HTTPException(status_code=400, detail=f"文件内容不是有效图片：{os.path.basename(uf.filename or fname)}")
            saved.append(dst)

        t0 = time.time()
        with _gpu_lock:
            model, device, weights = _ensure_model_loaded_locked()
            # 必须 vis_async=False：确保返回 HTTP 200 前总览与裁块 PNG 已完整落盘，避免立即拉图 404
            results = D.detect_files(
                saved, conf, out_dir,
                model=model, roi=parsed_roi, weights=weights, device=device,
                vis=True, vis_async=False,
            )
        total_sec = round(time.time() - t0, 2)
    except Exception:
        shutil.rmtree(out_dir, ignore_errors=True)
        raise

    summary = []
    for r in results:
        base = os.path.basename(r["overview"]) if r.get("overview") else ""
        boxes = []
        for b in r["boxes"]:
            boxes.append({
                "x1": b["x1"], "y1": b["y1"], "x2": b["x2"], "y2": b["y2"],
                "conf": b["conf"], "cls": b["cls"], "name": b["name"],
                "crop": os.path.basename(b["crop"]) if b.get("crop") else "",
            })
        summary.append({
            "file": os.path.basename(r["file"]),
            "overview": base,
            "width": r["width"],
            "height": r["height"],
            "boxes": boxes,
            "seconds": r["seconds"],
        })
    with _lock, db_conn() as conn:
        conn.execute(
            "INSERT INTO detections(id, user_id, created_at, out_dir, images, seconds, summary) VALUES(?,?,?,?,?,?,?)",
            (det_id, user["id"], now_iso(), out_dir, len(summary), total_sec, json.dumps(summary, ensure_ascii=False)),
        )
    return {
        "id": det_id,
        "seconds": total_sec,
        "results": summary,
        "device": "CPU" if str(device) == "cpu" else "GPU",
        "weights": weights,
    }


@app.get("/api/detections")
def api_detections(user=Depends(require_api_user)):
    with _lock, db_conn() as conn:
        rows = conn.execute(
            "SELECT id, created_at, images, seconds, summary FROM detections WHERE user_id=? ORDER BY created_at DESC LIMIT 50",
            (user["id"],),
        ).fetchall()
    return [
        {
            "id": r["id"],
            "created_at": r["created_at"],
            "images": r["images"],
            "seconds": r["seconds"],
            "results": json.loads(r["summary"]),
        }
        for r in rows
    ]


@app.get("/api/detections/{det_id}/file/{name}")
def api_detection_file(det_id: str, name: str, user=Depends(require_api_user)):
    safe_name = os.path.basename(name)
    if not safe_name or safe_name in (".", ".."):
        raise HTTPException(status_code=400, detail="文件名非法")
    with _lock, db_conn() as conn:
        row = conn.execute(
            "SELECT out_dir FROM detections WHERE id=? AND user_id=?",
            (det_id, user["id"]),
        ).fetchone()
    if not row:
        raise HTTPException(status_code=404, detail="记录不存在")
    root_dir = os.path.abspath(row["out_dir"])
    p = os.path.abspath(os.path.join(root_dir, safe_name))
    if os.path.commonpath([root_dir, p]) != root_dir or not os.path.isfile(p):
        raise HTTPException(status_code=404, detail="文件不存在")
    return FileResponse(p)


@app.get("/api/health")
def health():
    return {"ok": True, "time": now_iso()}
