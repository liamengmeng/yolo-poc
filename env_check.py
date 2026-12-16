# -*- coding: utf-8 -*-
"""
环境自检与离线清单生成：把 Python 版本 / 依赖包 / CUDA 状态以 JSON 输出，供工作台显示清单；
并支持 --wheel-list 生成单文件离线下载清单 HTML、--wheel-url 解析国内镜像 wheel 直链。

只依赖标准库，缺依赖时也能正常跑出结果（这正是它的用途）。
"""
import gzip
import html as _html
import importlib.util
import json
import os
import re
import string
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor, as_completed
from urllib.parse import urljoin
from urllib.request import Request, urlopen

try:
    from importlib.metadata import version as dist_version
except Exception:  # Python < 3.8
    dist_version = None

# ============================================================
# 统一国内镜像源（与 EnvForm.cs 保持完全一致；官方源仅作最后兜底并明确标注）
# ============================================================

MIRROR_PYPI_LIST = [
    ("阿里云镜像", "https://mirrors.aliyun.com/pypi/simple/"),
    ("清华镜像", "https://pypi.tuna.tsinghua.edu.cn/simple/"),
    ("华为云镜像", "https://repo.huaweicloud.com/repository/pypi/simple/"),
    ("官方源（兜底·较慢）", "https://pypi.org/simple/"),
]

MIRROR_TORCH_CU126_LIST = [
    ("阿里云镜像", "https://mirrors.aliyun.com/pytorch-wheels/cu126/"),
    ("上海交大镜像", "https://mirror.sjtu.edu.cn/pytorch-wheels/cu126/"),
    ("官方源（兜底·极慢）", "https://download.pytorch.org/whl/cu126/"),
]

MIRROR_TORCH_CPU_LIST = [
    ("阿里云镜像", "https://mirrors.aliyun.com/pytorch-wheels/cpu/"),
    ("上海交大镜像", "https://mirror.sjtu.edu.cn/pytorch-wheels/cpu/"),
    ("官方源（兜底·较慢）", "https://download.pytorch.org/whl/cpu/"),
]

PYTHON_INSTALLER_MIRRORS = [
    ("华为云镜像（推荐）", "https://repo.huaweicloud.com/python/3.11.9/python-3.11.9-amd64.exe"),
    ("npmmirror 镜像（备用）", "https://registry.npmmirror.com/-/binary/python/3.11.9/python-3.11.9-amd64.exe"),
    ("官方源（兜底·较慢）", "https://www.python.org/downloads/windows/"),
]

MIRROR_PYPI = MIRROR_PYPI_LIST[0][1]
MIRROR_TORCH = MIRROR_TORCH_CU126_LIST[0][1]

TORCH_VER = "2.8.0"
TORCHVISION_VER = "0.23.0"

# (import 名, pip 包名, 中文说明, 是否必需, 建议版本说明)
PACKAGES = [
    ("torch",       "torch",         "深度学习框架（训练与推理核心）", True,  "有 N 卡选 CUDA 12.6 版"),
    ("torchvision", "torchvision",   "Torch 视觉库（需与 torch 配套）", True,  "需与 torch 版本严格配套"),
    ("ultralytics", "ultralytics",   "YOLO 训练、检测与导出核心",       True,  ">= 8.4 才支持 YOLO26"),
    ("cv2",         "opencv-python", "OpenCV 图像处理",                True,  "最新稳定版（排除 4.13.0.90）"),
    ("numpy",       "numpy",         "数值与矩阵计算",                  True,  ">= 1.24"),
    ("PIL",         "pillow",        "Pillow 图像读写（支持中文路径）",  True,  "最新稳定版"),
    ("openvino",    "openvino",      "OpenVINO CPU 推理加速（可选）",   False, "2025 及以上"),
    ("onnxruntime", "onnxruntime",   "ONNX 跨平台推理（可选）",         False, "最新稳定版"),
]

_PYTAG = "cp%d%d" % (sys.version_info[0], sys.version_info[1])


def _default_download_urls(has_nv):
    """生成列表行「浏览器下载」默认 URL（统一优先阿里云镜像）。"""
    if has_nv:
        torch_u = "%storch-%s%%2Bcu126-%s-%s-win_amd64.whl" % (
            MIRROR_TORCH, TORCH_VER, _PYTAG, _PYTAG)
        tv_u = "%storchvision-%s%%2Bcu126-%s-%s-win_amd64.whl" % (
            MIRROR_TORCH, TORCHVISION_VER, _PYTAG, _PYTAG)
    else:
        torch_u = MIRROR_PYPI + "torch/"
        tv_u = MIRROR_PYPI + "torchvision/"
    return {
        "torch": torch_u,
        "torchvision": tv_u,
        "ultralytics": MIRROR_PYPI + "ultralytics/",
        "cv2": MIRROR_PYPI + "opencv-python/",
        "numpy": MIRROR_PYPI + "numpy/",
        "PIL": MIRROR_PYPI + "pillow/",
        "openvino": MIRROR_PYPI + "openvino/",
        "onnxruntime": MIRROR_PYPI + "onnxruntime/",
    }


