# -*- coding: utf-8 -*-
"""训练服务：供 YoloTrainer 界面调用。stdin 收一行 JSON 请求，stdout 回多行 JSON 进度。

协议（stdout 每行一个 JSON，其余日志全部吞掉，保证协议干净）：
  <- {"cmd":"scan",  "images":..., "labels":...}
  <- {"cmd":"preset","model":"yolov8n"}        # 可选：让 Python 根据硬件推荐
  <- {"cmd":"train", "images":..., "labels":..., "work":..., "epochs":60,
      "model":"yolov8n", "batch":8, "patience":20,
      "device":"auto"|"cpu"|"0"|"1"|...,
      "imgsz":640, "workers":4, "amp":"auto"|"on"|"off",
      "optimizer":"auto"|"SGD"|"AdamW"|"Adam"|"RMSProp",
      "lr0":0.01, "lrf":0.01, "weight_decay":0.0005,
      "warmup_epochs":3, "close_mosaic":10,
      "cos_lr":false, "rect":false,
      "names":[...] 或 null}
  <- {"cmd":"export","weights":..., "imgsz":640}
  -> {"stage":"ready","hw":{torch,cuda_available,cuda_version,gpus:[{idx,name,mem_gb}],...}}
  -> {"stage":"preset","model":..., "device":..., "batch":..., "imgsz":...,
        "workers":..., "amp":..., "optimizer":..., "reason":"..."}
  -> {"stage":"device","device":..., "amp":..., "imgsz":..., "workers":...,
        "optimizer":..., "lr0":..., "close_mosaic":..., "cos_lr":...}
  -> {"stage":"scan","report":{...}}
  -> {"stage":"split","train":n,"val":m}
  -> {"stage":"tile","tiles":..,"pos":..,"neg":..,"boxes":..}
  -> {"stage":"train_start","epochs":N}
  -> {"stage":"epoch","epoch":i,"total":N,"box_loss":..,"map50":..,"seconds":..,"eta_min":..}
  -> {"stage":"done","best":..,"metrics":{...},"device":...}
  -> {"stage":"exported","onnx":..,"openvino":..}
  -> {"stage":"error","error":..}
"""
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

# 协议通道 = 真正的 stdout；库的打印全部改道 devnull，避免污染 JSON 行
_REAL_OUT = os.fdopen(os.dup(sys.stdout.fileno()), "w", encoding="utf-8")
sys.stdout = open(os.devnull, "w", encoding="utf-8")

import tiling as T


def emit(obj):
    _REAL_OUT.write(json.dumps(obj, ensure_ascii=False) + "\n")
    _REAL_OUT.flush()


# ======================================================================
# 硬件探测
# ======================================================================

def probe_hw():
    # 键必须始终齐全：C# 端按固定键取值，缺键会抛 KeyNotFoundException
    info = {
        "torch": None,
        "cuda_available": False,
        "cuda_version": None,
        "gpu_count": 0,
        "gpus": [],
        "python": "%d.%d.%d" % sys.version_info[:3],
        "python_exe": sys.executable,
        "ultralytics": None,
    }
    try:
        # 用 importlib.metadata 读版本号，避免为了版本号把 ultralytics 整包导入（很慢）
        from importlib.metadata import version as _ver
        info["ultralytics"] = _ver("ultralytics")
    except Exception:
        try:
            import ultralytics as _ul
            info["ultralytics"] = getattr(_ul, "__version__", None)
        except Exception:
            pass
    try:
        import torch
        info["torch"] = torch.__version__
        info["cuda_available"] = bool(torch.cuda.is_available())
        if info["cuda_available"]:
            info["cuda_version"] = torch.version.cuda
            info["gpu_count"] = torch.cuda.device_count()
            for i in range(info["gpu_count"]):
                p = torch.cuda.get_device_properties(i)
                info["gpus"].append({
                    "idx": i,
                    "name": p.name,
                    "mem_gb": round(p.total_memory / 1024 ** 3, 1),
                })
    except Exception as ex:
        info["torch_error"] = str(ex)
    return info


# ======================================================================
# 自动推荐（根据硬件 + 模型规模给出 batch/imgsz/workers 默认值）
# ======================================================================

