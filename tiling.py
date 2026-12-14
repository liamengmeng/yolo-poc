# -*- coding: utf-8 -*-
"""切块数据集生成：把大图切成重叠小块，让小目标保持原始像素尺寸进入训练。
被 tile.py（命令行）和 train_server.py（训练工具）共用，保证两处行为一致。
"""
import os
import random
import shutil

from PIL import Image

IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp")


def find_image(src_img, base):
    for ext in IMG_EXTS:
        p = os.path.join(src_img, base + ext)
        if os.path.exists(p):
            return p
    return None


def positions(size, tile, stride):
    pos = list(range(0, size - tile + 1, stride))
    if pos[-1] != size - tile:
        pos.append(size - tile)
    return pos


def read_boxes(label_path, w, h):
    """YOLO txt -> 像素坐标 [(cls, x, y, bw, bh), ...]"""
    boxes = []
    with open(label_path, encoding="utf-8") as f:
        for line in f:
            p = line.split()
            if not p:
                continue
            cls, cx, cy, bw, bh = int(p[0]), *map(float, p[1:5])
            boxes.append((cls, (cx - bw / 2) * w, (cy - bh / 2) * h, bw * w, bh * h))
    return boxes


def scan_dataset(src_img, src_lbl):
    """训练前体检：图片/标注配对、每类框数、框尺寸分布。返回报告 dict"""
    report = {"images": 0, "labeled": 0, "missing_image": [], "empty_label": [],
              "classes": {}, "box_w": [], "box_h": []}
    for lf in sorted(os.listdir(src_lbl)):
        if not lf.endswith(".txt"):
            continue
        base = lf[:-4]
        path = find_image(src_img, base)
        if path is None:
            report["missing_image"].append(base)
            continue
        with Image.open(path) as im:
            w, h = im.size
        boxes = read_boxes(os.path.join(src_lbl, lf), w, h)
        report["images"] += 1
        if not boxes:
            report["empty_label"].append(base)
            continue
        report["labeled"] += 1
        for cls, x, y, bw, bh in boxes:
            report["classes"][cls] = report["classes"].get(cls, 0) + 1
            report["box_w"].append(round(bw, 1))
            report["box_h"].append(round(bh, 1))
    return report


def split_train_val(src_lbl, src_img, val_ratio=0.2, seed=42):
    """按整图划分 train/val；保证每个类别至少在 train 里有一张图（否则该类学不到）"""
    rnd = random.Random(seed)
    per_image = {}
    for lf in sorted(os.listdir(src_lbl)):
        if not lf.endswith(".txt"):
            continue
        base = lf[:-4]
        if find_image(src_img, base) is None:
            continue
        classes = set()
        with open(os.path.join(src_lbl, lf), encoding="utf-8") as f:
            for line in f:
                p = line.split()
                if p:
                    classes.add(int(p[0]))
        per_image[base] = classes

    names = list(per_image.keys())
    rnd.shuffle(names)
    n_val = max(1, round(len(names) * val_ratio)) if names else 0
    val, train = set(names[:n_val]), set(names[n_val:])

    # 某类在 train 里一张都没有 -> 从 val 挪一张过去
    for cls in set().union(*per_image.values()) if per_image else set():
        if any(cls in per_image[t] for t in train):
            continue
        donors = [v for v in val if cls in per_image[v]]
        if donors and len(val) > 1:
            val.discard(donors[0])
            train.add(donors[0])
    return sorted(train), sorted(val)


def tile_dataset(src_img, src_lbl, out, names, tile=640, overlap=128,
                 neg_keep=0.06, val_images=None, seed=42):
    """切块并写出 YOLO 目录结构 + data.yaml。返回统计 dict"""
    rnd = random.Random(seed)
    if os.path.isdir(out):
        shutil.rmtree(out)
    for split in ("train", "val"):
        os.makedirs(os.path.join(out, "images", split))
        os.makedirs(os.path.join(out, "labels", split))

    stride = tile - overlap
    val_images = set(val_images or [])
    stats = {"tiles": 0, "pos": 0, "neg": 0, "boxes": 0, "per_image": []}

    for lf in sorted(os.listdir(src_lbl)):
        if not lf.endswith(".txt"):
            continue
        base = lf[:-4]
        path = find_image(src_img, base)
        if path is None:
            continue
        split = "val" if base in val_images else "train"
        with Image.open(path) as img:
            w, h = img.size
            boxes = read_boxes(os.path.join(src_lbl, lf), w, h)

        kept_pos = kept_neg = 0
        for ty in positions(h, tile, stride):
            for tx in positions(w, tile, stride):
                tile_boxes = []
                for cls, bx, by, bw, bh in boxes:
                    cxp, cyp = bx + bw / 2, by + bh / 2
                    if tx <= cxp < tx + tile and ty <= cyp < ty + tile:
                        nx = min(max((bx - tx) / tile, 0.0), 1.0)
                        ny = min(max((by - ty) / tile, 0.0), 1.0)
                        nw = min(max(bw / tile, 0.0), 1.0 - nx)
                        nh = min(max(bh / tile, 0.0), 1.0 - ny)
                        if nw > 0.002 and nh > 0.002:
                            tile_boxes.append((cls, nx + nw / 2, ny + nh / 2, nw, nh))
                if tile_boxes:
                    keep, kept_pos = True, kept_pos + 1
                else:
                    keep = rnd.random() < neg_keep
                    kept_neg += 1 if keep else 0
                if not keep:
                    continue

                name = f"{base}_x{tx}_y{ty}"
                with Image.open(path) as im2:
                    im2.crop((tx, ty, tx + tile, ty + tile)).save(
                        os.path.join(out, "images", split, name + ".png"))
                with open(os.path.join(out, "labels", split, name + ".txt"), "w", encoding="utf-8") as f:
                    for b in tile_boxes:
                        f.write("%d %.6f %.6f %.6f %.6f\n" % b)
                stats["tiles"] += 1
                stats["pos" if tile_boxes else "neg"] += 1
                stats["boxes"] += len(tile_boxes)
        stats["per_image"].append({"image": base, "split": split,
                                   "boxes": len(boxes), "pos": kept_pos, "neg": kept_neg})

    with open(os.path.join(out, "data.yaml"), "w", encoding="utf-8") as f:
        f.write(f"path: {out}\ntrain: images/train\nval: images/val\n"
                f"nc: {len(names)}\nnames: {names}\n")
    return stats