# 完整依赖闭包：只写包名，具体版本由脚本按当前 Python 的 wheel 标签自动挑最新的。
# 为什么不交给 pip 自己解析：部分镜像不提供 PEP 658 元数据，pip 为了读依赖信息
# 会把 2.8GB 的 torch 整个下载下来，非常耗时。
DOWNLOAD_PLAN = [
    ("torch",                "深度学习核心（体积最大，建议优先开始下载）"),
    ("torchvision",          "Torch 视觉库（版本必须与 torch 配套）"),
    ("setuptools",           "基础运行依赖（Python 3.12+ 虚拟环境默认不含）"),
    ("filelock",             "torch 依赖：文件锁"),
    ("typing-extensions",    "torch 依赖：类型标注扩展"),
    ("sympy",                "torch 依赖：符号计算"),
    ("mpmath",               "sympy 依赖：高精度数学（需 < 1.4）"),
    ("networkx",             "torch 依赖：图结构"),
    ("jinja2",               "torch 依赖：模板引擎"),
    ("markupsafe",           "jinja2 依赖"),
    ("fsspec",               "torch 依赖：文件系统抽象"),
    ("ultralytics",          "YOLO 训练与检测核心（>= 8.4 支持 YOLO11/26）"),
    ("ultralytics-thop",     "ultralytics 依赖：计算量统计"),
    ("ultralytics-platform", "ultralytics 8.4+ 依赖（仅 Python >= 3.11 需要）"),
    ("httpx",                "ultralytics-platform 依赖（仅 Python >= 3.11 需要）"),
    ("httpcore",             "httpx 依赖（仅 Python >= 3.11 需要）"),
    ("h11",                  "httpcore 依赖（仅 Python >= 3.11 需要）"),
    ("anyio",                "httpx 依赖（仅 Python >= 3.11 需要）"),
    ("sniffio",              "anyio 依赖（仅 Python >= 3.11 需要）"),
    ("matplotlib",           "ultralytics 依赖：训练曲线与混淆矩阵绘图"),
    ("contourpy",            "matplotlib 依赖"),
    ("cycler",               "matplotlib 依赖"),
    ("fonttools",            "matplotlib 依赖"),
    ("kiwisolver",           "matplotlib 依赖"),
    ("packaging",            "matplotlib 依赖"),
    ("pyparsing",            "matplotlib 依赖"),
    ("python-dateutil",      "matplotlib 依赖"),
    ("six",                  "python-dateutil 依赖"),
    ("tzdata",               "python-dateutil 依赖：Windows 时区数据"),
    ("importlib-resources",  "matplotlib 依赖（仅 Python < 3.10 需要）"),
    ("zipp",                 "importlib-resources 依赖（仅 Python < 3.10 需要）"),
    ("scipy",                "ultralytics 依赖：科学计算"),
    ("pyyaml",               "ultralytics 依赖：配置读写"),
    ("requests",             "ultralytics 依赖：网络请求"),
    ("charset-normalizer",   "requests 依赖"),
    ("idna",                 "requests 依赖"),
    ("urllib3",              "requests 依赖"),
    ("certifi",              "requests 依赖：根证书"),
    ("tqdm",                 "ultralytics 依赖：进度条"),
    ("colorama",             "tqdm 依赖：Windows 彩色输出"),
    ("psutil",               "ultralytics 依赖：硬件信息"),
    ("py-cpuinfo",           "ultralytics 依赖：CPU 信息"),
    ("polars",               "ultralytics 依赖：数据表格引擎"),
    ("polars-runtime-32",    "polars 运行时（版本必须与 polars 完全一致）"),
    ("nvidia-ml-py",         "ultralytics 依赖：NVIDIA 显卡监控"),
    ("opencv-python",        "OpenCV 图像处理（排除 4.13.0.90）"),
    ("numpy",                "数值计算（torch / opencv 基础依赖）"),
    ("pillow",               "图像读写（支持中文路径）"),
]

# 版本约束：「取最新」可能撞上游的 Requires-Dist，这里按 PEP 440 写死。
VERSION_SPEC = {
    # sympy 1.14 要求 mpmath>=1.1.0,<1.4，取 1.4.x 会直接 ResolutionImpossible
    "mpmath": "<1.4",
    # ultralytics 明确排除 opencv-python 4.13.0.90
    "opencv-python": "!=4.13.0.90",
    # 必须 >= 8.4 才支持 YOLO26
    "ultralytics": ">=8.4",
}

# 条件依赖：上游 Requires-Dist 里带 marker 的包，条件不成立就不应出现在清单里。
NEEDS_WHEN = {
    "importlib-resources": "python_version < 3.10",
    "zipp": "python_version < 3.10",
    "ultralytics-platform": "python_version >= 3.11",
    "httpx": "python_version >= 3.11",
    "httpcore": "python_version >= 3.11",
    "h11": "python_version >= 3.11",
    "anyio": "python_version >= 3.11",
    "sniffio": "python_version >= 3.11",
}

# ============================================================
# 离线一键下载清单 HTML（单文件、零外部资源、离线可用；简约几何深色 + NVIDIA 绿）
# ============================================================

