# -*- coding: utf-8 -*-
"""将 YOLO best.pt 导出为 TensorRT FP16 动态 Batch 推理引擎（.engine）。

适用场景:
    Windows + NVIDIA GPU（如 RTX 4070 Super 12GB，Ada Lovelace sm_89）
    默认导出：FP16 半精度 + 动态 Batch（1 ~ 32）+ imgsz=640，匹配 5120×5120 滑窗 640×640 切块推理。

前置依赖:
    1) CUDA 版 PyTorch（torch.cuda.is_available() == True，支持当前显卡架构）
    2) ultralytics（与训练权重版本一致，YOLO11/26 建议 >= 8.4）
    3) tensorrt Python 包（未安装时可用国内镜像安装）:
       .venv\\Scripts\\python.exe -m pip install tensorrt -i https://mirrors.aliyun.com/pypi/simple/
    4) onnx（可选 onnxslim，用于图简化；导出中间 ONNX 时使用）

重要注意事项:
    - TensorRT .engine 强绑定当前机器的「GPU 架构（如 sm_89）+ CUDA 版本 + TensorRT 版本」，
      必须直接在目标 4070 Super 机器上导出，不能跨不同架构显卡或不同 TensorRT 版本直接拷贝使用。
    - 默认开启 dynamic=True（动态 batch 1 ~ --batch，默认 32），推理时 --batch 可在 1 ~ 上限 之间任意配置
      （如默认 batch=16 时 100 块会分为 6 批 16 + 1 批 4，均由同一个 .engine 直接执行）。
    - 导出成功后在同目录生成 best.engine（如 runs/poc/weights/best.engine），
      detect.py / detect_server.py / infer_full.py 在 CUDA 环境下会自动优先加载该 .engine。

常用命令:
    # 1. 仅检查当前环境（CUDA / TensorRT / 权重）是否就绪
    .venv\\Scripts\\python.exe export_tensorrt.py --check-only

    # 2. 默认导出（FP16、动态 batch 1~32、imgsz=640、workspace=4GB）
    .venv\\Scripts\\python.exe export_tensorrt.py

    # 3. 按指定参数导出并在导出后做动态 batch 自检
    .venv\\Scripts\\python.exe export_tensorrt.py --weights runs\\poc\\weights\\best.pt --imgsz 640 --batch 32 --workspace 4 --verify

    # 4. 仅需 batch 1~16（更紧显存预算 / opt=16）
    .venv\\Scripts\\python.exe export_tensorrt.py --weights runs\\poc\\weights\\best.pt --imgsz 640 --batch 16 --workspace 4
"""
import argparse
import os
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
DEPLOY_WEIGHTS_DIR = os.path.join(HERE, "runs", "poc", "weights")
DEFAULT_WEIGHTS = os.path.join(DEPLOY_WEIGHTS_DIR, "best.pt")
FALLBACK_WEIGHTS = os.path.join(HERE, "weights", "best.pt")
PIP_MIRRORS = (
    ("阿里云镜像", "https://mirrors.aliyun.com/pypi/simple/"),
    ("清华镜像", "https://pypi.tuna.tsinghua.edu.cn/simple/"),
)
NVIDIA_PYPI = "https://pypi.nvidia.com"


def resolve_default_weights(raw_weights=None):
    """默认权重优先 runs/poc/weights/best.pt，不存在时自动兜底仓库 weights/best.pt。"""
    if raw_weights:
        return raw_weights
    if os.path.isfile(DEFAULT_WEIGHTS):
        return DEFAULT_WEIGHTS
    if os.path.isfile(FALLBACK_WEIGHTS):
        return FALLBACK_WEIGHTS
    return DEFAULT_WEIGHTS


