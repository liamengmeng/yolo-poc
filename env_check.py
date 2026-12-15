# -*- coding: utf-8 -*-
"""
环境自检：把 Python 版本 / 依赖包 / CUDA 状态以 JSON 输出，供 YoloTrainer 显示清单。

只依赖标准库，缺依赖时也能正常跑出结果（这正是它的用途）。
"""
import json
import subprocess
import sys

try:
    from importlib.metadata import version as dist_version
except Exception:  # Python < 3.8
    dist_version = None

# (import 名, pip 包名, 中文说明, 是否必需, 建议版本说明)
PACKAGES = [
    ("torch",       "torch",         "深度学习框架（训练核心）", True,  "按显卡选 CPU / CUDA 版"),
    ("torchvision", "torchvision",   "Torch 视觉库",           True,  "需与 torch 版本配套"),
    ("ultralytics", "ultralytics",   "YOLO 训练与导出",        True,  ">= 8.4 才支持 YOLO26"),
    ("cv2",         "opencv-python", "OpenCV 图像处理",        True,  "最新稳定版"),
    ("numpy",       "numpy",         "数值计算",               True,  ">= 1.24"),
    ("PIL",         "pillow",        "Pillow 图像读写",        True,  "最新稳定版"),
    ("openvino",    "openvino",      "OpenVINO 加速（可选）",   False, "2025 及以上"),
    ("onnxruntime", "onnxruntime",   "ONNX 推理（可选）",       False, "最新稳定版"),
]

# 下载地址：浏览器通道实测可达 8MB/s，远快于 pip/命令行（公司网络对命令行限速）
_PYTAG = "cp%d%d" % (sys.version_info[0], sys.version_info[1])
DOWNLOAD_URL = {
    "torch": "https://mirror.sjtu.edu.cn/pytorch-wheels/cu126/torch-2.8.0%%2Bcu126-%s-%s-win_amd64.whl" % (_PYTAG, _PYTAG),
    "torchvision": "https://mirror.sjtu.edu.cn/pytorch-wheels/cu126/torchvision-0.23.0%%2Bcu126-%s-%s-win_amd64.whl" % (_PYTAG, _PYTAG),
    "ultralytics": "https://mirrors.aliyun.com/pypi/simple/ultralytics/",
    "cv2": "https://mirrors.aliyun.com/pypi/simple/opencv-python/",
    "numpy": "https://mirrors.aliyun.com/pypi/simple/numpy/",
    "PIL": "https://mirrors.aliyun.com/pypi/simple/pillow/",
    "openvino": "https://mirrors.aliyun.com/pypi/simple/openvino/",
    "onnxruntime": "https://mirrors.aliyun.com/pypi/simple/onnxruntime/",
}

MIRROR_PYPI = "https://mirrors.aliyun.com/pypi/simple/"
MIRROR_TORCH = "https://mirror.sjtu.edu.cn/pytorch-wheels/cu126/"

# 完整依赖闭包：只写包名，具体版本由脚本按当前 Python 的 wheel 标签自动挑最新的。
# 为什么不交给 pip 自己解析：阿里云镜像不提供 PEP 658 元数据，pip 为了读依赖信息
# 会把 2.8GB 的 torch 整个下载下来，实测 15 分钟都出不来结果。
DOWNLOAD_PLAN = [
    ("torch",              "训练核心（CUDA 12.6 版，用固定直链下载）"),
    ("torchvision",        "Torch 视觉库（CUDA 12.6 版，用固定直链下载）"),
    ("filelock",           "torch 依赖：文件锁"),
    ("typing-extensions",  "torch 依赖：类型标注"),
    ("sympy",              "torch 依赖：符号计算"),
    ("mpmath",             "sympy 依赖：高精度数学"),
    ("networkx",           "torch 依赖：图结构"),
    ("jinja2",             "torch 依赖：模板引擎"),
    ("markupsafe",         "jinja2 依赖"),
    ("fsspec",             "torch 依赖：文件系统抽象"),
    ("ultralytics",         "YOLO 训练与导出（>= 8.4 才支持 YOLO11/26）"),
    ("ultralytics-thop",    "ultralytics 依赖：算力统计"),
    ("matplotlib",          "ultralytics 依赖：绘图"),
    ("contourpy",           "matplotlib 依赖"),
    ("cycler",              "matplotlib 依赖"),
    ("fonttools",           "matplotlib 依赖"),
    ("kiwisolver",          "matplotlib 依赖"),
    ("packaging",           "matplotlib 依赖"),
    ("pyparsing",           "matplotlib 依赖"),
    ("python-dateutil",     "matplotlib 依赖"),
    ("six",                 "python-dateutil 依赖"),
    ("tzdata",              "python-dateutil 依赖：Windows 时区数据"),
    ("importlib-resources", "matplotlib 依赖（仅 Python < 3.10 需要）"),
    ("zipp",                "importlib-resources 依赖（仅 Python < 3.10 需要）"),
    ("scipy",               "ultralytics 依赖：科学计算"),
    ("pyyaml",              "ultralytics 依赖：配置读写"),
    ("requests",            "ultralytics 依赖：网络请求"),
    ("charset-normalizer",  "requests 依赖"),
    ("idna",                "requests 依赖"),
    ("urllib3",             "requests 依赖"),
    ("certifi",             "requests 依赖：根证书"),
    ("tqdm",                "ultralytics 依赖：进度条"),
    ("colorama",            "tqdm 依赖：Windows 彩色输出"),
    ("psutil",              "ultralytics 依赖：系统信息"),
    ("py-cpuinfo",          "ultralytics 依赖：CPU 信息"),
    ("polars",              "ultralytics 依赖：表格数据"),
    ("polars-runtime-32",   "polars 运行时（版本必须与 polars 完全一致）"),
    ("nvidia-ml-py",        "ultralytics 依赖：GPU 状态监控"),
    ("opencv-python",       "OpenCV 图像处理"),
    ("numpy",               "数值计算（torch / opencv 依赖）"),
    ("pillow",              "图像读写"),
]