# 模型规模对应的"基础显存系数"，单位 MB/张（imgsz=640、AMP 开启时）。
# 该表原先写成 1~13，比实际小约 100 倍（实测 yolov8n/640/batch16/AMP 约 2.3GB，
# 即约 110MB/张），导致 12GB 卡上推荐出 batch64 + imgsz1920 这种必然 OOM 的组合。
# 数值按实测 n=110MB/张 同比例校准：s≈1.7x、m≈3x、l≈4.5x、x≈7x。
_MODEL_BASE_MEM_MB = {
    # YOLOv8
    "yolov8n": 110,
    "yolov8s": 190,
    "yolov8m": 330,
    "yolov8l": 500,
    "yolov8x": 760,
    # YOLO11
    "yolo11n": 110,
    "yolo11s": 200,
    "yolo11m": 350,
    "yolo11l": 520,
    "yolo11x": 800,
    # YOLO26（NMS-Free 端到端，同规模显存略省）
    "yolo26n": 115,
    "yolo26s": 200,
    "yolo26m": 350,
    "yolo26l": 520,
    "yolo26x": 800,
}

_SCALE_SUFFIX = (("x", 760), ("l", 500), ("m", 330), ("s", 190), ("n", 110))


def model_base_mem(model):
    """取模型显存系数；不在表里就按 n/s/m/l/x 后缀推断（兼容 yolov11n 等写法）。"""
    m = (model or "").strip().lower()
    if m in _MODEL_BASE_MEM_MB:
        return _MODEL_BASE_MEM_MB[m]
    for suf, base in _SCALE_SUFFIX:
        if m.endswith(suf):
            return base
    return 330


def model_scale(model):
    """返回模型规模后缀：n / s / m / l / x。"""
    m = (model or "").strip().lower()
    for suf, _ in _SCALE_SUFFIX:
        if m.endswith(suf):
            return suf
    return "m"


def auto_preset(hw, model="yolov8n"):
    """根据硬件 + 模型规模给出一组实用的默认值。"""
    model = (model or "yolov8n").strip().lower()
    reason = ""

    gpus = hw.get("gpus") or []
    if hw.get("cuda_available") and gpus:
        # --- GPU 路径 ---
        gpu = gpus[0]
        mem_gb = gpu["mem_gb"]
        base = model_base_mem(model)

        # 显存预算：留 40% 给 CUDA context / 显存碎片 / 桌面占用
        budget_mb = mem_gb * 1024 * 0.60

        # imgsz 固定 640：切块（tiling.py）和推理（detect.py）都是 640，
        # 训练放大到 960/1920 只是上采样，既没新细节又多吃 2~9 倍显存。
        imgsz = 640
        max_batch = max(1, int(budget_mb / base))
        batch = 1
        for b in (64, 48, 32, 24, 16, 8, 4, 2, 1):
            if b <= max_batch:
                batch = b
                break
        reason = (f"按 {gpu['name']} {mem_gb}GB 留 40% 余量（预算 {int(budget_mb)}MB），"
                  f"模型 {model} 每张约 {int(base)}MB → batch={batch}，imgsz=640（与切块一致）")

        # workers：GPU 路径 CPU 不是瓶颈，Windows 上 8 够了
        workers = 8

        return {
            "device": "0",
            "batch": batch,
            "imgsz": imgsz,
            "workers": workers,
            "amp": "on",
            "optimizer": "auto",
            "lr0": 0.01,
            "lrf": 0.01,
            "weight_decay": 0.0005,
            "close_mosaic": 10,
            "cos_lr": False,
            "rect": False,
            "warmup_epochs": 3,
            "reason": reason,
        }

    else:
        # --- CPU / 无 CUDA 路径 ---
        reason = "未检测到 CUDA，CPU 训练保守配置"
        # 按模型规模给不同默认（后缀判断，兼容 yolo11n / yolov8x 等）
        scale = model_scale(model)
        if scale in ("l", "x"):
            imgsz, batch, workers = 640, 2, 4
        elif scale == "m":
            imgsz, batch, workers = 640, 4, 4
        else:
            imgsz, batch, workers = 640, 8, 4

        return {
            "device": "cpu",
            "batch": batch,
            "imgsz": imgsz,
            "workers": workers,
            "amp": "off",
            "optimizer": "auto",
            "lr0": 0.01,
            "lrf": 0.01,
            "weight_decay": 0.0005,
            "close_mosaic": 10,
            "cos_lr": False,
            "rect": False,
            "warmup_epochs": 3,
            "reason": reason,
        }


# ======================================================================
# 参数解析（device / amp / 超参）
# ======================================================================