_HTML = """<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>YOLO POC 离线安装包清单</title>
<style>
:root{
  --bg:#0F1115;--card:#171A21;--surface:#1E222B;--hover:#262B36;--inset:#12141A;
  --border:#262B35;--border-strong:#373E4C;--divider:#20242D;
  --text:#F2F4F7;--sec:#B4BCC8;--muted:#858E9E;
  --nv:#76B900;--nv-h:#86CE08;--nv-d:#629C00;--nv-soft:#1C2A10;--nv-bd:#3E620E;
  --red:#E8554E;--red-soft:#30181A;--red-bd:#762E2C;
  --amber:#EBA834;--amber-soft:#2B2210;--amber-bd:#6E4F16;
}
*{box-sizing:border-box}
body{
  margin:0;padding:28px 24px 48px;background:var(--bg);color:var(--text);
  font-family:"Microsoft YaHei UI","Microsoft YaHei","Segoe UI",sans-serif;
  font-size:14px;line-height:1.6;-webkit-font-smoothing:antialiased;
}
.wrap{max-width:1160px;margin:0 auto}
.card{
  background:var(--card);border:1px solid var(--border);border-radius:4px;
  position:relative;overflow:hidden;margin-bottom:16px;
}
.card::before{
  content:"";position:absolute;top:0;left:0;width:40px;height:2px;background:var(--nv);
}
.hero{padding:22px 24px 20px}
.hero-top{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:12px;margin-bottom:10px}
.brand{display:flex;align-items:center;gap:12px}
.brand-bar{width:4px;height:26px;background:var(--nv);border-radius:1px;flex-shrink:0}
h1{margin:0;font-size:21px;font-weight:700;letter-spacing:.3px}
.badges{display:flex;flex-wrap:wrap;gap:8px}
.badge{
  display:inline-flex;align-items:center;gap:6px;padding:3px 10px;border-radius:3px;
  font-size:12px;background:var(--surface);border:1px solid var(--border);color:var(--sec);
}
.badge.nv{background:var(--nv-soft);border-color:var(--nv-bd);color:#B5F04A;font-weight:600}
.lead{margin:0 0 18px;color:var(--sec);font-size:14.5px}
.lead b{color:var(--text)}

.progress-box{
  background:var(--inset);border:1px solid var(--border);border-radius:4px;
  padding:16px 18px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:16px;
}
.prog-left{flex:1 1 360px;min-width:260px}
.prog-nums{display:flex;align-items:baseline;gap:12px;flex-wrap:wrap;margin-bottom:8px}
.prog-main{font-size:20px;font-weight:700;color:var(--text)}
.num-ok{color:var(--nv);font-weight:700}
.num-no{color:var(--red);font-weight:700}
.prog-sub{font-size:13px;color:var(--muted)}
.track{height:10px;background:#0B0D10;border:1px solid var(--border);border-radius:3px;overflow:hidden}
.fill{height:100%;background:var(--nv);transition:width .25s ease}

.cta-wrap{display:flex;flex-direction:column;align-items:flex-end;gap:6px}
#all{
  background:var(--nv);color:#0B0D0F;border:0;border-radius:4px;
  padding:13px 26px;font-size:15px;font-weight:700;font-family:inherit;
  cursor:pointer;letter-spacing:.2px;min-width:250px;
  box-shadow:0 4px 16px rgba(118,185,0,.22);transition:background .15s,transform .08s;
}
#all:hover:not(:disabled){background:var(--nv-h)}
#all:active:not(:disabled){background:var(--nv-d);transform:translateY(1px)}
#all:disabled{background:var(--surface);color:var(--muted);border:1px solid var(--border);box-shadow:none;cursor:default}
#all.done-btn{background:var(--nv-soft);color:#B5F04A;border:1px solid var(--nv-bd)}
.cta-note{font-size:12px;color:var(--muted);text-align:right;max-width:440px}

.steps{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin-bottom:16px}
@media(max-width:860px){.steps{grid-template-columns:1fr}}
.step{
  background:var(--card);border:1px solid var(--border);border-radius:4px;
  padding:14px 16px;position:relative;
}
.step-num{
  display:inline-flex;align-items:center;justify-content:center;
  width:22px;height:22px;border-radius:3px;background:var(--nv-soft);
  border:1px solid var(--nv-bd);color:#B5F04A;font-weight:700;font-size:12px;margin-right:8px;
}
.step-title{font-weight:700;color:var(--text);font-size:14px;margin-bottom:6px;display:flex;align-items:center}
.step-desc{margin:0;color:var(--sec);font-size:13px;line-height:1.65}
.step-desc b{color:var(--text)}
.kbd{
  display:inline-block;padding:1px 6px;border-radius:3px;font-size:12px;
  background:var(--surface);border:1px solid var(--border-strong);color:var(--text);
  font-family:Consolas,monospace;
}

.dir-card{padding:16px 20px}
.dir-head{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:10px;margin-bottom:10px}
.dir-title{font-weight:700;color:var(--text);font-size:14px}
.dir-hint{font-size:12.5px;color:var(--muted)}
.dir-bar{
  display:flex;align-items:center;gap:10px;background:var(--inset);
  border:1px solid var(--nv-bd);border-radius:4px;padding:10px 14px;
}
.dir-path{
  flex:1;font-family:Consolas,"Courier New",monospace;font-size:14px;
  color:#B5F04A;word-break:break-all;user-select:all;
}
.btn-sec{
  background:var(--surface);color:var(--text);border:1px solid var(--border-strong);
  border-radius:3px;padding:7px 14px;font-size:13px;font-family:inherit;
  cursor:pointer;white-space:nowrap;transition:background .12s,border-color .12s;
}
.btn-sec:hover{background:var(--hover);border-color:var(--nv)}
.scan-dirs{margin-top:8px;font-size:12px;color:var(--muted);line-height:1.7}
.scan-dirs code{
  font-family:Consolas,monospace;background:var(--inset);padding:1px 6px;
  border-radius:3px;border:1px solid var(--border);color:var(--sec);margin-right:6px;
  display:inline-block;margin-top:3px;
}

.warn-banner{
  background:var(--amber-soft);border:1px solid var(--amber-bd);border-left:3px solid var(--amber);
  border-radius:4px;padding:10px 14px;margin-bottom:16px;color:#F3CA7A;font-size:13px;
}

.tbl-card{padding:16px 20px 20px}
.toolbar{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:12px;margin-bottom:14px}
.filters{display:flex;flex-wrap:wrap;gap:8px}
.f{
  background:var(--surface);border:1px solid var(--border);color:var(--sec);
  border-radius:3px;padding:7px 14px;font-size:13px;font-family:inherit;cursor:pointer;
}
.f:hover{background:var(--hover);color:var(--text)}
.f.on{background:var(--nv-soft);border-color:var(--nv);color:#B5F04A;font-weight:700}
.search{
  background:var(--inset);border:1px solid var(--border);border-radius:3px;
  color:var(--text);padding:7px 12px;font-size:13px;font-family:inherit;min-width:220px;outline:none;
}
.search:focus{border-color:var(--nv)}

.table-wrap{overflow-x:auto}
table{width:100%;border-collapse:collapse;font-size:13.5px}
th{
  background:var(--surface);color:var(--muted);font-weight:700;font-size:12px;
  text-align:left;padding:10px 12px;border-bottom:1px solid var(--border);
  white-space:nowrap;
}
td{
  padding:10px 12px;border-bottom:1px solid var(--divider);vertical-align:middle;
}
tr.row-todo:hover td{background:rgba(232,85,78,.06)}
tr.row-done td{color:var(--muted)}
tr.row-done:hover td{background:rgba(118,185,0,.05)}
tr.grp-row td{
  padding:9px 12px;font-weight:700;font-size:13px;letter-spacing:.2px;
  border-top:1px solid var(--border);border-bottom:1px solid var(--border);
}
tr.grp-todo td{background:#21171A;color:#F48B86}
tr.grp-done td{background:#161E14;color:#A7DB46}

.pkg-name{font-family:Consolas,monospace;font-weight:700;color:var(--text);font-size:13.5px}
tr.row-done .pkg-name{color:var(--sec);font-weight:600}
.pkg-ver{font-family:Consolas,monospace;font-size:12.5px;color:var(--sec);white-space:nowrap}
.pill{
  display:inline-flex;align-items:center;gap:5px;padding:3px 9px;border-radius:3px;
  font-size:12px;font-weight:700;white-space:nowrap;border:1px solid transparent;
}
.pill.no{background:var(--red-soft);color:#FF8B85;border-color:var(--red-bd)}
.pill.warn{background:var(--amber-soft);color:#F7C266;border-color:var(--amber-bd)}
.pill.ok{background:var(--nv-soft);color:#A8E63A;border-color:var(--nv-bd)}
.pill.sent{background:#1B2638;color:#7CB4FF;border-color:#2D4A78}
.local-sub{display:block;font-size:11.5px;color:var(--muted);margin-top:3px;font-family:Consolas,monospace}

.src-tag{
  display:inline-block;padding:2px 7px;border-radius:3px;font-size:11.5px;
  background:var(--inset);border:1px solid var(--border);color:var(--sec);white-space:nowrap;
}
.src-tag.fallback{border-color:var(--amber-bd);color:#F7C266;background:var(--amber-soft)}

a.dl{
  display:inline-block;padding:5px 12px;border-radius:3px;text-decoration:none;
  font-size:12.5px;font-weight:700;white-space:nowrap;
  background:var(--nv);color:#0B0D0F;transition:background .12s;
}
a.dl:hover{background:var(--nv-h)}
a.dl.redl{
  background:var(--surface);color:var(--sec);border:1px solid var(--border);font-weight:500;
}
a.dl.redl:hover{background:var(--hover);color:var(--text);border-color:var(--border-strong)}
a.dl.clicked{background:#22334D;color:#99C5FF;border:1px solid #35527D}

.footer-guide{
  padding:16px 20px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:12px;
}
.footer-guide p{margin:0;color:var(--sec);font-size:13.5px}
.footer-guide b{color:#B5F04A}
details{margin-top:8px;color:var(--muted);font-size:12.5px}
summary{cursor:pointer;color:var(--sec)}
</style>
</head>
<body>
<div class="wrap">

  <!-- 顶部主卡：一句话说明 + 总进度 + 一键大按钮 -->
  <div class="card hero">
    <div class="hero-top">
      <div class="brand">
        <div class="brand-bar"></div>
        <h1>YOLO POC 离线安装包清单</h1>
      </div>
      <div class="badges">
        <span class="badge">Python {{PYTAG}}</span>
        <span class="badge nv">{{MODE_TAG}}</span>
        <span class="badge">下载源优先：阿里云 / 清华 / 上交国内镜像</span>
      </div>
    </div>
    <p class="lead">
      <b>这一页干什么：</b>帮你用浏览器高速下载所有必需组件——点右侧绿色大按钮把<b>未下载</b>的全部下完，再把下载好的 <code>.whl</code> 文件拖回软件一键离线安装。
    </p>
    <div class="progress-box">
      <div class="prog-left">
        <div class="prog-nums">
          <div class="prog-main">已下载 <span class="num-ok">{{DONE}}</span> / 共 {{COUNT}} 个</div>
          <div class="prog-sub">{{TODO_SUMMARY}}</div>
        </div>
        <div class="track"><div class="fill" style="width:{{PCT}}%"></div></div>
      </div>
      <div class="cta-wrap">
        <button id="all" data-todo="{{TODO}}">⬇ 一键下载未下载的 {{TODO}} 个</button>
        <div class="cta-note">只下载缺少的文件，已下载的不会重复请求；浏览器如询问「允许下载多个文件」请点<b>允许</b></div>
      </div>
    </div>
  </div>

  <!-- 三步傻瓜指引 -->
  <div class="steps">
    <div class="step">
      <div class="step-title"><span class="step-num">1</span>点上方绿色按钮开始下载</div>
      <p class="step-desc">程序已把大文件（<b>torch / torchvision</b>）排在最前先下。{{SIZE_NOTE}} 下载时<b>不要改文件名</b>，也不要重复点出带 <code>(1)</code> 的副本。</p>
    </div>
    <div class="step">
      <div class="step-title"><span class="step-num">2</span>打开下载目录全选 .whl 文件</div>
      <p class="step-desc">等浏览器下载列表全部完成后，打开下方展示的<b>下载目录</b>，按 <span class="kbd">Ctrl</span> + <span class="kbd">A</span> 全选所有 <code>.whl</code> 文件（或直接拖整个文件夹）。</p>
    </div>
    <div class="step">
      <div class="step-title"><span class="step-num">3</span>回到软件点「安装拖入文件」</div>
      <p class="step-desc">切回 <b>YOLO POC 工作台 →「0. 运行环境」</b>，把文件拖进虚线框，点击 <b>「安装拖入文件」</b> 即可全程离线装完；想刷新本页状态回软件再点一次 <b>「生成下载清单」</b>。</p>
    </div>
  </div>

  <!-- 醒目下载目录展示 -->
  <div class="card dir-card">
    <div class="dir-head">
      <div class="dir-title">📁 浏览器默认下载目录（下完的文件在这里找）</div>
      <div class="dir-hint">复制路径后粘贴到文件资源管理器地址栏即可直达</div>
    </div>
    <div class="dir-bar">
      <div class="dir-path" id="dlPath">{{PRIMARY_DIR}}</div>
      <button class="btn-sec" id="copyDir">复制目录路径</button>
    </div>
    <div class="scan-dirs">本次自动核对已扫描以下目录：{{SCAN_DIRS}}</div>
  </div>

  {{EXTRA_WARN}}

  <!-- 分组表格（未下载在前，已下载在后） -->
  <div class="card tbl-card">
    <div class="toolbar">
      <div class="filters">
        <button class="f on" data-f="all">全部 ({{COUNT}})</button>
        <button class="f" data-f="missing">只看未下载 ({{TODO}})</button>
        <button class="f" data-f="done">只看已下载 ({{DONE}})</button>
      </div>
      <input class="search" id="kw" type="text" placeholder="搜索包名或说明…">
    </div>
    <div class="table-wrap">
      <table>
        <thead>
          <tr>
            <th style="width:44px">#</th>
            <th style="width:190px">组件包名</th>
            <th style="width:140px">适配版本</th>
            <th style="width:185px">下载状态</th>
            <th>用途说明</th>
            <th style="width:120px">下载源</th>
            <th style="width:96px">操作</th>
          </tr>
        </thead>
        <tbody id="tb">
{{ROWS}}
        </tbody>
      </table>
    </div>
  </div>

  <!-- 底部回软件指引 + 折叠说明 -->
  <div class="card footer-guide">
    <p>全部变成 <b>✓ 已下载就绪</b> 后 → 回到软件 <b>「0. 运行环境」</b> → 拖入虚线框 → 点击 <b>「安装拖入文件」</b>（纯本地安装，不联网）。</p>
    <details>
      <summary>为什么清单里有 {{COUNT}} 个包？</summary>
      这是离线安装所需的完整依赖闭包：ultralytics 依赖 torch、matplotlib、polars 等，这些包又各自有底层依赖，离线安装时缺任何一个都会报错。本页面已自动按你电脑的 Python {{PYTAG}} 与显卡筛选好全部适配版本。
    </details>
  </div>

</div>
<script>
(function () {
  var btn = document.getElementById("all");
  var todo = parseInt(btn.getAttribute("data-todo"), 10) || 0;
  if (todo <= 0) {
    btn.disabled = true;
    btn.className = "done-btn";
    btn.textContent = "✓ 全部 " + {{COUNT}} + " 个安装包已就绪，请回软件安装";
  } else {
    btn.onclick = function () {
      var links = [].slice.call(document.querySelectorAll('tr.row-todo[data-done="0"] a.dl'));
      if (!links.length) return;
      var i = 0;
      btn.disabled = true;
      (function next() {
        if (i >= links.length) {
          btn.textContent = "✓ 已全部发起下载（共 " + links.length + " 个）— 下完回软件拖入安装";
          btn.className = "done-btn";
          return;
        }
        var a = links[i++];
        btn.textContent = "正在发起下载 " + i + " / " + links.length + " …";
        markTriggered(a);
        a.click();
        setTimeout(next, 1200);
      })();
    };
  }

  function markTriggered(a) {
    a.classList.add("clicked");
    a.textContent = "已发起";
    var tr = a.closest ? a.closest("tr") : a.parentNode.parentNode;
    if (tr && tr.getAttribute("data-done") === "0") {
      var pill = tr.querySelector(".pill");
      if (pill) {
        pill.className = "pill sent";
        pill.textContent = "↓ 已发起下载";
      }
    }
  }

  [].slice.call(document.querySelectorAll("a.dl")).forEach(function (a) {
    a.addEventListener("click", function () { markTriggered(a); });
  });

  // 复制目录路径（兼容离线 file:// 协议）
  var copyBtn = document.getElementById("copyDir");
  if (copyBtn) {
    copyBtn.onclick = function () {
      var text = document.getElementById("dlPath").textContent || "";
      function ok() {
        copyBtn.textContent = "✓ 已复制路径";
        setTimeout(function () { copyBtn.textContent = "复制目录路径"; }, 2200);
      }
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(ok, fallbackCopy);
      } else {
        fallbackCopy();
      }
      function fallbackCopy() {
        var ta = document.createElement("textarea");
        ta.value = text;
        ta.style.position = "fixed";
        ta.style.left = "-9999px";
        document.body.appendChild(ta);
        ta.select();
        try { document.execCommand("copy"); ok(); } catch (e) {}
        document.body.removeChild(ta);
      }
    };
  }

  // 分组筛选 + 关键字搜索
  var curMode = "all";
  var kwInput = document.getElementById("kw");
  function applyFilter() {
    var kw = (kwInput && kwInput.value || "").trim().toLowerCase();
    var todoVis = 0, doneVis = 0;
    [].slice.call(document.querySelectorAll("tr[data-done]")).forEach(function (tr) {
      var isDone = tr.getAttribute("data-done") === "1";
      var modeOk = curMode === "all" || (curMode === "missing" && !isDone) || (curMode === "done" && isDone);
      var textOk = !kw || (tr.textContent || "").toLowerCase().indexOf(kw) >= 0;
      var show = modeOk && textOk;
      tr.style.display = show ? "" : "none";
      if (show) { if (isDone) doneVis++; else todoVis++; }
    });
    var gTodo = document.querySelector("tr.grp-todo");
    var gDone = document.querySelector("tr.grp-done");
    if (gTodo) gTodo.style.display = todoVis > 0 ? "" : "none";
    if (gDone) gDone.style.display = doneVis > 0 ? "" : "none";
  }

  [].slice.call(document.querySelectorAll("button.f")).forEach(function (b) {
    b.onclick = function () {
      curMode = b.getAttribute("data-f");
      [].slice.call(document.querySelectorAll("button.f")).forEach(function (x) {
        x.className = x === b ? "f on" : "f";
      });
      applyFilter();
    };
  });
  if (kwInput) kwInput.addEventListener("input", applyFilter);
})();
</script>
</body>
</html>"""


