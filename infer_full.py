# -*- coding: utf-8 -*-
"""整图滑窗推理 + NMS 合并 + GT 精度评估 + 可视化。

在 5120x5120 原图上按 640 块、步长 512 滑窗检测，把框映射回原图坐标，
NMS 去重后与 GT 标注按 IoU 匹配，输出逐图与汇总指标及分段计时（ms）。

用法示例:
    python infer_full.py
    python infer_full.py --img-dir <原图目录> --lbl-dir data/标注-样品 --weights runs/poc/weights/best.pt --no-fp16 --no-vis
    python infer_full.py --img-dir <原图目录> --lbl-dir data/标注-样品 --weights runs/poc/weights/best.engine --batch 16 --no-vis
    python infer_full.py --img-dir <原图目录> --lbl-dir data/标注-样品 --weights runs/poc/weights/best.engine --batch 16 --blank-filter --no-vis
"""
import argparse
import os
import sys
import time

import cv2
import numpy as np
import torch
from ultralytics import YOLO

# 路径相对脚本自身位置解析：工作区目录改名/搬迁后不用改代码
HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import detect as D
import tile_postprocess as TP

WS = os.path.dirname(HERE)
WEIGHTS = D.WEIGHTS
SRC_IMG = os.path.join(WS, "dataset", "images")
SRC_LBL = os.path.join(WS, "dataset", "labels")
VIS = os.path.join(HERE, "vis")

TILE = D.TILE
STRIDE = D.STRIDE
CONF = 0.25
NMS_IOU = D.NMS_IOU
OVERVIEW = D.OVERVIEW
NAMES = list(D.NAMES)
COLORS = {"pred": (255, 0, 0), "gt": (0, 255, 0)}       # RGB（保留旧常量兼容）
COLORS_BGR = {"pred": (0, 0, 255), "gt": (0, 255, 0)}   # OpenCV BGR 顺序
IMG_EXTS = (".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff")


def positions(size):
    return D.positions(size, tile=TILE, stride=STRIDE)


def find_image_path(img_dir, base):
    for ext in IMG_EXTS:
        p = os.path.join(img_dir, base + ext)
        if os.path.isfile(p):
            return p
        p_upper = os.path.join(img_dir, base + ext.upper())
        if os.path.isfile(p_upper):
            return p_upper
    return os.path.join(img_dir, base + ".png")


def list_label_bases(lbl_dir):
    return sorted(
        f[:-4] for f in os.listdir(lbl_dir)
        if f.lower().endswith(".txt") and not f.startswith("_") and f.lower() != "classes.txt"
    )


def match(gt, pred, thr=0.3):
    """贪心按 IoU 匹配，返回 (matched, fp_pred)。"""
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
            iou = inter / union if union > 0 else 0.0
            if iou > best:
                best, bi = iou, pi
        if bi >= 0:
            used.add(bi)
            matched.append((gi, bi, round(best, 3)))
        else:
            matched.append((gi, -1, 0.0))
    fp = [pi for pi in range(len(pred)) if pi not in used]
    return matched, fp


