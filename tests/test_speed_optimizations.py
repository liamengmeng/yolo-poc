# -*- coding: utf-8 -*-
"""速度优化模块单元测试（零拷贝 BMP、极速空白预筛、多线程预读缓存、速度预设、TensorRT 导出脚本）。"""
import os
import sys
import tempfile
import time
import unittest

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

import export_tensorrt as TRT
import tile_postprocess as TP


class TestSpeedOptimizations(unittest.TestCase):

    def test_fast_read_bmp_bgr_24bit_and_8bit_gray_exact_match(self):
        rng = np.random.default_rng(123)
        rgb = rng.integers(0, 255, size=(137, 211, 3), dtype=np.uint8)  # 故意用非 4 的倍数宽测行对齐
        gray = rng.integers(0, 255, size=(137, 211), dtype=np.uint8)

        with tempfile.TemporaryDirectory() as td:
            p24 = os.path.join(td, "rgb24.bmp")
            p8 = os.path.join(td, "gray8.bmp")
            p_png = os.path.join(td, "not_bmp.png")
            p_pal = os.path.join(td, "color_pal8.bmp")

            Image.fromarray(rgb, mode="RGB").save(p24)
            Image.fromarray(gray, mode="L").save(p8)
            Image.fromarray(rgb, mode="RGB").save(p_png)

            # 构造非灰度调色板 8-bit BMP，确认返回 None 安全回退
            im_p = Image.fromarray(gray, mode="P")
            pal = []
            for i in range(256):
                pal.extend([255 - i, i, (i * 3) % 256])
            im_p.putpalette(pal)
            im_p.save(p_pal)

            out24 = TP.fast_read_bmp_bgr(p24)
            self.assertIsNotNone(out24)
            self.assertEqual(out24.shape, (137, 211, 3))
            np.testing.assert_array_equal(out24[:, :, ::-1], rgb)

            out8 = TP.fast_read_bmp_bgr(p8)
            self.assertIsNotNone(out8)
            self.assertEqual(out8.shape, (137, 211, 3))
            np.testing.assert_array_equal(out8[:, :, 0], gray)
            np.testing.assert_array_equal(out8[:, :, 1], gray)
            np.testing.assert_array_equal(out8[:, :, 2], gray)

            self.assertIsNone(TP.fast_read_bmp_bgr(p_png))
            self.assertIsNone(TP.fast_read_bmp_bgr(p_pal))

    def test_slice_tiles_fast_keeps_tiny_single_channel_defect_and_skips_blank(self):
        # 1280x1280 暗场图，仅在 (700, 700) 放一个 20x20 仅红色通道亮度 20 的微缺陷
        arr = np.zeros((1280, 1280, 3), dtype=np.uint8)
        arr[700:720, 700:720, 2] = 20  # BGR 的 R 通道
        xs = TP.positions(1280, 640, 512)
        ys = TP.positions(1280, 640, 512)

        all_tiles, all_coords, _, _ = TP.slice_tiles_fast(arr, xs, ys, 640, blank_filter=False)
        self.assertEqual(len(all_tiles), len(xs) * len(ys))

        kept_tiles, kept_coords, _, _ = TP.slice_tiles_fast(arr, xs, ys, 640, blank_filter=True)
        self.assertLess(len(kept_tiles), len(all_tiles))
        # 包含 (700, 700) 的切片必须全部被保留（零漏检）
        for tx, ty in all_coords:
            if tx <= 700 < tx + 640 and ty <= 700 < ty + 640:
                self.assertIn((tx, ty), kept_coords)

    def test_decode_prefetcher_cache_invalidation_and_pipeline_overlap(self):
        with tempfile.TemporaryDirectory() as td:
            paths = []
            for i in range(4):
                p = os.path.join(td, f"img_{i}.bmp")
                arr = np.full((64, 64, 3), i * 20, dtype=np.uint8)
                Image.fromarray(arr).save(p)
                paths.append(p)

            calls = {"n": 0}

            def slow_reader(path):
                calls["n"] += 1
                time.sleep(0.08)  # 模拟 80ms 解码
                return TP.fast_read_bmp_bgr(path)

            pf = TP.DecodePrefetcher(slow_reader, max_workers=2, cache_size=2)
            try:
                # 1) 模拟批量检测流水线：推理 80ms 与后台解码 80ms 并行
                t0 = time.perf_counter()
                pf.prefetch(paths[:2])
                for idx, p in enumerate(paths):
                    if idx + 1 < len(paths):
                        pf.prefetch(paths[idx + 1:idx + 3])
                    arr, hit, _ = pf.get(p)
                    self.assertEqual(arr.shape, (64, 64, 3))
                    time.sleep(0.08)  # 模拟 GPU 推理
                pipe_ms = (time.perf_counter() - t0) * 1000.0
                # 串行需 4*(80+80)=640ms；并行流水线应显著低于串行耗时
                self.assertLess(pipe_ms, 520.0, f"流水线耗时 {pipe_ms:.1f}ms 应显著低于串行 640ms")

                # 2) 重检当前图命中 LRU 缓存（零重新解码）
                prev_calls = calls["n"]
                arr_cached, hit2, wait2 = pf.get(paths[-1])
                self.assertTrue(hit2)
                self.assertEqual(calls["n"], prev_calls)
                self.assertLess(wait2, 15.0)

                # 3) 文件修改后自动失效（绝不返回旧图）
                time.sleep(0.02)
                Image.fromarray(np.full((64, 64, 3), 210, dtype=np.uint8)).save(paths[-1])
                os.utime(paths[-1], None)
                arr_new, hit3, _ = pf.get(paths[-1])
                self.assertFalse(hit3)
                self.assertEqual(int(arr_new[0, 0, 0]), 210)
            finally:
                pf.close()

    def test_speed_presets_zero_regression_default(self):
        bal = TP.resolve_speed_preset(None)
        self.assertEqual(bal["name"], "balanced")
        self.assertEqual(bal["batch_size"], 16)
        self.assertFalse(bal["blank_filter"])
        self.assertIsNone(bal["tta"])
        self.assertFalse(bal["consensus_boost"])
        self.assertEqual(bal["merge_mode"], "nms")

        fast = TP.resolve_speed_preset("极速")
        self.assertEqual(fast["name"], "fast")
        self.assertEqual(fast["batch_size"], 32)
        self.assertTrue(fast["blank_filter"])

        rec = TP.resolve_speed_preset("高召回")
        self.assertEqual(rec["name"], "recall")
        self.assertEqual(rec["merge_mode"], "wbf")
        self.assertEqual(rec["tta"], "h")
        self.assertTrue(rec["consensus_boost"])

    def test_export_tensorrt_defaults_and_parser(self):
        w = TRT.resolve_default_weights(None)
        self.assertTrue(w.endswith("best.pt"))
        # 若仓库自带 weights/best.pt 且无 runs/poc/weights/best.pt，应自动兜底到 weights/best.pt
        if not os.path.isfile(TRT.DEFAULT_WEIGHTS) and os.path.isfile(TRT.FALLBACK_WEIGHTS):
            self.assertEqual(w, TRT.FALLBACK_WEIGHTS)

        ap = TRT.build_parser()
        args = ap.parse_args(["--batch", "32", "--deploy", "--verify", "--auto-install", "--check-only"])
        self.assertEqual(args.batch, 32)
        self.assertTrue(args.deploy)
        self.assertTrue(args.verify)
        self.assertTrue(args.auto_install)
        self.assertTrue(args.check_only)


if __name__ == "__main__":
    unittest.main()
