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
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import tile_postprocess as TP

WS = os.path.dirname(HERE)

TILE = 640
STRIDE = 512
NMS_IOU = 0.5
DEFAULT_BATCH = 16
DEFAULT_MAX_BOXES_WARN = 15
NAMES = ["defect0", "defect1"]
IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp")


def positions(size, tile=TILE, stride=STRIDE):
    return TP.positions(size, tile=tile, stride=stride)


def list_images(d):
    return sorted(f for f in os.listdir(d) if f.lower().endswith(IMG_EXTS))


def labeled_bases(d):
    """已在 labeled-dir 里标过图的 basename 集合（含空标签图）"""
    return {f[:-4] for f in os.listdir(d)
            if f.lower().endswith(".txt") and not f.startswith("_")
            and f.lower() != "classes.txt"}


def predict_boxes(model, arr_bgr, conf, device, tile, stride, nms_iou,
                  batch_size=DEFAULT_BATCH, roi=None, roi_strict=True,
                  ios_thr=TP.DEFAULT_IOS_THR, merge_mode="nms",
                  tta=None, consensus_boost=False, weights=None):
    """分批滑窗推理 + 跨切片边界感知合并，返回原图坐标框 [[x1,y1,x2,y2,score,cls], ...]。

    注意：arr_bgr 为 OpenCV/Ultralytics 标准 BGR 通道顺序（修复旧版直传 PIL RGB 的通道错乱）。
    """
    import detect as D

    H, W = arr_bgr.shape[:2]
    xs = positions(W, tile, stride)
    ys = positions(H, tile, stride)
    if roi and len(roi) >= 4:
        rx1, ry1, rx2, ry2 = roi[0] * W, roi[1] * H, roi[2] * W, roi[3] * H
        if rx2 > rx1 and ry2 > ry1:
            xs_f = [x for x in xs if x + tile > rx1 and x < rx2]
            ys_f = [y for y in ys if y + tile > ry1 and y < ry2]
            if xs_f and ys_f:
                xs, ys = xs_f, ys_f

    tiles, coords = [], []
    for ty in ys:
        for tx in xs:
            tiles.append(np.ascontiguousarray(arr_bgr[ty:ty + tile, tx:tx + tile]))
            coords.append((tx, ty))

    bs = max(1, int(batch_size))
    pred_kw = D.fast_predict_kwargs(device, weights=weights, model=model)
    raw_conf = D._raw_floor_conf(conf, None, consensus_boost)
    views = TP.parse_tta_views(tta)

    preds = []
    for view in views:
        view_tiles = tiles if view == "orig" else [TP.flip_tile(im, view) for im in tiles]
        for start in range(0, len(view_tiles), bs):
            batch_imgs = view_tiles[start:start + bs]
            batch_coords = coords[start:start + bs]
            res = model.predict(batch_imgs, conf=raw_conf, device=device, verbose=False,
                                imgsz=tile, batch=len(batch_imgs), **pred_kw)
            for r, im_arr, (tx, ty) in zip(res, batch_imgs, batch_coords):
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

    return TP.merge_tile_detections(
        preds, W, H,
        iou_thr=nms_iou,
        ios_thr=ios_thr,
        merge_mode=merge_mode,
        conf=conf,
        consensus_boost=consensus_boost,
        roi=roi,
        roi_strict=roi_strict,
    )