def _ver_key(ver):
    """把版本号变成可比较的数字元组：2.0.10 > 2.0.2。"""
    return tuple(int(x) for x in re.findall(r"\d+", ver)) or (0,)


def _parse_cp_tag(tag):
    """把 cp311 / cp39 解析成 (3, 11) / (3, 9)，解析不了返回 None。"""
    if not tag or not tag.startswith("cp") or len(tag) < 4 or not tag[2:].isdigit():
        return None
    return (int(tag[2]), int(tag[3:]))


def _tag_ok(py_tags, abi, plat):
    """这个 wheel 能不能装在当前解释器上（Windows 64 位 / 纯 Python）。"""
    cur = sys.version_info[:2]
    cp = "cp%d%d" % cur
    pyver_tag = "py%d%d" % cur
    tags = py_tags.split(".")
    if plat == "any":
        return "py3" in tags or cp in tags or pyver_tag in tags
    if plat != "win_amd64":
        return False
    if abi == "none":
        return "py3" in tags or cp in tags or pyver_tag in tags
    if abi == "abi3":
        # cp38-abi3-win_amd64 这类向后兼容轮子：按 (major, minor) 元组精确比较
        for t in tags:
            parsed = _parse_cp_tag(t)
            if parsed is not None and parsed <= cur:
                return True
        return False
    return cp in tags and abi == cp


