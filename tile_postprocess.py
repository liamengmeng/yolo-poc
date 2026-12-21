# -*- coding: utf-8 -*-
"""滑窗切块几何与跨切片检测后处理核心模块（纯 NumPy，零 PyTorch/OpenCV 强依赖）。

供 detect.py / detect_server.py / infer_full.py / auto_pseudo_label.py / tiling.py 共用，
消除多处重复的 NMS 与切块逻辑，并解决暗场 5120×5120 滑窗检测中的 5 类关键问题：
1. 训练切块左/上边界裁切坐标偏移修复（clip_box_to_tile）
2. 按类别分组 NMS + 坐标钳制（避免多类互杀与越界框）
3. 切边感知跨切片合并：内部切边截断半框软降权、IoS 包含嵌套去重（消除实测 115 处双框伪影）、
   跨相邻切边长条缺陷拼接
4. 框级 ROI 过滤（彻底消除骑跨 ROI 边界切片带入的光纤端面/底座误报）
5. 可选多视角翻转 TTA 坐标逆变换、按类别置信度阈值与跨切片/多视角共识召回增强
"""
from collections import OrderedDict
from concurrent.futures import ThreadPoolExecutor
import json
import math
import os
import struct
import threading
import time
import numpy as np

EDGE_L = 1
EDGE_R = 2
EDGE_T = 4
EDGE_B = 8

DEFAULT_EDGE_TOL = 4.0
DEFAULT_EDGE_PENALTY = 0.85
DEFAULT_IOS_THR = 0.75
DEFAULT_STITCH_GAP = 8.0
DEFAULT_STITCH_ALIGN = 0.50


def positions(size, tile=640, stride=512):
    """生成覆盖 [0, size) 的滑窗起点列表；图像小于 tile 时返回 [0]。"""
    size = int(size)
    tile = max(1, int(tile))
    stride = max(1, int(stride))
    if size <= tile:
        return [0]
    pos = list(range(0, size - tile + 1, stride))
    if not pos or pos[-1] != size - tile:
        pos.append(size - tile)
    return pos


def clip_box_to_tile(bx, by, bw, bh, tx, ty, tile):
    """把原图像素框 (bx, by, bw, bh) 精确裁切到切片 [tx, tx+tile]×[ty, ty+tile]。

    修复旧 tiling.py 在 bx < tx 或 by < ty 时把 nx 钳 0 却保留完整宽度导致框整体平移的 Bug。
    返回 (cx_norm, cy_norm, w_norm, h_norm, vis_ratio) 或 None（无交集）。
    """
    tile = float(tile)
    x1 = max(float(bx), float(tx))
    y1 = max(float(by), float(ty))
    x2 = min(float(bx) + float(bw), float(tx) + tile)
    y2 = min(float(by) + float(bh), float(ty) + tile)
    if x2 <= x1 or y2 <= y1:
        return None
    cw = x2 - x1
    ch = y2 - y1
    orig_area = max(float(bw) * float(bh), 1e-9)
    vis_ratio = (cw * ch) / orig_area
    nx = (x1 - tx) / tile
    ny = (y1 - ty) / tile
    nw = cw / tile
    nh = ch / tile
    return (nx + nw * 0.5, ny + nh * 0.5, nw, nh, vis_ratio)


