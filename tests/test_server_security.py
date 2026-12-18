# -*- coding: utf-8 -*-
"""FastAPI 账号与检测服务安全加固单元测试（隔离临时目录，不污染 server/data/）。"""
import importlib
import io
import os
import re
import sqlite3
import sys
import tempfile
import types
import unittest

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

try:
    import bcrypt  # noqa: F401
    import fastapi  # noqa: F401
    from fastapi.testclient import TestClient
    HAS_SERVER_DEPS = True
except Exception:
    HAS_SERVER_DEPS = False


def _make_png_bytes(w=32, h=32):
    buf = io.BytesIO()
    Image.new("RGB", (w, h), color=(20, 40, 20)).save(buf, format="PNG")
    return buf.getvalue()


@unittest.skipUnless(HAS_SERVER_DEPS, "缺少 fastapi / httpx / bcrypt，跳过服务端集成测试")
class TestServerSecurity(unittest.TestCase):

    def setUp(self):
        self._td = tempfile.TemporaryDirectory()
        self._old_env = {k: os.environ.get(k) for k in (
            "YOLO_DATA_DIR", "YOLO_INVITE_CODE", "YOLO_MAX_UPLOAD_MB", "YOLO_MAX_UPLOAD_FILES"
        )}
        os.environ["YOLO_DATA_DIR"] = self._td.name
        os.environ["YOLO_INVITE_CODE"] = "test-secret-invite-99"
        os.environ["YOLO_MAX_UPLOAD_MB"] = "1"
        os.environ["YOLO_MAX_UPLOAD_FILES"] = "3"

        if "server.app" in sys.modules:
            del sys.modules["server.app"]
        self.mod = importlib.import_module("server.app")
        self.mod._rate_limiter.reset()
        self.client = TestClient(self.mod.app)

    def tearDown(self):
        self.client.close()
        for k, v in self._old_env.items():
            if v is None:
                os.environ.pop(k, None)
            else:
                os.environ[k] = v
        self._td.cleanup()

    def _extract_csrf(self, html_text):
        m = re.search(r"name='csrf_token' value='([^']+)'", html_text)
        self.assertIsNotNone(m, "页面应包含 csrf_token 隐藏字段")
        return m.group(1)

    def _register_and_get_token(self, username="alice", password="password123"):
        r = self.client.get("/register")
        self.assertEqual(r.status_code, 200)
        csrf = self._extract_csrf(r.text)
        r2 = self.client.post(
            "/register",
            data={
                "username": username,
                "password": password,
                "password2": password,
                "invite": "test-secret-invite-99",
                "csrf_token": csrf,
                "next": "/",
            },
            follow_redirects=False,
        )
        self.assertEqual(r2.status_code, 302)

        # 启动设备码 -> 网页批准 -> 轮询拿 token
        ds = self.client.post("/api/device/start").json()
        dp = self.client.get(f"/device?code={ds['user_code']}")
        self.assertEqual(dp.status_code, 200)
        csrf2 = self._extract_csrf(dp.text)
        ap = self.client.post(
            "/device/approve",
            data={"code": ds["user_code"], "csrf_token": csrf2},
        )
        self.assertEqual(ap.status_code, 200)

        tok_resp = self.client.get("/api/device/token", params={"device_code": ds["device_code"]}).json()
        self.assertEqual(tok_resp["status"], "approved")
        self.assertIn("token", tok_resp)
        return ds["device_code"], tok_resp["token"]

    def test_csrf_required_and_get_logout_safe(self):
        r = self.client.post(
            "/login",
            data={"username": "noone", "password": "wrong", "csrf_token": "forged"},
        )
        self.assertEqual(r.status_code, 403)

        # 注册登录后，GET /logout 不得直接销毁会话
        self._register_and_get_token("user_csrf")
        r_get = self.client.get("/logout", follow_redirects=False)
        self.assertEqual(r_get.status_code, 200)
        r_home = self.client.get("/", follow_redirects=False)
        self.assertEqual(r_home.status_code, 200)

    def test_device_token_one_time_pickup_hashed_storage_and_logout(self):
        device_code, raw_token = self._register_and_get_token("bob")

        # 1) 第二次轮询设备码不得再次返回 token（一次性消费防重放）
        again = self.client.get("/api/device/token", params={"device_code": device_code}).json()
        self.assertEqual(again["status"], "consumed")
        self.assertNotIn("token", again)

        # 2) 数据库中不得存明文 token，只存 SHA-256 哈希
        with sqlite3.connect(self.mod.DB_PATH) as conn:
            toks = [r[0] for r in conn.execute("SELECT token FROM api_tokens").fetchall()]
            dev_tok = conn.execute("SELECT token FROM device_codes WHERE device_code=?", (device_code,)).fetchone()[0]
        self.assertNotIn(raw_token, toks)
        self.assertIn(self.mod.hash_token(raw_token), toks)
        self.assertIsNone(dev_tok)

        # 3) URL ?token= 查询参数必须被拒绝
        r_q = self.client.get(f"/api/me?token={raw_token}")
        self.assertEqual(r_q.status_code, 401)

        # 4) Authorization: Bearer 合法通过
        headers = {"Authorization": f"Bearer {raw_token}"}
        r_ok = self.client.get("/api/me", headers=headers)
        self.assertEqual(r_ok.status_code, 200)
        self.assertEqual(r_ok.json()["username"], "bob")

        # 5) POST /api/logout 立即吊销令牌
        r_out = self.client.post("/api/logout", headers=headers)
        self.assertEqual(r_out.status_code, 200)
        r_after = self.client.get("/api/me", headers=headers)
        self.assertEqual(r_after.status_code, 401)

    def test_expired_api_token_rejected(self):
        _, raw_token = self._register_and_get_token("charlie")
        th = self.mod.hash_token(raw_token)
        with sqlite3.connect(self.mod.DB_PATH) as conn:
            conn.execute("UPDATE api_tokens SET expires_at='2020-01-01T00:00:00' WHERE token=?", (th,))
            conn.commit()
        r = self.client.get("/api/me", headers={"Authorization": f"Bearer {raw_token}"})
        self.assertEqual(r.status_code, 401)

    def test_clean_next_and_device_redirect_escaping(self):
        self.assertEqual(self.mod.clean_next("//evil.com"), "/")
        self.assertEqual(self.mod.clean_next("/\\evil.com"), "/")
        self.assertEqual(self.mod.clean_next("/ok\r\nSet-Cookie:a=1"), "/")
        self.assertEqual(self.mod.clean_next("/device?code=AB12"), "/device?code=AB12")

        r = self.client.get("/device?code=ABCD&x=1", follow_redirects=False)
        self.assertEqual(r.status_code, 302)
        loc = r.headers["location"]
        self.assertTrue(loc.startswith("/login?next="))
        self.assertNotIn("&x=1", loc)

    def test_upload_validation_dedup_vis_sync_and_acl(self):
        _, tok1 = self._register_and_get_token("det_user1")
        headers1 = {"Authorization": f"Bearer {tok1}"}

        # 构造 mock detect 模块，校验 server/app.py 传给 detect_files 的参数（必须 vis_async=False）
        recorded = {}
        fake_detect = types.ModuleType("detect")
        fake_detect._parse_roi_arg = lambda s: [float(x) for x in s.split(",")]
        fake_detect.pick_weights = lambda: os.path.join(self._td.name, "fake.pt")
        fake_detect.load_model = lambda w: "MOCK_MODEL"
        fake_detect.pick_device = lambda m, weights=None: "cpu"

        def fake_detect_files(files, conf, out_dir, **kwargs):
            recorded["files"] = list(files)
            recorded["conf"] = conf
            recorded["vis"] = kwargs.get("vis")
            recorded["vis_async"] = kwargs.get("vis_async")
            res = []
            for idx, f in enumerate(files):
                ov = os.path.join(out_dir, f"ov_{idx}.png")
                cp = os.path.join(out_dir, f"crop_{idx}.png")
                with open(ov, "wb") as fp:
                    fp.write(_make_png_bytes(16, 16))
                with open(cp, "wb") as fp:
                    fp.write(_make_png_bytes(8, 8))
                res.append({
                    "file": f, "overview": ov, "width": 32, "height": 32, "seconds": 0.01,
                    "boxes": [{"x1": 1, "y1": 1, "x2": 10, "y2": 10, "conf": 0.88, "cls": 0, "name": "class0", "crop": cp}],
                })
            return res

        fake_detect.detect_files = fake_detect_files
        with open(os.path.join(self._td.name, "fake.pt"), "wb") as fp:
            fp.write(b"fakeweights")

        old_detect = sys.modules.get("detect")
        sys.modules["detect"] = fake_detect
        try:
            png = _make_png_bytes()

            # 1) 伪造非图片内容被 PIL.verify 拦截
            r_fake = self.client.post(
                "/api/detect", headers=headers1,
                files=[("files", ("evil.png", b"not a real png image", "image/png"))],
                data={"conf": "0.35"},
            )
            self.assertEqual(r_fake.status_code, 400)

            # 2) 非法 conf 拦截
            r_conf = self.client.post(
                "/api/detect", headers=headers1,
                files=[("files", ("a.png", png, "image/png"))],
                data={"conf": "1.5"},
            )
            self.assertEqual(r_conf.status_code, 400)

            # 3) 超数量上限（> 3）拦截
            r_many = self.client.post(
                "/api/detect", headers=headers1,
                files=[("files", (f"i{k}.png", png, "image/png")) for k in range(4)],
                data={"conf": "0.35"},
            )
            self.assertEqual(r_many.status_code, 400)

            # 4) 超单文件大小上限（> 1MB）拦截 413
            r_big = self.client.post(
                "/api/detect", headers=headers1,
                files=[("files", ("big.png", b"0" * (1024 * 1024 + 100), "image/png"))],
                data={"conf": "0.35"},
            )
            self.assertEqual(r_big.status_code, 413)

            # 5) 同批两个同名 dup.png 不互覆，且 vis_async 必须为 False
            r_ok = self.client.post(
                "/api/detect", headers=headers1,
                files=[
                    ("files", ("dup.png", png, "image/png")),
                    ("files", ("dup.png", png, "image/png")),
                ],
                data={"conf": "0.35"},
            )
            self.assertEqual(r_ok.status_code, 200)
            self.assertEqual(len(recorded["files"]), 2)
            self.assertNotEqual(recorded["files"][0], recorded["files"][1])
            self.assertTrue(recorded["vis"])
            self.assertFalse(recorded["vis_async"])

            # 6) 立即取回生成的结果图成功；换第二个用户访问同 det_id 被 404 隔离
            det_id = r_ok.json()["id"]
            ov_name = r_ok.json()["results"][0]["overview"]
            self.assertEqual(self.client.get(f"/api/detections/{det_id}/file/{ov_name}", headers=headers1).status_code, 200)

            self.client.cookies.clear()
            _, tok2 = self._register_and_get_token("det_user2")
            r_acl = self.client.get(
                f"/api/detections/{det_id}/file/{ov_name}",
                headers={"Authorization": f"Bearer {tok2}"},
            )
            self.assertEqual(r_acl.status_code, 404)
        finally:
            if old_detect is not None:
                sys.modules["detect"] = old_detect
            else:
                sys.modules.pop("detect", None)

    def test_rate_limiting_blocks_brute_force(self):
        r = self.client.get("/login")
        csrf = self._extract_csrf(r.text)
        got_429 = False
        for _ in range(18):
            resp = self.client.post(
                "/login",
                data={"username": "noone", "password": "bad", "csrf_token": csrf},
            )
            if resp.status_code == 429:
                got_429 = True
                break
        self.assertTrue(got_429, "连续暴力登录必须触发 429 限流")

    def test_legacy_db_schema_auto_migrates_expires_at(self):
        # 模拟旧库缺少 api_tokens.expires_at 列，验证 init_db 平滑补列
        with sqlite3.connect(self.mod.DB_PATH) as conn:
            conn.execute("DROP TABLE api_tokens")
            conn.execute("CREATE TABLE api_tokens (token TEXT PRIMARY KEY, user_id INTEGER NOT NULL, created_at TEXT NOT NULL)")
            conn.commit()
        self.mod.init_db()
        with sqlite3.connect(self.mod.DB_PATH) as conn:
            cols = {r[1] for r in conn.execute("PRAGMA table_info(api_tokens)").fetchall()}
        self.assertIn("expires_at", cols)


if __name__ == "__main__":
    unittest.main()
