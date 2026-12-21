# -*- coding: utf-8 -*-
"""常驻检测进程：模型只加载一次，之后逐行接收 JSON 请求、逐行回 JSON 结果。
上位机每次点识别不再付冷启动代价。

协议（stdin 每行一个请求，stdout 每行一个响应）：
请求: {
    "images": ["路径", ...],
    "conf": 0.25,
    "out": "结果目录",
    "model": "可选：自定义模型路径（.engine/.pt/.onnx），null 表示自动选择",
    "roi": [x1, y1, x2, y2],         // 可选：归一化检测区域
    "batch": 16,                     // 可选：分批大小，默认 16
    "fp16": true,                    // 可选：GPU 半精度，默认 true
    "blank_filter": false,           // 可选：暗场空白 tile 预筛，默认 false
    "blank_std": 3.0,                // 可选：空白预筛标准差阈值
    "blank_edge": 12.0,              // 可选：空白预筛最大梯度阈值
    "vis": false,                    // 可选：是否落盘总览/裁块，默认 false（上位机直接矢量叠框）
    "vis_async": true,               // 可选：开启 vis 时默认后台异步，不阻塞响应
    "device": null                   // 可选：强制指定设备，默认自动（.engine/.pt 走 GPU）
}
响应: {"ok": true, "seconds": 0.42, "results": [ ...同 detect.py --json 结构... ], "timings": {...}}
      {"ok": false, "error": "原因"}
启动后先输出一行 {"ready": true, "weights": "...", "device": "GPU", ...} 表示模型已就绪。
"""
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import detect as D


def _as_bool(val, default=False):
    if val is None:
        return default
    if isinstance(val, bool):
        return val
    return str(val).strip().lower() in ("1", "true", "yes", "y", "on")


def _as_int(val, default):
    if val is None or val == "":
        return default
    try:
        return int(val)
    except Exception:
        return default


def _as_float(val, default):
    if val is None or val == "":
        return default
    try:
        return float(val)
    except Exception:
        return default


def _same_weights_path(a, b):
    """跨斜杠/盘符大小写安全比对权重路径，避免 Windows 下同一 best.pt 被误判切换模型触发重载。"""
    if not a or not b:
        return a == b
    try:
        return os.path.normcase(os.path.abspath(str(a))) == os.path.normcase(os.path.abspath(str(b)))
    except Exception:
        return str(a) == str(b)


def _weights_stamp(path):
    """权重指纹：单文件取 (mtime_ns, size)；OpenVINO 等目录汇总内部主要权重文件，
    避免目录重写后 inode 不变导致未触发热重载。"""
    if not path:
        return None
    try:
        if os.path.isdir(path):
            items = []
            for fn in sorted(os.listdir(path)):
                fp = os.path.join(path, fn)
                if os.path.isfile(fp):
                    st = os.stat(fp)
                    items.append((fn, st.st_mtime_ns, st.st_size))
            return tuple(items) if items else None
        st = os.stat(path)
        if st.st_size <= 0:
            return None
        return (st.st_mtime_ns, st.st_size)
    except OSError:
        return None


def _load_and_warmup_stable(weights, req_device, batch_size, fp16, retries=3):
    """带竞态防抖的模型加载与预热：若训练端正在替换权重文件，等待短退避后重试，
    且校验加载前后文件指纹一致，避免读到半截权重。"""
    last_err = None
    for attempt in range(max(1, int(retries))):
        st_before = _weights_stamp(weights)
        if st_before is None:
            last_err = FileNotFoundError(f"权重文件暂不可用或为空: {weights}")
            if attempt + 1 < retries:
                time.sleep(0.2)
                continue
            raise last_err
        try:
            new_model = D.load_model(weights)
            new_device = D.pick_device(new_model, req_device, weights=weights)
            D.warmup_model(new_model, new_device, batch_size=batch_size, fp16=fp16,
                           rounds=1, weights=weights)
            st_after = _weights_stamp(weights)
            if st_after is not None and st_after == st_before:
                return new_model, new_device, st_after
            # 加载过程中文件刚好被再次替换，重试一次读最新稳定版本
            last_err = RuntimeError("模型权重在加载过程中发生变更")
        except Exception as ex:
            last_err = ex
        if attempt + 1 < retries:
            time.sleep(0.25)
    raise last_err


