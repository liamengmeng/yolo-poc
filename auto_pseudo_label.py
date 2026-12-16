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
import shutil
import sys
import time

import numpy as np
import torch
from PIL import Image, ImageDraw
from torchvision.ops import nms
from ultralytics import YOLO

from detect import fast_predict_kwargs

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
    return {f[:-4] for f in os.listdir(d)
            if f.lower().endswith(".txt") and not f.startswith("_")
            and f.lower() != "classes.txt"}


def predict_boxes(model, arr, conf, device, tile, stride, nms_iou):
    """滑窗推理 + NMS，返回原图坐标框 [(x1,y1,x2,y2,score,cls), ...]"""
    H, W = arr.shape[:2]
    tiles, coords = [], []
    for ty in positions(H, tile, stride):
        for tx in positions(W, tile, stride):
            tiles.append(arr[ty:ty + tile, tx:tx + tile])
            coords.append((tx, ty))

    preds = []
    res = model.predict(tiles, conf=conf, device=device, verbose=False, imgsz=tile,
                        **fast_predict_kwargs(device))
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


def _same_path(a, b):
    """两个路径是不是同一个文件/目录（Windows 下忽略大小写与斜杠差异）"""
    try:
        return os.path.normcase(os.path.abspath(a)) == os.path.normcase(os.path.abspath(b))
    except Exception:
        return False


def _copy_file(src, dst):
    """复制文件；源和目标本来就是同一个文件时直接跳过（不能 shutil.copyfile，会抛 SameFileError）"""
    if _same_path(src, dst):
        return
    shutil.copyfile(src, dst)


def merge_for_training(labeled_dir, out_dir, merge_dir):
    """把「人工标注」和「伪标签」合并成一份可直接训练的标注目录。

    - 文件名相同的以人工标注为准（人工重新标过的图不会被伪标签覆盖）
    - 同时写 _人工标注.txt 记录哪些图是人工标的（训练时用来当验证集）
    - 清掉合并目录里已不存在的旧 .txt，避免覆盖重跑后残留
    """
    os.makedirs(merge_dir, exist_ok=True)
    manual = sorted(f[:-4] for f in os.listdir(labeled_dir)
                    if f.lower().endswith(".txt") and not f.startswith("_")
                    and f.lower() != "classes.txt")
    manual_set = set(manual)
    pseudo = sorted(f[:-4] for f in os.listdir(out_dir)
                    if f.lower().endswith(".txt") and not f.startswith("_")
                    and f.lower() != "classes.txt" and f[:-4] not in manual_set)
    keep = {b + ".txt" for b in manual} | {b + ".txt" for b in pseudo}

    for f in os.listdir(merge_dir):
        if f.lower().endswith(".txt") and f not in keep and not f.startswith("_") \
                and f.lower() != "classes.txt":
            try:
                os.remove(os.path.join(merge_dir, f))
            except OSError:
                pass
    # 类别名对照表跟着合并过去（优先用人工标注目录的），训练出的模型才能带可读的类名
    dst_cls = os.path.join(merge_dir, "classes.txt")
    copied = False
    for src in (labeled_dir, out_dir):
        p = os.path.join(src, "classes.txt")
        if os.path.isfile(p):
            _copy_file(p, dst_cls)
            copied = True
            break
    if not copied and os.path.isfile(dst_cls):
        try:
            os.remove(dst_cls)
        except OSError:
            pass
    for b in manual:
        _copy_file(os.path.join(labeled_dir, b + ".txt"),
                   os.path.join(merge_dir, b + ".txt"))
    for b in pseudo:
        _copy_file(os.path.join(out_dir, b + ".txt"),
                   os.path.join(merge_dir, b + ".txt"))
    with open(os.path.join(merge_dir, "_人工标注.txt"), "w", encoding="utf-8") as fp:
        for b in manual:
            fp.write(b + "\n")
    return manual, pseudo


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
    ap.add_argument("--device", default=None, help="cpu 或 0（首块 GPU），不填时自动选：有显卡用显卡")
    ap.add_argument("--overwrite", action="store_true", help="覆盖 out-dir 里已有的伪标签（换新模型重新跑时用）")
    ap.add_argument("--vis", action="store_true", help="额外生成核对用缩略总览图")
    ap.add_argument("--limit", type=int, default=0, help="只处理前 N 张，先小批试跑用（0 = 全部）")
    ap.add_argument("--merge-to", default=None,
                    help="合并后的训练标注目录；默认是输出目录同级的「标注-训练」")
    args = ap.parse_args()

    if args.device is None:
        args.device = "0" if torch.cuda.is_available() else "cpu"
    merge_dir = args.merge_to or os.path.join(os.path.dirname(os.path.abspath(args.out_dir)), "标注-训练")

    if _same_path(args.labeled_dir, merge_dir):
        print("[中止] 「标注目录」不能选自动合并的结果目录：%s" % merge_dir)
        print("        它里面已经包含全部已标注的图，程序会认为没有图需要自动标。")
        print("        请把「标注目录」改回人工标注的目录（例如 %s）。" % os.path.join(WS, "标注-样品"))
        sys.exit(2)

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
    pending = len(todo)
    if args.limit:
        todo = todo[:args.limit]

    print("模型:   %s" % args.weights)
    print("图片:   %d 张（已人工标注 %d，还没标注 %d，本次处理 %d 张）" %
          (len(images), len(labeled), pending, len(todo)))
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

    if not todo:
        print("提示：没有需要自动标注的图（全部图片都已有标注或伪标签）。")
        print("      如果是换了新模型想重标，请勾选「重新生成并覆盖上次自动结果」再跑。")

    manifest = os.path.join(args.out_dir, "_核对清单.csv")
    if todo:   # 没有处理任何图时不要覆盖上一次的核对清单
        with open(manifest, "w", newline="", encoding="utf-8-sig") as fp:
            w = csv.writer(fp)
            w.writerow(["图片", "伪标签框数", "最高置信度", "备注"])
            w.writerows(rows)

    empty = sum(1 for r in rows if r[1] == 0)
    print("\n本次自动标注: %d 张，共 %d 框，其中没有任何缺陷的图 %d 张，用时 %.1fs" %
          (len(rows), sum(r[1] for r in rows), empty, time.time() - t0))
    print("核对清单: %s" % manifest)

    if args.limit and pending > len(todo):
        print("\n本次是试跑（只处理 %d / %d 张），不自动合并到训练目录。" % (len(todo), pending))
        print("自动合并目录（%s）保持原样未动；试跑结果只写在 %s。" % (merge_dir, args.out_dir))
        print("要并入训练集，请把「先试跑」张数改成 0（全部）再跑一次。")
        return

    manual, pseudo = merge_for_training(args.labeled_dir, args.out_dir, merge_dir)
    print("\n已合并成可直接训练的数据集: %s" % merge_dir)
    print("  = 你人工标注的 %d 张 + 模型自动标注的 %d 张（同名时以人工为准）" % (len(manual), len(pseudo)))
    print("下一步：")
    print("  1) 打开工作台的「数据集 / 伪标签」页，点「核对并改框」检查自动标注结果（重点看框不对的和空标签的图）")
    print("  2) 核对完去「模型训练」页，把标注目录选成 %s，点「开始训练」" % merge_dir)


if __name__ == "__main__":
    main()
