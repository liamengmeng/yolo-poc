# -*- coding: utf-8 -*-
"""整图滑窗推理 + NMS 合并 + 可视化。
在 5120x5120 原图上按 640 块、步长 512 滑窗检测，把框映射回原图坐标，
NMS 去重后画在缩略总览图和每个检出的原分辨率裁块上，并与 GT 对比。
"""
import os

import cv2
import numpy as np
import torch
from PIL import Image
from torchvision.ops import nms
from ultralytics import YOLO

# 路径相对脚本自身位置解析：工作区目录改名/搬迁后不用改代码
HERE = os.path.dirname(os.path.abspath(__file__))
WS = os.path.dirname(HERE)
WEIGHTS = os.path.join(HERE, "runs", "poc", "weights", "best.pt")
SRC_IMG = os.path.join(WS, "dataset", "images")
SRC_LBL = os.path.join(WS, "dataset", "labels")
VIS = os.path.join(HERE, "vis")

TILE = 640
STRIDE = 512
CONF = 0.25
NMS_IOU = 0.5
OVERVIEW = 1600
NAMES = ["defect0", "defect1"]
COLORS = {"pred": (255, 0, 0), "gt": (0, 255, 0)}   # RGB 顺序，写图前转 BGR


def positions(size):
    pos = list(range(0, size - TILE + 1, STRIDE))
    if pos[-1] != size - TILE:
        pos.append(size - TILE)
    return pos


def match(gt, pred, thr=0.3):
    """贪心按 IoU 匹配，返回 (matched, missed_gt, fp_pred)。"""
    used = set()
    matched, fp = [], []
    for gi, g in enumerate(gt):
        best, bi = thr, -1
        for pi, p in enumerate(pred):
            if pi in used:
                continue
            x1, y1 = max(g[0], p[0]), max(g[1], p[1])
            x2, y2 = min(g[2], p[2]), min(g[3], p[3])
            inter = max(0.0, x2 - x1) * max(0.0, y2 - y1)
            union = (g[2] - g[0]) * (g[3] - g[1]) + (p[2] - p[0]) * (p[3] - p[1]) - inter
            iou = inter / union if union > 0 else 0
            if iou > best:
                best, bi = iou, pi
        if bi >= 0:
            used.add(bi)
            matched.append((gi, bi, round(best, 3)))
        else:
            matched.append((gi, -1, 0.0))
    fp = [pi for pi in range(len(pred)) if pi not in used]
    return matched, fp


def main(images=None):
    os.makedirs(VIS, exist_ok=True)
    model = YOLO(WEIGHTS)
    if images is None:
        images = sorted(f[:-4] for f in os.listdir(SRC_LBL) if f.endswith(".txt"))

    total_gt = total_pred = total_match = 0
    for base in images:
        img = Image.open(os.path.join(SRC_IMG, base + ".png"))
        W, H = img.size
        arr = np.asarray(img.convert("RGB"))

        tiles, coords = [], []
        for ty in positions(H):
            for tx in positions(W):
                tiles.append(arr[ty:ty + TILE, tx:tx + TILE])
                coords.append((tx, ty))

        preds = []
        res = model.predict(tiles, conf=CONF, device="cpu", verbose=False, imgsz=TILE)
        for r, (tx, ty) in zip(res, coords):
            for b in r.boxes:
                x1, y1, x2, y2 = b.xyxy[0].tolist()
                preds.append([x1 + tx, y1 + ty, x2 + tx, y2 + ty,
                              float(b.conf), int(b.cls)])

        merged = []
        if preds:
            t = torch.tensor([[p[0], p[1], p[2], p[3]] for p in preds])
            scores = torch.tensor([p[4] for p in preds])
            for i in nms(t, scores, NMS_IOU).tolist():
                merged.append(preds[i])

        gt = []
        with open(os.path.join(SRC_LBL, base + ".txt"), encoding="utf-8") as f:
            for line in f:
                p = line.split()
                if not p:
                    continue
                cls, cx, cy, w, h = int(p[0]), *map(float, p[1:5])
                gt.append([(cx - w / 2) * W, (cy - h / 2) * H, (cx + w / 2) * W, (cy + h / 2) * H, cls])

        matched, fp = match(gt, merged)
        n_match = sum(1 for m in matched if m[1] >= 0)
        total_gt += len(gt)
        total_pred += len(merged)
        total_match += n_match

        canvas = cv2.resize(arr, (OVERVIEW, int(OVERVIEW * H / W)))
        s = OVERVIEW / W
        # 目标在原图仅 20~240px，缩略图上直接画框看不见，用圆圈定位 + 原分辨率裁块佐证
        for i, g in enumerate(gt):
            cx, cy = int((g[0] + g[2]) / 2 * s), int((g[1] + g[3]) / 2 * s)
            cv2.circle(canvas, (cx, cy), 30, COLORS["gt"], 3)
            cv2.putText(canvas, f"GT{i}", (cx + 32, cy + 6), cv2.FONT_HERSHEY_SIMPLEX, 0.8, COLORS["gt"], 2)
        for i, m in enumerate(merged):
            cx, cy = int((m[0] + m[2]) / 2 * s), int((m[1] + m[3]) / 2 * s)
            cv2.circle(canvas, (cx, cy), 22, COLORS["pred"], 3)
            cv2.putText(canvas, f"P{i} {NAMES[m[5]]} {m[4]:.2f}", (cx + 24, cy - 24),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.7, COLORS["pred"], 2)
        cv2.imwrite(os.path.join(VIS, base + "_overview.png"), cv2.cvtColor(canvas, cv2.COLOR_RGB2BGR))

        for i, m in enumerate(merged):
            pad = 80
            x1, y1 = int(max(0, m[0] - pad)), int(max(0, m[1] - pad))
            x2, y2 = int(min(W, m[2] + pad)), int(min(H, m[3] + pad))
            crop = cv2.rectangle(arr[y1:y2, x1:x2].copy(),
                                 (int(m[0]) - x1, int(m[1]) - y1), (int(m[2]) - x1, int(m[3]) - y1),
                                 COLORS["pred"], 3)
            cv2.imwrite(os.path.join(VIS, f"{base}_det{i}_{NAMES[m[5]]}_{m[4]:.2f}.png"),
                        cv2.cvtColor(crop, cv2.COLOR_RGB2BGR))

        for gi, pi, _ in matched:
            if pi >= 0:
                continue
            g = gt[gi]
            pad = 80
            x1, y1 = int(max(0, g[0] - pad)), int(max(0, g[1] - pad))
            x2, y2 = int(min(W, g[2] + pad)), int(min(H, g[3] + pad))
            crop = cv2.rectangle(arr[y1:y2, x1:x2].copy(),
                                 (int(g[0]) - x1, int(g[1]) - y1), (int(g[2]) - x1, int(g[3]) - y1),
                                 COLORS["gt"], 3)
            cv2.imwrite(os.path.join(VIS, f"{base}_missGT{gi}.png"), cv2.cvtColor(crop, cv2.COLOR_RGB2BGR))

        print(f"{base}: gt={len(gt)} pred={len(merged)} matched={n_match} fp={len(fp)} "
              f"missed={[i for i, m in enumerate(matched) if m[1] < 0]}")

    print(f"ALL: gt={total_gt} pred={total_pred} matched={total_match} "
          f"recall={total_match / max(total_gt, 1):.2f} precision={total_match / max(total_pred, 1):.2f}")


if __name__ == "__main__":
    main()