def _py_ok(requires):
    """data-requires-python 检查，例如 >=3.10 的包在 3.9 上要跳过。"""
    if not requires:
        return True
    try:
        from pip._vendor.packaging.specifiers import SpecifierSet
        from pip._vendor.packaging.version import Version
        pyver = "%d.%d.%d" % sys.version_info[:3]
        return Version(pyver) in SpecifierSet(requires)
    except Exception:
        m = re.search(r">=\s*3\.(\d+)", requires)
        if m and sys.version_info[1] < int(m.group(1)):
            return False
        m2 = re.search(r"<\s*3\.(\d+)", requires)
        if m2 and sys.version_info[1] >= int(m2.group(1)):
            return False
        return True


def _need_now(cond):
    """NEEDS_WHEN 的条件求值，例如 python_version < 3.10 或 >= 3.11。"""
    if not cond:
        return True
    m = re.match(r"python_version\s*(<=|>=|==|<|>)\s*(\d+)\.(\d+)", cond)
    if not m:
        return True
    cur = sys.version_info[:2]
    want = (int(m.group(2)), int(m.group(3)))
    return {"<": cur < want, ">": cur > want, "<=": cur <= want,
            ">=": cur >= want, "==": cur == want}[m.group(1)]


def _spec_ok(ver, spec):
    """版本是否满足 VERSION_SPEC / 固定 pin，例如 '<1.4' 或 '>=8.4' 或 '==1.36.1'。"""
    if not spec:
        return True
    try:
        from pip._vendor.packaging.specifiers import SpecifierSet
        from pip._vendor.packaging.version import Version
        return Version(ver) in SpecifierSet(spec)
    except Exception:
        for part in spec.split(","):
            m = re.match(r"(<=|>=|==|!=|<|>)\s*(\d+(?:\.\d+)*)", part.strip())
            if not m:
                continue
            op, want = m.group(1), _ver_key(m.group(2))
            got = _ver_key(ver)
            ok = {"<": got < want, ">": got > want, "<=": got <= want,
                  ">=": got >= want, "==": got == want, "!=": got != want}[op]
            if not ok:
                return False
        return True


def _pick(links, spec=None):
    """在 [(版本, 文件名, 直链)] 里挑满足版本约束的最新版；没有满足的返回 None。"""
    cand = [x for x in links if _spec_ok(x[0], spec)]
    if not cand:
        return None
    return max(cand, key=lambda x: _ver_key(x[0]))


def _parse_wheel_filename(fname):
    """解析合法 wheel 文件名，返回 (norm_dist, ver, py_tags, abi, plat) 或 None。
    兼容 PEP 427 的 5 段与带 build tag 的 6 段文件名。"""
    if not _valid_wheel(fname):
        return None
    parts = fname[:-4].split("-")
    if len(parts) < 5:
        return None
    dist = parts[0].lower().replace("_", "-")
    ver = parts[1]
    py_tags, abi, plat = parts[-3], parts[-2], parts[-1]
    return dist, ver, py_tags, abi, plat