def _try_auto_install(missing_pkgs):
    """按国内镜像优先、NVIDIA 官方源兜底顺序自动安装缺失依赖。"""
    if not missing_pkgs:
        return True
    print("\n[自动安装] 尝试安装缺失依赖：" + " ".join(missing_pkgs))
    other_pkgs = [p for p in missing_pkgs if p != "tensorrt"]
    need_trt = "tensorrt" in missing_pkgs

    def _run_pip(args, label):
        cmd = [sys.executable, "-m", "pip", "install"] + args
        print(f"  -> 使用 {label}: {' '.join(cmd)}")
        r = subprocess.run(cmd)
        return r.returncode == 0

    ok = True
    if other_pkgs:
        installed = False
        for name, url in PIP_MIRRORS:
            if _run_pip(other_pkgs + ["-i", url], name):
                installed = True
                break
        if not installed:
            installed = _run_pip(other_pkgs, "官方 PyPI 兜底")
        ok = ok and installed

    if need_trt:
        installed = False
        # 国内镜像优先，再试国内镜像 + NVIDIA 官方 extra-index-url（Windows 常见需要 tensorrt-cu12 wheel）
        for name, url in PIP_MIRRORS:
            if _run_pip(["tensorrt", "-i", url], name):
                installed = True
                break
        if not installed:
            if _run_pip(["tensorrt", "-i", PIP_MIRRORS[0][1], "--extra-index-url", NVIDIA_PYPI],
                        "阿里云主源 + NVIDIA PyPI 兜底"):
                installed = True
        ok = ok and installed
    return ok


def print_tensorrt_offline_guide(cuda_ver=None):
    """Windows 下 pip 安装 TensorRT 失败时输出清晰中文离线 ZIP 指引。"""
    cu_hint = f"CUDA {cuda_ver}" if cuda_ver else "CUDA 12.x"
    print("\n[Windows 离线安装 TensorRT 指引]")
    print("  Windows 上若 pip 直接安装 tensorrt 失败或缺少 nvinfer DLL，请按以下 4 步处理：")
    print(f"  1) 打开 NVIDIA TensorRT 下载页，选择匹配本机 {cu_hint} 的 Windows ZIP 包（如 TensorRT 10.x for Windows）；")
    print("  2) 解压到本地目录（例如 D:\\TensorRT-10.x），将其中 lib\\ 目录加入系统环境变量 PATH；")
    print("  3) 安装包内对应本机 Python 版本的 wheel（例如 python\\tensorrt-*-cp311-none-win_amd64.whl）：")
    print(f'       "{sys.executable}" -m pip install "D:\\TensorRT-10.x\\python\\tensorrt-*-win_amd64.whl"')
    print("  4) 重开终端再次运行：一键导出TensorRT.bat（或 export_tensorrt.py --check-only）。")


def _pkg_version(module_name, dist_name=None):
    try:
        mod = __import__(module_name)
        ver = getattr(mod, "__version__", None)
        if ver:
            return True, str(ver), None
        try:
            from importlib.metadata import version as dist_ver
            return True, dist_ver(dist_name or module_name), None
        except Exception:
            return True, "installed", None
    except Exception as ex:
        return False, None, str(ex)


