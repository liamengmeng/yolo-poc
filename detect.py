# -*- coding: utf-8 -*-
"""本机检测工具：对任意新图片跑切块检测并输出可视化结果与分段计时。

用法:
    python detect.py 图片.png
    python detect.py 某个文件夹
    python detect.py a.png b.png --conf 0.3 --open
    python detect.py a.png --weights runs/poc/weights/best.engine --batch 16 --no-vis --warmup 3 --repeat 10
    python detect.py a.png --blank-filter --no-vis

加速特性:
- 有 CUDA 时优先自动加载 best.engine（TensorRT），其次 best.pt，均走 GPU；
- GPU 推理默认开启 FP16（--no-fp16 可回退 FP32 对照精度）；
- 滑窗切片按可控 batch（默认 16，--batch 可调）分批送入模型，兼容 TensorRT 动态 batch；
- 支持暗场空白 tile 预筛（--blank-filter 开关，默认关闭，真值回归确认零漏检后开启）；
- 可视化写盘可关闭（--no-vis），开启时默认后台异步写盘不阻塞主路径（--vis-sync 可改为同步）；
- 输出解码/切块/预筛/推理/NMS/可视化分段耗时（ms），CUDA 路径自动同步保证计时准确。
"""
import argparse
import atexit
from concurrent.futures import ThreadPoolExecutor
import contextlib
import json
import os
import subprocess
import sys
import time

import cv2
import numpy as np
import torch
from PIL import Image
from ultralytics import YOLO

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import tile_postprocess as TP

WEIGHTS_DIR = os.path.join(HERE, "runs", "poc", "weights")
ENGINE_WEIGHTS = os.path.join(WEIGHTS_DIR, "best.engine")
WEIGHTS = os.path.join(WEIGHTS_DIR, "best.pt")
def _fallback_weights():
    """仓库随附权重：weights/best_YYYYMMDD_HHMM.pt 取最新一份，兼容旧版 weights/best.pt。"""
    d = os.path.join(HERE, "weights")
    try:
        dated = sorted(f for f in os.listdir(d)
                       if f.startswith("best_") and f.endswith(".pt"))
    except OSError:
        dated = []
    if dated:
        return os.path.join(d, dated[-1])
    return os.path.join(d, "best.pt")


FALLBACK_WEIGHTS = _fallback_weights()

NAMES = ["defect0", "defect1"]   # 仅当模型自身没带类别名时兜底
TILE = 640
STRIDE = 512
NMS_IOU = 0.5
DEFAULT_BATCH = 16
DEFAULT_BLANK_STD = 3.0
DEFAULT_BLANK_EDGE = 12.0
RED = (255, 0, 0)                # RGB（保留旧常量兼容）
RED_BGR = (0, 0, 255)            # OpenCV BGR 顺序
OVERVIEW = 1600

_VIS_EXECUTOR = None
_VIS_FUTURES = []
_PINNED_BUF_CACHE = {}
_ZERO_TILE_CACHE = {}
_NMS_FN = None


def _get_nms_fn():
    """兼容 Ultralytics 8.3/8.4：优先 ultralytics.utils.nms，回退 ultralytics.utils.ops。"""
    global _NMS_FN
    if _NMS_FN is not None:
        return _NMS_FN
    for mod_name in ("ultralytics.utils.nms", "ultralytics.utils.ops"):
        try:
            mod = __import__(mod_name, fromlist=["non_max_suppression"])
            fn = getattr(mod, "non_max_suppression", None)
            if callable(fn):
                _NMS_FN = fn
                return _NMS_FN
        except Exception:
            pass
    raise ImportError("未在 ultralytics.utils.nms/ops 中找到 non_max_suppression")


def cuda_ok():
    try:
        return torch.cuda.is_available() and torch.cuda.device_count() > 0
    except Exception:
        return False


def is_cpu_device(device):
    return str(device).strip().lower() == "cpu"


def cuda_sync(device):
    """CUDA 核函数异步执行：分段计时起止点必须同步才能拿到真实耗时。"""
    if isinstance(device, int) and cuda_ok():
        try:
            torch.cuda.synchronize()
        except Exception:
            pass


def normalize_device(device):
    if device is None:
        return None
    if isinstance(device, int):
        return device
    s = str(device).strip()
    low = s.lower()
    if low == "cpu":
        return "cpu"
    if low in ("gpu", "cuda"):
        return 0
    if low.startswith("cuda:") and low[5:].isdigit():
        return int(low[5:])
    if s.isdigit():
        return int(s)
    return s


def model_source_path(model, weights=None):
    """提取模型来源路径（兼容 .pt / .engine / .onnx / OpenVINO）。"""
    cands = [weights]
    if model is not None:
        for attr in ("ckpt_path", "model_name"):
            try:
                cands.append(getattr(model, attr, None))
            except Exception:
                pass
        try:
            m = getattr(model, "model", None)
            if isinstance(m, str):
                cands.append(m)
        except Exception:
            pass
    for c in cands:
        if c:
            s = str(c).strip()
            if s:
                return s.lower()
    return ""


def is_engine_model(model=None, weights=None):
    return model_source_path(model, weights).endswith(".engine")


def pick_weights():
    """有 NVIDIA 显卡时优先 TensorRT .engine（仅当不旧于 best.pt 时），其次 PyTorch .pt；
    没有显卡才退回 CPU 友好的 OpenVINO / ONNX；runs/poc/weights 缺失时兜底仓库自带 weights/best.pt。"""
    if cuda_ok():
        has_eng = os.path.exists(ENGINE_WEIGHTS)
        has_pt = os.path.exists(WEIGHTS)
        if has_eng and has_pt:
            try:
                if os.path.getmtime(WEIGHTS) > os.path.getmtime(ENGINE_WEIGHTS) + 1.0:
                    sys.stderr.write(
                        "[权重提示] 检测到 runs/poc/weights/best.pt 比 best.engine 更新，"
                        "自动优先加载新 best.pt（避免误用过期 TensorRT 引擎）。\n"
                    )
                    return WEIGHTS
            except OSError:
                pass
            return ENGINE_WEIGHTS
        if has_eng:
            return ENGINE_WEIGHTS
        if has_pt:
            return WEIGHTS
        if os.path.exists(FALLBACK_WEIGHTS):
            return FALLBACK_WEIGHTS
    ov = os.path.join(WEIGHTS_DIR, "best_openvino_model")
    if os.path.isdir(ov):
        return ov
    onnx = os.path.join(WEIGHTS_DIR, "best.onnx")
    if os.path.exists(onnx):
        return onnx
    if os.path.exists(WEIGHTS):
        return WEIGHTS
    if os.path.exists(FALLBACK_WEIGHTS):
        return FALLBACK_WEIGHTS
    return WEIGHTS