# 版本约束：「取最新」会撞上游的 Requires-Dist，这里按 PEP 440 写死。
# 不写就默认取当前 Python 能装的最新版。
VERSION_SPEC = {
    # sympy 1.14 要求 mpmath>=1.1.0,<1.4，取 1.4.1 会直接 ResolutionImpossible
    "mpmath": "<1.4",
    # ultralytics 明确排除 opencv-python 4.13.0.90
    "opencv-python": "!=4.13.0.90",
}

# 条件依赖：上游 Requires-Dist 里带 marker 的包，条件不成立就不该出现在清单里。
# 只支持 python_version 与整数版本的比较（matplotlib / importlib-resources 用的就是这种）。
NEEDS_WHEN = {
    "importlib-resources": "python_version < 3.10",
    "zipp": "python_version < 3.10",
}

_HTML = """<!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
<title>YOLO Trainer 离线安装包清单</title>
<style>
body{font-family:"Microsoft YaHei",sans-serif;margin:32px;color:#243043;background:#f5f7fb}
h2{margin:0 0 10px}
p{color:#5b6b82;line-height:1.8}
table{border-collapse:collapse;width:100%;background:#fff;box-shadow:0 2px 8px rgba(30,50,80,.08)}
th,td{padding:9px 12px;border-bottom:1px solid #e6ebf3;text-align:left;font-size:14px}
th{background:#eef3fa;color:#3a4a63}
a{color:#2f6fed;font-weight:600;text-decoration:none}
a:hover{text-decoration:underline}
.tip{background:#fff8e6;border-left:4px solid #f0b429;padding:12px 16px;margin:16px 0;color:#7a5c00;line-height:1.9}
.big{background:#eef7ee;border-left:4px solid #3aa15a;padding:12px 16px;margin:16px 0;color:#1d6b36}
.stat{font-size:15px}
.ok{color:#1d6b36}
.no{color:#c0392b}
.st.ok{color:#1d6b36;font-weight:700}
.st.no{color:#c0392b;font-weight:700}
.st.warn{color:#b57300;font-weight:700}
#all{background:#2f6fed;color:#fff;border:0;border-radius:6px;padding:12px 22px;font-size:15px;
     font-family:inherit;font-weight:700;cursor:pointer;box-shadow:0 2px 6px rgba(47,111,237,.35)}
#all:hover{background:#1f5bd8}
#all:disabled{background:#9db8e8;cursor:default}
.f{background:#fff;border:1px solid #cbd7e8;color:#3a4a63;border-radius:5px;padding:7px 14px;
   font-size:14px;font-family:inherit;cursor:pointer;margin-right:8px}
.f.on{background:#e8f0ff;border-color:#2f6fed;color:#1f4fbf;font-weight:700}
</style></head><body>
<h2>YOLO Trainer 离线安装包清单</h2>
<p>共 <b>{{COUNT}}</b> 个包（对应 Python {{PYTAG}}）。<b>这些是一个完整的依赖闭包</b>：ultralytics 依赖 torch，
torch 又依赖 sympy、networkx、jinja2 等，所以选 2 个会带出一整串，缺任何一个都装不上。</p>
<p class="stat">已下载 <b class="ok">{{DONE}}</b> 个，还缺 <b class="no">{{TODO}}</b> 个。</p>
<p>
  <button class="f on" data-f="all">全部 {{COUNT}}</button>
  <button class="f" data-f="missing">只看未下载 {{TODO}}</button>
</p>
<p><button id="all" data-todo="{{TODO}}">一键下载未下载的 {{TODO}} 个</button>
<span style="color:#5b6b82;margin-left:14px">只下还缺的，已下载的不会重复请求；浏览器会询问「是否允许本站下载多个文件」，选<b>允许</b>。</span></p>
<div class="tip">
「状态」列是程序扫你电脑上的下载目录算出来的，不是猜的；下完再点一次「下载清单」就会变成 ✓。<br>
全部变成 ✓ 后，把文件全选拖进训练工具的「环境检查」窗口虚线框，再点 <b>安装拖入文件</b>（纯本地安装，不联网）。
</div>
<div class="big">只有 torch / torchvision 比较大（合计约 2.7 GB），其余加起来不到 100 MB，先让它们慢慢下。</div>
<table><tr><th>#</th><th>包名</th><th>版本</th><th>状态</th><th>说明</th><th>操作</th></tr>
{{ROWS}}
</table>
<script>
(function () {
  var btn = document.getElementById("all");
  var todo = parseInt(btn.getAttribute("data-todo"), 10) || 0;
  if (todo <= 0) {
    btn.disabled = true;
    btn.textContent = "已全部下载，无需下载";
    return;
  }
  btn.onclick = function () {
    // 只挑状态还是「未下载」的行：已下载的不再重复请求
    var as = [].slice.call(document.querySelectorAll('tr[data-done="0"] a.dl')), i = 0;
    btn.disabled = true;
    (function next() {
      if (i >= as.length) { btn.textContent = "已全部发起下载"; return; }
      btn.textContent = "正在发起下载 " + (i + 1) + " / " + as.length + " …";
      as[i++].click();
      setTimeout(next, 1200);
    })();
  };
})();
[].slice.call(document.querySelectorAll("button.f")).forEach(function (b) {
  b.onclick = function () {
    var mode = b.getAttribute("data-f");
    [].slice.call(document.querySelectorAll("button.f")).forEach(function (x) {
      x.className = x === b ? "f on" : "f";
    });
    [].slice.call(document.querySelectorAll("tr[data-done]")).forEach(function (tr) {
      tr.style.display = (mode === "missing" && tr.getAttribute("data-done") === "1") ? "none" : "";
    });
  };
});
</script>
</body></html>"""