def _render_and_save_eval_vis(arr_bgr, gt, merged, matched, names, vis_dir, base, W, H):
    """绘制 GT+检出总览图、检出裁块与漏检 GT 裁块并写盘（BGR + 中文路径安全）。"""
    t0 = time.perf_counter()
    os.makedirs(vis_dir, exist_ok=True)
    canvas = cv2.resize(arr_bgr, (OVERVIEW, max(1, int(OVERVIEW * H / W))))
    s = OVERVIEW / float(W)
    # 目标在原图仅 20~240px，缩略图上直接画框看不见，用圆圈定位 + 原分辨率裁块佐证
    for i, g in enumerate(gt):
        cx, cy = int((g[0] + g[2]) / 2 * s), int((g[1] + g[3]) / 2 * s)
        cv2.circle(canvas, (cx, cy), 30, COLORS_BGR["gt"], 3)
        cv2.putText(canvas, f"GT{i}", (cx + 32, cy + 6),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.8, COLORS_BGR["gt"], 2)
    for i, m in enumerate(merged):
        cls_id = int(m[5])
        label = names[cls_id] if cls_id < len(names) else ("class%d" % cls_id)
        cx, cy = int((m[0] + m[2]) / 2 * s), int((m[1] + m[3]) / 2 * s)
        cv2.circle(canvas, (cx, cy), 22, COLORS_BGR["pred"], 3)
        cv2.putText(canvas, f"P{i} {D.ascii_label(label, cls_id)} {m[4]:.2f}", (cx + 24, cy - 24),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.7, COLORS_BGR["pred"], 2)
    D.write_image_bgr(os.path.join(vis_dir, base + "_overview.png"), canvas, png_compression=1)

    for i, m in enumerate(merged):
        cls_id = int(m[5])
        label = names[cls_id] if cls_id < len(names) else ("class%d" % cls_id)
        pad = 80
        x1, y1 = int(max(0, m[0] - pad)), int(max(0, m[1] - pad))
        x2, y2 = int(min(W, m[2] + pad)), int(min(H, m[3] + pad))
        crop = arr_bgr[y1:y2, x1:x2].copy()
        cv2.rectangle(crop, (int(m[0]) - x1, int(m[1]) - y1),
                      (int(m[2]) - x1, int(m[3]) - y1), COLORS_BGR["pred"], 3)
        D.write_image_bgr(
            os.path.join(vis_dir, f"{base}_det{i}_{D.safe_file_name(label)}_{m[4]:.2f}.png"),
            crop, png_compression=1,
        )

    for gi, pi, _ in matched:
        if pi >= 0:
            continue
        g = gt[gi]
        pad = 80
        x1, y1 = int(max(0, g[0] - pad)), int(max(0, g[1] - pad))
        x2, y2 = int(min(W, g[2] + pad)), int(min(H, g[3] + pad))
        crop = arr_bgr[y1:y2, x1:x2].copy()
        cv2.rectangle(crop, (int(g[0]) - x1, int(g[1]) - y1),
                      (int(g[2]) - x1, int(g[3]) - y1), COLORS_BGR["gt"], 3)
        D.write_image_bgr(os.path.join(vis_dir, f"{base}_missGT{gi}.png"), crop, png_compression=1)

    return (time.perf_counter() - t0) * 1000.0