def fast_predict_kwargs(device, fp16=True, weights=None, model=None):
    """GPU 上默认启用 FP16 半精度推理（Ada sm_89 吞吐约为 FP32 的 4×）。
    TensorRT .engine 的精度在导出时已固化，直接沿用引擎原生精度；
    CPU 不启用半精度；--no-fp16 时在 GPU 显式关闭 half 以作 FP32 基线对照。"""
    if not isinstance(device, int):
        return {}
    if is_engine_model(model, weights):
        return {}
    if not fp16:
        return {"half": False}
    try:
        from ultralytics.cfg import DEFAULT_CFG_DICT
        if "quantize" in DEFAULT_CFG_DICT:
            return {"quantize": 16}
    except Exception:
        pass
    return {"half": True}


def openvino_xpu_ok():
    """本机 OpenVINO 是否有可用的 Intel GPU（核显/独显）"""
    try:
        import openvino as ov
        return any(str(d).upper().startswith("GPU") for d in ov.Core().available_devices)
    except Exception:
        return False


def pick_device(model, device=None, weights=None):
    """.engine / .pt 模型且 CUDA 可用 → GPU 0；openvino 模型优先 Intel GPU（xpu），没有则 CPU；onnx 默认 CPU。"""
    if device is not None:
        return normalize_device(device)
    p = model_source_path(model, weights)
    if (p.endswith(".engine") or p.endswith(".pt")) and cuda_ok():
        return 0
    if "_openvino_model" in p.lower() and openvino_xpu_ok():
        return "xpu"
    return "cpu"


def load_model(weights):
    """加载模型权重：.engine / .onnx 显式指定 task='detect'，避免 Ultralytics 输出猜测任务警告。"""
    if cuda_ok():
        try:
            # 滑窗推理存在变长尾批（如 100 块按 batch=16 分出尾批 4，ROI/空白预筛块数每图可变），
            # 必须保持 cudnn.benchmark=False，避免遇到新尾批尺寸时触发 1.5~3.5 秒 cuDNN 全层算法重搜！
            torch.backends.cudnn.benchmark = False
        except Exception:
            pass
    if str(weights or "").strip().lower().endswith((".engine", ".onnx")):
        return YOLO(weights, task="detect")
    return YOLO(weights)


def model_names(model):
    """取模型自带的类别名（训练时 data.yaml 的 names，来自标注目录的 classes.txt）"""
    try:
        n = getattr(model, "names", None)
    except Exception:
        n = None
    if isinstance(n, dict) and n:
        top = max(int(k) for k in n.keys())
        out = []
        for i in range(top + 1):
            v = n.get(i, n.get(str(i)))
            out.append(str(v) if v else "class%d" % i)
        return out
    if isinstance(n, (list, tuple)) and n:
        return [str(x) for x in n]
    return list(NAMES)


def ascii_label(name, cls):
    """OpenCV 画字不支持中文：非 ASCII 类名在总览图上退回 classN"""
    try:
        str(name).encode("ascii")
        return str(name)
    except Exception:
        return "class%d" % cls


def safe_file_name(s):
    for ch in '\\/:*?"<>|':
        s = str(s).replace(ch, "_")
    return s or "defect"


def positions(size, tile=TILE, stride=STRIDE):
    return TP.positions(size, tile=tile, stride=stride)


def read_image_bgr_with_backend(path):
    """高速读图并返回 (img_bgr, backend)，backend 为 'bmp_fast' / 'cv2' / 'pil'，便于计时埋点诊断。"""
    if not os.path.isfile(path):
        raise FileNotFoundError(f"图片不存在: {path}")
    if path.lower().endswith(".bmp"):
        fast = TP.fast_read_bmp_bgr(path)
        if fast is not None:
            return fast, "bmp_fast"
    raw = np.fromfile(path, dtype=np.uint8)
    img = cv2.imdecode(raw, cv2.IMREAD_COLOR) if raw.size > 0 else None
    if img is not None:
        return img, "cv2"
    with Image.open(path) as pil_img:
        rgb = np.asarray(pil_img.convert("RGB"))
    return cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR), "pil"


def read_image_bgr(path):
    """高速读图并原生支持 Windows 中文路径，输出 OpenCV/Ultralytics 标准 BGR ndarray。
    无压缩 8-bit 灰度 / 24-bit BGR BMP 走零拷贝直读（实测 5120×5120 灰度 BMP 仅约 6ms）。"""
    img, _ = read_image_bgr_with_backend(path)
    return img


def write_image_bgr(path, img_bgr, png_compression=1):
    """支持 Windows 中文路径的写图，PNG 默认压缩级别 1（较默认级别 3 写盘快 3~5×）。"""
    ext = os.path.splitext(path)[1].lower() or ".png"
    params = [int(cv2.IMWRITE_PNG_COMPRESSION), int(png_compression)] if ext == ".png" else []
    ok, buf = cv2.imencode(ext, img_bgr, params)
    if not ok:
        return False
    buf.tofile(path)
    return True