def _ver_key(ver):
    """把版本号变成可比较的数字元组：2.0.10 > 2.0.2。"""
    return tuple(int(x) for x in __import__("re").findall(r"\d+", ver)) or (0,)


def _tag_ok(py_tags, abi, plat):
    """这个 wheel 能不能装在当前解释器上（只看 Windows / 纯 Python）。"""
    cp = "cp%d%d" % (sys.version_info[0], sys.version_info[1])
    tags = py_tags.split(".")
    if plat == "any":
        return "py3" in tags or cp in tags
    if plat != "win_amd64":
        return False
    if abi == "none":
        return "py3" in tags or cp in tags
    if abi == "abi3":
        # cp36-abi3-win_amd64 这类向后兼容轮子
        for t in tags:
            if t.startswith("cp") and t[2:].isdigit():
                return int(t[2:]) <= int(cp[2:])
        return False
    return py_tags == cp and abi == cp


def _py_ok(requires):
    """数据-requires-python 检查，例如 >=3.10 的包在 3.9 上要跳过。"""
    if not requires:
        return True
    try:
        from pip._vendor.packaging.specifiers import SpecifierSet
        from pip._vendor.packaging.version import Version
        pyver = "%d.%d.%d" % sys.version_info[:3]
        return Version(pyver) in SpecifierSet(requires)
    except Exception:
        import re
        m = re.search(r">=\s*3\.(\d+)", requires)
        if m and sys.version_info[1] < int(m.group(1)):
            return False
        return True