def check_environment(weights_path, device_str="0"):
    """检查 Python / PyTorch CUDA / Ultralytics / TensorRT / 权重文件是否满足导出条件。"""
    print("=" * 68)
    print("TensorRT 导出环境检查")
    print("=" * 68)
    print(f"Python      : {sys.version.split()[0]} ({sys.executable})")

    ok_all = True
    missing_hints = []

    # 1) PyTorch & CUDA
    torch_ok, torch_ver, torch_err = _pkg_version("torch")
    if not torch_ok:
        print(f"PyTorch     : [缺失] {torch_err}")
        ok_all = False
    else:
        import torch
        cuda_avail = bool(torch.cuda.is_available())
        cuda_ver = torch.version.cuda
        print(f"PyTorch     : {torch_ver} (CUDA={cuda_ver or 'CPU-only'}, available={cuda_avail})")
        if not cuda_avail:
            print("  [错误] 未检测到可用的 CUDA GPU，TensorRT 引擎必须在 NVIDIA 显卡环境下构建。")
            ok_all = False
        else:
            try:
                dev_idx = int(str(device_str).replace("cuda:", "").strip())
            except Exception:
                dev_idx = 0
            if dev_idx >= torch.cuda.device_count():
                dev_idx = 0
            props = torch.cuda.get_device_properties(dev_idx)
            cap = torch.cuda.get_device_capability(dev_idx)
            mem_gb = props.total_memory / (1024.0 ** 3)
            print(f"GPU [{dev_idx}]     : {props.name} | 显存 {mem_gb:.1f} GB | 算力架构 sm_{cap[0]}{cap[1]}")
            try:
                x = torch.randn(32, 32, device=f"cuda:{dev_idx}")
                float((x @ x).sum().item())
                torch.cuda.synchronize(dev_idx)
                print("CUDA 自检   : [通过]")
            except Exception as ex:
                print(f"CUDA 自检   : [失败] {ex}")
                ok_all = False

    # 2) Ultralytics
    ul_ok, ul_ver, ul_err = _pkg_version("ultralytics")
    if ul_ok:
        print(f"Ultralytics : {ul_ver}")
    else:
        print(f"Ultralytics : [缺失] {ul_err}")
        ok_all = False
        missing_hints.append("ultralytics")

    # 3) TensorRT
    trt_ok, trt_ver, trt_err = _pkg_version("tensorrt")
    if trt_ok:
        print(f"TensorRT    : {trt_ver}")
    else:
        print(f"TensorRT    : [缺失] {trt_err}")
        ok_all = False
        missing_hints.append("tensorrt")

    # 4) ONNX / onnxslim（ONNX 为中间表示，onnxslim 用于可选图简化）
    onnx_ok, onnx_ver, _ = _pkg_version("onnx")
    print(f"ONNX        : {onnx_ver if onnx_ok else '[未安装]（Ultralytics 导出时可能需要）'}")
    if not onnx_ok:
        missing_hints.append("onnx")

    slim_ok, slim_ver, _ = _pkg_version("onnxslim")
    print(f"onnxslim    : {slim_ver if slim_ok else '[未安装]（可选，无此包时可加 --no-simplify）'}")

    # 5) 权重文件
    if weights_path:
        if os.path.isfile(weights_path):
            size_mb = os.path.getsize(weights_path) / (1024.0 * 1024.0)
            print(f"输入权重    : {weights_path} ({size_mb:.1f} MB)")
        else:
            print(f"输入权重    : [不存在] {weights_path}")
            ok_all = False

    print("=" * 68)
    if missing_hints:
        pkgs = " ".join(missing_hints)
        print("[安装提示] 缺少导出依赖（国内镜像优先，NVIDIA 源兜底）：")
        print(f'  1) 阿里云镜像: "{sys.executable}" -m pip install {pkgs} -i {PIP_MIRRORS[0][1]}')
        print(f'  2) 含 NVIDIA 源: "{sys.executable}" -m pip install {pkgs} -i {PIP_MIRRORS[0][1]} --extra-index-url {NVIDIA_PYPI}')
        print(f'  3) 或加 --auto-install 自动尝试安装: "{sys.executable}" export_tensorrt.py --auto-install --verify')
        if "tensorrt" in missing_hints:
            print_tensorrt_offline_guide()
    if ok_all:
        print("[结论] 环境检查通过，可以开始导出 TensorRT .engine。")
    else:
        print("[结论] 环境未就绪，请先处理上方标记为 [缺失]/[错误]/[不存在] 的项。")
    return ok_all, missing_hints


def verify_engine(engine_path, imgsz, max_batch, device):
    """导出后快速验证动态 batch（1 与 min(16, max_batch)）能否在 GPU 正常前向推理。"""
    import numpy as np
    import torch
    from ultralytics import YOLO

    print("\n[自检] 正在加载导出引擎并验证动态 batch 推理...")
    model = YOLO(engine_path, task="detect")
    test_batches = [1]
    opt_b = min(16, max_batch)
    if opt_b not in test_batches:
        test_batches.append(opt_b)
    if max_batch not in test_batches and max_batch <= 32:
        test_batches.append(max_batch)

    for b in test_batches:
        dummy = [np.zeros((imgsz, imgsz, 3), dtype=np.uint8) for _ in range(b)]
        torch.cuda.synchronize()
        t0 = time.perf_counter()
        model.predict(dummy, device=device, imgsz=imgsz, batch=b, verbose=False)
        torch.cuda.synchronize()
        ms = (time.perf_counter() - t0) * 1000.0
        print(f"  batch={b:2d} ({imgsz}×{imgsz}) -> 通过 ({ms:.1f} ms，含首次调用开销)")
    print("[自检] 动态 batch 推理验证通过。")