def _fetch_html(url, timeout=20):
    req = Request(url, headers={"User-Agent": "YoloTrainer/1.0",
                                "Accept-Encoding": "gzip"})
    resp = urlopen(req, timeout=timeout)
    raw = resp.read()
    if "gzip" in (resp.headers.get("Content-Encoding") or ""):
        raw = gzip.decompress(raw)
    return raw.decode("utf-8", "replace")


def _parse_simple_links(page_url, html_text, allow_local_ver=False):
    """解析 PEP 503 Simple 索引页 HTML，兼容任意属性顺序、单双引号与大小写。"""
    out = []
    for m in re.finditer(r"<a\b([^>]*)>([^<]+)</a>", html_text, re.I):
        attrs, text = m.group(1), m.group(2).strip()
        if not text.endswith(".whl"):
            continue
        hm = re.search(r"""href\s*=\s*["']([^"']+)["']""", attrs, re.I)
        if not hm:
            continue
        href = hm.group(1)
        parsed = _parse_wheel_filename(text)
        if not parsed:
            continue
        _, ver, py_tags, abi, plat = parsed
        # 只认正式版本号，过滤 alpha/beta/rc 预览版（允许 +cu126/+cpu 本地标签按需放行）
        ver_pat = r"\d+(\.\d+)*(\+[a-z0-9]+)?" if allow_local_ver else r"\d+(\.\d+)*"
        if not re.fullmatch(ver_pat, ver):
            continue
        if not _tag_ok(py_tags, abi, plat):
            continue
        rp = re.search(r"""data-requires-python\s*=\s*["']([^"']*)["']""", attrs, re.I)
        needs = _html.unescape(rp.group(1)) if rp else ""
        if not _py_ok(needs):
            continue
        out.append((ver, text, urljoin(page_url, href.split("#")[0])))
    return out


def _page_links_with_fallback(name):
    """按国内镜像优先级抓取包索引页：阿里云 → 清华 → 华为云 → 官方源（最后兜底）。
    返回 (links, mirror_label)。"""
    last_err = None
    for label, base in MIRROR_PYPI_LIST:
        page = base + name + "/"
        try:
            html_text = _fetch_html(page, timeout=20)
            links = _parse_simple_links(page, html_text, allow_local_ver=False)
            if links:
                return links, label
            last_err = "镜像 %s 上无适配 Python %d.%d 的 wheel" % (
                label, sys.version_info[0], sys.version_info[1])
        except Exception as ex:
            last_err = "%s: %s" % (label, ex)
    raise RuntimeError(last_err or "所有镜像均读取失败")


def _url_reachable(url, timeout=6):
    """轻量探测直链是否存在（先 HEAD；仅在 405 不支持 HEAD 时退回 Range GET，超时立刻放弃）。"""
    from urllib.error import HTTPError
    try:
        req = Request(url, headers={"User-Agent": "YoloTrainer/1.0"}, method="HEAD")
        with urlopen(req, timeout=timeout) as resp:
            return 200 <= getattr(resp, "status", 200) < 400
    except HTTPError as e:
        if e.code != 405:
            return False
    except Exception:
        return False
    try:
        req = Request(url, headers={"User-Agent": "YoloTrainer/1.0", "Range": "bytes=0-0"}, method="GET")
        with urlopen(req, timeout=timeout) as resp:
            return 200 <= getattr(resp, "status", 200) < 400
    except Exception:
        return False


def _resolve_torch_wheel(pkg, use_cuda):
    """统一解析 torch / torchvision 直链：优先阿里云 → 上海交大 → 官方源（最后兜底）。
    返回 (version_str, filename, url, mirror_label)。"""
    base_ver = TORCH_VER if pkg == "torch" else TORCHVISION_VER
    if use_cuda:
        ver_str = base_ver + "+cu126"
        fn = "%s-%s-%s-%s-win_amd64.whl" % (pkg, ver_str, _PYTAG, _PYTAG)
        enc_fn = fn.replace("+", "%2B")
        for label, base in MIRROR_TORCH_CU126_LIST:
            url = base + enc_fn
            if _url_reachable(url, timeout=8):
                return ver_str, fn, url, label
        # 网络受限时仍默认给阿里云直链，交由浏览器通道尝试下载
        return ver_str, fn, MIRROR_TORCH_CU126_LIST[0][1] + enc_fn, MIRROR_TORCH_CU126_LIST[0][0]
    else:
        # CPU 版优先国内 pytorch-wheels/cpu 镜像，其次常规 PyPI 国内镜像
        ver_str = base_ver + "+cpu"
        fn = "%s-%s-%s-%s-win_amd64.whl" % (pkg, ver_str, _PYTAG, _PYTAG)
        enc_fn = fn.replace("+", "%2B")
        for label, base in MIRROR_TORCH_CPU_LIST:
            url = base + enc_fn
            if _url_reachable(url, timeout=8):
                return ver_str, fn, url, label
        links, label = _page_links_with_fallback(pkg)
        hit = _pick(links, "==" + base_ver) or _pick(links, None)
        if hit:
            return hit[0], hit[1], hit[2], label
        return base_ver, fn, MIRROR_PYPI + pkg + "/", MIRROR_PYPI_LIST[0][0]


def _valid_wheel(name):
    """文件名是不是合法 wheel：浏览器重复下载会生成 'xxx (1).whl'，pip 直接报
    not a supported wheel on this platform，扫到它必须当不存在处理。"""
    if not name.lower().endswith(".whl") or any(c in name for c in " ()"):
        return False
    return name[:-4].count("-") >= 4


def _scan_local_wheels(extra_dirs):
    """扫常见下载目录，返回 (主下载目录, 扫了的目录, {包名: [(文件名, 路径)]})。"""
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
    primary_dir = os.path.abspath(os.path.join(home, "Downloads"))
    add(primary_dir)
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
            full = os.path.join(d, n)
            try:
                if os.path.getsize(full) <= 0:
                    continue
            except Exception:
                continue
            key = n.split("-")[0].lower().replace("_", "-")
            idx.setdefault(key, []).append((n, full))
    return primary_dir, dirs, idx


def _local_wheel_compat(fname, pkg_name, use_cuda, spec):
    """核对本地已有 wheel 是否真的兼容当前 Python / 显卡 / 版本约束。"""
    parsed = _parse_wheel_filename(fname)
    if not parsed:
        return False, "文件名格式不合法"
    _, ver, py_tags, abi, plat = parsed
    if not _tag_ok(py_tags, abi, plat):
        return False, "不适配当前 Python %s（文件是 %s-%s-%s）" % (_PYTAG, py_tags, abi, plat)
    if pkg_name in ("torch", "torchvision"):
        has_cu = "+cu" in ver.lower()
        if use_cuda and not has_cu:
            return False, "本地是 CPU 版，当前机器有 N 卡需要 CUDA 12.6 版"
    base_ver = ver.split("+")[0]
    if spec and not _spec_ok(base_ver, spec):
        return False, "本地版本 %s 不满足要求（%s）" % (ver, spec)
    return True, ""