def _need_now(cond):
    """NEEDS_WHEN 的条件求值，例如 python_version < 3.10。只支持 python_version 比较。"""
    if not cond:
        return True
    import re
    m = re.match(r"python_version\s*(<=|>=|==|<|>)\s*(\d+)\.(\d+)", cond)
    if not m:
        return True
    cur = sys.version_info[:2]
    want = (int(m.group(2)), int(m.group(3)))
    return {"<": cur < want, ">": cur > want, "<=": cur <= want,
            ">=": cur >= want, "==": cur == want}[m.group(1)]


def _spec_ok(ver, spec):
    """版本是否满足 VERSION_SPEC / 固定 pin，例如 '<1.4' 或 '==1.36.1'。"""
    if not spec:
        return True
    import re
    try:
        from pip._vendor.packaging.specifiers import SpecifierSet
        from pip._vendor.packaging.version import Version
        return Version(ver) in SpecifierSet(spec)
    except Exception:
        # 没有 pip 时的极简回退：只认 '< x' / '<= x' / '== x' / '!= x'
        for part in spec.split(","):
            m = re.match(r"(<=|>=|==|!=|<|>)\s*(\d+(?:\.\d+)*)", part.strip())
            if not m:
                continue
            op, want = m.group(1), _ver_key(m.group(2))
            got = _ver_key(ver)
            ok = {"<": got < want, ">": got > want, "<=": got <= want,
                  ">=" : got >= want, "==": got == want, "!=": got != want}[op]
            if not ok:
                return False
        return True


def _pick(links, spec=None):
    """在 [(版本, 文件名, 直链)] 里挑满足版本约束的最新版；没有满足的返回 None。"""
    cand = [x for x in links if _spec_ok(x[0], spec)]
    if not cand:
        return None
    return max(cand, key=lambda x: _ver_key(x[0]))


def _page_links(name):
    """抓镜像的包页面，返回 [(版本, 文件名, 直链)]。"""
    import gzip
    import re
    from urllib.parse import urljoin
    from urllib.request import Request, urlopen

    page = MIRROR_PYPI + name + "/"
    req = Request(page, headers={"User-Agent": "YoloTrainer/1.0",
                                 "Accept-Encoding": "gzip"})
    resp = urlopen(req, timeout=30)
    raw = resp.read()
    # 索引页动辄几 MB，公司网络不限速但带宽小，必须 gzip 压一下
    if "gzip" in (resp.headers.get("Content-Encoding") or ""):
        raw = gzip.decompress(raw)
    html = raw.decode("utf-8", "replace")

    out = []
    for m in re.finditer(r'<a\s+href="([^"]+)"([^>]*)>([^<]+)</a>', html):
        href, attrs, text = m.group(1), m.group(2), m.group(3).strip()
        if not text.endswith(".whl"):
            continue
        parts = text[:-4].split("-")
        if len(parts) < 5:
            continue
        ver, py_tags, abi, plat = parts[-4], parts[-3], parts[-2], parts[-1]
        # 只认纯数字版本号，过滤 1.5.0a2 / 2.0.0rc1 这类预览版
        if not re.fullmatch(r"\d+(\.\d+)*", ver):
            continue
        if not _tag_ok(py_tags, abi, plat):
            continue
        rp = re.search(r'data-requires-python="([^"]*)"', attrs)
        needs = ""
        if rp:
            needs = (rp.group(1).replace("&gt;", ">").replace("&lt;", "<").replace("&amp;", "&"))
        if not _py_ok(needs):
            continue
        out.append((ver, text, urljoin(page, href.split("#")[0])))
    return out


def _valid_wheel(name):
    """文件名是不是合法 wheel：浏览器重复下载会生成 "xxx (1).whl"，pip 直接报
    not a supported wheel on this platform，扫到它必须当不存在处理。"""
    if not name.lower().endswith(".whl") or any(c in name for c in " ()"):
        return False
    return name[:-4].count("-") >= 4


def _scan_local_wheels(extra_dirs):
    """扫常见下载目录，返回 (扫了的目录, {包名: [(文件名, 路径)]})。"""
    import os
    import string

    dirs = []

    def add(p):
        if not p:
            return
        try:
            p = os.path.abspath(p)
            if os.path.isdir(p) and p not in dirs:
                dirs.append(p)
        except Exception:
            pass

    home = os.path.expanduser("~")
    add(os.path.join(home, "Downloads"))
    add(os.path.join(home, "Desktop"))
    add(os.getcwd())
    add(os.path.join(os.getcwd(), "wheels"))
    for d in (extra_dirs or []):
        add(d)
    # 浏览器/下载工具常把文件丢在某个盘根目录下的这些文件夹里
    for ch in string.ascii_uppercase:
        if ch in "AB":
            continue
        root = ch + ":\\"
        if not os.path.isdir(root):
            continue
        for n in ("QMDownload", "Downloads", "下载"):
            add(os.path.join(root, n))

    idx = {}
    for d in dirs:
        try:
            names = os.listdir(d)
        except Exception:
            continue
        for n in names:
            if not _valid_wheel(n):
                continue
            key = n.split("-")[0].lower().replace("_", "-")
            idx.setdefault(key, []).append((n, os.path.join(d, n)))
    return dirs, idx