def export_engine(weights, imgsz=640, batch=32, workspace=4.0, device="0",
                  fp16=True, dynamic=True, simplify=True, out_path=None):
    """调用 Ultralytics 将 .pt 权重导出为带元数据头的 TensorRT .engine。"""
    from ultralytics import YOLO

    if not os.path.isfile(weights):
        raise FileNotFoundError(f"找不到输入权重文件: {weights}")
    if batch < 1:
        raise ValueError(f"--batch 必须 >= 1，当前值: {batch}")
    if batch > 32:
        print(f"[提示] 当前 --batch={batch} 超过 32，12GB 显存构建大模型时请留意显存占用。")

    # 兼容不同 Ultralytics 版本的 export 参数表
    supported_keys = None
    try:
        from ultralytics.cfg import DEFAULT_CFG_DICT
        supported_keys = set(DEFAULT_CFG_DICT.keys())
    except Exception:
        supported_keys = None

    export_kwargs = {
        "format": "engine",
        "imgsz": int(imgsz),
        "half": bool(fp16),
        "dynamic": bool(dynamic),
        "batch": int(batch),
        "workspace": float(workspace),
        "device": device,
        "simplify": bool(simplify),
    }
    if supported_keys is not None:
        export_kwargs = {k: v for k, v in export_kwargs.items() if k in supported_keys}

    print("\n开始导出 TensorRT 引擎（首次构建约需 1~5 分钟，取决于模型大小与显卡算力）...")
    print(f"  输入权重  : {weights}")
    print(f"  输入尺寸  : {imgsz}×{imgsz}")
    print(f"  精度模式  : {'FP16 (Tensor Core)' if fp16 else 'FP32'}")
    print(f"  Batch模式 : {'动态 1 ~ ' + str(batch) if dynamic else '固定 ' + str(batch)}")
    print(f"  工作区    : {workspace} GB | 设备: {device} | ONNX 简化: {'开' if simplify else '关'}\n")

    t0 = time.perf_counter()
    model = YOLO(weights)
    exported = model.export(**export_kwargs)
    elapsed = time.perf_counter() - t0

    exported_path = str(exported)
    if not os.path.isfile(exported_path):
        # 兜底按约定路径查找同目录 .engine
        guess = os.path.splitext(weights)[0] + ".engine"
        if os.path.isfile(guess):
            exported_path = guess
        else:
            raise RuntimeError(f"导出未生成预期的 .engine 文件（返回值: {exported}）")

    final_path = exported_path
    if out_path:
        final_abs = os.path.abspath(out_path)
        exp_abs = os.path.abspath(exported_path)
        if os.path.normcase(final_abs) != os.path.normcase(exp_abs):
            os.makedirs(os.path.dirname(final_abs), exist_ok=True)
            shutil.move(exp_abs, final_abs)
        final_path = final_abs

    size_mb = os.path.getsize(final_path) / (1024.0 * 1024.0)
    print(f"\n[完成] TensorRT 引擎已生成: {final_path} ({size_mb:.1f} MB，用时 {elapsed:.1f}s)")
    print("[说明] 推理时指定的 --batch 必须 <= 本次导出的上限 %d。" % batch)
    print("       若放在 runs/poc/weights/best.engine，detect.py 与 detect_server.py 将自动优先加载。")
    print("\n下一步建议（RTX 4070 Super 实机测速与精度回归）:")
    print(f'  1) 测速: python detect.py "<测试图.png>" --weights "{final_path}" --batch {min(16, batch)} --no-vis --warmup 3 --repeat 10')
    print(f'  2) 回归: python infer_full.py --img-dir "<样品原图目录>" --lbl-dir data\\标注-样品 --weights "{final_path}" --batch {min(16, batch)} --no-vis')
    return final_path