def classify_review_priority(boxes, max_boxes_warn=DEFAULT_MAX_BOXES_WARN, uncertain_hi=0.55):
    """为主动学习核对清单打标签：标记最值得人工优先核对的难例/疑似误报图。"""
    n = len(boxes)
    if n == 0:
        return "空标签-复核是否漏检"
    scores = [float(b[4]) for b in boxes]
    lo, hi = min(scores), max(scores)
    flags = []
    if max_boxes_warn > 0 and n >= max_boxes_warn:
        flags.append(f"框数偏多({n})疑似误报")
    if hi < uncertain_hi:
        flags.append("全为低置信难例")
    elif lo < uncertain_hi:
        flags.append("含低置信边界框")
    return "；".join(flags) if flags else "高置信"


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
    """把「已有标注」和「伪标签」合并成一份可直接训练的标注目录。

    - 文件名相同的以已有标注为准（人工标过/已核对改过的图不会被伪标签覆盖）
    - 同时写 _人工标注.txt 记录哪些图是真人工标的（训练时用来当验证集）
    - 清掉合并目录里已不存在的旧 .txt，避免覆盖重跑后残留

    增量模式（第二轮起）：labeled_dir 就是合并目录本身（标注-训练），
    out_dir 是新目录（如 伪标签2）。此时已有标注全部保留、只把本次新生成的
    伪标签并进去，且 _人工标注.txt 沿用上一轮的真人工清单，
    不能把已核对的伪标签误记成人工标注（否则验证集会被污染）。
    返回 (真人工标注清单, 本次并入的伪标签清单, 合并前已有标注数)。
    """
    incremental = _same_path(labeled_dir, merge_dir)
    os.makedirs(merge_dir, exist_ok=True)
    manual = sorted(f[:-4] for f in os.listdir(labeled_dir)
                    if f.lower().endswith(".txt") and not f.startswith("_")
                    and f.lower() != "classes.txt")
    manual_set = set(manual)
    if incremental:
        # 先读旧的真人工清单（下面会重写这个文件），只保留仍存在的图
        true_manual = []
        man_file = os.path.join(merge_dir, "_人工标注.txt")
        if os.path.isfile(man_file):
            with open(man_file, encoding="utf-8") as fp:
                true_manual = [ln.strip() for ln in fp
                               if ln.strip() and ln.strip() in manual_set]
    else:
        true_manual = manual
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
        for b in true_manual:
            fp.write(b + "\n")
    return true_manual, pseudo, len(manual)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--weights", default=None, help="模型权重路径（留空自动选 runs/poc/weights/best.pt 或 weights/best_*.pt）")
    ap.add_argument("--img-dir", default=os.path.join(WS, "样品20261207"))
    ap.add_argument("--labeled-dir", default=os.path.join(WS, "标注-样品"))
    ap.add_argument("--out-dir", default=os.path.join(WS, "标注-伪标签"))
    ap.add_argument("--conf", type=float, default=0.35, help="置信度阈值（默认 0.35，兼顾召回并减少低置信误报污染训练集）")
    ap.add_argument("--iou", type=float, default=NMS_IOU)
    ap.add_argument("--ios", type=float, default=TP.DEFAULT_IOS_THR, help="嵌套重复框去重 IoS 阈值（默认 0.75，<=0 关闭）")
    ap.add_argument("--merge-mode", choices=("nms", "wbf"), default="nms")
    ap.add_argument("--roi", default=None, help="可选：归一化检测区域 x1,y1,x2,y2（过滤光纤端面/底座误报）")
    ap.add_argument("--tta", choices=("none", "h", "v", "hv"), default="none", help="可选翻转 TTA")
    ap.add_argument("--consensus", action="store_true", help="开启跨切片共识提权召回")
    ap.add_argument("--batch", type=int, default=DEFAULT_BATCH, help="分批推理 batch 大小（默认 16，防止整图 OOM）")
    ap.add_argument("--max-boxes-warn", type=int, default=DEFAULT_MAX_BOXES_WARN,
                    help="单图伪标签框数达到该值时在核对清单中标红告警（默认 15）")
    ap.add_argument("--tile", type=int, default=TILE)
    ap.add_argument("--stride", type=int, default=STRIDE)
    ap.add_argument("--device", default=None, help="cpu 或 0（首块 GPU），不填时自动选：有显卡用显卡")
    ap.add_argument("--overwrite", action="store_true", help="覆盖 out-dir 里已有的伪标签（换新模型重新跑时用）")
    ap.add_argument("--vis", action="store_true", help="额外生成核对用缩略总览图")
    ap.add_argument("--limit", type=int, default=0, help="只处理前 N 张，先小批试跑用（0 = 全部）")
    ap.add_argument("--merge-to", default=None,
                    help="合并后的训练标注目录；默认是输出目录同级的「标注-训练」")
    ap.add_argument("--merge-only", action="store_true",
                    help="只把输出目录里已有的伪标签与标注目录合并成「标注-训练」，不生成新伪标签"
                         "（试跑几张并核对完后，只想把这几张并入训练集时用）")
    args = ap.parse_args()

    if args.merge_to:
        merge_dir = args.merge_to
    elif os.path.basename(os.path.abspath(args.labeled_dir)) == "标注-训练":
        merge_dir = os.path.abspath(args.labeled_dir)   # 增量模式：并回标注-训练本身
    else:
        merge_dir = os.path.join(os.path.dirname(os.path.abspath(args.out_dir)), "标注-训练")

    # 增量模式（第二轮起）：标注目录选已有的「标注-训练」、输出选新目录（如 伪标签2），
    # 只给还没标注的新图生成伪标签，已人工标/已核对改过的绝不覆盖，最后并回标注-训练。
    incremental = _same_path(args.labeled_dir, merge_dir)
    if _same_path(args.out_dir, args.labeled_dir) or _same_path(args.out_dir, merge_dir):
        print("[中止] 「输出目录」不能和「标注目录」/「标注-训练」是同一个目录：%s" % args.out_dir)
        print("        请给本轮伪标签选一个新目录（例如 %s），已有标注才不会被覆盖。"
              % os.path.join(os.path.dirname(os.path.abspath(merge_dir)), "伪标签2"))
        sys.exit(2)

    if args.merge_only:
        for name, d in (("标注目录", args.labeled_dir), ("输出目录", args.out_dir)):
            if not os.path.isdir(d):
                print("[中止] %s不存在：%s" % (name, d))
                sys.exit(2)
        manual, pseudo, existing = merge_for_training(args.labeled_dir, args.out_dir, merge_dir)
        print("已合并成可直接训练的数据集: %s" % merge_dir)
        if incremental:
            print("  = 原有标注 %d 张（人工 %d 张，全部保留）+ 本次并入伪标签 %d 张"
                  % (existing, len(manual), len(pseudo)))
        else:
            print("  = 你人工标注的 %d 张 + 输出目录里的伪标签 %d 张（同名时以人工为准）"
                  % (len(manual), len(pseudo)))
        print("下一步：去「模型训练」页，标注目录选 %s，点「开始训练」" % merge_dir)
        return

    import detect as D
    import torch

    if args.device is None:
        args.device = "0" if torch.cuda.is_available() else "cpu"
    weights = args.weights or D.pick_weights()
    roi = D._parse_roi_arg(args.roi) if args.roi else None
    ios_thr = None if args.ios <= 0 else float(args.ios)

    if not os.path.exists(weights):
        print("[中止] 找不到模型权重: %s" % weights)
        print("        伪标签必须依赖初版模型。请先部署 runs/poc/weights/best.pt 或放入 weights/best_*.pt，")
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

    print("模型:   %s" % weights)
    if incremental:
        print("模式:   增量（标注目录=标注-训练，已有标注全部保留，只标还没标注的新图）")
    print("图片:   %d 张（已有标注 %d，还没标注 %d，本次处理 %d 张）" %
          (len(images), len(labeled), pending, len(todo)))
    print("输出:   %s" % args.out_dir)
    print("参数:   conf=%.2f iou=%.2f ios=%s batch=%d tile=%d stride=%d tta=%s device=%s\n" %
          (args.conf, args.iou, str(ios_thr), args.batch, args.tile, args.stride, args.tta, args.device))

    model = D.load_model(weights)
    vis_dir = os.path.join(args.out_dir, "_核对图")
    crop_dir = os.path.join(vis_dir, "_裁块")
    if args.vis:
        os.makedirs(crop_dir, exist_ok=True)

    rows = []
    warn_high = 0
    t0 = time.time()
    for i, f in enumerate(todo, 1):
        path = os.path.join(args.img_dir, f)
        base = os.path.splitext(f)[0]
        with Image.open(path) as im:
            W, H = im.size
            rgb = np.asarray(im.convert("RGB"))
            # 转 BGR 与 Ultralytics/OpenCV 训练与推理通道保持一致
            arr_bgr = np.ascontiguousarray(rgb[:, :, ::-1])
            boxes = predict_boxes(
                model, arr_bgr, args.conf, args.device,
                args.tile, args.stride, args.iou,
                batch_size=args.batch, roi=roi, ios_thr=ios_thr,
                merge_mode=args.merge_mode,
                tta=None if args.tta == "none" else args.tta,
                consensus_boost=args.consensus, weights=weights,
            )
            lines = to_yolo_lines(boxes, W, H)
            if args.vis:
                save_vis(im, boxes, os.path.join(vis_dir, base + "_核对.png"), W, H,
                         crop_dir=crop_dir, base=base)

        with open(os.path.join(args.out_dir, base + ".txt"), "w", encoding="utf-8") as fp:
            for line in lines:
                fp.write(line + "\n")

        top = max((b[4] for b in boxes), default=0.0)
        low = min((b[4] for b in boxes), default=0.0)
        priority = classify_review_priority(boxes, max_boxes_warn=args.max_boxes_warn)
        if args.max_boxes_warn > 0 and len(lines) >= args.max_boxes_warn:
            warn_high += 1
        rows.append((base, len(lines), round(top, 3), round(low, 3), priority))
        warn_tag = "  [警告:框数偏多]" if (args.max_boxes_warn > 0 and len(lines) >= args.max_boxes_warn) else ""
        print("[%3d/%d] %s  检出 %2d 框  置信 %.2f~%.2f%s%s" %
              (i, len(todo), base, len(lines), low, top,
               "  (空标签)" if not lines else "", warn_tag))

    if not todo:
        print("提示：没有需要自动标注的图（全部图片都已有标注或伪标签）。")
        if incremental:
            print("      标注-训练里已经有全部图片的标注了；有新图片时把新图放进图片目录再跑，")
            print("      只会标新图。若想用新模型重标旧的伪标签，请把「标注目录」改回人工标注目录、")
            print("      输出选新目录再跑（合并时会覆盖标注-训练里未人工核对的旧伪标签，先备份）。")
        else:
            print("      如果是换了新模型想重标，请勾选「重新生成并覆盖上次自动结果」再跑。")

    manifest = os.path.join(args.out_dir, "_核对清单.csv")
    if todo:   # 没有处理任何图时不要覆盖上一次的核对清单
        with open(manifest, "w", newline="", encoding="utf-8-sig") as fp:
            w = csv.writer(fp)
            w.writerow(["图片", "伪标签框数", "最高置信度", "最低置信度", "优先核对建议"])
            w.writerows(rows)

    empty = sum(1 for r in rows if r[1] == 0)
    print("\n本次自动标注: %d 张，共 %d 框，其中空标签 %d 张，异常多框告警 %d 张，用时 %.1fs" %
          (len(rows), sum(r[1] for r in rows), empty, warn_high, time.time() - t0))
    print("核对清单: %s" % manifest)

    if args.limit and pending > len(todo):
        print("\n本次是试跑（只处理 %d / %d 张），不自动合并到训练目录。" % (len(todo), pending))
        print("自动合并目录（%s）保持原样未动；试跑结果只写在 %s。" % (merge_dir, args.out_dir))
        print("核对完这几张后，点「合并到标注-训练」只把这几张并入训练集；")
        print("或把「先试跑」改成 0 再跑一次，把剩余未标图全部标完并合并。")
        return

    manual, pseudo, existing = merge_for_training(args.labeled_dir, args.out_dir, merge_dir)
    print("\n已合并成可直接训练的数据集: %s" % merge_dir)
    if incremental:
        print("  = 原有标注 %d 张（人工 %d 张，全部保留）+ 本次新增伪标签 %d 张"
              % (existing, len(manual), len(pseudo)))
    else:
        print("  = 你人工标注的 %d 张 + 模型自动标注的 %d 张（同名时以人工为准）" % (len(manual), len(pseudo)))
    print("下一步：")
    print("  1) 打开工作台的「数据集 / 伪标签」页，点「核对并改框」检查自动标注结果（重点看框不对的和空标签的图）")
    print("  2) 核对完去「模型训练」页，把标注目录选成 %s，点「开始训练」" % merge_dir)


if __name__ == "__main__":
    main()