def gen_download_list(extra_dirs=None):
    """按固定依赖闭包生成带直链的 HTML 清单（不做 pip 解析，避免下载 2.8GB 包体）。"""
    import os
    import tempfile
    from concurrent.futures import ThreadPoolExecutor, as_completed
    from urllib.parse import unquote

    # torch / torchvision：pip 解析会拖 2.8GB 包体，直接用固定 CUDA 直链
    fixed = {"torch": "2.8.0+cu126", "torchvision": "0.23.0+cu126"}
    need = [n for n, _ in DOWNLOAD_PLAN
            if n not in fixed and _need_now(NEEDS_WHEN.get(n))]

    print("正在并行读取镜像上 %d 个包的可用版本…" % len(need))
    pages = {}
    with ThreadPoolExecutor(max_workers=8) as ex:
        futs = dict((ex.submit(_page_links, n), n) for n in need)
        for f in as_completed(futs):
            n = futs[f]
            try:
                pages[n] = f.result()
            except Exception as ex2:
                pages[n] = None
                print("[警告] %s 读取失败：%s" % (n, ex2))

    # items: (包名, 版本, 直链, 说明, 期望文件名)
    items = []
    picked = {}
    for name, desc in DOWNLOAD_PLAN:
        if not _need_now(NEEDS_WHEN.get(name)):
            print("[跳过] %s：当前 Python %d.%d 不需要" %
                  (name, sys.version_info[0], sys.version_info[1]))
            continue
        if name in fixed:
            url = DOWNLOAD_URL[name]
            items.append((name, fixed[name], url, desc, unquote(url.rsplit("/", 1)[-1])))
            picked[name] = fixed[name]
            print("[%d] %s %s（固定直链）" % (len(items), name, fixed[name]))
            continue
        links = pages.get(name)
        if links is None:
            print("[跳过] %s 页面读取失败，需手动下载" % name)
            items.append((name, "手动选择", MIRROR_PYPI + name + "/",
                          desc + "（页面读取失败，点链接自行选）", ""))
            continue
        if not links:
            print("[跳过] %s 没有适配 Python %d.%d 的 wheel" %
                  (name, sys.version_info[0], sys.version_info[1]))
            continue
        # polars 把运行时拆成了独立包且要求 == 同版本，必须跟着已选的 polars 走
        spec = VERSION_SPEC.get(name)
        if name == "polars-runtime-32" and "polars" in picked:
            spec = "==" + picked["polars"]
        hit = _pick(links, spec)
        if hit is None:
            print("[跳过] %s 没有满足「%s」的 wheel（最新版是 %s）" %
                  (name, spec, max(links, key=lambda x: _ver_key(x[0]))[0]))
            continue
        ver, fn, url = hit
        picked[name] = ver
        items.append((name, ver, url, desc, fn))
        print("[%d] %s %s" % (len(items), name, ver))

    dirs, idx = _scan_local_wheels(extra_dirs)
    print("正在 %d 个下载目录里核对哪些已经下好了…" % len(dirs))

    rows = []
    done = 0
    for i, (n, v, u, d, fn) in enumerate(items, 1):
        key = n.lower().replace("_", "-")
        candidates = idx.get(key, [])
        state, cls, have, is_done = "未下载", "no", "", 0
        for fname, path in candidates:
            if fn and fname.lower() == fn.lower():
                state, cls, have, is_done = "✓ 已下载", "ok", path, 1
                break
        else:
            if candidates:
                state, cls, have, is_done = "✓ 已有其他版本", "warn", candidates[0][1], 1
        done += is_done
        title = (' title="%s"' % have.replace('"', "")) if have else ""
        rows.append(
            '<tr data-done="%d"><td>%d</td><td>%s</td><td>%s</td>'
            '<td class="st %s"%s>%s</td><td>%s</td>'
            '<td><a class="dl" href="%s" target="_blank">下载</a></td></tr>'
            % (is_done, i, n, v, cls, title, state, d, u))

    pytag = "cp%d%d（%d.%d）" % (sys.version_info[0], sys.version_info[1],
                               sys.version_info[0], sys.version_info[1])
    html = (_HTML.replace("{{COUNT}}", str(len(items)))
                 .replace("{{DONE}}", str(done))
                 .replace("{{TODO}}", str(len(items) - done))
                 .replace("{{PYTAG}}", pytag)
                 .replace("{{ROWS}}", "\n".join(rows)))
    out = os.path.join(tempfile.gettempdir(), "yolo_wheels.html")
    with open(out, "w", encoding="utf-8") as f:
        f.write(html)
    print("共 %d 个包，已下载 %d 个，还缺 %d 个" % (len(items), done, len(items) - done))
    print(out)
    return 0