def build_parser():
    ap = argparse.ArgumentParser(
        description="将 YOLO best.pt 导出为 TensorRT FP16 动态 Batch 引擎（.engine）",
    )
    ap.add_argument("--weights", default=None,
                    help="待导出的 .pt 权重路径（默认优先 runs/poc/weights/best.pt，不存在时兜底 weights/best.pt）")
    ap.add_argument("--imgsz", type=int, default=640,
                    help="输入尺寸（默认 640，需与切块 TILE=640 一致）")
    ap.add_argument("--batch", type=int, default=32,
                    help="动态 batch 上限（默认 32，支持 1~32 任意批大小；显存紧张可设为 16）")
    ap.add_argument("--workspace", type=float, default=4.0,
                    help="TensorRT 构建工作区显存上限 GB（默认 4）")
    ap.add_argument("--device", default="0",
                    help="导出使用的 GPU 设备编号（默认 0）")
    ap.add_argument("--no-fp16", action="store_true",
                    help="关闭 FP16，导出 FP32 引擎（仅用于精度/排错对照）")
    ap.add_argument("--static-batch", action="store_true",
                    help="关闭动态 batch（不推荐；默认开启 dynamic=True 以兼容 1~batch 尾批）")
    ap.add_argument("--no-simplify", action="store_true",
                    help="导出中间 ONNX 时关闭图简化（默认已关闭：Windows 上 onnxslim 可能崩溃）")
    ap.add_argument("--simplify", action="store_true",
                    help="导出中间 ONNX 时启用 onnxslim 图简化（部分 Windows 环境会 0xC0000005 崩溃）")
    ap.add_argument("--out", default=None,
                    help="可选：自定义输出 .engine 路径（默认生成在输入权重同目录）")
    ap.add_argument("--deploy", action="store_true",
                    help="导出成功后自动原子部署到 runs/poc/weights/best.engine，供工作台与 detect.py 立即生效")
    ap.add_argument("--auto-install", action="store_true",
                    help="检测到缺少 tensorrt/onnx 时自动按国内镜像优先顺序尝试安装")
    ap.add_argument("--check-only", action="store_true",
                    help="仅检查 CUDA / TensorRT / 权重环境，不执行导出")
    ap.add_argument("--verify", action="store_true",
                    help="导出完成后用空张量验证 batch=1 与动态批推理是否正常")
    return ap


def _atomic_copy(src, dst):
    os.makedirs(os.path.dirname(os.path.abspath(dst)), exist_ok=True)
    tmp = dst + f".tmp.{os.getpid()}"
    try:
        shutil.copy2(src, tmp)
        os.replace(tmp, dst)
    finally:
        if os.path.exists(tmp):
            try:
                os.remove(tmp)
            except OSError:
                pass


def main():
    ap = build_parser()
    args = ap.parse_args()
    weights = resolve_default_weights(args.weights)

    ready, missing = check_environment(weights, device_str=args.device)
    if not ready and args.auto_install and missing:
        _try_auto_install(missing)
        ready, _ = check_environment(weights, device_str=args.device)

    if args.check_only:
        sys.exit(0 if ready else 1)
    if not ready:
        sys.exit(1)

    dev = int(args.device) if str(args.device).isdigit() else args.device
    engine_path = export_engine(
        weights=weights,
        imgsz=args.imgsz,
        batch=args.batch,
        workspace=args.workspace,
        device=dev,
        fp16=not args.no_fp16,
        dynamic=not args.static_batch,
        simplify=bool(args.simplify) and not args.no_simplify,
        out_path=args.out,
    )
    if args.deploy:
        dst_eng = os.path.join(DEPLOY_WEIGHTS_DIR, "best.engine")
        if os.path.normcase(os.path.abspath(engine_path)) != os.path.normcase(os.path.abspath(dst_eng)):
            _atomic_copy(engine_path, dst_eng)
            print(f"[已部署] 原子复制到检测默认路径: {dst_eng}")
            engine_path = dst_eng
    if args.verify:
        verify_engine(engine_path, imgsz=args.imgsz, max_batch=args.batch, device=dev)


if __name__ == "__main__":
    main()