def resolve_device_and_amp(req):
    """解析 device + amp 强制开关。auto 时 GPU 自动选 AMP=on。"""
    import torch

    # device
    raw_dev = (req.get("device") or "auto").strip().lower()
    if raw_dev in ("auto", ""):
        device = "0" if torch.cuda.is_available() else "cpu"
    elif raw_dev in ("cpu", "cuda"):
        device = "0" if raw_dev == "cuda" else "cpu"
    else:
        try:
            idx = int(raw_dev.replace("cuda:", ""))
            device = str(idx)
        except Exception:
            device = "0" if torch.cuda.is_available() else "cpu"

    # amp：auto / on / off / True / False
    raw_amp = req.get("amp", "auto")
    if isinstance(raw_amp, bool):
        amp = raw_amp
    else:
        raw_amp = (str(raw_amp) or "auto").strip().lower()
        if raw_amp in ("auto", ""):
            amp = device != "cpu"
        elif raw_amp in ("on", "true", "1"):
            amp = True
        else:
            amp = False

    # workers：请求里给了就用，否则根据 device 默认
    workers = req.get("workers")
    if workers is None:
        workers = 8 if device != "cpu" else 4
    workers = int(workers)

    return device, amp, workers


def _get_float(req, key, default=None):
    v = req.get(key)
    if v is None or v == "":
        return default
    try:
        return float(v)
    except Exception:
        return default


def _get_int(req, key, default=None):
    v = req.get(key)
    if v is None or v == "":
        return default
    try:
        return int(v)
    except Exception:
        return default


def _get_bool(req, key, default=False):
    v = req.get(key)
    if v is None or v == "":
        return default
    if isinstance(v, bool):
        return v
    return str(v).strip().lower() in ("1", "true", "yes", "y", "on")


# 暗场小缺陷（中位 24×27px，75.3% <32px）专用增强默认值：
# - erasing=0.0：Ultralytics 默认 0.4 的随机擦除容易抹掉 20px 小缺陷却保留标签，教模型漏检；
# - flipud=0.5：立式光纤上下翻转提供免费 2× 几何多样性；
# - hsv_h/s/v & scale 收敛：暗场图色相/饱和度无意义，过度缩小会让极小缺陷消失。
_DARKFIELD_AUG_DEFAULTS = {
    "erasing": 0.0,
    "flipud": 0.5,
    "hsv_h": 0.0,
    "hsv_s": 0.1,
    "hsv_v": 0.25,
    "scale": 0.3,
}


def resolve_hparams(req):
    """从请求中抽取所有超参，None 表示用 ultralytics 默认值。"""
    optimizer = req.get("optimizer")
    if optimizer is None or str(optimizer).strip().lower() in ("auto", ""):
        optimizer = None   # 交给 ultralytics 自动选

    preset = str(req.get("augment_preset") or "darkfield").strip().lower()
    use_darkfield = preset not in ("ultralytics", "raw", "none", "off")

    hp = {
        "lr0": _get_float(req, "lr0"),
        "lrf": _get_float(req, "lrf"),
        "weight_decay": _get_float(req, "weight_decay"),
        "warmup_epochs": _get_float(req, "warmup_epochs"),
        "close_mosaic": _get_int(req, "close_mosaic"),
        "cos_lr": _get_bool(req, "cos_lr"),
        "rect": _get_bool(req, "rect"),
        "optimizer": optimizer,
    }
    for k, default_val in _DARKFIELD_AUG_DEFAULTS.items():
        v = _get_float(req, k)
        if v is not None:
            hp[k] = v
        elif use_darkfield:
            hp[k] = default_val
    return hp


# ======================================================================
# 显存保护：训练前按显存预算钳制 batch，OOM 时自动降档重试
# ======================================================================

def gpu_total_mem_gb(hw, device):
    """按 device 取对应 GPU 的总显存（GB）；取不到返回 0。"""
    idx = 0
    try:
        idx = int(str(device).replace("cuda:", "").split(":")[-1])
    except Exception:
        idx = 0
    gpus = hw.get("gpus") or []
    if 0 <= idx < len(gpus):
        return float(gpus[idx].get("mem_gb") or 0)
    if gpus:
        return float(gpus[0].get("mem_gb") or 0)
    return 0.0


