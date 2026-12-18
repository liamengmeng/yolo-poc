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


def _weights_stamp(path):
    """权重文件指纹 (修改时间, 大小)：同路径 best.pt 被重新部署后，常驻进程据此自动重载新模型。"""
    try:
        st = os.stat(path)
        return (st.st_mtime_ns, st.st_size)
    except OSError:
        return None


def main():
    default_batch = max(1, _as_int(os.environ.get("YOLO_BATCH"), D.DEFAULT_BATCH))
    default_blank_filter = _as_bool(os.environ.get("YOLO_BLANK_FILTER"), False)
    default_vis = _as_bool(os.environ.get("YOLO_SERVER_VIS"), False)

    cur_weights = D.pick_weights()
    cur_stamp = _weights_stamp(cur_weights)
    model = D.load_model(cur_weights)
    cur_device = D.pick_device(model, weights=cur_weights)
    # 按实际推理 batch 预热：消掉首次加载/cuDNN workspace/TensorRT 分配与 stdout 杂散日志
    D.warmup_model(model, cur_device, batch_size=default_batch, fp16=True,
                   rounds=1, weights=cur_weights)

    sys.stdout.write(json.dumps({
        "ready": True,
        "weights": cur_weights,
        "device": "CPU" if D.is_cpu_device(cur_device) else "GPU",
        "fp16": not D.is_cpu_device(cur_device),
        "batch": default_batch,
    }, ensure_ascii=False) + "\n")
    sys.stdout.flush()

    try:
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            try:
                req = json.loads(line)
                images = req.get("images") or []
                conf = _as_float(req.get("conf"), 0.25)
                batch_size = max(1, _as_int(req.get("batch"), default_batch))
                fp16 = _as_bool(req.get("fp16"), True)
                blank_filter = _as_bool(req.get("blank_filter"), default_blank_filter)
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
                # 没带该字段则沿用当前模型。先加载并同 batch 预热成功再替换，失败不影响旧模型。
                weights = (req.get("model") or D.pick_weights()) if "model" in req else cur_weights
                new_stamp = _weights_stamp(weights)
                # 路径变了，或同一路径的 best.pt 被重新部署（修改时间/大小变了）→ 重载模型，
                # 这样在训练页点「部署」后，检测页下一次识别直接生效，无需重启工作台
                if weights != cur_weights or new_stamp != cur_stamp:
                    new_model = D.load_model(weights)
                    new_device = D.pick_device(new_model, req_device, weights=weights)
                    D.warmup_model(new_model, new_device, batch_size=batch_size, fp16=fp16,
                                   rounds=1, weights=weights)
                    model, cur_weights, cur_device, cur_stamp = new_model, weights, new_device, new_stamp

                run_device = D.pick_device(model, req_device, weights=cur_weights) if req_device is not None else cur_device

                t0 = time.perf_counter()
                results = D.detect_files(
                    images, conf, out_dir if vis else None,
                    model=model, roi=req.get("roi"),
                    weights=cur_weights, device=run_device,
                    batch_size=batch_size, fp16=fp16,
                    blank_filter=blank_filter, blank_std=blank_std, blank_edge=blank_edge,
                    vis=vis, vis_async=vis_async,
                )
                elapsed = time.perf_counter() - t0

                for r in results:
                    if "timings" in r:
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
        D.flush_vis_tasks()


if __name__ == "__main__":
    main()
