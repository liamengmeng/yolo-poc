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

# 安装时传给 pip 的规格；None 表示特殊处理（如 torch 要按显卡选 index-url）
PIP_SPEC = {
    "torch": None,
    "torchvision": None,
    "ultralytics": "ultralytics>=8.4",
    "cv2": "opencv-python",
    "numpy": "numpy>=1.24",
    "PIL": "pillow",
    "openvino": "openvino",
    "onnxruntime": "onnxruntime",
}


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
        p["pip_spec"] = PIP_SPEC.get(module)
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
                result["arch_supported"] = target in archs
                result["torch_archs"] = archs[-6:]
            except Exception:
                pass
    except Exception:
        result["torch_build"] = None

    print(json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
