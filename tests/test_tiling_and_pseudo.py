# -*- coding: utf-8 -*-
"""切片训练数据集、验证集隔离、暗场增强预设与伪标签合并规则单元测试。"""
import os
import sys
import tempfile
import unittest

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

import auto_pseudo_label as APL
import tiling as T


class TestTilingAndPseudoLabel(unittest.TestCase):

    def test_tile_dataset_exact_clip_and_hard_neg_boost(self):
        with tempfile.TemporaryDirectory() as td:
            img_dir = os.path.join(td, "images")
            lbl_dir = os.path.join(td, "labels")
            os.makedirs(img_dir)
            os.makedirs(lbl_dir)

            # 构造 1280x1280 暗场模拟图：中央竖向光纤带 x∈[480, 800] 有明显纹理，两侧纯黑
            rng = np.random.default_rng(7)
            for name, has_defect in (("def01", True), ("norm01", False)):
                arr = np.zeros((1280, 1280, 3), dtype=np.uint8)
                arr[:, 480:800, :] = rng.integers(45, 130, size=(1280, 320, 3), dtype=np.uint8)
                Image.fromarray(arr).save(os.path.join(img_dir, name + ".png"))
                with open(os.path.join(lbl_dir, name + ".txt"), "w", encoding="utf-8") as fp:
                    if has_defect:
                        # 故意放在 tx=512 左边界跨越处：x∈[492, 552], y∈[200, 240]
                        cx = (492 + 552) / 2.0 / 1280.0
                        cy = (200 + 240) / 2.0 / 1280.0
                        bw = 60.0 / 1280.0
                        bh = 40.0 / 1280.0
                        fp.write(f"0 {cx:.6f} {cy:.6f} {bw:.6f} {bh:.6f}\n")

            out_dir = os.path.join(td, "tiled")
            stats = T.tile_dataset(
                img_dir, lbl_dir, out_dir, ["class0"],
                tile=640, overlap=128, neg_keep=0.06, normal_neg_keep=0.35,
                hard_neg_boost=True, val_images=[], seed=42,
            )
            self.assertGreater(stats["pos"], 0)
            self.assertGreater(stats["hard_neg"], 0)

            # 校验 tx=512, ty=0 切片里被左裁切的框坐标完全精确（宽=40px，而非旧 Bug 的 60px）
            lbl_tile = os.path.join(out_dir, "labels", "train", "def01_x512_y0.txt")
            self.assertTrue(os.path.isfile(lbl_tile))
            with open(lbl_tile, encoding="utf-8") as fp:
                parts = fp.readline().split()
            self.assertEqual(int(parts[0]), 0)
            cx_px = float(parts[1]) * 640.0
            w_px = float(parts[3]) * 640.0
            self.assertAlmostEqual(w_px, 40.0, places=2)
            self.assertAlmostEqual(cx_px, 20.0, places=2)

    def test_split_by_manual_never_leaks_val_into_train(self):
        with tempfile.TemporaryDirectory() as td:
            img_dir = os.path.join(td, "images")
            lbl_dir = os.path.join(td, "labels")
            os.makedirs(img_dir)
            os.makedirs(lbl_dir)
            for name in ("m1", "m2", "p1", "p2", "p3"):
                Image.new("RGB", (64, 64)).save(os.path.join(img_dir, name + ".png"))
                with open(os.path.join(lbl_dir, name + ".txt"), "w", encoding="utf-8") as fp:
                    fp.write("0 0.5 0.5 0.1 0.1\n")

            pair = T.split_by_manual(lbl_dir, img_dir, ["m1", "m2"])
            self.assertIsNotNone(pair)
            train_imgs, val_imgs = pair
            self.assertEqual(val_imgs, ["m1", "m2"])
            self.assertEqual(train_imgs, ["p1", "p2", "p3"])
            self.assertEqual(set(train_imgs) & set(val_imgs), set())

    def test_read_boxes_handles_utf8_bom_and_bad_lines(self):
        with tempfile.TemporaryDirectory() as td:
            p = os.path.join(td, "bom.txt")
            with open(p, "w", encoding="utf-8-sig") as fp:
                fp.write("0 0.5 0.5 0.1 0.2\n")
                fp.write("bad line here\n")
                fp.write("0 0.1 0.1 0.0 0.1\n")  # 宽为 0 忽略
            boxes = T.read_boxes(p, 1000, 1000)
            self.assertEqual(len(boxes), 1)
            self.assertEqual(boxes[0][0], 0)

    def test_merge_for_training_manual_priority_and_incremental_idempotent(self):
        with tempfile.TemporaryDirectory() as td:
            manual_dir = os.path.join(td, "manual")
            pseudo1 = os.path.join(td, "pseudo1")
            pseudo2 = os.path.join(td, "pseudo2")
            merged = os.path.join(td, "merged")
            for d in (manual_dir, pseudo1, pseudo2):
                os.makedirs(d)

            with open(os.path.join(manual_dir, "classes.txt"), "w", encoding="utf-8") as fp:
                fp.write("class0\n")
            with open(os.path.join(manual_dir, "a.txt"), "w", encoding="utf-8") as fp:
                fp.write("0 0.1 0.1 0.1 0.1\n")
            # 伪标签目录包含同名 a.txt（绝不可覆盖人工）以及新图 b.txt
            with open(os.path.join(pseudo1, "a.txt"), "w", encoding="utf-8") as fp:
                fp.write("0 0.9 0.9 0.2 0.2\n")
            with open(os.path.join(pseudo1, "b.txt"), "w", encoding="utf-8") as fp:
                fp.write("0 0.3 0.3 0.1 0.1\n")

            man1, pse1, _ = APL.merge_for_training(manual_dir, pseudo1, merged)
            self.assertEqual(man1, ["a"])
            self.assertEqual(pse1, ["b"])
            with open(os.path.join(merged, "a.txt"), encoding="utf-8") as fp:
                self.assertIn("0.1 0.1", fp.read())

            # 第二轮增量合并：labeled_dir == merged，新增 c.txt，绝不可把 b.txt 误登记进 _人工标注.txt
            with open(os.path.join(pseudo2, "c.txt"), "w", encoding="utf-8") as fp:
                fp.write("")  # 空标签正常图
            man2, pse2, existing = APL.merge_for_training(merged, pseudo2, merged)
            self.assertEqual(man2, ["a"])
            self.assertEqual(pse2, ["c"])
            self.assertEqual(existing, 2)
            with open(os.path.join(merged, "_人工标注.txt"), encoding="utf-8") as fp:
                self.assertEqual([ln.strip() for ln in fp if ln.strip()], ["a"])

            # 幂等重跑
            man3, pse3, _ = APL.merge_for_training(merged, pseudo2, merged)
            self.assertEqual(man3, ["a"])
            self.assertEqual(pse3, [])

    def test_classify_review_priority(self):
        self.assertIn("空标签", APL.classify_review_priority([]))
        self.assertIn("框数偏多", APL.classify_review_priority([[0, 0, 10, 10, 0.8, 0]] * 16, max_boxes_warn=15))
        self.assertIn("低置信", APL.classify_review_priority([[0, 0, 10, 10, 0.42, 0]]))
        self.assertEqual(APL.classify_review_priority([[0, 0, 10, 10, 0.88, 0]]), "高置信")

    def test_train_server_darkfield_augment_defaults(self):
        # 直接解析 resolve_hparams 源码避免导入 train_server 重定向 stdout
        import ast
        src_path = os.path.join(ROOT, "train_server.py")
        with open(src_path, encoding="utf-8") as fp:
            src = fp.read()
        tree = ast.parse(src, filename=src_path)
        ns = {}
        wanted = {"_DARKFIELD_AUG_DEFAULTS", "_get_float", "_get_int", "_get_bool", "resolve_hparams"}
        for node in tree.body:
            if isinstance(node, ast.Assign):
                for tgt in node.targets:
                    if isinstance(tgt, ast.Name) and tgt.id in wanted:
                        exec(compile(ast.Module(body=[node], type_ignores=[]), src_path, "exec"), ns)
            elif isinstance(node, ast.FunctionDef) and node.name in wanted:
                exec(compile(ast.Module(body=[node], type_ignores=[]), src_path, "exec"), ns)
        resolve_hparams = ns["resolve_hparams"]

        hp_default = resolve_hparams({})
        self.assertEqual(hp_default["erasing"], 0.0)
        self.assertEqual(hp_default["flipud"], 0.5)
        self.assertEqual(hp_default["hsv_h"], 0.0)
        self.assertEqual(hp_default["scale"], 0.3)

        hp_override = resolve_hparams({"erasing": 0.2, "flipud": 0.0})
        self.assertEqual(hp_override["erasing"], 0.2)
        self.assertEqual(hp_override["flipud"], 0.0)

        hp_raw = resolve_hparams({"augment_preset": "ultralytics"})
        self.assertNotIn("erasing", hp_raw)


if __name__ == "__main__":
    unittest.main()
