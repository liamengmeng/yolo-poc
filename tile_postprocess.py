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
import json
import math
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