def main():
    default_batch = max(1, _as_int(os.environ.get("YOLO_BATCH"), D.DEFAULT_BATCH))
    default_blank_filter = _as_bool(os.environ.get("YOLO_BLANK_FILTER"), False)
    default_vis = _as_bool(os.environ.get("YOLO_SERVER_VIS"), False)
    prefetch_workers = max(1, _as_int(os.environ.get("YOLO_PREFETCH_WORKERS"), 2))
    prefetch_cache = max(2, _as_int(os.environ.get("YOLO_PREFETCH_CACHE"), 4))
    prefetcher = D.TP.DecodePrefetcher(
        D.read_image_bgr, max_workers=prefetch_workers, cache_size=prefetch_cache
    )

    using_default_model = True
    cur_weights = D.pick_weights()
    t_boot0 = time.perf_counter()
    model, cur_device, cur_stamp = _load_and_warmup_stable(
        cur_weights, None, batch_size=default_batch, fp16=True, retries=2
    )
    boot_ms = round((time.perf_counter() - t_boot0) * 1000.0, 1)
    boot_rt = D._inspect_runtime(model, cur_device, weights=cur_weights)

    sys.stdout.write(json.dumps({
        "ready": True,
        "weights": cur_weights,
        "device": "CPU" if D.is_cpu_device(cur_device) else "GPU",
        "actual_device": boot_rt["actual_device"],
        "fp16": not D.is_cpu_device(cur_device),
        "actual_fp16": boot_rt["actual_fp16"],
        "fast_gpu": bool(getattr(model, "_yolo_poc_fast_pt", False)),
        "vram_free_mb": boot_rt["vram_free_mb"],
        "vram_total_mb": boot_rt["vram_total_mb"],
        "batch": default_batch,
        "prefetch": True,
        "warmup_ms": boot_ms,
    }, ensure_ascii=False) + "\n")
    sys.stdout.flush()

    try:
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            try:
                req = json.loads(line)
                cmd = (req.get("cmd") or "").strip().lower()
                if cmd == "prefetch":
                    queued = prefetcher.prefetch(req.get("images") or req.get("prefetch") or [])
                    sys.stdout.write(json.dumps({"ok": True, "cmd": "prefetch", "queued": queued}, ensure_ascii=False) + "\n")
                    sys.stdout.flush()
                    continue

                # 随路预读：在当前图进入 GPU 推理之前，先把接下来 1~2 张待检图扔给后台线程解码
                pf_list = req.get("prefetch")
                if pf_list:
                    prefetcher.prefetch(pf_list)

                images = req.get("images") or []
                preset = D.TP.resolve_speed_preset(req.get("preset"))
                has_preset = bool(req.get("preset"))
                conf = _as_float(req.get("conf"), 0.25)
                batch_size = max(1, _as_int(req.get("batch"), preset["batch_size"] if has_preset else default_batch))
                fp16 = _as_bool(req.get("fp16"), True)
                blank_filter = _as_bool(req.get("blank_filter"), preset["blank_filter"] if has_preset else default_blank_filter)
                blank_std = _as_float(req.get("blank_std"), D.DEFAULT_BLANK_STD)
                blank_edge = _as_float(req.get("blank_edge"), D.DEFAULT_BLANK_EDGE)
                vis = _as_bool(req.get("vis"), default_vis)
                vis_async = _as_bool(req.get("vis_async"), True)
                req_device = req.get("device")

                out_dir = req.get("out") or os.path.join(
                    D.HERE, "检测结果", "app_" + time.strftime("%Y%m%d_%H%M%S"))
                if vis:
                    os.makedirs(out_dir, exist_ok=True)

                # 请求里带了 model 字段时按它切换模型：非空 = 指定路径，空/null = 回默认模型；
                # 没带该字段且当前使用默认模型时，重新解析 pick_weights()，保证新部署 best.pt 立即接管。
                if "model" in req:
                    req_model = req.get("model")
                    if req_model:
                        using_default_model = False
                        weights = req_model
                    else:
                        using_default_model = True
                        weights = D.pick_weights()
                else:
                    weights = D.pick_weights() if using_default_model else cur_weights

                new_stamp = _weights_stamp(weights)
                # 路径规范化比对：同文件不同大小写/斜杠不重载；仅真正换权重或 best.pt 更新时才热重载
                reloaded = False
                reload_ms = 0.0
                if (not _same_weights_path(weights, cur_weights)) or (new_stamp is not None and new_stamp != cur_stamp):
                    t_rl0 = time.perf_counter()
                    new_model, new_device, stable_stamp = _load_and_warmup_stable(
                        weights, req_device, batch_size=batch_size, fp16=fp16, retries=3
                    )
                    reload_ms = round((time.perf_counter() - t_rl0) * 1000.0, 2)
                    reloaded = True
                    model, cur_weights, cur_device, cur_stamp = new_model, weights, new_device, stable_stamp

                run_device = D.pick_device(model, req_device, weights=cur_weights) if req_device is not None else cur_device

                iou_thr = _as_float(req.get("iou"), D.NMS_IOU)
                raw_ios = req.get("ios")
                ios_thr = None if (raw_ios is not None and _as_float(raw_ios, -1.0) <= 0) else _as_float(raw_ios, D.TP.DEFAULT_IOS_THR)
                merge_mode = (req.get("merge_mode") or preset["merge_mode"]).strip().lower()
                tta = req.get("tta") if "tta" in req else preset["tta"]
                consensus_boost = _as_bool(req.get("consensus_boost"), preset["consensus_boost"])
                roi_strict = _as_bool(req.get("roi_strict"), True)
                class_conf = req.get("class_conf")
                tile_sz = _as_int(req.get("tile"), D.TILE)
                stride_sz = _as_int(req.get("stride"), None) if req.get("stride") is not None else None

                t0 = time.perf_counter()
                results = D.detect_files(
                    images, conf, out_dir if vis else None,
                    model=model, roi=req.get("roi"),
                    weights=cur_weights, device=run_device,
                    batch_size=batch_size, fp16=fp16,
                    blank_filter=blank_filter, blank_std=blank_std, blank_edge=blank_edge,
                    vis=vis, vis_async=vis_async,
                    tile=tile_sz, stride=stride_sz, iou_thr=iou_thr, ios_thr=ios_thr,
                    merge_mode=merge_mode, class_conf=class_conf,
                    tta=tta, consensus_boost=consensus_boost, roi_strict=roi_strict,
                    prefetcher=prefetcher,
                )
                elapsed = time.perf_counter() - t0

                for idx_r, r in enumerate(results):
                    if "timings" in r:
                        r["timings"]["reloaded"] = bool(reloaded and idx_r == 0)
                        r["timings"]["reload_ms"] = reload_ms if idx_r == 0 else 0.0
                        sys.stderr.write(
                            f"{os.path.basename(r['file'])} {D.format_timing_line(r['timings'])}\n"
                        )
                sys.stderr.flush()

                timings_out = (results[0].get("timings") if len(results) == 1
                               else [r.get("timings") for r in results])
                resp = {
                    "ok": True,
                    "seconds": round(elapsed, 3),
                    "out": out_dir,
                    "weights": cur_weights,
                    "preset": preset["name"],
                    "reloaded": reloaded,
                    "reload_ms": reload_ms,
                    "device": "CPU" if D.is_cpu_device(run_device) else "GPU",
                    "fp16": bool(fp16 and not D.is_cpu_device(run_device)),
                    "batch": batch_size,
                    "vis": vis,
                    "timings": timings_out,
                    "results": results,
                }
            except Exception as ex:  # 单次请求失败不杀进程，回错误让调用方兜底
                resp = {"ok": False, "error": f"{type(ex).__name__}: {ex}"}

            sys.stdout.write(json.dumps(resp, ensure_ascii=False) + "\n")
            sys.stdout.flush()
    finally:
        prefetcher.close()
        D.flush_vis_tasks()


if __name__ == "__main__":
    main()
