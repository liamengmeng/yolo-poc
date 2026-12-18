# -*- coding: utf-8 -*-
"""切块数据集生成：把大图切成重叠小块，让小目标保持原始像素尺寸进入训练。
被 tile.py（命令行）和 train_server.py（训练工具）共用，保证两处行为一致。
"""
import os
import random
import shutil

import numpy as np
from PIL import Image

import tile_postprocess as TP

IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff")
CLASS_FILE = "classes.txt"   # 类别名对照表：标注目录里每行一个名字，顺序对应 class 0、1…


def is_label_file(name):
    """是不是一张图的标注文件（排除 _人工标注.txt 这类说明文件和 classes.txt 类别表）"""
    low = name.lower()
    if not low.endswith(".txt") or name.startswith("_"):
        return False
    return low != CLASS_FILE


def load_class_names(labels_dir, n_cls=None):
    """读标注目录里的 classes.txt 得到类别名列表；没写的一律用 classN 占位。
    n_cls 给出时保证返回长度至少为 n_cls；不给时返回文件里写的名字（没有文件则返回空列表）。"""
    names = []
    path = os.path.join(labels_dir, CLASS_FILE) if labels_dir else ""
    if path and os.path.isfile(path):
        try:
            with open(path, encoding="utf-8-sig") as f:
                for line in f:
                    s = line.strip()
                    if s and not s.startswith("#"):
                        names.append(s)
        except OSError:
            names = []
    if n_cls is not None:
        while len(names) < n_cls:
            names.append("class%d" % len(names))
    return names


def find_image(src_img, base):
    for ext in IMG_EXTS:
        p = os.path.join(src_img, base + ext)
        if os.path.exists(p):
            return p
    return None


def positions(size, tile, stride):
    return TP.positions(size, tile=tile, stride=stride)


def read_boxes(label_path, w, h):
    """YOLO txt -> 像素坐标 [(cls, x, y, bw, bh), ...]"""
    boxes = []
    with open(label_path, encoding="utf-8-sig") as f:
        for line in f:
            p = line.split()
            if len(p) < 5:
                continue
            try:
                cls = int(p[0])
                cx, cy, bw, bh = map(float, p[1:5])
            except ValueError:
                continue
            if bw <= 0 or bh <= 0:
                continue
            boxes.append((cls, (cx - bw / 2) * w, (cy - bh / 2) * h, bw * w, bh * h))
    return boxes


def scan_dataset(src_img, src_lbl):
    """训练前体检：图片/标注配对、每类框数、框尺寸分布。返回报告 dict"""
    report = {"images": 0, "labeled": 0, "missing_image": [], "empty_label": [],
              "classes": {}, "box_w": [], "box_h": [],
              "dir_images": 0, "label_files": 0, "unlabeled": []}

    img_bases = set()
    if os.path.isdir(src_img):
        for f in os.listdir(src_img):
            if f.lower().endswith(IMG_EXTS):
                report["dir_images"] += 1
                img_bases.add(os.path.splitext(f)[0])

    labeled_bases = set()
    for lf in sorted(os.listdir(src_lbl)):
        if not is_label_file(lf):
            continue   # 跳过 _人工标注.txt 这类说明/索引文件与 classes.txt 类别表
        report["label_files"] += 1
        base = lf[:-4]
        path = find_image(src_img, base)
        if path is None:
            report["missing_image"].append(base)
            continue
        labeled_bases.add(base)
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
    report["unlabeled"] = sorted(img_bases - labeled_bases)
    n_cls = (max(report["classes"]) + 1) if report["classes"] else 0
    report["names"] = load_class_names(src_lbl, n_cls) if n_cls else load_class_names(src_lbl)
    report["named"] = bool(load_class_names(src_lbl))   # 标注目录里有没有写 classes.txt
    return report


def split_train_val(src_lbl, src_img, val_ratio=0.2, seed=42):
    """按整图划分 train/val；保证每个类别至少在 train 里有一张图（否则该类学不到）"""
    rnd = random.Random(seed)
    per_image = {}
    for lf in sorted(os.listdir(src_lbl)):
        if not is_label_file(lf):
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


def split_by_manual(src_lbl, src_img, manual_bases):
    """验证集固定为人工标注的图（自动标注是模型自己猜的，拿来打分会让成绩虚高）。
    返回 (train, val)；人工标注图缺失或占满全部样本时返回 None，由调用方退回随机划分。"""
    usable = []
    for lf in sorted(os.listdir(src_lbl)):
        if not is_label_file(lf):
            continue
        base = lf[:-4]
        if find_image(src_img, base) is not None:
            usable.append(base)
    man = set(manual_bases)
    val = [b for b in usable if b in man]
    train = [b for b in usable if b not in man]
    if not val or not train:
        return None
    return sorted(train), sorted(val)


