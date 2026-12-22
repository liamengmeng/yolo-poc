# -*- coding: utf-8 -*-
"""Convert a trained Ultralytics YOLO .pt checkpoint to a K230 .kmodel.

Usage (from the yolo-poc project root):
    .venv\\Scripts\\python.exe export_kmodel.py
    .venv\\Scripts\\python.exe export_kmodel.py --imgsz 320
    .venv\\Scripts\\python.exe export_kmodel.py --weights path\\to\\best.pt --imgsz 640

Requirements:
    pip install nncase==2.11.0
    pip install nncase_kpu-2.11.0-py2.py3-none-win_amd64.whl
    (download the nncase_kpu wheel from the kendryte/nncase GitHub release)
"""
import argparse
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent
DEFAULT_WEIGHTS = ROOT / "train_runs" / "ui_20261221_155013" / "runs" / "train" / "weights" / "best.pt"
DEFAULT_CALIB = ROOT / "train_runs" / "ui_20261221_155013" / "tiled" / "images" / "val"


def guess_calib_dir(weights):
    """Infer the calibration folder from a training output layout."""
    try:
        # .../<work>/runs/train/weights/best.pt -> .../<work>/tiled/images/val
        work = Path(weights).resolve().parents[3]
        for split in ("val", "train"):
            candidate = work / "tiled" / "images" / split
            if candidate.is_dir():
                return candidate
    except Exception:
        pass
    return DEFAULT_CALIB


