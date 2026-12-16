# -*- coding: utf-8 -*-
"""自训练伪标签自动标注：用初版模型给「未标注」的原图生成 YOLO 格式 .txt 伪标签。

流程对应交接文档的闭环：手工标注 -> 训初版模型 -> 【本脚本】模型标剩余图 -> 人工核对改框 -> 重训。

用法（路径默认相对脚本位置解析，搬迁后不用改代码）:
    python auto_pseudo_label.py
    python auto_pseudo_label.py --weights runs/poc/weights/best.pt --conf 0.3 --device 0
    python auto_pseudo_label.py --img-dir ../样品20261207 --labeled-dir ../标注-样品 --out-dir ../标注-伪标签 --vis

要点:
- 只标注 labeled-dir 里还没有 txt 的图；已人工标注的图绝不覆盖。
- 正常图（零检出）必须写一个空的 .txt，绝不能跳过——删掉空标签会让模型满屏误报。
- 5120x5120 原图按 640 块滑窗推理，框映射回原图坐标后做 NMS 去重，再归一化写成 YOLO 格式。
- 用 PIL 读图，避开 Windows 下 cv2.imread 读不了中文路径的坑。
"""
import argparse
import csv
import os
import time

import numpy as np
import torch
from PIL import Image, ImageDraw
from torchvision.ops import nms
from ultralytics import YOLO

HERE = os.path.dirname(os.path.abspath(__file__))
WS = os.path.dirname(HERE)

TILE = 640
STRIDE = 512
NMS_IOU = 0.5
NAMES = ["defect0", "defect1"]
IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp")


def positions(size, tile=TILE, stride=STRIDE):
    pos = list(range(0, size - tile + 1, stride))
    if pos[-1] != size - tile:
        pos.append(size - tile)
    return pos


def list_images(d):
    return sorted(f for f in os.listdir(d) if f.lower().endswith(IMG_EXTS))


def labeled_bases(d):
    """已在 labeled-dir 里标过图的 basename 集合（含空标签图）"""
    return {f[:-4] for f in os.listdir(d) if f.lower().endswith(".txt")}


def predict_boxes(model, arr, conf, device, tile, stride, nms_iou):
    """滑窗推理 + NMS，返回原图坐标框 [(x1,y1,x2,y2,score,cls), ...]"""
    H, W = arr.shape[:2]
    tiles, coords = [], []
    for ty in positions(H, tile, stride):
        for tx in positions(W, tile, stride):
            tiles.append(arr[ty:ty + tile, tx:tx + tile])
            coords.append((tx, ty))

    preds = []
    res = model.predict(tiles, conf=conf, device=device, verbose=False, imgsz=tile)
    for r, (tx, ty) in zip(res, coords):
        for b in r.boxes:
            x1, y1, x2, y2 = b.xyxy[0].tolist()
            preds.append([x1 + tx, y1 + ty, x2 + tx, y2 + ty, float(b.conf), int(b.cls)])

    merged = []
    if preds:
        t = torch.tensor([p[:4] for p in preds])
        s = torch.tensor([p[4] for p in preds])
        for i in nms(t, s, nms_iou).tolist():
            merged.append(preds[i])
    return merged


def to_yolo_lines(boxes, W, H):
    """原图坐标框 -> YOLO 归一化文本行；坐标钳制到 [0,1]"""
    lines = []
    for x1, y1, x2, y2, score, cls in boxes:
        cx = min(max((x1 + x2) / 2 / W, 0.0), 1.0)
        cy = min(max((y1 + y2) / 2 / H, 0.0), 1.0)
        bw = min(max((x2 - x1) / W, 0.0), 1.0)
        bh = min(max((y2 - y1) / H, 0.0), 1.0)
        lines.append("%d %.6f %.6f %.6f %.6f" % (cls, cx, cy, bw, bh))
    return lines