def build_parser():
    ap = argparse.ArgumentParser(description="整图滑窗推理 + 真值集精度回归 + 分段测速")
    ap.add_argument("--img-dir", default=SRC_IMG, help="原图目录")
    ap.add_argument("--lbl-dir", default=SRC_LBL, help="YOLO 真值标注目录")
    ap.add_argument("--vis-dir", "--out", dest="vis_dir", default=VIS, help="可视化输出目录")
    ap.add_argument("--weights", default=None, help="模型权重路径（.engine/.pt/.onnx），默认优先 .engine/.pt")
    ap.add_argument("--device", default=None, help="推理设备：0/GPU 或 cpu，默认自动选 GPU")
    ap.add_argument("--preset", choices=("balanced", "fast", "recall"), default="balanced",
                    help="推理预设：balanced(均衡默认)/fast(极速跳过暗背景+batch32)/recall(高召回WBF+TTA+共识)")
    ap.add_argument("--tile", type=int, default=TILE, help="滑窗切块边长（默认 640，用于 896/1024 A/B 对比）")
    ap.add_argument("--stride", type=int, default=None, help="滑窗步长（默认 512，用于 stride A/B 对比）")
    ap.add_argument("--conf", type=float, default=CONF, help="置信度阈值（默认 0.25）")
    ap.add_argument("--iou", type=float, default=NMS_IOU, help="全局 NMS IoU 阈值（默认 0.5）")
    ap.add_argument("--ios", type=float, default=TP.DEFAULT_IOS_THR, help="包含嵌套去重 IoS 阈值（默认 0.75，<=0 关闭）")
    ap.add_argument("--merge-mode", choices=("nms", "wbf"), default=None, help="跨切片合并模式：nms 或 wbf")
    ap.add_argument("--tta", choices=("none", "h", "v", "hv"), default=None, help="可选翻转 TTA：none/h/v/hv")
    ap.add_argument("--consensus", action="store_true", help="开启跨切片/多视角共识提权召回")
    ap.add_argument("--no-prefetch", action="store_true", help="关闭批量评估时的后台预读流水线")
    ap.add_argument("--roi", default=None, help="可选：归一化检测区域 x1,y1,x2,y2（0~1）")
    ap.add_argument("--no-roi-strict", action="store_true", help="关闭框级 ROI 过滤")
    ap.add_argument("--match-iou", type=float, default=0.3, help="与 GT 匹配的 IoU 阈值（默认 0.3）")
    ap.add_argument("--batch", type=int, default=None, help="tile 分批推理 batch 大小（默认跟随预设）")
    ap.add_argument("--no-fp16", action="store_true", help="关闭 GPU FP16 半精度，使用 FP32 推理（精度基线对照）")
    ap.add_argument("--blank-filter", action="store_true", help="开启暗场空白 tile 预筛")
    ap.add_argument("--blank-std", type=float, default=D.DEFAULT_BLANK_STD, help="空白预筛标准差阈值（默认 3.0）")
    ap.add_argument("--blank-edge", type=float, default=D.DEFAULT_BLANK_EDGE, help="空白预筛最大梯度阈值（默认 12.0）")
    ap.add_argument("--no-vis", action="store_true", help="关闭可视化写盘")
    ap.add_argument("--vis-sync", action="store_true", help="同步执行可视化写盘（默认后台异步不阻塞主路径）")
    ap.add_argument("--warmup", type=int, default=1, help="推理前 GPU 预热轮数（默认 1）")
    ap.add_argument("--images", nargs="*", default=None, help="可选：只评估指定图像 basename 列表")
    return ap


