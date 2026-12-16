# -*- coding: utf-8 -*-
"""本机检测工具：对任意新图片跑切块检测并输出可视化结果。
用法:
    python detect.py 图片.png
    python detect.py 某个文件夹
    python detect.py a.png b.png --conf 0.3 --open
输出: 结果目录里每张图一个总览图(红圈=检出) + 每个检出的原分辨率裁块。
"""
import argparse
import json
import os
import subprocess
import sys
import time

import cv2
import numpy as np
import torch
from PIL import Image
from torchvision.ops import nms
from ultralytics import YOLO

HERE = os.path.dirname(os.path.abspath(__file__))
WEIGHTS = os.path.join(HERE, "runs", "poc", "weights", "best.pt")


def cuda_ok():
    try:
        return torch.cuda.is_available() and torch.cuda.device_count() > 0
    except Exception:
        return False


def pick_weights():
    """有 NVIDIA 显卡时优先 PyTorch .pt（直接吃 GPU，比 CPU 快 20 倍以上）；
    没有显卡才退回 CPU 友好的 OpenVINO / ONNX。"""
    w = os.path.join(HERE, "runs", "poc", "weights")
    if cuda_ok() and os.path.exists(WEIGHTS):
        return WEIGHTS
    ov = os.path.join(w, "best_openvino_model")
    if os.path.isdir(ov):
        return ov
    onnx = os.path.join(w, "best.onnx")
    if os.path.exists(onnx):
        return onnx
    return WEIGHTS


def fast_predict_kwargs(device):
    """GPU 上用 FP16（半精度）推理，速度约提升 3~4 倍，框结果与 FP32 一致。
    新版 ultralytics 用 quantize=16，旧版用 half=True；CPU 不启用。"""
    if str(device).lower() == "cpu":
        return {}
    try:
        from ultralytics.cfg import DEFAULT_CFG_DICT
        if "quantize" in DEFAULT_CFG_DICT:
            return {"quantize": 16}
    except Exception:
        pass
    return {"half": True}


def pick_device(model, device=None):
    """.pt 模型且 CUDA 可用 → GPU 0；onnx / openvino 只能 CPU"""
    if device is not None:
        return device
    try:
        p = str(getattr(model, "ckpt_path", "") or "").lower()
    except Exception:
        p = ""
    if p.endswith(".pt") and cuda_ok():
        return 0
    return "cpu"


def detect_files(files, conf, out_dir, model=None, roi=None, weights=None, device=None):
    """对一批图片跑切块检测，返回结构化结果列表（供命令行和常驻进程共用）
    roi: 归一化 [x1,y1,x2,y2] 或 None；给出时只切与该区域相交的块
    weights: 自定义模型路径，None 时按 pick_weights() 自动选择
    device: 0/“cuda:0”/“cpu” 或 None（自动：pt 且有显卡用 GPU）"""
    if model is None:
        model = YOLO(weights or pick_weights())
    dev = pick_device(model, device)
    return [detect_one(model, f, conf, out_dir, roi=roi, device=dev) for f in files]
NAMES = ["defect0", "defect1"]   # 仅当模型自身没带类别名时兜底
TILE = 640
STRIDE = 512
NMS_IOU = 0.5
RED = (255, 0, 0)      # RGB
OVERVIEW = 1600


def model_names(model):
    """取模型自带的类别名（训练时 data.yaml 的 names，来自标注目录的 classes.txt）"""
    n = getattr(model, "names", None)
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


def positions(size):
    pos = list(range(0, size - TILE + 1, STRIDE))
    if pos[-1] != size - TILE:
        pos.append(size - TILE)
    return pos


def collect(paths):
    files = []
    for p in paths:
        if os.path.isdir(p):
            for f in sorted(os.listdir(p)):
                if f.lower().endswith((".png", ".jpg", ".jpeg", ".bmp")):
                    files.append(os.path.join(p, f))
        elif os.path.isfile(p):
            files.append(p)
        else:
            print(f"[跳过] 不存在: {p}")
    return files