def is_blank_tile_np(tile_arr, std_thr=3.0, edge_thr=12.0):
    """纯 NumPy 版暗场空白块判定（4×4 均值降采样压制单像素噪点，不依赖 OpenCV）。
    返回 True 表示纯黑/平坦背景，False 表示含光纤/接头/潜在缺陷的非空白块。
    """
    arr = np.asarray(tile_arr)
    if arr.ndim == 3:
        # 灰度近似（对 RGB 与 BGR 均保持一致）
        gray = (arr[:, :, 0].astype(np.float32) + arr[:, :, 1].astype(np.float32) +
                arr[:, :, 2].astype(np.float32)) * (1.0 / 3.0)
    else:
        gray = arr.astype(np.float32)
    h, w = gray.shape[:2]
    fh = max(1, h // 4)
    fw = max(1, w // 4)
    if fh >= 4 and fw >= 4:
        small = gray[:fh * 4, :fw * 4].reshape(fh, 4, fw, 4).mean(axis=(1, 3))
    else:
        small = gray
    if float(small.std()) >= float(std_thr):
        return False
    dx = float(np.abs(small[:, 1:] - small[:, :-1]).max()) if small.shape[1] > 1 else 0.0
    dy = float(np.abs(small[1:, :] - small[:-1, :]).max()) if small.shape[0] > 1 else 0.0
    return max(dx, dy) < float(edge_thr)


def parse_conf_spec(conf, class_conf=None, names=None):
    """解析统一或按类别置信度配置，返回 (default_conf, per_class_dict)。

    支持：
    - conf=0.35（单一浮点）
    - conf={"default": 0.35, "0": 0.45, "class1": 0.25} 或 JSON 字符串
    - class_conf={"0": 0.45} 或 "0:0.45,1:0.25"
    """
    default_conf = 0.25
    per_cls = {}
    name_to_id = {}
    if names:
        for idx, n in enumerate(names):
            name_to_id[str(n).strip().lower()] = idx

    def _put(k, v):
        try:
            fv = float(v)
        except Exception:
            return
        fv = min(max(fv, 0.001), 0.999)
        ks = str(k).strip()
        if ks.lower() in ("default", "*", "all"):
            nonlocal default_conf
            default_conf = fv
            return
        try:
            per_cls[int(ks)] = fv
            return
        except ValueError:
            pass
        cid = name_to_id.get(ks.lower())
        if cid is not None:
            per_cls[cid] = fv

    if isinstance(conf, dict):
        for k, v in conf.items():
            _put(k, v)
    elif isinstance(conf, str):
        s = conf.strip()
        if s.startswith("{"):
            try:
                obj = json.loads(s)
                if isinstance(obj, dict):
                    for k, v in obj.items():
                        _put(k, v)
            except Exception:
                pass
        else:
            try:
                default_conf = min(max(float(s), 0.001), 0.999)
            except Exception:
                pass
    elif conf is not None:
        try:
            default_conf = min(max(float(conf), 0.001), 0.999)
        except Exception:
            pass

    if isinstance(class_conf, dict):
        for k, v in class_conf.items():
            _put(k, v)
    elif isinstance(class_conf, str) and class_conf.strip():
        s = class_conf.strip()
        if s.startswith("{"):
            try:
                obj = json.loads(s)
                if isinstance(obj, dict):
                    for k, v in obj.items():
                        _put(k, v)
            except Exception:
                pass
        else:
            for item in s.split(","):
                if ":" in item:
                    k, v = item.split(":", 1)
                    _put(k, v)
                elif "=" in item:
                    k, v = item.split("=", 1)
                    _put(k, v)

    return default_conf, per_cls


def class_threshold(cls_id, default_conf, per_cls):
    return per_cls.get(int(cls_id), default_conf)


def min_predict_conf(default_conf, per_cls, consensus_boost=False, consensus_ratio=0.75):
    """计算送给 YOLO predict() 的最低内部阈值；开启共识召回时免费下探候选地板。"""
    vals = [default_conf] + list(per_cls.values())
    floor = min(vals) if vals else 0.25
    if consensus_boost:
        floor = max(0.05, floor * float(consensus_ratio))
    return round(float(floor), 4)


def parse_tta_views(tta):
    """将 tta 参数解析为视角列表（恒以 'orig' 开头）。
    支持：False/None/'none'/'' -> ['orig']；True/'h'/'fliplr' -> ['orig','h']；
    'v'/'flipud' -> ['orig','v']；'hv'/'both' -> ['orig','h','v']。
    """
    if not tta:
        return ["orig"]
    if isinstance(tta, bool):
        return ["orig", "h"]
    s = str(tta).strip().lower()
    if s in ("", "0", "false", "none", "off"):
        return ["orig"]
    if s in ("1", "true", "on", "h", "fliplr", "horizontal"):
        return ["orig", "h"]
    if s in ("v", "flipud", "vertical"):
        return ["orig", "v"]
    if s in ("hv", "vh", "both", "all"):
        return ["orig", "h", "v"]
    return ["orig"]


def flip_tile(tile_arr, view):
    """按 TTA 视角翻转切片，返回连续内存 ndarray。"""
    if view == "h":
        return np.ascontiguousarray(tile_arr[:, ::-1])
    if view == "v":
        return np.ascontiguousarray(tile_arr[::-1, :])
    return tile_arr


def unflip_box_in_tile(x1, y1, x2, y2, tile_w, tile_h, view):
    """将翻转视角下的切片局部框映射回原切片局部坐标。"""
    if view == "h":
        return (float(tile_w) - float(x2), float(y1), float(tile_w) - float(x1), float(y2))
    if view == "v":
        return (float(x1), float(tile_h) - float(y2), float(x2), float(tile_h) - float(y1))
    return (float(x1), float(y1), float(x2), float(y2))


def touching_internal_edges(x1, y1, x2, y2, tx, ty, tile_w, tile_h, img_w, img_h,
                            tol=DEFAULT_EDGE_TOL):
    """判断框是否贴近切片的「内部裁切边」（贴整图最外边界不算截断）。"""
    mask = 0
    if tx > 0 and x1 <= tx + tol:
        mask |= EDGE_L
    if tx + tile_w < img_w and x2 >= tx + tile_w - tol:
        mask |= EDGE_R
    if ty > 0 and y1 <= ty + tol:
        mask |= EDGE_T
    if ty + tile_h < img_h and y2 >= ty + tile_h - tol:
        mask |= EDGE_B
    return mask


def _box_iou_ios(a, b):
    ix1 = max(a[0], b[0])
    iy1 = max(a[1], b[1])
    ix2 = min(a[2], b[2])
    iy2 = min(a[3], b[3])
    iw = max(0.0, ix2 - ix1)
    ih = max(0.0, iy2 - iy1)
    inter = iw * ih
    if inter <= 0.0:
        return 0.0, 0.0
    area_a = max(0.0, (a[2] - a[0]) * (a[3] - a[1]))
    area_b = max(0.0, (b[2] - b[0]) * (b[3] - b[1]))
    union = area_a + area_b - inter
    iou = inter / union if union > 0.0 else 0.0
    smaller = min(area_a, area_b)
    ios = inter / smaller if smaller > 0.0 else 0.0
    return iou, ios


def filter_boxes_by_roi(boxes, W, H, roi, mode="center"):
    """按归一化 ROI [rx1, ry1, rx2, ry2] 对检测框做框级过滤。

    mode:
      - 'center'（默认）：框中心落在 ROI 内即保留（最符合人眼判断，防止纤维端面/底座误报）
      - 'inside'：整框完全落在 ROI 内才保留
      - 'any'：与 ROI 有任意相交即保留
    """
    if not roi or len(roi) < 4:
        return boxes
    rx1 = max(0.0, min(1.0, float(roi[0]))) * float(W)
    ry1 = max(0.0, min(1.0, float(roi[1]))) * float(H)
    rx2 = max(0.0, min(1.0, float(roi[2]))) * float(W)
    ry2 = max(0.0, min(1.0, float(roi[3]))) * float(H)
    if rx2 <= rx1 or ry2 <= ry1:
        return boxes

    kept = []
    for b in boxes:
        x1, y1, x2, y2 = b[0], b[1], b[2], b[3]
        if mode == "inside":
            ok = (x1 >= rx1 and y1 >= ry1 and x2 <= rx2 and y2 <= ry2)
        elif mode == "any":
            ok = (x2 > rx1 and x1 < rx2 and y2 > ry1 and y1 < ry2)
        else:
            cx = 0.5 * (x1 + x2)
            cy = 0.5 * (y1 + y2)
            ok = (rx1 <= cx <= rx2 and ry1 <= cy <= ry2)
        if ok:
            kept.append(b)
    return kept


def _normalize_raw_pred(p, W, H, edge_tol=DEFAULT_EDGE_TOL):
    """将 6 元组或带切片元数据的字典/扩展元组统一转为内部记录 dict。"""
    if isinstance(p, dict):
        x1, y1, x2, y2 = float(p["x1"]), float(p["y1"]), float(p["x2"]), float(p["y2"])
        score = float(p["score"])
        cls_id = int(p["cls"])
        tx = p.get("tx")
        ty = p.get("ty")
        tw = p.get("tile_w")
        th = p.get("tile_h")
        view = p.get("view", "orig")
    else:
        x1, y1, x2, y2 = float(p[0]), float(p[1]), float(p[2]), float(p[3])
        score = float(p[4])
        cls_id = int(p[5])
        tx = p[6] if len(p) > 6 else None
        ty = p[7] if len(p) > 7 else None
        tw = p[8] if len(p) > 8 else None
        th = p[9] if len(p) > 9 else None
        view = p[10] if len(p) > 10 else "orig"

    x1 = min(max(x1, 0.0), float(W))
    y1 = min(max(y1, 0.0), float(H))
    x2 = min(max(x2, 0.0), float(W))
    y2 = min(max(y2, 0.0), float(H))
    if x2 - x1 < 1.0 or y2 - y1 < 1.0 or not math.isfinite(score):
        return None

    edge_mask = 0
    if tx is not None and ty is not None and tw is not None and th is not None:
        edge_mask = touching_internal_edges(
            x1, y1, x2, y2, float(tx), float(ty), float(tw), float(th),
            float(W), float(H), tol=edge_tol
        )
        source = (int(tx), int(ty), str(view))
    else:
        source = None

    return {
        "box": (x1, y1, x2, y2),
        "score": score,
        "cls": cls_id,
        "edge": edge_mask,
        "source": source,
        "tx": tx,
        "ty": ty,
        "tw": tw,
        "th": th,
    }


def _apply_consensus_boost(items, iou_thr=0.45, ios_thr=0.70):
    """跨切片/多视角共识提权：同一缺陷在 ≥2 个独立切片或 TTA 视角均被检出时，温和提升置信度。"""
    n = len(items)
    if n < 2:
        return
    boosted_scores = [it["score"] for it in items]
    for i in range(n):
        src_i = items[i]["source"]
        if src_i is None:
            continue
        sources = {src_i}
        max_s = items[i]["score"]
        for j in range(n):
            if i == j:
                continue
            src_j = items[j]["source"]
            if src_j is None or src_j == src_i:
                continue
            iou, ios = _box_iou_ios(items[i]["box"], items[j]["box"])
            if iou >= iou_thr or ios >= ios_thr:
                sources.add(src_j)
                if items[j]["score"] > max_s:
                    max_s = items[j]["score"]
        k = len(sources)
        if k >= 2:
            gain = 0.20 if k == 2 else 0.30
            boosted_scores[i] = min(0.99, max_s + gain * (1.0 - max_s))
    for i in range(n):
        items[i]["score"] = boosted_scores[i]


def _stitch_cross_edge_pairs(items, stitch_gap=DEFAULT_STITCH_GAP, align_thr=DEFAULT_STITCH_ALIGN):
    """拼接被相邻切片内部边截断的长缺陷（仅在没有完整内部框已覆盖两段时追加拼接候选）。"""
    stitched = []
    n = len(items)
    if n < 2:
        return stitched
    interior_boxes = [it["box"] for it in items if it["edge"] == 0]

    def _already_covered(u_box):
        for ib in interior_boxes:
            iou, ios = _box_iou_ios(u_box, ib)
            if iou >= 0.55 or (ios >= 0.85 and (ib[2] - ib[0]) * (ib[3] - ib[1]) >= 0.8 * (u_box[2] - u_box[0]) * (u_box[3] - u_box[1])):
                return True
        return False

    seen_pairs = set()
    for i in range(n):
        a = items[i]
        if a["edge"] == 0:
            continue
        ax1, ay1, ax2, ay2 = a["box"]
        for j in range(i + 1, n):
            b = items[j]
            if b["edge"] == 0:
                continue
            if a["source"] is not None and a["source"] == b["source"]:
                continue
            bx1, by1, bx2, by2 = b["box"]

            can_h = False
            if (a["edge"] & EDGE_R) and (b["edge"] & EDGE_L):
                # a 在左切片触右内边，b 在右切片触左内边，且来自相邻/重叠切片
                adj_x = (
                    a["tx"] is None or b["tx"] is None or a["tw"] is None
                    or (a["tx"] < b["tx"] <= a["tx"] + a["tw"] + stitch_gap)
                )
                gap_x = bx1 - ax2
                y_ov = max(0.0, min(ay2, by2) - max(ay1, by1))
                min_h = max(1.0, min(ay2 - ay1, by2 - by1))
                if adj_x and gap_x <= stitch_gap and ax1 < bx1 and bx2 > ax2 and (y_ov / min_h) >= align_thr:
                    can_h = True
            elif (b["edge"] & EDGE_R) and (a["edge"] & EDGE_L):
                adj_x = (
                    a["tx"] is None or b["tx"] is None or b["tw"] is None
                    or (b["tx"] < a["tx"] <= b["tx"] + b["tw"] + stitch_gap)
                )
                gap_x = ax1 - bx2
                y_ov = max(0.0, min(ay2, by2) - max(ay1, by1))
                min_h = max(1.0, min(ay2 - ay1, by2 - by1))
                if adj_x and gap_x <= stitch_gap and bx1 < ax1 and ax2 > bx2 and (y_ov / min_h) >= align_thr:
                    can_h = True

            can_v = False
            if (a["edge"] & EDGE_B) and (b["edge"] & EDGE_T):
                adj_y = (
                    a["ty"] is None or b["ty"] is None or a["th"] is None
                    or (a["ty"] < b["ty"] <= a["ty"] + a["th"] + stitch_gap)
                )
                gap_y = by1 - ay2
                x_ov = max(0.0, min(ax2, bx2) - max(ax1, bx1))
                min_w = max(1.0, min(ax2 - ax1, bx2 - bx1))
                if adj_y and gap_y <= stitch_gap and ay1 < by1 and by2 > ay2 and (x_ov / min_w) >= align_thr:
                    can_v = True
            elif (b["edge"] & EDGE_B) and (a["edge"] & EDGE_T):
                adj_y = (
                    a["ty"] is None or b["ty"] is None or b["th"] is None
                    or (b["ty"] < a["ty"] <= b["ty"] + b["th"] + stitch_gap)
                )
                gap_y = ay1 - by2
                x_ov = max(0.0, min(ax2, bx2) - max(ax1, bx1))
                min_w = max(1.0, min(ax2 - ax1, bx2 - bx1))
                if adj_y and gap_y <= stitch_gap and by1 < ay1 and ay2 > by2 and (x_ov / min_w) >= align_thr:
                    can_v = True

            if not (can_h or can_v):
                continue

            u_box = (min(ax1, bx1), min(ay1, by1), max(ax2, bx2), max(ay2, by2))
            if _already_covered(u_box):
                continue
            key = (round(u_box[0], 1), round(u_box[1], 1), round(u_box[2], 1), round(u_box[3], 1))
            if key in seen_pairs:
                continue
            seen_pairs.add(key)

            # 拼接后消除被拼合的那对共享内边标记
            new_edge = (a["edge"] | b["edge"])
            if can_h:
                new_edge &= ~(EDGE_L | EDGE_R)
            if can_v:
                new_edge &= ~(EDGE_T | EDGE_B)
            stitched.append({
                "box": u_box,
                "score": max(a["score"], b["score"]),
                "cls": a["cls"],
                "edge": new_edge,
                "source": ("stitched", i, j),
                "tx": None,
                "ty": None,
                "tw": None,
                "th": None,
            })
    return stitched


def _nms_class(items, iou_thr=0.5, ios_thr=DEFAULT_IOS_THR, edge_penalty=DEFAULT_EDGE_PENALTY):
    """单类别边界感知 NMS + IoS 包含去重。

    关键不变量：被内部切边截断的半框绝不会靠 IoS 反杀包含它的完整内部框；
    若半框因置信度更高先入选，随后遇到覆盖它的完整内部框时，原地升级为完整框几何并保留最高分。
    """
    def _rank_key(it):
        b = it["box"]
        area = (b[2] - b[0]) * (b[3] - b[1])
        rank = it["score"] * (edge_penalty if it["edge"] != 0 else 1.0)
        return (rank, it["edge"] == 0, area)

    ordered = sorted(items, key=_rank_key, reverse=True)
    kept = []
    for cand in ordered:
        cb = cand["box"]
        c_area = (cb[2] - cb[0]) * (cb[3] - cb[1])
        suppressed = False
        for idx, k in enumerate(kept):
            kb = k["box"]
            iou, ios = _box_iou_ios(kb, cb)
            k_area = (kb[2] - kb[0]) * (kb[3] - kb[1])
            # 截断半框先入选、后遇到覆盖它的完整内部框 → 原地升级为完整框，避免半框反杀
            if k["edge"] != 0 and cand["edge"] == 0 and c_area >= k_area:
                if iou >= iou_thr or (ios_thr is not None and ios >= ios_thr):
                    upgraded = dict(cand)
                    upgraded["score"] = max(k["score"], cand["score"])
                    kept[idx] = upgraded
                    suppressed = True
                    break
            if iou >= iou_thr:
                suppressed = True
                break
            if ios_thr is not None and ios >= ios_thr:
                # 1) 截断边缘碎片被完整框包含 → 必抑制
                # 2) 同类高度嵌套重复框（实测人工标注 0 对，伪标签存在 115 对）→ 抑制低优先级框
                if cand["edge"] != 0 or (k["edge"] == 0 and (c_area <= k_area * 1.15 or ios >= 0.85)):
                    suppressed = True
                    break
        if not suppressed:
            kept.append(cand)
    return kept


def _wbf_class(items, iou_thr=0.5, ios_thr=DEFAULT_IOS_THR, edge_penalty=DEFAULT_EDGE_PENALTY):
    """单类别边界感知加权框融合（WBF）：聚簇内优先用完整框坐标加权平均，保留最高置信度。"""
    def _rank_key(it):
        b = it["box"]
        area = (b[2] - b[0]) * (b[3] - b[1])
        rank = it["score"] * (edge_penalty if it["edge"] != 0 else 1.0)
        return (rank, it["edge"] == 0, area)

    ordered = sorted(items, key=_rank_key, reverse=True)
    clusters = []
    for cand in ordered:
        best_ci = -1
        best_metric = -1.0
        for ci, cl in enumerate(clusters):
            rep = cl["rep"]
            iou, ios = _box_iou_ios(rep, cand["box"])
            matched = (iou >= iou_thr) or (
                ios_thr is not None and ios >= ios_thr and (cand["edge"] != 0 or ios >= 0.85)
            )
            if matched and max(iou, ios * 0.9) > best_metric:
                best_metric = max(iou, ios * 0.9)
                best_ci = ci
        if best_ci < 0:
            clusters.append({"items": [cand], "rep": cand["box"]})
        else:
            cl = clusters[best_ci]
            cl["items"].append(cand)
            # 若簇内存在非切边完整框，仅用完整框加权坐标，避免被半框拉偏
            fulls = [x for x in cl["items"] if x["edge"] == 0]
            use = fulls if fulls else cl["items"]
            w_sum = sum(max(x["score"], 1e-4) for x in use)
            fx1 = sum(x["box"][0] * max(x["score"], 1e-4) for x in use) / w_sum
            fy1 = sum(x["box"][1] * max(x["score"], 1e-4) for x in use) / w_sum
            fx2 = sum(x["box"][2] * max(x["score"], 1e-4) for x in use) / w_sum
            fy2 = sum(x["box"][3] * max(x["score"], 1e-4) for x in use) / w_sum
            cl["rep"] = (fx1, fy1, fx2, fy2)

    out = []
    for cl in clusters:
        max_score = max(x["score"] for x in cl["items"])
        cls_id = cl["items"][0]["cls"]
        out.append({
            "box": cl["rep"],
            "score": max_score,
            "cls": cls_id,
            "edge": 0 if any(x["edge"] == 0 for x in cl["items"]) else cl["items"][0]["edge"],
        })
    return out


def merge_tile_detections(
    raw_preds,
    W,
    H,
    iou_thr=0.5,
    ios_thr=DEFAULT_IOS_THR,
    edge_penalty=DEFAULT_EDGE_PENALTY,
    edge_tol=DEFAULT_EDGE_TOL,
    stitch_edge=True,
    stitch_gap=DEFAULT_STITCH_GAP,
    merge_mode="nms",
    conf=None,
    class_conf=None,
    names=None,
    consensus_boost=False,
    roi=None,
    roi_strict=True,
    roi_mode="center",
):
    """统一跨切片检测后处理入口。

    返回排序后的标准列表 [[x1, y1, x2, y2, score, cls_id], ...]（按 score 降序）。
    """
    if not raw_preds:
        return []

    records = []
    for p in raw_preds:
        rec = _normalize_raw_pred(p, W, H, edge_tol=edge_tol)
        if rec is not None:
            records.append(rec)
    if not records:
        return []

    by_cls = {}
    for rec in records:
        by_cls.setdefault(rec["cls"], []).append(rec)

    has_conf_filter = (conf is not None) or (class_conf is not None)
    default_conf, per_cls = parse_conf_spec(conf, class_conf=class_conf, names=names) if has_conf_filter else (0.0, {})

    final = []
    mode = (merge_mode or "nms").strip().lower()
    for cls_id, cls_items in by_cls.items():
        if consensus_boost:
            _apply_consensus_boost(cls_items)

        if has_conf_filter:
            thr = class_threshold(cls_id, default_conf, per_cls)
            cls_items = [it for it in cls_items if it["score"] >= thr]
            if not cls_items:
                continue

        if stitch_edge:
            stitched = _stitch_cross_edge_pairs(cls_items, stitch_gap=stitch_gap)
            if stitched:
                cls_items = cls_items + stitched

        if mode == "wbf":
            kept = _wbf_class(cls_items, iou_thr=iou_thr, ios_thr=ios_thr, edge_penalty=edge_penalty)
        else:
            kept = _nms_class(cls_items, iou_thr=iou_thr, ios_thr=ios_thr, edge_penalty=edge_penalty)

        for it in kept:
            x1, y1, x2, y2 = it["box"]
            final.append([float(x1), float(y1), float(x2), float(y2), float(it["score"]), int(cls_id)])

    if roi and roi_strict:
        final = filter_boxes_by_roi(final, W, H, roi, mode=roi_mode)

    final.sort(key=lambda b: b[4], reverse=True)
    return final


# ======================================================================
# 速度/召回模式预设、零拷贝 BMP 读取、极速空白块预筛与多线程预读缓存
# ======================================================================

SPEED_PRESETS = {
    "balanced": {
        "label": "均衡（默认）",
        "batch_size": 16,
        "blank_filter": False,
        "merge_mode": "nms",
        "ios_thr": DEFAULT_IOS_THR,
        "tta": None,
        "consensus_boost": False,
        "fp16": True,
    },
    "fast": {
        "label": "极速（跳过纯黑背景块 + 定形 batch=16）",
        # 4070S 上 batch=16 已打满 yolo11n 算力且与启动预热桶 {4,8,16} 对齐；
        # 避免 batch=32 触发未预热 cuDNN 9 计划构建与双倍显存 WDDM 换页卡顿
        "batch_size": 16,
        "blank_filter": True,
        "merge_mode": "nms",
        "ios_thr": DEFAULT_IOS_THR,
        "tta": None,
        "consensus_boost": False,
        "fp16": True,
    },
    "recall": {
        "label": "高召回（WBF + 水平翻转 TTA + 跨块共识）",
        "batch_size": 16,
        "blank_filter": False,
        "merge_mode": "wbf",
        "ios_thr": DEFAULT_IOS_THR,
        "tta": "h",
        "consensus_boost": True,
        "fp16": True,
    },
}

DEFAULT_WARM_BUCKETS = (4, 8, 16)


def plan_fixed_batches(n_tiles, max_batch=16, buckets=DEFAULT_WARM_BUCKETS):
    """将任意数量切片拆分为严格落入预热桶的固定批计划，避免随机尾批触发 cuDNN 9 重编译。

    返回 [(start, valid_len, padded_batch), ...]：
    - 满批直接按 max_batch 执行；
    - 末批若小于 max_batch，向上对齐到最小的 >= valid_len 的预热桶（末批用黑块填充，
      eval 模式下批内样本完全独立，丢弃填充槽输出，精度 100% 逐位无损）。
    例：56 块 -> [(0,16,16), (16,16,16), (32,16,16), (48,8,8)]（零填充）；
        100 块 -> 6×16 + 1×4（零填充）；
        53 块 -> 3×16 + (valid=5, pad_to=8)（仅填 3 块，永不撞新形状）。
    """
    n_tiles = int(n_tiles)
    if n_tiles <= 0:
        return []
    max_b = max(1, int(max_batch))
    sorted_buckets = sorted({b for b in buckets if 1 <= int(b) <= max_b} | {max_b})

    plan = []
    start = 0
    while start < n_tiles:
        rem = n_tiles - start
        if rem >= max_b:
            plan.append((start, max_b, max_b))
            start += max_b
        else:
            pad_b = max_b
            for b in sorted_buckets:
                if b >= rem:
                    pad_b = b
                    break
            plan.append((start, rem, pad_b))
            start += rem
    return plan


def format_batch_plan(plan):
    """将批计划压缩为可读摘要，如 '16×3+8' 或 '16×3+5(→8)'。"""
    if not plan:
        return "0"
    parts = []
    idx = 0
    while idx < len(plan):
        _, valid, pad_b = plan[idx]
        if valid == pad_b:
            run = 1
            while idx + run < len(plan) and plan[idx + run][1] == valid and plan[idx + run][2] == pad_b:
                run += 1
            parts.append(f"{pad_b}×{run}" if run > 1 else str(pad_b))
            idx += run
        else:
            parts.append(f"{valid}(→{pad_b})")
            idx += 1
    return "+".join(parts)


def resolve_speed_preset(preset_name=None):
    """返回标准化的推理预设字典；未知或空值一律回退 balanced（零精度退化）。"""
    key = str(preset_name or "balanced").strip().lower()
    alias = {
        "default": "balanced",
        "normal": "balanced",
        "均衡": "balanced",
        "speed": "fast",
        "rapid": "fast",
        "极速": "fast",
        "快速": "fast",
        "high_recall": "recall",
        "high-recall": "recall",
        "高召回": "recall",
    }
    key = alias.get(key, key)
    if key not in SPEED_PRESETS:
        key = "balanced"
    out = dict(SPEED_PRESETS[key])
    out["name"] = key
    return out


def fast_read_bmp_bgr(path):
    """零拷贝直读无压缩 8-bit 灰度或 24-bit BGR BMP（兼容 Windows 中文路径）。

    实测 5120×5120 8-bit 灰度 BMP 读取约 6ms（比 PNG 解码快近百倍，且 100% 无损）；
    若是压缩 BMP、非标准位深或彩色调色板 BMP，返回 None 由调用方平滑回退 OpenCV/PIL。
    """
    try:
        with open(path, "rb") as fp:
            hdr = fp.read(54)
            if len(hdr) < 54 or hdr[:2] != b"BM":
                return None
            offset, dib_sz, w, h, planes, bpp, comp = struct.unpack_from("<IIiiHHI", hdr, 10)
            if dib_sz < 40 or planes != 1 or comp != 0 or bpp not in (8, 24) or w <= 0 or h == 0:
                return None
            ah = abs(h)
            top_down = (h < 0)
            if bpp == 8:
                # 仅在确认为标准灰度调色板（索引 i -> (i, i, i)）时走零拷贝广播，避免伪彩色 BMP 错色
                clr_used = struct.unpack_from("<I", hdr, 46)[0]
                n_colors = clr_used if 0 < clr_used <= 256 else 256
                pal_offset = 14 + dib_sz
                if pal_offset + n_colors * 4 > offset:
                    return None
                fp.seek(pal_offset)
                pal_bytes = fp.read(n_colors * 4)
                if len(pal_bytes) != n_colors * 4:
                    return None
                pal = np.frombuffer(pal_bytes, dtype=np.uint8).reshape(n_colors, 4)
                idx_ref = np.arange(n_colors, dtype=np.uint8)
                if not (np.array_equal(pal[:, 0], idx_ref)
                        and np.array_equal(pal[:, 1], idx_ref)
                        and np.array_equal(pal[:, 2], idx_ref)):
                    return None
                stride = ((w + 3) // 4) * 4
                fp.seek(offset)
                raw = np.fromfile(fp, dtype=np.uint8, count=stride * ah)
                if raw.size != stride * ah:
                    return None
                gray = raw.reshape(ah, stride)[:, :w]
                img = np.broadcast_to(gray[:, :, None], (ah, w, 3))
            else:
                stride = ((w * 3 + 3) // 4) * 4
                fp.seek(offset)
                raw = np.fromfile(fp, dtype=np.uint8, count=stride * ah)
                if raw.size != stride * ah:
                    return None
                img = raw.reshape(ah, stride)[:, :w * 3].reshape(ah, w, 3)
            if not top_down:
                img = img[::-1]
            return img
    except Exception:
        return None


def _copy_tile_bgr(arr_bgr, tx, ty, tile_sz):
    """提取单个连续内存 BGR 切片；对 8-bit 灰度零拷贝广播视图走专用三通道填充（快 3.3×）。"""
    sl = arr_bgr[ty:ty + tile_sz, tx:tx + tile_sz]
    if arr_bgr.ndim == 3 and arr_bgr.strides[2] == 0:
        g = sl[:, :, 0]
        h, w = g.shape
        out = np.empty((h, w, 3), dtype=arr_bgr.dtype)
        out[:, :, 0] = g
        out[:, :, 1] = g
        out[:, :, 2] = g
        return out
    return np.ascontiguousarray(sl)


def slice_tiles_fast(arr_bgr, xs, ys, tile_sz, blank_filter=False, blank_std=3.0, blank_edge=12.0):
    """高速切块与极速 strided 空白块预筛。

    相比旧版逐块调用 100 次 cv2.resize：
    - 开启 blank_filter 时仅取一次 1/4 步长灰度视图 + min/max 极速短路；
    - 跳过空白块的内存拷贝，使「预筛 + 切块」总 CPU 耗时低于全量拷贝 100 块！
    返回 (active_tiles, active_coords, tile_ms, filter_ms)。
    """
    t0 = time.perf_counter()
    if not blank_filter:
        active_tiles = []
        active_coords = []
        for ty in ys:
            for tx in xs:
                active_tiles.append(_copy_tile_bgr(arr_bgr, tx, ty, tile_sz))
                active_coords.append((tx, ty))
        return active_tiles, active_coords, (time.perf_counter() - t0) * 1000.0, 0.0

    # 仅建一次 1/4 步长视图（5120 -> 1280），零 cv2.resize 调用
    if arr_bgr.ndim == 3:
        if arr_bgr.strides[2] == 0:
            gray4 = arr_bgr[::4, ::4, 0]
        else:
            # 取三通道最大值，避免单通道微弱缺陷被漏掉
            gray4 = arr_bgr[::4, ::4].max(axis=2)
    else:
        gray4 = arr_bgr[::4, ::4]

    gh, gw = gray4.shape[:2]
    t_f0 = time.perf_counter()
    keep_coords = []
    for ty in ys:
        sy1 = max(0, min(gh - 1, ty // 4))
        sy2 = max(sy1 + 1, min(gh, (ty + tile_sz) // 4))
        for tx in xs:
            sx1 = max(0, min(gw - 1, tx // 4))
            sx2 = max(sx1 + 1, min(gw, (tx + tile_sz) // 4))
            sub = gray4[sy1:sy2, sx1:sx2]
            if sub.size == 0:
                continue
            lo = int(sub.min())
            hi = int(sub.max())
            # 数学恒等式：若 max - min < blank_edge，则任意邻域梯度必然 < blank_edge
            if (hi - lo) < blank_edge:
                if float(sub.std()) < blank_std:
                    continue
            else:
                if float(sub.std()) < blank_std:
                    g16 = sub.astype(np.int16)
                    dx = int(np.abs(g16[:, 1:] - g16[:, :-1]).max()) if g16.shape[1] > 1 else 0
                    dy = int(np.abs(g16[1:, :] - g16[:-1, :]).max()) if g16.shape[0] > 1 else 0
                    if max(dx, dy) < blank_edge:
                        continue
            keep_coords.append((tx, ty))
    filter_ms = (time.perf_counter() - t_f0) * 1000.0

    t_c0 = time.perf_counter()
    active_tiles = [
        _copy_tile_bgr(arr_bgr, tx, ty, tile_sz)
        for tx, ty in keep_coords
    ]
    tile_ms = (time.perf_counter() - t_c0) * 1000.0
    return active_tiles, keep_coords, tile_ms, filter_ms


class DecodePrefetcher:
    """后台异步图像解码预读 + 有界 LRU 缓存（按路径+修改时间+大小校验防脏读）。

    用于常驻检测服务 detect_server.py 与批量推理 detect_files()：
    - 批量检测时把下一张图的 CPU PNG 解码与当前图的 GPU 推理重叠执行；
    - 工作台「重检当前图」（调置信度/ROI/换模型）直接命中缓存，跳过整张 5120×5120 解码。
    """

    def __init__(self, reader, max_workers=2, cache_size=4):
        self._reader = reader
        self._max_workers = max(1, int(max_workers))
        self._cache_size = max(1, int(cache_size))
        self._lock = threading.Lock()
        self._cache = OrderedDict()
        self._inflight = {}
        self._executor = ThreadPoolExecutor(
            max_workers=self._max_workers,
            thread_name_prefix="yolo_prefetch",
        )
        self._closed = False

    @staticmethod
    def _file_key(path):
        ap = os.path.normcase(os.path.abspath(path))
        st = os.stat(path)
        return (ap, st.st_mtime_ns, st.st_size)

    def _put_locked(self, key, arr):
        self._cache[key] = arr
        self._cache.move_to_end(key)
        while len(self._cache) > self._cache_size:
            self._cache.popitem(last=False)

    def _decode_job(self, path, key):
        arr = self._reader(path)
        with self._lock:
            self._inflight.pop(key, None)
            if not self._closed:
                self._put_locked(key, arr)
        return arr

    def prefetch(self, paths):
        """非阻塞提交后续待检路径到后台预读队列，返回实际入队数量。"""
        if not paths:
            return 0
        queued = 0
        for path in paths:
            if not path or not os.path.isfile(path):
                continue
            try:
                key = self._file_key(path)
            except OSError:
                continue
            with self._lock:
                if self._closed:
                    break
                if key in self._cache:
                    self._cache.move_to_end(key)
                    continue
                if key in self._inflight:
                    continue
                # 限制同时在途任务数，避免一次性排队几十张 5120×5120 撑爆内存
                if len(self._inflight) >= self._cache_size:
                    break
                self._inflight[key] = self._executor.submit(self._decode_job, path, key)
                queued += 1
        return queued

    def get_with_source(self, path):
        """获取解码后的 BGR 图像及来源标记；返回 (arr_bgr, source, wait_ms)。

        source 取值：
        - 'cache'    : 命中 LRU 缓存（如重检当前图，零等待）
        - 'prefetch' : 命中后台预读在途任务（只需等待剩余尾段）
        - 'cold'     : 未预读，本次同步冷解码
        """
        t0 = time.perf_counter()
        key = self._file_key(path)
        fut = None
        with self._lock:
            if key in self._cache:
                arr = self._cache[key]
                self._cache.move_to_end(key)
                return arr, "cache", (time.perf_counter() - t0) * 1000.0
            fut = self._inflight.get(key)

        if fut is not None:
            try:
                arr = fut.result()
                return arr, "prefetch", (time.perf_counter() - t0) * 1000.0
            except Exception:
                with self._lock:
                    self._inflight.pop(key, None)

        arr = self._reader(path)
        with self._lock:
            if not self._closed:
                self._put_locked(key, arr)
        return arr, "cold", (time.perf_counter() - t0) * 1000.0

    def get(self, path):
        """获取解码后的 BGR 图像；返回 (arr_bgr, cache_hit, wait_ms)。"""
        arr, src, wait_ms = self.get_with_source(path)
        return arr, (src != "cold"), wait_ms

    def clear(self):
        with self._lock:
            self._cache.clear()

    def close(self):
        with self._lock:
            self._closed = True
            self._cache.clear()
            self._inflight.clear()
        try:
            self._executor.shutdown(wait=False)
        except Exception:
            pass