def gen_download_list(extra_dirs=None, force_mode=None):
    """按固定依赖闭包生成带直链的 HTML 清单（优先阿里云/清华/上交国内镜像）。"""
    gpus = nvidia_gpus()
    if force_mode == "cpu":
        use_cuda = False
    elif force_mode == "cuda":
        use_cuda = True
    else:
        use_cuda = bool(gpus)

    torch_pkgs = {"torch", "torchvision"}
    need = [n for n, _ in DOWNLOAD_PLAN
            if n not in torch_pkgs and _need_now(NEEDS_WHEN.get(n))]

    print("检测到硬件：%s → 生成【%s】依赖清单" % (
        ("NVIDIA 显卡: " + ", ".join(gpus)) if gpus else "未检测到 NVIDIA 显卡",
        "CUDA 12.6 显卡加速版" if use_cuda else "CPU 版",
    ))
    print("正在并行从国内镜像（阿里云 → 清华 → 华为云）读取 %d 个包的可用版本…" % len(need))

    pages = {}
    page_sources = {}
    with ThreadPoolExecutor(max_workers=8) as ex:
        futs = dict((ex.submit(_page_links_with_fallback, n), n) for n in need)
        for f in as_completed(futs):
            n = futs[f]
            try:
                links, src_label = f.result()
                pages[n] = links
                page_sources[n] = src_label
            except Exception as ex2:
                pages[n] = None
                page_sources[n] = "读取失败"
                print("[警告] %s 镜像读取失败：%s" % (n, ex2))

    # items: (包名, 版本, 直链, 说明, 期望文件名, 镜像来源, 版本约束)
    items = []
    picked = {}
    for name, desc in DOWNLOAD_PLAN:
        if not _need_now(NEEDS_WHEN.get(name)):
            print("[跳过] %s：当前 Python %d.%d 不需要" %
                  (name, sys.version_info[0], sys.version_info[1]))
            continue
        if name in torch_pkgs:
            try:
                ver, fn, url, src_label = _resolve_torch_wheel(name, use_cuda)
                items.append((name, ver, url, desc, fn, src_label, None))
                picked[name] = ver
                print("[%d] %s %s（%s）" % (len(items), name, ver, src_label))
            except Exception as ex2:
                fallback_url = (MIRROR_TORCH if use_cuda else MIRROR_PYPI + name + "/")
                items.append((name, "手动选择", fallback_url,
                              desc + "（直链解析失败，点右侧手动选）", "", "读取失败", None))
                print("[警告] %s 直链解析失败：%s" % (name, ex2))
            continue

        links = pages.get(name)
        src_label = page_sources.get(name, MIRROR_PYPI_LIST[0][0])
        if links is None:
            print("[提示] %s 页面读取失败，已保留手动下载链接" % name)
            items.append((name, "手动选择", MIRROR_PYPI + name + "/",
                          desc + "（镜像读取失败，点链接自行选择适配 %s 的 .whl）" % _PYTAG,
                          "", "需手动", VERSION_SPEC.get(name)))
            continue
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
        items.append((name, ver, url, desc, fn, src_label, spec))
        print("[%d] %s %s（%s）" % (len(items), name, ver, src_label))

    primary_dir, dirs, idx = _scan_local_wheels(extra_dirs)
    print("正在 %d 个本地目录里核对哪些已经下好且版本匹配…" % len(dirs))

    todo_rows = []
    done_rows = []
    incompat_count = 0

    for n, v, u, d, fn, src_label, spec in items:
        key = n.lower().replace("_", "-")
        candidates = idx.get(key, [])
        is_done = 0
        pill_cls = "no"
        pill_text = "● 未下载"
        sub_note = ""
        title_attr = ""

        # 1) 精确命中目标文件名
        exact_path = None
        for fname, path in candidates:
            if fn and fname.lower() == fn.lower():
                exact_path = path
                break

        if exact_path:
            is_done = 1
            pill_cls = "ok"
            pill_text = "✓ 已下载就绪"
            sub_note = os.path.basename(os.path.dirname(exact_path))
            title_attr = exact_path
        elif candidates:
            # 2) 看看有没有兼容的同包其他版本（不兼容的不能算已下载！）
            compat_hit = None
            bad_reason = ""
            for fname, path in candidates:
                ok_c, reason = _local_wheel_compat(fname, n, use_cuda, spec)
                if ok_c:
                    compat_hit = (fname, path)
                    break
                if not bad_reason:
                    bad_reason = "%s：%s" % (fname, reason)
            if compat_hit:
                is_done = 1
                pill_cls = "ok"
                pill_text = "✓ 本地已有兼容版"
                sub_note = compat_hit[0]
                title_attr = compat_hit[1]
            else:
                is_done = 0
                incompat_count += 1
                pill_cls = "warn"
                pill_text = "▲ 需重下（版本不匹配）"
                sub_note = bad_reason
                title_attr = bad_reason
        elif v == "手动选择":
            is_done = 0
            pill_cls = "warn"
            pill_text = "▲ 请手动下载"

        row_info = (is_done, n, v, u, d, src_label, pill_cls, pill_text, sub_note, title_attr)
        if is_done:
            done_rows.append(row_info)
        else:
            todo_rows.append(row_info)

    def render_row(seq, info):
        is_done, n, v, u, d, src_label, pill_cls, pill_text, sub_note, title_attr = info
        row_cls = "row-done" if is_done else "row-todo"
        t_attr = (' title="%s"' % _html.escape(title_attr, True)) if title_attr else ""
        sub_html = ('<span class="local-sub">%s</span>' % _html.escape(sub_note)) if sub_note else ""
        src_cls = "src-tag fallback" if ("兜底" in src_label or "失败" in src_label or "手动" in src_label) else "src-tag"
        a_cls = "dl redl" if is_done else "dl"
        a_txt = "重新下载" if is_done else "下载 .whl"
        return (
            '<tr class="%s" data-done="%d">'
            '<td>%d</td>'
            '<td class="pkg-name">%s</td>'
            '<td class="pkg-ver">%s</td>'
            '<td%s><span class="pill %s">%s</span>%s</td>'
            '<td>%s</td>'
            '<td><span class="%s">%s</span></td>'
            '<td><a class="%s" href="%s" target="_blank" rel="noopener">%s</a></td>'
            '</tr>'
            % (
                row_cls, is_done, seq,
                _html.escape(n), _html.escape(v),
                t_attr, pill_cls, _html.escape(pill_text), sub_html,
                _html.escape(d),
                src_cls, _html.escape(src_label),
                a_cls, _html.escape(u, True), a_txt,
            )
        )

    all_rows = []
    seq = 1
    if todo_rows:
        all_rows.append(
            '<tr class="grp-row grp-todo"><td colspan="7">'
            '🔴 未下载 / 需补齐（共 %d 个）— 请先点页面顶部绿色大按钮一键下载，或逐行点右侧下载'
            '</td></tr>' % len(todo_rows)
        )
        for info in todo_rows:
            all_rows.append(render_row(seq, info))
            seq += 1
    if done_rows:
        all_rows.append(
            '<tr class="grp-row grp-done"><td colspan="7">'
            '🟢 已在本机目录找到（共 %d 个）— 无需重复下载，悬停状态可看文件路径'
            '</td></tr>' % len(done_rows)
        )
        for info in done_rows:
            all_rows.append(render_row(seq, info))
            seq += 1

    total = len(items)
    done = len(done_rows)
    todo = len(todo_rows)
    pct = int(round(done * 100.0 / total)) if total > 0 else 100
    pytag = "cp%d%d（%d.%d · %d位）" % (
        sys.version_info[0], sys.version_info[1],
        sys.version_info[0], sys.version_info[1],
        struct.calcsize("P") * 8,
    )
    mode_tag = "CUDA 12.6 显卡加速版" if use_cuda else "CPU 通用版（无 NVIDIA 独显）"
    size_note = ("torch + torchvision 约 2.7 GB 较慢，其余合计不到 100 MB。"
                 if use_cuda else "CPU 版全部包合计约 300 MB，下载较快。")
    todo_summary = (
        "已全部下载就绪，可以直接回软件离线安装了！"
        if todo == 0
        else ("还缺 <span class='num-no'>%d</span> 个待下载（离线安装缺一个都装不上）" % todo)
    )
    extra_warn = ""
    if incompat_count > 0:
        extra_warn = (
            '<div class="warn-banner">'
            '注意：在本地目录发现 %d 个版本/Python 架构不匹配的旧 .whl 文件，已自动归入「未下载 / 需重下」。'
            '请先点上方按钮重新下载匹配版本，拖入软件安装时不要选旧文件。'
            '</div>' % incompat_count
        )
    if struct.calcsize("P") * 8 != 64 or not ((3, 10) <= sys.version_info[:2] <= (3, 12)):
        extra_warn += (
            '<div class="warn-banner">'
            '警告：当前 Python 为 %d.%d（%d 位），推荐安装 <b>64 位 Python 3.10 ~ 3.12</b>，'
            '否则部分深度学习包可能没有适配版本或安装失败。'
            '</div>' % (sys.version_info[0], sys.version_info[1], struct.calcsize("P") * 8)
        )

    scan_dirs_html = "".join("<code>%s</code>" % _html.escape(x) for x in dirs) if dirs else "（未找到默认下载目录）"
    html_out = (
        _HTML
        .replace("{{COUNT}}", str(total))
        .replace("{{DONE}}", str(done))
        .replace("{{TODO}}", str(todo))
        .replace("{{PCT}}", str(pct))
        .replace("{{PYTAG}}", _html.escape(pytag))
        .replace("{{MODE_TAG}}", _html.escape(mode_tag))
        .replace("{{SIZE_NOTE}}", _html.escape(size_note))
        .replace("{{TODO_SUMMARY}}", todo_summary)
        .replace("{{PRIMARY_DIR}}", _html.escape(primary_dir))
        .replace("{{SCAN_DIRS}}", scan_dirs_html)
        .replace("{{EXTRA_WARN}}", extra_warn)
        .replace("{{ROWS}}", "\n".join(all_rows))
    )

    out = os.path.join(tempfile.gettempdir(), "yolo_wheels.html")
    with open(out, "w", encoding="utf-8") as f:
        f.write(html_out)
    print("共 %d 个包，已下载 %d 个，还缺 %d 个" % (total, done, todo))
    print(out)
    return 0