def detect_one(model, path, conf, out_dir, roi=None, device="cpu"):
    t_start = time.time()
    names = model_names(model)
    base = os.path.splitext(os.path.basename(path))[0]
    img = Image.open(path)
    W, H = img.size
    arr = np.asarray(img.convert("RGB"))

    xs, ys = positions(W), positions(H)
    if roi:
        # 只保留与 ROI 相交的块：区域外的黑背景/金属台不再浪费算力
        rx1, ry1, rx2, ry2 = roi[0] * W, roi[1] * H, roi[2] * W, roi[3] * H
        xs = [x for x in xs if x + TILE > rx1 and x < rx2]
        ys = [y for y in ys if y + TILE > ry1 and y < ry2]
        if not xs or not ys:      # 区域非法时退回全图，保证不出空结果
            xs, ys = positions(W), positions(H)

    tiles, coords = [], []
    for ty in ys:
        for tx in xs:
            tiles.append(arr[ty:ty + TILE, tx:tx + TILE])
            coords.append((tx, ty))

    preds = []
    res = model.predict(tiles, conf=conf, device=device, verbose=False, imgsz=TILE,
                        **fast_predict_kwargs(device))
    for r, (tx, ty) in zip(res, coords):
        for b in r.boxes:
            x1, y1, x2, y2 = b.xyxy[0].tolist()
            preds.append([x1 + tx, y1 + ty, x2 + tx, y2 + ty, float(b.conf), int(b.cls)])

    merged = []
    if preds:
        t = torch.tensor([p[:4] for p in preds])
        s = torch.tensor([p[4] for p in preds])
        for i in nms(t, s, NMS_IOU).tolist():
            merged.append(preds[i])

    canvas = cv2.resize(arr, (OVERVIEW, int(OVERVIEW * H / W)))
    k = OVERVIEW / W
    for i, m in enumerate(merged):
        cx, cy = int((m[0] + m[2]) / 2 * k), int((m[1] + m[3]) / 2 * k)
        cv2.circle(canvas, (cx, cy), 22, RED, 3)
        label = names[m[5]] if m[5] < len(names) else "class%d" % m[5]
        cv2.putText(canvas, f"{i} {ascii_label(label, m[5])} {m[4]:.2f}", (cx + 24, cy - 24),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.7, RED, 2)
    overview = os.path.join(out_dir, base + "_总览.png")
    cv2.imwrite(overview, cv2.cvtColor(canvas, cv2.COLOR_RGB2BGR))

    boxes = []
    for i, m in enumerate(merged):
        pad = 80
        x1, y1 = int(max(0, m[0] - pad)), int(max(0, m[1] - pad))
        x2, y2 = int(min(W, m[2] + pad)), int(min(H, m[3] + pad))
        crop = cv2.rectangle(arr[y1:y2, x1:x2].copy(),
                             (int(m[0]) - x1, int(m[1]) - y1), (int(m[2]) - x1, int(m[3]) - y1), RED, 3)
        crop_path = os.path.join(out_dir, f"{base}_检出{i}_{safe_file_name(label)}_{m[4]:.2f}.png")
        cv2.imwrite(crop_path, cv2.cvtColor(crop, cv2.COLOR_RGB2BGR))
        boxes.append({"x1": m[0], "y1": m[1], "x2": m[2], "y2": m[3],
                      "conf": round(m[4], 4), "cls": m[5], "name": label, "crop": crop_path})
    return {"file": path, "overview": overview, "width": W, "height": H, "boxes": boxes,
            "seconds": round(time.time() - t_start, 2),
            "device": "CPU" if str(device).lower() == "cpu" else "GPU"}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("paths", nargs="+", help="图片文件或文件夹")
    ap.add_argument("--conf", type=float, default=0.25)
    ap.add_argument("--out", default=None)
    ap.add_argument("--open", action="store_true", help="完成后打开结果文件夹")
    ap.add_argument("--json", default=None, help="把结构化结果写到该 JSON 文件（供上位机读取）")
    ap.add_argument("--weights", default=None, help="自定义模型路径（.pt/.onnx），不填用默认模型")
    ap.add_argument("--device", default=None, help="推理设备：0/GPU（NVIDIA）或 cpu，不填自动选（有显卡用 GPU）")
    args = ap.parse_args()

    files = collect(args.paths)
    if not files:
        print("没有可检测的图片。")
        sys.exit(1)

    out_dir = args.out or os.path.join(HERE, "检测结果", time.strftime("%Y%m%d_%H%M%S"))
    os.makedirs(out_dir, exist_ok=True)
    weights = args.weights or pick_weights()
    print(f"模型: {weights}")
    print(f"图片数: {len(files)}  置信度阈值: {args.conf}")
    print(f"结果目录: {out_dir}\n")

    results = detect_files(files, args.conf, out_dir, weights=args.weights, device=args.device)
    for r in results:
        print(f"{os.path.basename(r['file'])}: 检出 {len(r['boxes'])} 处  {r.get('seconds')}s  {r.get('device')}")

    if args.json:
        with open(args.json, "w", encoding="utf-8") as fp:
            json.dump(results, fp, ensure_ascii=False)

    print(f"\n合计检出 {sum(len(r['boxes']) for r in results)} 处，结果在: {out_dir}")
    if args.open:
        subprocess.Popen(["explorer", out_dir.replace("/", "\\")])


if __name__ == "__main__":
    main()