def per_sample_mem_mb(model, imgsz, amp=True):
    """估算单张图训练显存占用（MB）。base 为 640 输入、AMP 开启时的值。"""
    return model_base_mem(model) * (imgsz / 640.0) ** 2 * (1.0 if amp else 1.7)


def clamp_for_gpu(model, imgsz, batch, amp, mem_gb, keep=0.70):
    """把 (batch, imgsz) 压到显存预算内，返回调整后的 (batch, imgsz)。"""
    budget = mem_gb * 1024 * keep
    per = per_sample_mem_mb(model, imgsz, amp)
    while batch > 1 and batch * per > budget:
        batch = max(1, batch // 2)
    while batch * per > budget and imgsz > 640:
        imgsz = max(s for s in (640, 960, 1280, 1920) if s < imgsz)
        per = per_sample_mem_mb(model, imgsz, amp)
    return batch, imgsz


# ======================================================================
# 命令处理
# ======================================================================

def do_scan(req):
    report = T.scan_dataset(req["images"], req["labels"])
    emit({"stage": "scan", "report": report})
    return report


def do_preset(req, hw):
    p = auto_preset(hw, req.get("model") or "yolov8n")
    # 保留界面当前选择的尺寸（例如 K230 常用的 320），避免自动推荐把 320 改回 640
    try:
        req_imgsz = int(req.get("imgsz") or 0)
    except Exception:
        req_imgsz = 0
    if 0 < req_imgsz <= 640 and req_imgsz % 32 == 0:
        if req_imgsz != p.get("imgsz"):
            p["imgsz"] = req_imgsz
            reason = p.get("reason") or ""
            p["reason"] = (reason + "；" if reason else "") + f"保留界面尺寸 {req_imgsz}"
    p["stage"] = "preset"
    p["model"] = req.get("model") or "yolov8n"
    emit(p)


def do_train(req, hw):
    from ultralytics import YOLO

    device, amp, workers = resolve_device_and_amp(req)
    imgsz = int(req.get("imgsz") or 640)
    batch = int(req.get("batch") or 8)
    patience = int(req.get("patience") or 20)
    hparams = resolve_hparams(req)

    model_name = req.get("model") or "yolov8n"
    # 切块固定 640（tiling.py 默认 tile=640，推理 detect.py 也用 TILE=640）。
    # 超过 640 只是把 640 块上采样放大，既没新细节又多吃显存，统一压回 640；
    # 320 等小于 640 的合法尺寸要保留，供 K230 部署场景使用。
    if imgsz > 640:
        imgsz = 640
    if imgsz <= 0 or imgsz % 32 != 0:
        imgsz = 640
    # 训练前显存预检：batch 太大就按预算自动降，避免一开训就 OOM
    if device != "cpu":
        mem_gb = gpu_total_mem_gb(hw, device)
        if mem_gb > 0:
            batch, imgsz = clamp_for_gpu(model_name, imgsz, batch, amp, mem_gb, keep=0.70)

    emit({
        "stage": "device",
        "device": device, "amp": amp,
        "imgsz": imgsz, "batch": batch, "workers": workers,
        "patience": patience,
        "optimizer": hparams["optimizer"] or "auto",
        "lr0": hparams["lr0"], "lrf": hparams["lrf"],
        "weight_decay": hparams["weight_decay"],
        "warmup_epochs": hparams["warmup_epochs"],
        "close_mosaic": hparams["close_mosaic"],
        "cos_lr": hparams["cos_lr"],
        "rect": hparams["rect"],
    })

    report = T.scan_dataset(req["images"], req["labels"])
    emit({"stage": "scan", "report": report})
    if not report["labeled"]:
        raise RuntimeError("没有可用标注：labels 目录里找不到带框且图片存在的样本")

    n_cls = (max(report["classes"]) + 1) if report["classes"] else 0
    # 类别名优先用标注目录里的 classes.txt（没有就退回 class0/class1）
    names = req.get("names") or T.load_class_names(req["labels"], n_cls)

    train_imgs, val_imgs = T.split_train_val(req["labels"], req["images"])
    split_mode = "random"
    if req.get("val_manual"):
        # 用人工标注的图做验证集：伪标签是模型自己猜的，拿它当考卷会让分数虚高
        man_file = os.path.join(req["labels"], "_人工标注.txt")
        if os.path.isfile(man_file):
            with open(man_file, encoding="utf-8") as fp:
                man = [ln.strip() for ln in fp if ln.strip()]
            pair = T.split_by_manual(req["labels"], req["images"], man) if man else None
            if pair:
                train_imgs, val_imgs = pair
                split_mode = "manual"
    emit({"stage": "split", "train": len(train_imgs), "val": len(val_imgs), "mode": split_mode})

    work = req["work"]
    tiled = os.path.join(work, "tiled")

    model_name = req.get("model") or "yolov8n"
    weights = os.path.join(HERE, model_name + ".pt")
    if not os.path.exists(weights):
        # GUI 的 exe 在 YoloTrainer/bin/Debug 下，权重也可能下载到那里
        alt = os.path.join(HERE, "YoloTrainer", "bin", "Debug", model_name + ".pt")
        if os.path.exists(alt):
            weights = alt
        else:
            weights = model_name + ".pt"
    emit({"stage": "info", "weights": weights, "weights_exists": os.path.exists(weights),
          "tiled": tiled, "work": work, "names": names,
          "has_val": len(val_imgs) > 0})

    def tile_progress(p):
        q = dict(p)
        q["stage"] = "tile_progress"
        emit(q)

    neg_keep = _get_float(req, "neg_keep", 0.06)
    normal_neg_keep = _get_float(req, "normal_neg_keep", 0.25)
    hard_neg_boost = _get_bool(req, "hard_neg_boost", True)

    stats = T.tile_dataset(req["images"], req["labels"], tiled, names,
                           neg_keep=neg_keep, normal_neg_keep=normal_neg_keep,
                           hard_neg_boost=hard_neg_boost,
                           val_images=val_imgs, on_progress=tile_progress)
    emit({"stage": "tile", "tiles": stats["tiles"], "pos": stats["pos"],
          "neg": stats["neg"], "hard_neg": stats.get("hard_neg", 0),
          "blank_neg": stats.get("blank_neg", 0), "boxes": stats["boxes"]})

    state = {"last": None, "best_map": None, "best_epoch": None, "last_epoch": 0,
             "last_epochs_run": 0}

    def _metric(trainer, key):
        try:
            v = trainer.metrics.get(key)
            return round(float(v), 4) if v is not None else None
        except Exception:
            return None

    def on_epoch(trainer):
        now = time.time()
        sec = round(now - state["last"], 1) if state["last"] else 0
        state["last"] = now
        ep = int(trainer.epoch) + 1
        state["last_epoch"] = ep
        losses = {}
        try:
            items = getattr(trainer, "loss_items", None)
            if items is not None:
                vals = [float(x) for x in (items.tolist() if hasattr(items, "tolist") else items)]
                for name, v in zip(("box_loss", "cls_loss", "dfl_loss"), vals):
                    losses[name] = round(v, 4)
        except Exception:
            pass
        map50 = _metric(trainer, "metrics/mAP50(B)")
        map50_95 = _metric(trainer, "metrics/mAP50-95(B)")
        prec = _metric(trainer, "metrics/precision(B)")
        rec = _metric(trainer, "metrics/recall(B)")
        best = False
        if map50 is not None and (state["best_map"] is None or map50 > state["best_map"]):
            state["best_map"] = map50
            state["best_epoch"] = ep
            best = True
        lr = None
        try:
            d = getattr(trainer, "lr", None)
            if isinstance(d, dict) and d:
                lr = round(float(list(d.values())[0]), 6)
        except Exception:
            pass
        left = max(0, req["epochs"] - ep)
        eta = round(left * sec / 60.0, 1) if sec else None
        emit({"stage": "epoch", "epoch": ep, "total": req["epochs"],
              "box_loss": losses.get("box_loss"), "cls_loss": losses.get("cls_loss"),
              "dfl_loss": losses.get("dfl_loss"),
              "map50": map50, "map50_95": map50_95,
              "precision": prec, "recall": rec, "lr": lr,
              "best": best, "seconds": sec, "eta_min": eta})

    # 组装 train() 参数：超参 None 表示 ultralytics 默认，跳过不传
    train_kwargs = dict(
        data=os.path.join(tiled, "data.yaml"),
        epochs=int(req["epochs"]), imgsz=imgsz, batch=batch,
        device=device, workers=workers, amp=amp, patience=patience,
        seed=42, plots=True, project=os.path.join(work, "runs"),
        name="train", exist_ok=True, verbose=False,
    )
    for k, v in hparams.items():
        if v is not None:
            train_kwargs[k] = v

    def emit_device_now():
        emit({
            "stage": "device",
            "device": device, "amp": amp,
            "imgsz": train_kwargs["imgsz"], "batch": train_kwargs["batch"],
            "workers": workers, "patience": patience,
            "optimizer": hparams["optimizer"] or "auto",
            "lr0": hparams["lr0"], "lrf": hparams["lrf"],
            "weight_decay": hparams["weight_decay"],
            "warmup_epochs": hparams["warmup_epochs"],
            "close_mosaic": hparams["close_mosaic"],
            "cos_lr": hparams["cos_lr"], "rect": hparams["rect"],
        })

    emit({"stage": "train_start", "epochs": req["epochs"]})
    state["last"] = time.time()

    # 训练 + OOM 自动降档重试：batch 减半；batch=1 仍 OOM 则降一档 imgsz
    attempt = 0
    while True:
        model = YOLO(weights)
        model.add_callback("on_train_epoch_end", on_epoch)
        state["last"] = time.time()
        try:
            model.train(**train_kwargs)
            break
        except Exception as ex:
            if "out of memory" not in str(ex).lower() or attempt >= 5:
                raise
            attempt += 1
            try:
                del model
            except Exception:
                pass
            import gc
            gc.collect()
            try:
                import torch
                if torch.cuda.is_available():
                    torch.cuda.empty_cache()
            except Exception:
                pass
            old_b = int(train_kwargs["batch"])
            old_s = int(train_kwargs["imgsz"])
            if old_b > 1:
                train_kwargs["batch"] = max(1, old_b // 2)
            else:
                smaller = [s for s in (640, 960, 1280, 1920) if s < old_s]
                if not smaller:
                    raise
                train_kwargs["imgsz"] = max(smaller)
                train_kwargs["batch"] = 1
            emit_device_now()

    best = os.path.join(work, "runs", "train", "weights", "best.pt")
    metrics = {"map50": None, "map50_95": None, "per_class": []}
    try:
        m = YOLO(best)
        res = m.val(data=os.path.join(tiled, "data.yaml"), device=device, verbose=False)
        metrics["map50"] = round(float(res.box.map50), 4)
        metrics["map50_95"] = round(float(res.box.map), 4)
        idx = getattr(res.box, "ap_class_index", None)
        all_ap = getattr(res.box, "all_ap", None)
        if idx is not None and all_ap is not None:
            for row, ci in enumerate(idx):
                ci = int(ci)
                metrics["per_class"].append({
                    "name": names[ci] if ci < len(names) else f"class{ci}",
                    "map50": round(float(all_ap[row][0]), 4),
                })
    except Exception as ex:
        metrics["val_error"] = str(ex)
    emit({"stage": "done", "best": best, "metrics": metrics, "device": device,
          "epochs_run": state["last_epoch"], "epochs_planned": req["epochs"],
          "best_epoch": state["best_epoch"], "best_map50": state["best_map"]})


def do_export(req):
    from ultralytics import YOLO
    imgsz = int(req.get("imgsz") or 640)
    m = YOLO(req["weights"])
    # 必须导动态 batch：检测端 detect.py 一次批处理多块切片，固定 batch=1 会直接报维度不匹配
    onnx = m.export(format="onnx", imgsz=imgsz, dynamic=True, simplify=True,
                    opset=17, device="cpu")
    ov = None
    ov_err = None
    try:
        ov = m.export(format="openvino", imgsz=imgsz)
    except Exception as ex:
        ov_err = str(ex)
    emit({"stage": "exported", "onnx": str(onnx), "openvino": str(ov) if ov else None,
          "ov_error": ov_err})


# ======================================================================
# 主循环
# ======================================================================

def main():
    hw = probe_hw()
    emit({"stage": "ready", "hw": hw})

    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            cmd = req.get("cmd")
            if cmd == "probe":
                # 重新探测：用户可能在服务启动后新装了 CUDA 版 torch，重启服务前先试这里
                hw = probe_hw()
                emit({"stage": "hw", "hw": hw})
            elif cmd == "scan":
                do_scan(req)
            elif cmd == "preset":
                do_preset(req, hw)
            elif cmd == "train":
                do_train(req, hw)
            elif cmd == "export":
                do_export(req)
            else:
                emit({"stage": "error", "error": f"未知命令: {cmd}"})
        except Exception as ex:
            emit({"stage": "error", "error": f"{type(ex).__name__}: {ex}"})


if __name__ == "__main__":
    main()