def wheel_url(name, force_mode=None):
    """给一个包名，打印它当前 Python 能用的最新国内镜像 wheel 直链（遵守 VERSION_SPEC）。"""
    low = name.lower().replace("_", "-")
    if low in ("torch", "torchvision"):
        use_cuda = (force_mode == "cuda") if force_mode else bool(nvidia_gpus())
        try:
            ver, fn, url, src_label = _resolve_torch_wheel(low, use_cuda)
            print("已选版本：%s（%s · 来源：%s）" % (ver, fn, src_label))
            print(url)
            return 0
        except Exception as ex:
            print("解析失败：" + str(ex))
            return 1
    try:
        links, src_label = _page_links_with_fallback(low)
    except Exception as ex:
        print("解析失败：" + str(ex))
        return 1
    spec = VERSION_SPEC.get(low)
    hit = _pick(links, spec)
    if not hit:
        print("国内镜像上没有适配 Python %d.%d（约束 %s）的 wheel" % (
            sys.version_info[0], sys.version_info[1], spec or "无"))
        return 1
    ver, fn, url = hit
    print("已选版本：%s（%s · 来源：%s）" % (ver, fn, src_label))
    print(url)
    return 0


def nvidia_gpus():
    """不看 torch，直接问驱动：这样 CPU 版 torch 也能发现机器有 N 卡。"""
    try:
        out = subprocess.run(
            ["nvidia-smi", "--query-gpu=name", "--format=csv,noheader"],
            capture_output=True, text=True, timeout=8)
        if out.returncode != 0:
            return []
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
    force_mode = None
    if "--cpu" in args:
        force_mode = "cpu"
    elif "--cuda" in args:
        force_mode = "cuda"

    if "--wheel-list" in args:
        extra = []
        for i, a in enumerate(args):
            if a == "--extra-dir" and i + 1 < len(args):
                extra.append(args[i + 1])
        sys.exit(gen_download_list(extra, force_mode=force_mode))

    if "--wheel-url" in args:
        i = args.index("--wheel-url")
        if i + 1 >= len(args):
            print("用法：env_check.py --wheel-url <包名>")
            sys.exit(2)
        sys.exit(wheel_url(args[i + 1], force_mode=force_mode))

    gpus = nvidia_gpus()
    bits = struct.calcsize("P") * 8
    py_supported = (3, 10) <= sys.version_info[:2] <= (3, 12) and bits == 64
    dl_urls = _default_download_urls(bool(gpus))

    result = {
        "python": sys.version.split()[0],
        "python_bits": bits,
        "python_supported": py_supported,
        "in_venv": sys.prefix != getattr(sys, "base_prefix", sys.prefix),
        "pip_ok": importlib.util.find_spec("pip") is not None,
        "executable": sys.executable,
        "gpus": gpus,
        "torch_cuda": False,
        "cuda_version": None,
        "packages": [],
    }

    for module, dist, desc, required, recommend in PACKAGES:
        p = pkg_info(module, dist)
        p["desc"] = desc
        p["required"] = required
        p["recommend"] = recommend
        p["download_url"] = dl_urls.get(module, "")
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