def _tile_is_blank_from_thumb(gray_small, tx, ty, tile, scale=4, std_thr=3.0, edge_thr=12.0):
    """基于 1/4 缩放灰度图快速判定某切片是否为纯黑平坦背景（无需逐块重复裁剪/转数组）。"""
    sh, sw = gray_small.shape[:2]
    x1 = max(0, min(sw - 1, int(tx // scale)))
    y1 = max(0, min(sh - 1, int(ty // scale)))
    x2 = max(x1 + 1, min(sw, int((tx + tile) // scale)))
    y2 = max(y1 + 1, min(sh, int((ty + tile) // scale)))
    sub = gray_small[y1:y2, x1:x2]
    if sub.size == 0:
        return True
    if float(sub.std()) >= float(std_thr):
        return False
    dx = float(np.abs(sub[:, 1:] - sub[:, :-1]).max()) if sub.shape[1] > 1 else 0.0
    dy = float(np.abs(sub[1:, :] - sub[:-1, :]).max()) if sub.shape[0] > 1 else 0.0
    return max(dx, dy) < float(edge_thr)


def tile_dataset(src_img, src_lbl, out, names, tile=640, overlap=128,
                 neg_keep=0.06, normal_neg_keep=0.25, hard_neg_boost=True,
                 min_box_vis=0.35, val_images=None, seed=42, on_progress=None):
    """切块并写出 YOLO 目录结构 + data.yaml。返回统计 dict。

    相比旧版改进：
    1. 修复左/上边界裁切偏移 Bug：使用精确 (x1,y1,x2,y2) 交集裁切而非平移整框；
    2. 正常空图使用更高保留率 normal_neg_keep（默认 0.25），缓解正常图稀缺；
    3. 开启 hard_neg_boost 时，对含光纤/端面/接口的非空白负块给予更高抽样概率，
       降低纯黑背景块占比，针对性压制误报。

    on_progress: 可选回调，每处理完一张原图调用一次，入参为 dict
    {done, total, tiles, pos, neg, boxes, image}，供界面显示切片进度。
    """
    rnd = random.Random(seed)
    if os.path.isdir(out):
        shutil.rmtree(out)
    for split in ("train", "val"):
        os.makedirs(os.path.join(out, "images", split))
        os.makedirs(os.path.join(out, "labels", split))

    stride = max(1, int(tile) - int(overlap))
    val_images = set(val_images or [])
    stats = {"tiles": 0, "pos": 0, "neg": 0, "hard_neg": 0, "blank_neg": 0,
             "boxes": 0, "per_image": []}

    label_files = []
    for lf in sorted(os.listdir(src_lbl)):
        if is_label_file(lf) and find_image(src_img, lf[:-4]) is not None:
            label_files.append(lf)
    total_images = len(label_files)

    for idx, lf in enumerate(label_files, 1):
        base = lf[:-4]
        path = find_image(src_img, base)
        split = "val" if base in val_images else "train"
        img = Image.open(path)
        w, h = img.size
        boxes = read_boxes(os.path.join(src_lbl, lf), w, h)
        is_normal_img = (len(boxes) == 0)

        gray_small = None
        if hard_neg_boost:
            try:
                tw_s = max(4, w // 4)
                th_s = max(4, h // 4)
                gray_small = np.asarray(
                    img.convert("L").resize((tw_s, th_s), Image.BILINEAR),
                    dtype=np.float32,
                )
            except Exception:
                gray_small = None

        kept_pos = kept_neg = 0
        for ty in positions(h, tile, stride):
            for tx in positions(w, tile, stride):
                tile_boxes = []
                for cls, bx, by, bw, bh in boxes:
                    cxp, cyp = bx + bw / 2.0, by + bh / 2.0
                    if tx <= cxp < tx + tile and ty <= cyp < ty + tile:
                        clipped = TP.clip_box_to_tile(bx, by, bw, bh, tx, ty, tile)
                        if clipped is None:
                            continue
                        ncx, ncy, nw, nh, vis_ratio = clipped
                        if nw > 0.002 and nh > 0.002 and vis_ratio >= min_box_vis:
                            tile_boxes.append((cls, ncx, ncy, nw, nh))
                is_blank = False
                if tile_boxes:
                    keep, kept_pos = True, kept_pos + 1
                else:
                    base_p = normal_neg_keep if is_normal_img else neg_keep
                    if gray_small is not None:
                        is_blank = _tile_is_blank_from_thumb(gray_small, tx, ty, tile, scale=4)
                        if is_normal_img:
                            p_keep = min(1.0, base_p * 0.20) if is_blank else min(1.0, base_p * 2.0)
                        else:
                            p_keep = min(1.0, base_p * 0.30) if is_blank else min(1.0, base_p * 2.5)
                    else:
                        p_keep = base_p
                    keep = rnd.random() < p_keep
                    kept_neg += 1 if keep else 0
                if not keep:
                    continue

                name = f"{base}_x{tx}_y{ty}"
                # 整图只解码一次：直接复用外层已打开的 img 裁剪，避免每个保留块重复 Image.open 解码 5120x5120 PNG
                img.crop((tx, ty, tx + tile, ty + tile)).save(
                    os.path.join(out, "images", split, name + ".png"))
                with open(os.path.join(out, "labels", split, name + ".txt"), "w", encoding="utf-8") as f:
                    for b in tile_boxes:
                        f.write("%d %.6f %.6f %.6f %.6f\n" % b)
                stats["tiles"] += 1
                if tile_boxes:
                    stats["pos"] += 1
                else:
                    stats["neg"] += 1
                    if gray_small is not None:
                        stats["blank_neg" if is_blank else "hard_neg"] += 1
                stats["boxes"] += len(tile_boxes)
        stats["per_image"].append({"image": base, "split": split,
                                   "boxes": len(boxes), "pos": kept_pos, "neg": kept_neg})
        img.close()
        if on_progress is not None:
            try:
                on_progress({"done": idx, "total": total_images, "image": base,
                             "tiles": stats["tiles"], "pos": stats["pos"],
                             "neg": stats["neg"], "boxes": stats["boxes"],
                             "img_boxes": len(boxes), "img_pos": kept_pos,
                             "split": split})
            except Exception:
                pass

    with open(os.path.join(out, "data.yaml"), "w", encoding="utf-8") as f:
        f.write(f"path: {out}\ntrain: images/train\nval: images/val\n"
                f"nc: {len(names)}\nnames: {names}\n")
    return stats