def is_blank_tile(tile_bgr, std_thr=DEFAULT_BLANK_STD, edge_thr=DEFAULT_BLANK_EDGE):
    """暗场空白 tile 预筛：4×4 INTER_AREA 降采样压制单像素噪点，保留 20×20 微缺陷特征。
    仅当灰度标准差 < std_thr 且最大邻域梯度 < edge_thr 时视作纯黑/平坦背景跳过。"""
    h, w = tile_bgr.shape[:2]
    sw, sh = max(4, w // 4), max(4, h // 4)
    small = cv2.resize(tile_bgr, (sw, sh), interpolation=cv2.INTER_AREA)
    gray = cv2.cvtColor(small, cv2.COLOR_BGR2GRAY) if small.ndim == 3 else small
    if float(gray.std()) >= std_thr:
        return False
    g = gray.astype(np.int16)
    dx = int(np.abs(g[:, 1:] - g[:, :-1]).max()) if g.shape[1] > 1 else 0
    dy = int(np.abs(g[1:, :] - g[:-1, :]).max()) if g.shape[0] > 1 else 0
    return max(dx, dy) < edge_thr


def _get_zero_tile(tile_sz):
    arr = _ZERO_TILE_CACHE.get(tile_sz)
    if arr is None:
        arr = np.zeros((tile_sz, tile_sz, 3), dtype=np.uint8)
        _ZERO_TILE_CACHE[tile_sz] = arr
    return arr


def _get_pinned_u8_buffer(batch_sz, tile_sz, pin=True):
    """复用按 (batch, tile) 缓存的 uint8 主机缓冲（CUDA 下使用锁页内存加速 H2D DMA）。"""
    key = (int(batch_sz), int(tile_sz), bool(pin))
    buf = _PINNED_BUF_CACHE.get(key)
    if buf is None:
        t = torch.empty((batch_sz, tile_sz, tile_sz, 3), dtype=torch.uint8)
        if pin and cuda_ok():
            try:
                t = t.pin_memory()
            except Exception:
                pass
        if len(_PINNED_BUF_CACHE) > 8:
            _PINNED_BUF_CACHE.clear()
        _PINNED_BUF_CACHE[key] = t
        buf = t
    return buf


def _inspect_runtime(model, device, weights=None):
    """读取底层模型真实运行设备、真实 FP16 状态与当前 GPU 显存余量（MB）。"""
    if is_cpu_device(device):
        _dev_str = "cpu"
    elif isinstance(device, int):
        _dev_str = f"cuda:{device}"
    else:
        _dev_str = str(device)
    info = {
        "actual_device": _dev_str,
        "actual_fp16": False,
        "vram_used_mb": 0,
        "vram_free_mb": 0,
        "vram_total_mb": 0,
    }
    ab = getattr(getattr(model, "predictor", None), "model", None)
    if ab is not None:
        if hasattr(ab, "fp16"):
            info["actual_fp16"] = bool(ab.fp16)
        inner = getattr(ab, "model", None)
        if inner is not None and hasattr(inner, "parameters"):
            try:
                p0 = next(inner.parameters())
                info["actual_device"] = str(p0.device)
                info["actual_fp16"] = (p0.dtype == torch.float16)
            except Exception:
                pass
    elif is_engine_model(model, weights):
        info["actual_fp16"] = True

    if isinstance(device, int) and cuda_ok():
        try:
            dev_idx = int(device) if isinstance(device, int) else 0
            free_b, total_b = torch.cuda.mem_get_info(dev_idx)
            alloc_b = torch.cuda.memory_allocated(dev_idx)
            info["vram_free_mb"] = int(round(free_b / (1024.0 * 1024.0)))
            info["vram_total_mb"] = int(round(total_b / (1024.0 * 1024.0)))
            info["vram_used_mb"] = int(round(alloc_b / (1024.0 * 1024.0)))
        except Exception:
            pass
    return info


def _can_use_fast_pt(model, device, weights, tile_sz):
    """检查当前模型是否适合走直连 GPU 前向（仅标准 PyTorch .pt 非 end2end 检测头）。"""
    if is_cpu_device(device) or not cuda_ok():
        return False
    if is_engine_model(model, weights):
        return False
    src = model_source_path(model, weights)
    if src and not src.endswith(".pt"):
        return False
    ab = getattr(getattr(model, "predictor", None), "model", None)
    if ab is None or not getattr(ab, "pt", False):
        return False
    if getattr(ab, "end2end", False) or getattr(getattr(ab, "model", None), "end2end", False):
        return False
    return int(tile_sz) > 0


def _fast_pt_batch_forward(ab, batch_imgs, valid_len, pad_b, tile_sz, device, fp16, raw_conf):
    """直连 PyTorch AutoBackend 批量推理（零 LetterBox / 锁页 DMA / GPU 侧归一化 / 精确子段计时）。

    返回 (det_list_valid, prep_ms, fwd_ms, post_ms, d2h_ms)，det_list_valid 每项为 (K,6) ndarray。
    """
    nms_fn = _get_nms_fn()

    use_fp16 = bool(fp16 and not is_cpu_device(device))
    dev_obj = torch.device(f"cuda:{device}" if isinstance(device, int) else str(device))
    if use_fp16 and not getattr(ab, "fp16", False):
        try:
            ab.model.half()
            ab.fp16 = True
        except Exception:
            use_fp16 = False
    elif (not use_fp16) and getattr(ab, "fp16", False):
        ab.model.float()
        ab.fp16 = False

    # 1) 预处理：填充可复用锁页 uint8 缓冲 + 异步 H2D + GPU 上 BGR->RGB / HWC->CHW / FP16 归一化
    t0 = time.perf_counter()
    buf = _get_pinned_u8_buffer(pad_b, tile_sz, pin=True)
    buf_np = buf.numpy()
    for i in range(valid_len):
        buf_np[i] = batch_imgs[i]
    if valid_len < pad_b:
        buf_np[valid_len:pad_b].fill(0)
    x = buf.to(dev_obj, non_blocking=True)
    x = x.flip(-1).permute(0, 3, 1, 2).contiguous()
    x = x.half() if use_fp16 else x.float()
    x /= 255.0
    cuda_sync(device)
    prep_ms = (time.perf_counter() - t0) * 1000.0

    # 2) 纯 GPU 前向
    t0 = time.perf_counter()
    raw = ab(x)
    cuda_sync(device)
    fwd_ms = (time.perf_counter() - t0) * 1000.0

    # 3) 批内 NMS（沿用 Ultralytics 标准 non_max_suppression，iou_thres=0.7, max_det=300）
    t0 = time.perf_counter()
    nms_out = nms_fn(raw, conf_thres=raw_conf, iou_thres=0.7, max_det=300)
    cuda_sync(device)
    post_ms = (time.perf_counter() - t0) * 1000.0

    # 4) 结果搬回 CPU（仅搬有效切片且有框的结果）
    t0 = time.perf_counter()
    valid_dets = []
    for i in range(valid_len):
        det = nms_out[i]
        if det is None or len(det) == 0:
            valid_dets.append(None)
        else:
            arr = det.detach().cpu().numpy()
            if arr.ndim != 2 or arr.shape[1] < 6:
                raise RuntimeError(f"unexpected fast_pt NMS shape: {arr.shape}")
            valid_dets.append(arr)
    d2h_ms = (time.perf_counter() - t0) * 1000.0
    return valid_dets, prep_ms, fwd_ms, post_ms, d2h_ms


def warmup_model(model, device, batch_size=DEFAULT_BATCH, fp16=True, rounds=1, weights=None):
    """按固定预热桶（16 / 8 / 4）预热模型并自检直连 GPU 路径，彻底消除首图与变长尾批卡顿。"""
    wb = max(1, int(batch_size)) if isinstance(device, int) else 1
    kw = fast_predict_kwargs(device, fp16=fp16, weights=weights, model=model)

    # 先通过一次标准 model.predict 初始化 Ultralytics predictor 与 AutoBackend（完成 fuse 与 fp16 转换）
    dummy_init = [_get_zero_tile(TILE) for _ in range(wb)]
    model.predict(dummy_init, device=device, verbose=False, imgsz=TILE, batch=wb, **kw)
    cuda_sync(device)

    warm_batches = [wb]
    if isinstance(device, int):
        for b in (16, 8, 4):
            if b <= wb and b not in warm_batches:
                warm_batches.append(b)

    # 启动期自检直连 GPU 快速路径：通过则用直连路径热完 {16, 8, 4} 全部桶，失败则安全回退 Ultralytics
    fast_ok = False
    if _can_use_fast_pt(model, device, weights, TILE):
        try:
            ab = model.predictor.model
            infer_ctx = torch.inference_mode if hasattr(torch, "inference_mode") else contextlib.nullcontext
            with infer_ctx():
                for _ in range(max(1, int(rounds))):
                    for b in warm_batches:
                        tiles_b = [_get_zero_tile(TILE) for _ in range(b)]
                        dets, _, _, _, _ = _fast_pt_batch_forward(
                            ab, tiles_b, b, b, TILE, device, fp16, 0.25
                        )
                        if not isinstance(dets, list) or len(dets) != b:
                            raise RuntimeError("unexpected fast_pt output length")
            fast_ok = True
        except Exception as ex:
            sys.stderr.write(f"[加速提示] 直连 GPU 路径自检未通过，安全回退标准 Ultralytics 路径: {ex}\n")
            fast_ok = False
    setattr(model, "_yolo_poc_fast_pt", fast_ok)

    if not fast_ok:
        for _ in range(max(1, int(rounds))):
            for b in warm_batches:
                if b == wb:
                    continue
                dummy = [_get_zero_tile(TILE) for _ in range(b)]
                model.predict(dummy, device=device, verbose=False, imgsz=TILE, batch=b, **kw)
    cuda_sync(device)


def submit_vis_task(fn, *args, **kwargs):
    """将可视化绘图与 PNG 写盘提交到后台单线程队列，不阻塞推理主路径。"""
    global _VIS_EXECUTOR
    if _VIS_EXECUTOR is None:
        _VIS_EXECUTOR = ThreadPoolExecutor(max_workers=1, thread_name_prefix="yolo_vis")
    # 清理已完成任务，避免常驻服务长期运行积累引用
    _VIS_FUTURES[:] = [f for f in _VIS_FUTURES if not f.done()]
    fut = _VIS_EXECUTOR.submit(fn, *args, **kwargs)
    _VIS_FUTURES.append(fut)
    return fut


def flush_vis_tasks():
    """等待后台所有可视化任务写盘完毕，返回后台累计可视化耗时（ms）。"""
    total_ms = 0.0
    pending = list(_VIS_FUTURES)
    _VIS_FUTURES.clear()
    for fut in pending:
        try:
            ms = fut.result()
            if isinstance(ms, (int, float)):
                total_ms += float(ms)
        except Exception as ex:
            sys.stderr.write(f"[可视化警告] 后台写盘失败: {ex}\n")
    return total_ms


def _shutdown_vis_executor():
    global _VIS_EXECUTOR
    flush_vis_tasks()
    if _VIS_EXECUTOR is not None:
        try:
            _VIS_EXECUTOR.shutdown(wait=True)
        except Exception:
            pass
        _VIS_EXECUTOR = None


atexit.register(_shutdown_vis_executor)


def _render_and_save_vis(arr_bgr, merged, names, W, H, overview_path, crop_entries):
    """在 BGR 图上绘制总览图与检出裁块并写盘（供同步与后台异步共用）。"""
    t0 = time.perf_counter()
    # 兼容零拷贝 BMP 倒序/广播视图：仅在需要落盘可视化时物化为连续内存
    if not arr_bgr.flags["C_CONTIGUOUS"]:
        arr_bgr = np.ascontiguousarray(arr_bgr)
    canvas = cv2.resize(arr_bgr, (OVERVIEW, max(1, int(OVERVIEW * H / W))))
    k = OVERVIEW / float(W)
    for i, m in enumerate(merged):
        cls_id = int(m[5])
        label = names[cls_id] if cls_id < len(names) else ("class%d" % cls_id)
        cx, cy = int((m[0] + m[2]) / 2 * k), int((m[1] + m[3]) / 2 * k)
        cv2.circle(canvas, (cx, cy), 22, RED_BGR, 3)
        cv2.putText(canvas, f"{i} {ascii_label(label, cls_id)} {m[4]:.2f}", (cx + 24, cy - 24),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.7, RED_BGR, 2)
    write_image_bgr(overview_path, canvas, png_compression=1)

    for m, crop_path in crop_entries:
        pad = 80
        x1, y1 = int(max(0, m[0] - pad)), int(max(0, m[1] - pad))
        x2, y2 = int(min(W, m[2] + pad)), int(min(H, m[3] + pad))
        crop = arr_bgr[y1:y2, x1:x2].copy()
        cv2.rectangle(crop, (int(m[0]) - x1, int(m[1]) - y1),
                      (int(m[2]) - x1, int(m[3]) - y1), RED_BGR, 3)
        write_image_bgr(crop_path, crop, png_compression=1)
    return (time.perf_counter() - t0) * 1000.0


def format_timing_line(timings, tag=""):
    t = timings
    prefix = f"[计时]{tag} " if tag else "[计时] "
    backend = t.get("decode_backend") or ("cache" if t.get("cache_hit") else "")
    b_tag = f"[{backend}]" if backend else ""
    reload_part = f" | reload={t['reload_ms']:.1f}" if t.get("reload_ms") else ""
    sub = ""
    if "fwd_ms" in t:
        sub = (f" [prep={t.get('prep_ms', 0):.1f}/fwd={t.get('fwd_ms', 0):.1f}/"
               f"post={t.get('post_ms', 0):.1f}/d2h={t.get('d2h_ms', 0):.1f}"
               f" via={t.get('infer_path', '?')} b={t.get('batches', '?')}]")
    return (f"{prefix}total={t['total_ms']:.1f}ms{b_tag} "
            f"(decode={t['decode_ms']:.1f} | filter={t['filter_ms']:.1f} | tile={t['tile_ms']:.1f} | "
            f"infer={t['infer_ms']:.1f}{sub} | nms={t['nms_ms']:.1f} | vis={t['vis_ms']:.1f}{reload_part}) | "
            f"tiles={t['tiles_run']}/{t['tiles_total']} dev={t.get('actual_device', t.get('device', '?'))}/"
            f"{'FP16' if t.get('actual_fp16', t.get('fp16')) else 'FP32'}")


def summarize_timings(timing_list):
    """计算多次重复测速的 Mean / P50 / P95 汇总（ms）。"""
    keys = ("total_ms", "decode_ms", "tile_ms", "filter_ms", "infer_ms", "nms_ms", "vis_ms")
    out = {}
    for k in keys:
        vals = np.array([float(t[k]) for t in timing_list], dtype=np.float64)
        out[k] = {
            "mean": float(np.mean(vals)),
            "p50": float(np.percentile(vals, 50)),
            "p95": float(np.percentile(vals, 95)),
        }
    return out


IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff")


def collect(paths):
    files = []
    for p in paths:
        if os.path.isdir(p):
            for f in sorted(os.listdir(p)):
                if f.lower().endswith(IMG_EXTS):
                    files.append(os.path.join(p, f))
        elif os.path.isfile(p):
            files.append(p)
        else:
            print(f"[跳过] 不存在: {p}")
    return files


def _parse_roi_arg(raw):
    if not raw:
        return None
    if isinstance(raw, (list, tuple)) and len(raw) >= 4:
        return [float(raw[i]) for i in range(4)]
    parts = [s.strip() for s in str(raw).replace(";", ",").split(",") if s.strip()]
    if len(parts) != 4:
        raise ValueError(f"ROI 格式应为 x1,y1,x2,y2（归一化 0~1），当前为: {raw}")
    vals = [float(p) for p in parts]
    if vals[2] <= vals[0] or vals[3] <= vals[1]:
        raise ValueError(f"ROI 范围无效: {vals}")
    return vals


def _raw_floor_conf(conf, class_conf, consensus_boost):
    """计算送入 YOLO predict 的最低候选阈值（兼容数字、dict 与中文类别名阈值）。"""
    vals = []
    for src in (conf, class_conf):
        if isinstance(src, (int, float)):
            vals.append(float(src))
        elif isinstance(src, dict):
            for v in src.values():
                try:
                    vals.append(float(v))
                except Exception:
                    pass
        elif isinstance(src, str) and src.strip():
            s = src.strip()
            if s.startswith("{"):
                try:
                    obj = json.loads(s)
                    if isinstance(obj, dict):
                        for v in obj.values():
                            try:
                                vals.append(float(v))
                            except Exception:
                                pass
                except Exception:
                    pass
            else:
                for item in s.split(","):
                    part = item.split(":", 1)[1] if ":" in item else (
                        item.split("=", 1)[1] if "=" in item else item)
                    try:
                        vals.append(float(part.strip()))
                    except Exception:
                        pass
    vals = [min(max(v, 0.001), 0.999) for v in vals]
    floor = min(vals) if vals else 0.25
    if consensus_boost:
        floor = max(0.05, floor * 0.75)
    return round(floor, 4)


def detect_one(model, path, conf, out_dir=None, roi=None, device="cpu",
               batch_size=DEFAULT_BATCH, fp16=True,
               blank_filter=False, blank_std=DEFAULT_BLANK_STD, blank_edge=DEFAULT_BLANK_EDGE,
               vis=True, vis_async=True, weights=None,
               tile=TILE, stride=None, iou_thr=NMS_IOU, ios_thr=TP.DEFAULT_IOS_THR,
               edge_penalty=TP.DEFAULT_EDGE_PENALTY, stitch_edge=True, merge_mode="nms",
               class_conf=None, tta=None, consensus_boost=False,
               roi_strict=True, roi_mode="center",
               preloaded_bgr=None, cache_hit=False, decode_wait_ms=None, decode_backend=None):
    t_total_0 = time.perf_counter()
    base = os.path.splitext(os.path.basename(path))[0]
    tile_sz = max(64, int(tile or TILE))
    stride_sz = int(stride) if stride is not None else (STRIDE if tile_sz == TILE else max(32, tile_sz - 128))

    # 1) 读盘与解码（优先命中后台预读/重检缓存，未命中则走零拷贝 BMP 或 OpenCV BGR）
    if preloaded_bgr is not None:
        arr_bgr = preloaded_bgr
        decode_ms = float(decode_wait_ms) if decode_wait_ms is not None else 0.0
        backend = decode_backend or ("cache" if cache_hit else "preloaded")
    else:
        t0 = time.perf_counter()
        arr_bgr, backend = read_image_bgr_with_backend(path)
        decode_ms = (time.perf_counter() - t0) * 1000.0
    H, W = arr_bgr.shape[:2]

    # 2) 切块坐标生成、ROI 过滤与极速 strided 空白预筛（跳过空白块拷贝，负开销）
    xs, ys = positions(W, tile=tile_sz, stride=stride_sz), positions(H, tile=tile_sz, stride=stride_sz)
    valid_roi = None
    if roi and len(roi) >= 4:
        rx1, ry1, rx2, ry2 = float(roi[0]) * W, float(roi[1]) * H, float(roi[2]) * W, float(roi[3]) * H
        if rx2 > rx1 and ry2 > ry1:
            valid_roi = [float(roi[0]), float(roi[1]), float(roi[2]), float(roi[3])]
            # 只保留与 ROI 相交的块：区域外的黑背景/金属台不再浪费算力
            xs_f = [x for x in xs if x + tile_sz > rx1 and x < rx2]
            ys_f = [y for y in ys if y + tile_sz > ry1 and y < ry2]
            if xs_f and ys_f:
                xs, ys = xs_f, ys_f

    total_tiles = len(xs) * len(ys)
    active_tiles, active_coords, tile_ms, filter_ms = TP.slice_tiles_fast(
        arr_bgr, xs, ys, tile_sz,
        blank_filter=blank_filter, blank_std=blank_std, blank_edge=blank_edge,
    )

    # 4) 分批推理：定形分桶 {4, 8, 16} 彻底消除随机尾批 cuDNN 9 重编译；
    #    标准 .pt 走直连 GPU 快速路径（零 LetterBox / 锁页 DMA / GPU 归一化），异常或特殊格式无缝回退 Ultralytics
    bs = max(1, int(batch_size))
    pred_kwargs = fast_predict_kwargs(device, fp16=fp16, weights=weights, model=model)
    raw_conf = _raw_floor_conf(conf, class_conf, consensus_boost)
    views = TP.parse_tta_views(tta)
    preds = []

    use_fixed_buckets = isinstance(device, int)
    uniform_shape = (
        len(active_tiles) > 0
        and all(im.shape == (tile_sz, tile_sz, 3) and im.dtype == np.uint8 for im in active_tiles)
    )
    use_fast_pt = bool(
        uniform_shape
        and getattr(model, "_yolo_poc_fast_pt", False)
        and _can_use_fast_pt(model, device, weights, tile_sz)
    )
    infer_path = "empty" if len(active_tiles) == 0 else ("fast_gpu" if use_fast_pt else "ultralytics")
    prep_ms = fwd_ms = post_ms = d2h_ms = 0.0
    plan_for_log = TP.plan_fixed_batches(len(active_tiles), max_batch=bs) if use_fixed_buckets else [
        (s, min(bs, len(active_tiles) - s), min(bs, len(active_tiles) - s))
        for s in range(0, len(active_tiles), bs)
    ]
    batches_desc = TP.format_batch_plan(plan_for_log)
    zero_tile = _get_zero_tile(tile_sz) if (use_fixed_buckets and uniform_shape) else None

    cuda_sync(device)
    t0 = time.perf_counter()
    if use_fast_pt:
        try:
            ab = model.predictor.model
            infer_ctx = torch.inference_mode if hasattr(torch, "inference_mode") else contextlib.nullcontext
            with infer_ctx():
                for view in views:
                    view_tiles = active_tiles if view == "orig" else [TP.flip_tile(im, view) for im in active_tiles]
                    for start, valid_len, pad_b in plan_for_log:
                        batch_imgs = view_tiles[start:start + valid_len]
                        batch_coords = active_coords[start:start + valid_len]
                        dets, p_ms, f_ms, po_ms, dh_ms = _fast_pt_batch_forward(
                            ab, batch_imgs, valid_len, pad_b, tile_sz, device, fp16, raw_conf
                        )
                        prep_ms += p_ms
                        fwd_ms += f_ms
                        post_ms += po_ms
                        d2h_ms += dh_ms
                        for det_np, (tx, ty) in zip(dets, batch_coords):
                            if det_np is None or len(det_np) == 0:
                                continue
                            for j in range(len(det_np)):
                                x1, y1, x2, y2 = TP.unflip_box_in_tile(
                                    det_np[j][0], det_np[j][1], det_np[j][2], det_np[j][3], tile_sz, tile_sz, view
                                )
                                preds.append((
                                    x1 + tx, y1 + ty, x2 + tx, y2 + ty,
                                    float(det_np[j][4]), int(det_np[j][5]),
                                    tx, ty, tile_sz, tile_sz, view,
                                ))
        except Exception as ex:
            sys.stderr.write(f"[加速提示] 直连 GPU 前向运行异常，已无缝回退标准 Ultralytics: {ex}\n")
            setattr(model, "_yolo_poc_fast_pt", False)
            use_fast_pt = False
            infer_path = "ultralytics_fallback"
            preds = []
            prep_ms = fwd_ms = post_ms = d2h_ms = 0.0

    if not use_fast_pt:
        for view in views:
            view_tiles = active_tiles if view == "orig" else [TP.flip_tile(im, view) for im in active_tiles]
            for start, valid_len, pad_b in plan_for_log:
                batch_imgs = view_tiles[start:start + valid_len]
                batch_coords = active_coords[start:start + valid_len]
                if pad_b > valid_len and zero_tile is not None:
                    feed_imgs = list(batch_imgs) + [zero_tile] * (pad_b - valid_len)
                else:
                    feed_imgs = batch_imgs
                res = model.predict(feed_imgs, conf=raw_conf, device=device, verbose=False,
                                    imgsz=tile_sz, batch=len(feed_imgs), **pred_kwargs)
                # 汇总 Ultralytics 自身统计的 preprocess / inference / postprocess 子段耗时
                for r in res:
                    spd = getattr(r, "speed", None)
                    if isinstance(spd, dict):
                        prep_ms += float(spd.get("preprocess") or 0.0)
                        fwd_ms += float(spd.get("inference") or 0.0)
                        post_ms += float(spd.get("postprocess") or 0.0)
                t_dh0 = time.perf_counter()
                for r, im_arr, (tx, ty) in zip(res[:valid_len], batch_imgs, batch_coords):
                    boxes_obj = r.boxes
                    if boxes_obj is None or len(boxes_obj) == 0:
                        continue
                    th, tw = im_arr.shape[:2]
                    xyxy = boxes_obj.xyxy.detach().cpu().numpy()
                    confs = boxes_obj.conf.detach().cpu().numpy()
                    clss = boxes_obj.cls.detach().cpu().numpy()
                    for j in range(len(xyxy)):
                        x1, y1, x2, y2 = TP.unflip_box_in_tile(
                            xyxy[j][0], xyxy[j][1], xyxy[j][2], xyxy[j][3], tw, th, view
                        )
                        preds.append((
                            x1 + tx, y1 + ty, x2 + tx, y2 + ty,
                            float(confs[j]), int(clss[j]),
                            tx, ty, tw, th, view,
                        ))
                d2h_ms += (time.perf_counter() - t_dh0) * 1000.0
    cuda_sync(device)
    infer_ms = (time.perf_counter() - t0) * 1000.0
    rt_info = _inspect_runtime(model, device, weights=weights)

    # 5) 跨切片边界感知合并 / 去重 / 框级 ROI 过滤（predict 之后取 names，确保 .engine 首次调用也能拿到类名）
    names = model_names(model)
    t0 = time.perf_counter()
    merged = TP.merge_tile_detections(
        preds, W, H,
        iou_thr=iou_thr,
        ios_thr=ios_thr,
        edge_penalty=edge_penalty,
        stitch_edge=stitch_edge,
        merge_mode=merge_mode,
        conf=conf,
        class_conf=class_conf,
        names=names,
        consensus_boost=consensus_boost,
        roi=valid_roi,
        roi_strict=roi_strict,
        roi_mode=roi_mode,
    )
    nms_ms = (time.perf_counter() - t0) * 1000.0

    # 6) 结构化结果组装
    do_vis = bool(vis and out_dir)
    overview_path = os.path.join(out_dir, base + "_总览.png") if do_vis else None
    boxes = []
    crop_entries = []
    for i, m in enumerate(merged):
        cls_id = int(m[5])
        label = names[cls_id] if cls_id < len(names) else ("class%d" % cls_id)
        if do_vis:
            crop_path = os.path.join(out_dir, f"{base}_检出{i}_{safe_file_name(label)}_{m[4]:.2f}.png")
            crop_entries.append((m, crop_path))
        else:
            crop_path = None
        boxes.append({
            "x1": m[0], "y1": m[1], "x2": m[2], "y2": m[3],
            "conf": round(m[4], 4), "cls": cls_id, "name": label, "crop": crop_path,
        })

    # 7) 可视化写盘（可关闭；开启时默认后台异步不阻塞主路径）
    vis_ms = 0.0
    if do_vis:
        os.makedirs(out_dir, exist_ok=True)
        if vis_async:
            submit_vis_task(_render_and_save_vis, arr_bgr, merged, names, W, H, overview_path, crop_entries)
        else:
            vis_ms = _render_and_save_vis(arr_bgr, merged, names, W, H, overview_path, crop_entries)

    total_ms = (time.perf_counter() - t_total_0) * 1000.0
    timings = {
        "decode_ms": round(decode_ms, 2),
        "decode_backend": backend,
        "tile_ms": round(tile_ms, 2),
        "filter_ms": round(filter_ms, 2),
        "infer_ms": round(infer_ms, 2),
        "prep_ms": round(prep_ms, 2),
        "fwd_ms": round(fwd_ms, 2),
        "post_ms": round(post_ms, 2),
        "d2h_ms": round(d2h_ms, 2),
        "nms_ms": round(nms_ms, 2),
        "vis_ms": round(vis_ms, 2),
        "total_ms": round(total_ms, 2),
        "tiles_run": len(active_tiles),
        "tiles_total": total_tiles,
        "cache_hit": bool(cache_hit),
        "batch": bs,
        "batches": batches_desc,
        "infer_path": infer_path,
        "fp16": bool(fp16 and not is_cpu_device(device)),
        "device": "CPU" if is_cpu_device(device) else "GPU",
        "actual_device": rt_info["actual_device"],
        "actual_fp16": rt_info["actual_fp16"],
        "vram_used_mb": rt_info["vram_used_mb"],
        "vram_free_mb": rt_info["vram_free_mb"],
        "vram_total_mb": rt_info["vram_total_mb"],
    }
    return {
        "file": path,
        "overview": overview_path,
        "width": W,
        "height": H,
        "boxes": boxes,
        "seconds": round(total_ms / 1000.0, 3),
        "device": "CPU" if is_cpu_device(device) else "GPU",
        "fp16": bool(fp16 and not is_cpu_device(device)),
        "batch": bs,
        "vis": do_vis,
        "vis_async": bool(do_vis and vis_async),
        "timings": timings,
    }


def detect_files(files, conf, out_dir, model=None, roi=None, weights=None, device=None,
                 batch_size=DEFAULT_BATCH, fp16=True,
                 blank_filter=False, blank_std=DEFAULT_BLANK_STD, blank_edge=DEFAULT_BLANK_EDGE,
                 vis=True, vis_async=True,
                 tile=TILE, stride=None, iou_thr=NMS_IOU, ios_thr=TP.DEFAULT_IOS_THR,
                 edge_penalty=TP.DEFAULT_EDGE_PENALTY, stitch_edge=True, merge_mode="nms",
                 class_conf=None, tta=None, consensus_boost=False,
                 roi_strict=True, roi_mode="center",
                 prefetch=True, prefetch_workers=2, prefetcher=None):
    """对一批图片跑切块检测，返回结构化结果列表（多图时自动启用后台预读流水线，重叠解码与 GPU 推理）。"""
    resolved_weights = weights or pick_weights()
    if model is None:
        model = load_model(resolved_weights)
    dev = pick_device(model, device, weights=resolved_weights)

    own_prefetcher = None
    active_pf = prefetcher
    if active_pf is None and prefetch and len(files) > 1:
        own_prefetcher = TP.DecodePrefetcher(
            read_image_bgr, max_workers=max(1, int(prefetch_workers)), cache_size=min(4, len(files))
        )
        active_pf = own_prefetcher

    results = []
    try:
        if active_pf is not None and len(files) > 1:
            active_pf.prefetch(files[:2])
        for idx, f in enumerate(files):
            preloaded = None
            hit = False
            wait_ms = None
            dec_backend = None
            if active_pf is not None:
                if idx + 1 < len(files):
                    active_pf.prefetch(files[idx + 1:idx + 3])
                if hasattr(active_pf, "get_with_source"):
                    preloaded, src_tag, wait_ms = active_pf.get_with_source(f)
                    hit = (src_tag != "cold")
                    dec_backend = src_tag
                else:
                    preloaded, hit, wait_ms = active_pf.get(f)
                    dec_backend = "cache" if hit else "cold"
            results.append(
                detect_one(
                    model, f, conf, out_dir, roi=roi, device=dev,
                    batch_size=batch_size, fp16=fp16,
                    blank_filter=blank_filter, blank_std=blank_std, blank_edge=blank_edge,
                    vis=vis, vis_async=vis_async, weights=resolved_weights,
                    tile=tile, stride=stride, iou_thr=iou_thr, ios_thr=ios_thr,
                    edge_penalty=edge_penalty, stitch_edge=stitch_edge, merge_mode=merge_mode,
                    class_conf=class_conf, tta=tta, consensus_boost=consensus_boost,
                    roi_strict=roi_strict, roi_mode=roi_mode,
                    preloaded_bgr=preloaded, cache_hit=hit, decode_wait_ms=wait_ms,
                    decode_backend=dec_backend,
                )
            )
    finally:
        if own_prefetcher is not None:
            own_prefetcher.close()
    return results


def main():
    ap = argparse.ArgumentParser(description="YOLO 5120×5120 切块检测与分段测速工具")
    ap.add_argument("paths", nargs="+", help="图片文件或文件夹")
    ap.add_argument("--preset", choices=("balanced", "fast", "recall"), default="balanced",
                    help="推理预设：balanced(均衡默认)/fast(极速跳过暗背景+batch32)/recall(高召回WBF+TTA+共识)")
    ap.add_argument("--conf", type=float, default=0.25, help="置信度阈值（默认 0.25）")
    ap.add_argument("--class-conf", default=None, help="可选：按类别置信度阈值，如 '0:0.40,1:0.25' 或 JSON")
    ap.add_argument("--roi", default=None, help="可选：归一化检测区域 x1,y1,x2,y2（0~1）")
    ap.add_argument("--no-roi-strict", action="store_true", help="关闭框级 ROI 过滤（仅做切片级过滤）")
    ap.add_argument("--tile", type=int, default=TILE, help="滑窗切块边长（默认 640）")
    ap.add_argument("--stride", type=int, default=None, help="滑窗步长（默认 512）")
    ap.add_argument("--iou", type=float, default=NMS_IOU, help="跨切片 NMS IoU 阈值（默认 0.50）")
    ap.add_argument("--ios", type=float, default=TP.DEFAULT_IOS_THR, help="包含嵌套去重 IoS 阈值（默认 0.75，<=0 关闭）")
    ap.add_argument("--merge-mode", choices=("nms", "wbf"), default=None, help="跨切片合并模式：nms 或 wbf（默认跟随预设）")
    ap.add_argument("--tta", choices=("none", "h", "v", "hv"), default=None, help="可选翻转 TTA：none/h/v/hv（默认跟随预设）")
    ap.add_argument("--consensus", action="store_true", help="开启跨切片/多视角共识提权召回（拯救弱缺陷）")
    ap.add_argument("--no-prefetch", action="store_true", help="关闭批量检测时的后台多线程预读流水线")
    ap.add_argument("--out", default=None, help="结果输出目录（开启可视化时有效）")
    ap.add_argument("--open", action="store_true", help="完成后打开结果文件夹")
    ap.add_argument("--json", default=None, help="把结构化结果写到该 JSON 文件（供上位机读取）")
    ap.add_argument("--weights", default=None, help="自定义模型路径（.engine/.pt/.onnx），不填自动优先 .engine/.pt")
    ap.add_argument("--device", default=None, help="推理设备：0/GPU（NVIDIA）或 cpu，不填自动选（有显卡用 GPU）")
    ap.add_argument("--batch", type=int, default=None, help="tile 分批推理 batch 大小（默认跟随预设：均衡16/极速32）")
    ap.add_argument("--no-fp16", action="store_true", help="关闭 GPU FP16 半精度，使用 FP32 推理（用于精度对照）")
    ap.add_argument("--blank-filter", action="store_true", help="开启极速暗场空白 tile 预筛，跳过纯黑低纹理块")
    ap.add_argument("--blank-std", type=float, default=DEFAULT_BLANK_STD, help="空白预筛灰度标准差阈值（默认 3.0）")
    ap.add_argument("--blank-edge", type=float, default=DEFAULT_BLANK_EDGE, help="空白预筛最大邻域梯度阈值（默认 12.0）")
    ap.add_argument("--no-vis", action="store_true", help="关闭总览图与裁块可视化写盘")
    ap.add_argument("--vis-sync", action="store_true", help="同步执行可视化写盘（默认后台异步不阻塞主路径）")
    ap.add_argument("--warmup", type=int, default=0, help="测速预热轮数（默认 0，建议测速时设为 3）")
    ap.add_argument("--repeat", type=int, default=1, help="重复执行轮数，输出 Mean / P50 / P95（默认 1）")
    args = ap.parse_args()

    files = collect(args.paths)
    if not files:
        print("没有可检测的图片。")
        sys.exit(1)

    preset = TP.resolve_speed_preset(args.preset)
    vis = not args.no_vis
    vis_async = not args.vis_sync
    fp16 = not args.no_fp16
    batch_size = max(1, int(args.batch if args.batch is not None else preset["batch_size"]))
    blank_filter = bool(args.blank_filter or preset["blank_filter"])
    merge_mode = args.merge_mode or preset["merge_mode"]
    tta_val = (None if args.tta == "none" else args.tta) if args.tta is not None else preset["tta"]
    consensus_boost = bool(args.consensus or preset["consensus_boost"])
    repeat = max(1, int(args.repeat))
    roi = _parse_roi_arg(args.roi) if args.roi else None
    ios_thr = None if args.ios <= 0 else float(args.ios)
    roi_strict = not args.no_roi_strict

    out_dir = args.out or os.path.join(HERE, "检测结果", time.strftime("%Y%m%d_%H%M%S"))
    if vis or args.open:
        os.makedirs(out_dir, exist_ok=True)

    weights = args.weights or pick_weights()
    model = load_model(weights)
    dev = pick_device(model, args.device, weights=weights)
    dev_label = "CPU" if is_cpu_device(dev) else f"GPU({dev})"
    prec_label = "TRT-native" if is_engine_model(model, weights) else ("FP16" if (fp16 and not is_cpu_device(dev)) else "FP32")
    vis_label = "关闭" if not vis else ("同步" if not vis_async else "后台异步")

    print(f"模型: {weights}")
    print(f"模式: {preset['name']} ({preset['label']})")
    print(f"设备: {dev_label}  精度: {prec_label}  batch: {batch_size}  "
          f"合并: {merge_mode}  TTA: {tta_val or 'none'}  空白预筛: {'开' if blank_filter else '关'}  可视化: {vis_label}")
    print(f"图片数: {len(files)}  置信度阈值: {args.conf}")
    if vis:
        print(f"结果目录: {out_dir}")
    print("")

    extra_kw = dict(
        roi=roi, tile=args.tile, stride=args.stride, iou_thr=args.iou, ios_thr=ios_thr,
        merge_mode=merge_mode, class_conf=args.class_conf,
        tta=tta_val, consensus_boost=consensus_boost, roi_strict=roi_strict,
    )

    if args.warmup > 0:
        for _ in range(args.warmup):
            detect_one(
                model, files[0], args.conf, out_dir=None, device=dev,
                batch_size=batch_size, fp16=fp16,
                blank_filter=blank_filter, blank_std=args.blank_std, blank_edge=args.blank_edge,
                vis=False, vis_async=False, weights=weights, **extra_kw,
            )
        print(f"[预热] 完成 {args.warmup} 轮预热（batch={batch_size}）")

    all_timings = []
    results = []
    for run_idx in range(repeat):
        # 多次重复测速 + 后台异步可视化时，只在最后一轮落盘避免重复写同一路径
        run_vis = vis and (not vis_async or run_idx == repeat - 1)
        results = detect_files(
            files, args.conf, out_dir if run_vis else None,
            model=model, weights=weights, device=dev,
            batch_size=batch_size, fp16=fp16,
            blank_filter=blank_filter, blank_std=args.blank_std, blank_edge=args.blank_edge,
            vis=run_vis, vis_async=vis_async,
            prefetch=not args.no_prefetch, **extra_kw,
        )
        for r in results:
            all_timings.append(r["timings"])
            tag = f" #{run_idx + 1}/{repeat}" if repeat > 1 else ""
            print(f"{os.path.basename(r['file'])}: 检出 {len(r['boxes'])} 处  "
                  f"{r['timings']['total_ms']:.1f}ms  {r.get('device')}")
            print(format_timing_line(r["timings"], tag=tag))

    if repeat > 1 and all_timings:
        s = summarize_timings(all_timings)
        print("\n[测速汇总] "
              f"total Mean={s['total_ms']['mean']:.1f}ms  "
              f"P50={s['total_ms']['p50']:.1f}ms  "
              f"P95={s['total_ms']['p95']:.1f}ms")
        print("           "
              f"decode={s['decode_ms']['mean']:.1f}ms | tile={s['tile_ms']['mean']:.1f}ms | "
              f"filter={s['filter_ms']['mean']:.1f}ms | infer={s['infer_ms']['mean']:.1f}ms | "
              f"nms={s['nms_ms']['mean']:.1f}ms | vis={s['vis_ms']['mean']:.1f}ms")

    if args.json:
        with open(args.json, "w", encoding="utf-8") as fp:
            json.dump(results, fp, ensure_ascii=False)

    bg_vis_ms = flush_vis_tasks()
    if vis and vis_async and bg_vis_ms > 0:
        print(f"[可视化] 后台异步写盘完成: {bg_vis_ms:.1f}ms（不计入主路径耗时）")

    if vis:
        print(f"\n合计检出 {sum(len(r['boxes']) for r in results)} 处，结果在: {out_dir}")
    else:
        print(f"\n合计检出 {sum(len(r['boxes']) for r in results)} 处（已关闭可视化写盘）")

    if args.open:
        subprocess.Popen(["explorer", out_dir.replace("/", "\\")])


if __name__ == "__main__":
    main()