def letterbox_rgb(img, size, color=(114, 114, 114)):
    """Resize keeping aspect ratio and pad to a square, matching YOLO letterbox."""
    img = img.convert("RGB")
    w, h = img.size
    r = min(size / w, size / h)
    nw, nh = max(1, int(round(w * r))), max(1, int(round(h * r)))
    resized = img.resize((nw, nh), Image.BILINEAR)
    canvas = Image.new("RGB", (size, size), color)
    canvas.paste(resized, ((size - nw) // 2, (size - nh) // 2))
    return canvas


def load_calibration(calib_dir, size, max_samples):
    exts = {".jpg", ".jpeg", ".png", ".bmp", ".webp"}
    paths = sorted(p for p in Path(calib_dir).glob("*") if p.suffix.lower() in exts)
    if not paths:
        raise RuntimeError(f"No calibration images found in: {calib_dir}")
    paths = paths[:max_samples]
    samples = []
    for p in paths:
        with Image.open(p) as im:
            canvas = letterbox_rgb(im, size)
        arr = np.asarray(canvas, dtype=np.uint8)  # HWC, RGB, 0-255
        arr = np.transpose(arr, (2, 0, 1))[None, ...]  # 1x3xHxW, NCHW
        samples.append([arr])
    return samples, len(paths)


def onnx_input_size(path):
    """Return (h, w) of an ONNX model input, or None if unreadable."""
    try:
        import onnx
        m = onnx.load(str(path))
        dims = [d.dim_value for d in m.graph.input[0].type.tensor_type.shape.dim]
        if len(dims) == 4 and dims[1] == 3:
            return int(dims[2]), int(dims[3])
    except Exception:
        pass
    return None


def export_onnx(weights, imgsz, opset, out_path, simplify=False):
    from ultralytics import YOLO

    model = YOLO(str(weights))
    exported = model.export(
        format="onnx",
        imgsz=imgsz,
        opset=opset,
        simplify=bool(simplify),
        dynamic=False,
    )
    exported = Path(exported)
    if out_path and exported.resolve() != Path(out_path).resolve():
        out_path = Path(out_path)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_bytes(exported.read_bytes())
        exported = out_path
    return exported


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--weights", default=str(DEFAULT_WEIGHTS))
    ap.add_argument("--calib-dir", default="", help="calibration image dir (default: auto-detect from weights path)")
    ap.add_argument("--imgsz", type=int, default=640, help="K230 input size; must be a multiple of 32")
    ap.add_argument("--samples", type=int, default=50, help="number of calibration images")
    ap.add_argument("--opset", type=int, default=11)
    ap.add_argument("--out", default="", help="output kmodel path (default: next to best.pt)")
    ap.add_argument("--onnx-out", default="", help="output onnx path (default: next to best.pt)")
    ap.add_argument("--skip-export", action="store_true", help="reuse existing ONNX instead of exporting")
    ap.add_argument("--simplify", action="store_true",
                    help="run onnxslim simplification (can crash with 0xC0000005 on some Windows envs; off by default)")
    ap.add_argument("--re-export", action="store_true",
                    help="always re-export ONNX even if an existing ONNX already matches --imgsz")
    ap.add_argument("--swap-rb", action="store_true", help="set true if your camera input is BGR")
    ap.add_argument("--quant-type", default="uint8", choices=["uint8", "int8", "int16"])
    ap.add_argument("--w-quant-type", default="uint8", choices=["uint8", "int8", "int16"])
    args = ap.parse_args()

    weights = Path(args.weights)
    if not weights.exists():
        raise SystemExit(f"weights not found: {weights}")
    if args.imgsz % 32 != 0:
        raise SystemExit("--imgsz must be a multiple of 32 (K230 hardware requirement)")
    if args.imgsz == 320:
        print("[WARN] 320 is faster on K230; validate mAP after conversion "
              "(small objects may lose accuracy).")

    calib_dir = Path(args.calib_dir) if args.calib_dir else guess_calib_dir(weights)

    onnx_path = Path(args.onnx_out) if args.onnx_out else weights.with_suffix(".onnx")
    reuse = False
    reuse_note = ""
    if onnx_path.exists() and not args.re_export:
        if args.skip_export:
            reuse = True
        else:
            sz = onnx_input_size(onnx_path)
            if sz == (args.imgsz, args.imgsz):
                reuse = True
                reuse_note = f" (input {sz[0]}x{sz[1]})"
    if reuse:
        print(f"[1/3] Reusing ONNX{reuse_note}: {onnx_path}")
    else:
        print(f"[1/3] Exporting ONNX at imgsz={args.imgsz}, opset={args.opset}, simplify={bool(args.simplify)} ...")
        onnx_path = export_onnx(weights, args.imgsz, args.opset, onnx_path, simplify=args.simplify)
        print(f"      ONNX: {onnx_path}")

    print(f"[2/3] Loading calibration images from: {calib_dir}")
    calib, count = load_calibration(calib_dir, args.imgsz, args.samples)
    print(f"      Using {count} calibration samples, input shape = [1, 3, {args.imgsz}, {args.imgsz}]")

    try:
        import nncase
    except Exception as e:
        raise SystemExit(
            "nncase is not installed. Run:\n"
            "  pip install nncase==2.11.0\n"
            "  pip install nncase_kpu-2.11.0-py2.py3-none-win_amd64.whl\n"
            f"Import error: {e}"
        )

    compile_options = nncase.CompileOptions()
    compile_options.target = "k230"
    compile_options.preprocess = True
    compile_options.input_type = "uint8"
    compile_options.input_shape = [1, 3, args.imgsz, args.imgsz]
    compile_options.input_range = [0, 1]
    compile_options.input_layout = "NCHW"
    compile_options.swapRB = bool(args.swap_rb)
    compile_options.mean = [0, 0, 0]
    compile_options.std = [1, 1, 1]
    compile_options.letterbox_value = 114
    if hasattr(compile_options, "export_weight_range_by_channel"):
        compile_options.export_weight_range_by_channel = True

    ptq_options = nncase.PTQTensorOptions()
    ptq_options.samples_count = len(calib)
    ptq_options.calibrate_method = "Kld"
    ptq_options.quant_type = args.quant_type
    ptq_options.w_quant_type = args.w_quant_type
    ptq_options.set_tensor_data(calib)

    print("[3/3] Compiling kmodel (PTQ) ...")
    compiler = nncase.Compiler(compile_options)
    compiler.import_onnx(onnx_path.read_bytes(), nncase.ImportOptions())
    compiler.use_ptq(ptq_options)
    compiler.compile()

    kmodel_path = Path(args.out) if args.out else weights.with_suffix(".kmodel")
    kmodel_path.parent.mkdir(parents=True, exist_ok=True)
    kmodel_path.write_bytes(compiler.gencode_tobytes())
    print(f"DONE: {kmodel_path}  ({kmodel_path.stat().st_size / 1024:.1f} KB)")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        raise