def save_vis(img, boxes, path, W, H, crop_dir=None, base=""):
    """缩略总览图定位 + 原分辨率裁块佐证（暗场图缩略后缺陷看不清，必须配裁块）"""
    scale = 1600 / W
    thumb = img.convert("RGB").resize((1600, int(H * scale)))
    d = ImageDraw.Draw(thumb)
    for i, (x1, y1, x2, y2, score, cls) in enumerate(boxes):
        cx, cy = int((x1 + x2) / 2 * scale), int((y1 + y2) / 2 * scale)
        d.ellipse((cx - 18, cy - 18, cx + 18, cy + 18), outline=(255, 0, 0), width=3)
        name = NAMES[cls] if cls < len(NAMES) else str(cls)
        d.text((cx + 20, cy - 20), "%d %s %.2f" % (i, name, score), fill=(255, 0, 0))
        if crop_dir:
            pad = 120
            bx1, by1 = int(max(0, x1 - pad)), int(max(0, y1 - pad))
            bx2, by2 = int(min(W, x2 + pad)), int(min(H, y2 + pad))
            crop = img.convert("RGB").crop((bx1, by1, bx2, by2))
            cd = ImageDraw.Draw(crop)
            cd.rectangle((int(x1) - bx1, int(y1) - by1, int(x2) - bx1, int(y2) - by1),
                         outline=(255, 0, 0), width=3)
            crop.save(os.path.join(crop_dir, "%s_裁块%d_%s_%.2f.png" % (base, i, name, score)))
    thumb.save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--weights", default=os.path.join(HERE, "runs", "poc", "weights", "best.pt"))
    ap.add_argument("--img-dir", default=os.path.join(WS, "样品20261207"))
    ap.add_argument("--labeled-dir", default=os.path.join(WS, "标注-样品"))
    ap.add_argument("--out-dir", default=os.path.join(WS, "标注-伪标签"))
    ap.add_argument("--conf", type=float, default=0.25, help="置信度阈值，伪标签宜偏低以保召回")
    ap.add_argument("--iou", type=float, default=NMS_IOU)
    ap.add_argument("--tile", type=int, default=TILE)
    ap.add_argument("--stride", type=int, default=STRIDE)
    ap.add_argument("--device", default="cpu", help="cpu 或 0（首块 GPU）")
    ap.add_argument("--overwrite", action="store_true", help="覆盖 out-dir 里已有的伪标签")
    ap.add_argument("--vis", action="store_true", help="额外生成核对用缩略总览图")
    ap.add_argument("--limit", type=int, default=0, help="只处理前 N 张，先小批验证用")
    args = ap.parse_args()

    if not os.path.isfile(args.weights):
        print("[中止] 找不到模型权重: %s" % args.weights)
        print("        伪标签必须依赖初版模型。请先从旧电脑拷来 runs/poc/weights/best.pt，")
        print("        或用 --weights 指定其它权重路径。")
        return

    os.makedirs(args.out_dir, exist_ok=True)
    labeled = labeled_bases(args.labeled_dir)
    images = list_images(args.img_dir)
    todo = [f for f in images if os.path.splitext(f)[0] not in labeled]
    if not args.overwrite:
        done = labeled_bases(args.out_dir)
        todo = [f for f in todo if os.path.splitext(f)[0] not in done]
    if args.limit:
        todo = todo[:args.limit]

    print("模型:   %s" % args.weights)
    print("图片:   %d 张（已标注 %d，待标注 %d）" % (len(images), len(labeled), len(todo)))
    print("输出:   %s" % args.out_dir)
    print("参数:   conf=%.2f iou=%.2f tile=%d stride=%d device=%s\n" %
          (args.conf, args.iou, args.tile, args.stride, args.device))

    model = YOLO(args.weights)
    vis_dir = os.path.join(args.out_dir, "_核对图")
    crop_dir = os.path.join(vis_dir, "_裁块")
    if args.vis:
        os.makedirs(crop_dir, exist_ok=True)

    rows = []
    t0 = time.time()
    for i, f in enumerate(todo, 1):
        path = os.path.join(args.img_dir, f)
        base = os.path.splitext(f)[0]
        with Image.open(path) as im:
            W, H = im.size
            arr = np.asarray(im.convert("RGB"))
            boxes = predict_boxes(model, arr, args.conf, args.device,
                                  args.tile, args.stride, args.iou)
            lines = to_yolo_lines(boxes, W, H)
            if args.vis:
                save_vis(im, boxes, os.path.join(vis_dir, base + "_核对.png"), W, H,
                         crop_dir=crop_dir, base=base)

        with open(os.path.join(args.out_dir, base + ".txt"), "w", encoding="utf-8") as fp:
            for line in lines:
                fp.write(line + "\n")

        top = max((b[4] for b in boxes), default=0.0)
        rows.append((base, len(lines), round(top, 3), "空" if not lines else ""))
        print("[%3d/%d] %s  检出 %2d 框  最高置信 %.2f%s" %
              (i, len(todo), base, len(lines), top, "  (空标签)" if not lines else ""))

    manifest = os.path.join(args.out_dir, "_核对清单.csv")
    with open(manifest, "w", newline="", encoding="utf-8-sig") as fp:
        w = csv.writer(fp)
        w.writerow(["图片", "伪标签框数", "最高置信度", "备注"])
        w.writerows(rows)

    empty = sum(1 for r in rows if r[1] == 0)
    print("\n完成: %d 张，共 %d 框，其中空标签 %d 张，用时 %.1fs" %
          (len(rows), sum(r[1] for r in rows), empty, time.time() - t0))
    print("核对清单: %s" % manifest)
    print("下一步: 人工核对改框（重点看高置信误检和空标签图），再并入训练集重训。")


if __name__ == "__main__":
    main()