def wheel_url(name):
    """给一个包名，打印它当前 Python 能用的最新 wheel 直链（供界面点「浏览器下载」用）。"""
    try:
        links = _page_links(name)
    except Exception as ex:
        print("解析失败：" + str(ex))
        return 1
    if not links:
        print("镜像上没有适配 Python %d.%d 的 wheel" % tuple(sys.version_info[:2]))
        return 1
    ver, fn, url = max(links, key=lambda x: _ver_key(x[0]))
    print("已选版本：%s（%s）" % (ver, fn))
    print(url)
    return 0


def nvidia_gpus():
    """不看 torch，直接问驱动：这样 CPU 版 torch 也能发现机器有 N 卡。"""
    try:
        out = subprocess.run(
            ["nvidia-smi", "--query-gpu=name", "--format=csv,noheader"],
            capture_output=True, text=True, timeout=8)
        return [x.strip() for x in out.stdout.splitlines() if x.strip()]
    except Exception:
        return []


def pkg_info(module, dist):
    info = {"module": module, "dist": dist, "ok": False, "version": None}
    try:
        __import__(module)
        info["ok"] = True
        if dist_version:
            try:
                info["version"] = dist_version(dist)
            except Exception:
                info["version"] = "已安装"
    except Exception as ex:
        info["error"] = str(ex)[:160]
    return info


def main():
    args = sys.argv[1:]
    if "--wheel-list" in args:
        extra = []
        for i, a in enumerate(args):
            if a == "--extra-dir" and i + 1 < len(args):
                extra.append(args[i + 1])
        sys.exit(gen_download_list(extra))
    if "--wheel-url" in args:
        i = args.index("--wheel-url")
        if i + 1 >= len(args):
            print("用法：env_check.py --wheel-url <包名>")
            sys.exit(2)
        sys.exit(wheel_url(args[i + 1]))
    result = {
        "python": sys.version.split()[0],
        "executable": sys.executable,
        "gpus": nvidia_gpus(),
        "torch_cuda": False,
        "cuda_version": None,
        "packages": [],
    }

    for module, dist, desc, required, recommend in PACKAGES:
        p = pkg_info(module, dist)
        p["desc"] = desc
        p["required"] = required
        p["recommend"] = recommend
        p["download_url"] = DOWNLOAD_URL.get(module, "")
        result["packages"].append(p)

    try:
        import torch
        result["torch_cuda"] = bool(torch.cuda.is_available())
        result["cuda_version"] = torch.version.cuda
        result["torch_build"] = "cuda" if torch.version.cuda else "cpu"
        result["arch_supported"] = None
        # is_available() 只说明驱动在，不代表这个 torch 编译进了当前显卡的算力架构。
        # 例如 cu116 的 wheel 不含 sm_89，跑 40 系会直接报 no kernel image。
        if torch.cuda.is_available():
            try:
                cap = torch.cuda.get_device_capability(0)
                target = "sm_%d%d" % (cap[0], cap[1])
                archs = torch.cuda.get_arch_list()
                result["device_arch"] = target
                result["torch_archs"] = archs[-6:]
                # 真正的判定：跑一个极小的矩阵乘。CUDA wheel 里通常不会列出 sm_89
                # 这类"中间"架构的 cubin，驱动会拿 PTX 现场编译，光比架构名会误报。
                try:
                    x = torch.randn(64, 64, device="cuda")
                    float((x @ x).sum().item())
                    result["cuda_selftest"] = "ok"
                    result["arch_supported"] = True
                except Exception as ex:
                    result["cuda_selftest"] = "fail"
                    result["cuda_error"] = str(ex)[:200]
                    result["arch_supported"] = target in archs
            except Exception:
                pass
    except Exception:
        result["torch_build"] = None

    print(json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
