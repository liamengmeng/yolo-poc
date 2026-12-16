# -*- coding: utf-8 -*-
"""常驻检测进程：模型只加载一次，之后逐行接收 JSON 请求、逐行回 JSON 结果。
上位机每次点识别不再付 6~7 秒的 Python/torch 冷启动代价。

协议（stdin 每行一个请求，stdout 每行一个响应）：
请求: {"images": ["路径", ...], "conf": 0.25, "out": "结果目录", "model": "可选：自定义模型路径"}
响应: {"ok": true, "seconds": 3.2, "results": [ ...同 detect.py --json 结构... ]}
      {"ok": false, "error": "原因"}
启动后先输出一行 {"ready": true, "weights": "..."} 表示模型已就绪。
"""
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import detect as D


def main():
    import numpy as np
    cur_weights = D.pick_weights()
    model = D.YOLO(cur_weights)
    cur_device = D.pick_device(model)
    cur_seconds = None
    # 预热：ultralytics 首次推理会往 stdout 打 "Loading ..." 日志并创建 ORT/CUDA 会话，
    # 提前跑一次空块把它消耗掉，保证之后 stdout 只有 JSON 行，协议不被污染
    model.predict(np.zeros((D.TILE, D.TILE, 3), dtype=np.uint8),
                  device=cur_device, verbose=False, **D.fast_predict_kwargs(cur_device))
    sys.stdout.write(json.dumps({"ready": True, "weights": cur_weights,
                                 "device": "CPU" if str(cur_device) == "cpu" else "GPU"},
                                ensure_ascii=False) + "\n")
    sys.stdout.flush()

    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            images = req.get("images") or []
            conf = float(req.get("conf", 0.25))
            out_dir = req.get("out") or os.path.join(
                D.HERE, "检测结果", "app_" + time.strftime("%Y%m%d_%H%M%S"))
            os.makedirs(out_dir, exist_ok=True)

            # 请求里带了 model 字段时按它切换模型：非空 = 指定路径，空/null = 回默认模型；
            # 没带该字段则沿用当前模型。
            # 先加载并预热成功再替换，失败则保留旧模型不影响下一次请求
            weights = (req.get("model") or D.pick_weights()) if "model" in req else cur_weights
            if weights != cur_weights:
                new_model = D.YOLO(weights)
                new_device = D.pick_device(new_model)
                new_model.predict(np.zeros((D.TILE, D.TILE, 3), dtype=np.uint8),
                                  device=new_device, verbose=False,
                                  **D.fast_predict_kwargs(new_device))
                model, cur_weights, cur_device = new_model, weights, new_device

            t0 = time.time()
            results = D.detect_files(images, conf, out_dir, model=model, roi=req.get("roi"),
                                     device=cur_device)
            resp = {"ok": True, "seconds": round(time.time() - t0, 2),
                    "out": out_dir, "weights": cur_weights,
                    "device": "CPU" if str(cur_device) == "cpu" else "GPU",
                    "results": results}
        except Exception as ex:  # 单次请求失败不杀进程，回错误让调用方兜底
            resp = {"ok": False, "error": f"{type(ex).__name__}: {ex}"}

        sys.stdout.write(json.dumps(resp, ensure_ascii=False) + "\n")
        sys.stdout.flush()


if __name__ == "__main__":
    main()