def main(images=None, argv=None):
    ap = build_parser()
    if argv is not None:
        args = ap.parse_args(argv)
    elif images is not None:
        args = ap.parse_args([])
    else:
        args = ap.parse_args()

    img_dir = args.img_dir
    lbl_dir = args.lbl_dir
    vis_dir = args.vis_dir
    preset = TP.resolve_speed_preset(args.preset)
    vis = not args.no_vis
    vis_async = not args.vis_sync
    fp16 = not args.no_fp16
    batch_size = max(1, int(args.batch if args.batch is not None else preset["batch_size"]))
    blank_filter = bool(args.blank_filter or preset["blank_filter"])
    merge_mode = args.merge_mode or preset["merge_mode"]
    tta_val = (None if args.tta == "none" else args.tta) if args.tta is not None else preset["tta"]
    consensus_boost = bool(args.consensus or preset["consensus_boost"])
    tile_sz = max(64, int(args.tile))
    stride_sz = int(args.stride) if args.stride is not None else (STRIDE if tile_sz == TILE else max(32, tile_sz - 128))

    if vis:
        os.makedirs(vis_dir, exist_ok=True)

    weights = args.weights or D.pick_weights()
    model = D.load_model(weights)
    device = D.pick_device(model, args.device, weights=weights)
    pred_kwargs = D.fast_predict_kwargs(device, fp16=fp16, weights=weights, model=model)

    dev_label = "CPU" if D.is_cpu_device(device) else f"GPU({device})"
    prec_label = ("TRT-native" if D.is_engine_model(model, weights)
                  else ("FP16" if (fp16 and not D.is_cpu_device(device)) else "FP32"))
    vis_label = "关闭" if not vis else ("同步" if not vis_async else "后台异步")
    print(f"模型: {weights} | 模式: {preset['name']} | 设备: {dev_label} | 精度: {prec_label} | "
          f"tile={tile_sz}/stride={stride_sz} | batch={batch_size} | "
          f"空白预筛={'开' if blank_filter else '关'} | 预读={'关' if args.no_prefetch else '开'} | 可视化={vis_label}")

    if images is None:
        images = args.images if args.images else list_label_bases(lbl_dir)
    if not images:
        print("没有可评估的标注样本。")
        return

    if args.warmup > 0:
        D.warmup_model(model, device, batch_size=batch_size, fp16=fp16,
                       rounds=args.warmup, weights=weights)
    names = D.model_names(model)

    roi = D._parse_roi_arg(args.roi) if args.roi else None
    ios_thr = None if args.ios <= 0 else float(args.ios)
    roi_strict = not args.no_roi_strict
    tta_views = TP.parse_tta_views(tta_val)
    raw_conf = D._raw_floor_conf(args.conf, None, consensus_boost)

    valid_pairs = []
    for base in images:
        p = find_image_path(img_dir, base)
        if os.path.isfile(p):
            valid_pairs.append((base, p))
        else:
            print(f"[跳过] 找不到图片: {p}")

    prefetcher = None
    if not args.no_prefetch and len(valid_pairs) > 1:
        prefetcher = TP.DecodePrefetcher(D.read_image_bgr, max_workers=2, cache_size=4)
        prefetcher.prefetch([p for _, p in valid_pairs[:2]])

    total_gt = total_pred = total_match = 0
    all_timings = []
    t_wall_0 = time.perf_counter()

    try:
        for idx_p, (base, img_path) in enumerate(valid_pairs):
            t_total_0 = time.perf_counter()

            # 1) 解码（支持后台预读与零拷贝 BMP）
            cache_hit = False
            if prefetcher is not None:
                if idx_p + 1 < len(valid_pairs):
                    prefetcher.prefetch([p for _, p in valid_pairs[idx_p + 1:idx_p + 3]])
                arr_bgr, cache_hit, decode_ms = prefetcher.get(img_path)
            else:
                t0 = time.perf_counter()
                arr_bgr = D.read_image_bgr(img_path)
                decode_ms = (time.perf_counter() - t0) * 1000.0
            H, W = arr_bgr.shape[:2]

            # 2) 切块 + ROI + 3) 极速 strided 空白预筛
            xs, ys = TP.positions(W, tile=tile_sz, stride=stride_sz), TP.positions(H, tile=tile_sz, stride=stride_sz)
            if roi:
                rx1, ry1, rx2, ry2 = roi[0] * W, roi[1] * H, roi[2] * W, roi[3] * H
                xs_f = [x for x in xs if x + tile_sz > rx1 and x < rx2]
                ys_f = [y for y in ys if y + tile_sz > ry1 and y < ry2]
                if xs_f and ys_f:
                    xs, ys = xs_f, ys_f
            total_tiles = len(xs) * len(ys)
            active_tiles, active_coords, tile_ms, filter_ms = TP.slice_tiles_fast(
                arr_bgr, xs, ys, tile_sz,
                blank_filter=blank_filter, blank_std=args.blank_std, blank_edge=args.blank_edge,
            )

            # 4) 分批推理（支持可选翻转 TTA）
            preds = []
            D.cuda_sync(device)
            t0 = time.perf_counter()
            with torch.inference_mode():
                for view in tta_views:
                    view_tiles = active_tiles if view == "orig" else [TP.flip_tile(im, view) for im in active_tiles]
                    for start in range(0, len(view_tiles), batch_size):
                        batch_imgs = view_tiles[start:start + batch_size]
                        batch_coords = active_coords[start:start + batch_size]
                        res = model.predict(batch_imgs, conf=raw_conf, device=device, verbose=False,
                                            imgsz=tile_sz, batch=len(batch_imgs), **pred_kwargs)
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
            D.cuda_sync(device)
            infer_ms = (time.perf_counter() - t0) * 1000.0

            # 5) 统一跨切片边界感知合并 / IoS 去重 / 框级 ROI
            t0 = time.perf_counter()
            merged = TP.merge_tile_detections(
                preds, W, H,
                iou_thr=args.iou, ios_thr=ios_thr,
                merge_mode=merge_mode,
                conf=args.conf,
                names=names,
                consensus_boost=consensus_boost,
                roi=roi,
                roi_strict=roi_strict,
            )
            nms_ms = (time.perf_counter() - t0) * 1000.0

            # 读取 GT 并匹配
            gt = []
            lbl_path = os.path.join(lbl_dir, base + ".txt")
            if os.path.isfile(lbl_path):
                with open(lbl_path, encoding="utf-8") as f:
                    for line in f:
                        p = line.split()
                        if len(p) < 5:
                            continue
                        cls, cx, cy, w, h = int(p[0]), *map(float, p[1:5])
                        gt.append([(cx - w / 2) * W, (cy - h / 2) * H,
                                   (cx + w / 2) * W, (cy + h / 2) * H, cls])

            matched, fp = match(gt, merged, thr=args.match_iou)
            n_match = sum(1 for m in matched if m[1] >= 0)
            total_gt += len(gt)
            total_pred += len(merged)
            total_match += n_match

            # 6) 可视化（默认后台异步不阻塞主路径；--no-vis 关闭；--vis-sync 同步）
            vis_ms = 0.0
            if vis:
                names = D.model_names(model)
                vis_arr = arr_bgr if arr_bgr.flags["C_CONTIGUOUS"] else np.ascontiguousarray(arr_bgr)
                if vis_async:
                    D.submit_vis_task(_render_and_save_eval_vis,
                                      vis_arr, gt, merged, matched, names, vis_dir, base, W, H)
                else:
                    vis_ms = _render_and_save_eval_vis(
                        vis_arr, gt, merged, matched, names, vis_dir, base, W, H)

            total_ms = (time.perf_counter() - t_total_0) * 1000.0
            timings = {
                "decode_ms": round(decode_ms, 2),
                "tile_ms": round(tile_ms, 2),
                "filter_ms": round(filter_ms, 2),
                "infer_ms": round(infer_ms, 2),
                "nms_ms": round(nms_ms, 2),
                "vis_ms": round(vis_ms, 2),
                "total_ms": round(total_ms, 2),
                "tiles_run": len(active_tiles),
                "tiles_total": total_tiles,
                "cache_hit": cache_hit,
            }
            all_timings.append(timings)

            missed = [i for i, m in enumerate(matched) if m[1] < 0]
            print(f"{base}: gt={len(gt)} pred={len(merged)} matched={n_match} fp={len(fp)} "
                  f"missed={missed} | {D.format_timing_line(timings)}")
    finally:
        if prefetcher is not None:
            prefetcher.close()

    wall_per_img = (time.perf_counter() - t_wall_0) * 1000.0 / max(len(all_timings), 1)
    bg_vis_ms = D.flush_vis_tasks()
    if vis and vis_async and bg_vis_ms > 0:
        print(f"[可视化] 后台异步写盘累计: {bg_vis_ms:.1f}ms（不计入主路径耗时）")

    print(f"ALL: gt={total_gt} pred={total_pred} matched={total_match} "
          f"recall={total_match / max(total_gt, 1):.2f} precision={total_match / max(total_pred, 1):.2f}")

    if all_timings:
        s = D.summarize_timings(all_timings)
        print(f"[计时汇总] images={len(all_timings)}  "
              f"wall_per_img={wall_per_img:.1f}ms  "
              f"total Mean={s['total_ms']['mean']:.1f}ms  "
              f"P50={s['total_ms']['p50']:.1f}ms  P95={s['total_ms']['p95']:.1f}ms")
        print(f"           decode={s['decode_ms']['mean']:.1f}ms | tile={s['tile_ms']['mean']:.1f}ms | "
              f"filter={s['filter_ms']['mean']:.1f}ms | infer={s['infer_ms']['mean']:.1f}ms | "
              f"nms={s['nms_ms']['mean']:.1f}ms | vis={s['vis_ms']['mean']:.1f}ms")


if __name__ == "__main__":
    main()
