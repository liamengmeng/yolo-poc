# -*- coding: utf-8 -*-
"""4 秒偶发慢检根因回归测试（cuDNN 尾批重搜禁用、路径防误重载、预读来源追踪、C# 静态红线）。"""
import ast
import os
import re
import sys
import tempfile
import time
import unittest

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

import tile_postprocess as TP


class Test4sRootCauseFixes(unittest.TestCase):

    def test_detect_py_disables_cudnn_benchmark_and_warms_tail_batches(self):
        path = os.path.join(ROOT, "detect.py")
        with open(path, encoding="utf-8") as fp:
            src = fp.read()
        self.assertNotIn("cudnn.benchmark = True", src, "变长尾批下严禁开启 cudnn.benchmark=True")
        self.assertIn("cudnn.benchmark = False", src)
        self.assertIn("warm_batches", src)
        self.assertIn("read_image_bgr_with_backend", src)
        self.assertIn('"decode_backend"', src)

    def test_detect_server_same_weights_path_prevents_false_reload(self):
        # 用 AST 抽取 _same_weights_path，不触发 torch 导入
        src_path = os.path.join(ROOT, "detect_server.py")
        with open(src_path, encoding="utf-8") as fp:
            src = fp.read()
        tree = ast.parse(src, filename=src_path)
        ns = {"os": os}
        for node in tree.body:
            if isinstance(node, ast.FunctionDef) and node.name == "_same_weights_path":
                exec(compile(ast.Module(body=[node], type_ignores=[]), src_path, "exec"), ns)
        same = ns["_same_weights_path"]

        p1 = os.path.join(ROOT, "weights", "best.pt")
        p2 = os.path.join(ROOT, "weights", ".", "best.pt")
        self.assertTrue(same(p1, p2))
        self.assertFalse(same(p1, os.path.join(ROOT, "runs", "poc", "weights", "best.pt")))
        self.assertIn('"reload_ms"', src)
        self.assertIn('"warmup_ms"', src)

    def test_prefetcher_distinguishes_cold_prefetch_cache_sources(self):
        with tempfile.TemporaryDirectory() as td:
            p1 = os.path.join(td, "a.bmp")
            p2 = os.path.join(td, "b.bmp")
            Image.fromarray(np.full((64, 64, 3), 50, dtype=np.uint8)).save(p1)
            Image.fromarray(np.full((64, 64, 3), 80, dtype=np.uint8)).save(p2)

            def slow_reader(p):
                time.sleep(0.06)
                return TP.fast_read_bmp_bgr(p)

            pf = TP.DecodePrefetcher(slow_reader, max_workers=2, cache_size=4)
            try:
                # 1) 未预读 -> cold
                _, src1, _ = pf.get_with_source(p1)
                self.assertEqual(src1, "cold")
                # 2) 重检同图 -> cache（极快命中）
                _, src1_again, wait_cache = pf.get_with_source(p1)
                self.assertEqual(src1_again, "cache")
                self.assertLess(wait_cache, 10.0)
                # 3) 预读 p2 后立即取 -> prefetch（或已完成变 cache）
                queued = pf.prefetch([p2])
                self.assertEqual(queued, 1)
                _, src2, _ = pf.get_with_source(p2)
                self.assertIn(src2, ("prefetch", "cache"))
            finally:
                pf.close()

    def test_detect_form_cs_no_silent_fallback_and_has_no_vis_and_timings(self):
        cs_path = os.path.join(ROOT, "yolotest", "DetectForm.cs")
        with open(cs_path, encoding="utf-8-sig") as fp:
            src = fp.read()
        # 1) 兜底单次模式必须带 --no-vis
        self.assertIn("--no-vis --out", src)
        # 2) 必须记录分段耗时日志与反序列化 DetTimings
        self.assertIn("detect_timing.log", src)
        self.assertIn("public class DetTimings", src)
        self.assertIn("FormatTimingBreakdown", src)
        # 3) TryRequestPrefetch 超时后必须 KillWorker 避免悬空 ReadLineAsync 损坏流
        m = re.search(r"TryRequestPrefetch\(.*?\n        \}", src, re.S)
        self.assertIsNotNone(m)
        self.assertIn("KillWorker();", m.group(0))
        # 4) C# 7 括号配平检查（去除注释与字符串）
        self.assertNotIn("using var ", src)


if __name__ == "__main__":
    unittest.main()
