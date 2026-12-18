# -*- coding: utf-8 -*-
"""跨切片几何与检测后处理单元测试（不依赖 torch/cv2/GPU，全平台可跑）。"""
import os
import sys
import unittest

import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

import tile_postprocess as TP
import tiling as T


class TestTileGeometryAndPostprocess(unittest.TestCase):

    def test_positions_handles_small_and_standard_images(self):
        self.assertEqual(TP.positions(300, tile=640, stride=512), [0])
        self.assertEqual(TP.positions(640, tile=640, stride=512), [0])
        pos = TP.positions(5120, tile=640, stride=512)
        self.assertEqual(pos[0], 0)
        self.assertEqual(pos[-1], 5120 - 640)
        self.assertEqual(len(pos), 10)  # 10x10 = 100 tiles

    def test_clip_box_to_tile_fixes_left_top_shift_bug(self):
        # 复现旧 tiling.py 经典偏移案例：tx=512, 框从 x=492 宽 60（右边界 552，中心 522 在块内）
        # 真实可见区域为 [512, 552]，切片内局部 x 应为 [0, 40]，中心 20/640，宽 40/640
        res = TP.clip_box_to_tile(bx=492.0, by=500.0, bw=60.0, bh=40.0, tx=512, ty=512, tile=640)
        self.assertIsNotNone(res)
        ncx, ncy, nw, nh, vis = res
        self.assertAlmostEqual(nw * 640.0, 40.0, places=5)
        self.assertAlmostEqual(ncx * 640.0, 20.0, places=5)
        self.assertAlmostEqual(nh * 640.0, 28.0, places=5)
        self.assertAlmostEqual(ncy * 640.0, 14.0, places=5)
        self.assertAlmostEqual(vis, (40.0 * 28.0) / (60.0 * 40.0), places=5)

    def test_clip_box_exact_zero_error_on_real_dataset_snapshot(self):
        lbl_dir = os.path.join(ROOT, "dataset", "标注")
        if not os.path.isdir(lbl_dir):
            self.skipTest("dataset/标注 不存在")
        W = H = 5120
        xs, ys = TP.positions(W, 640, 512), TP.positions(H, 640, 512)
        checked = 0
        for fn in sorted(os.listdir(lbl_dir)):
            if not T.is_label_file(fn) or "_冲突_" in fn:
                continue
            boxes = T.read_boxes(os.path.join(lbl_dir, fn), W, H)
            for ty in ys:
                for tx in xs:
                    for _, bx, by, bw, bh in boxes:
                        cxp, cyp = bx + bw / 2.0, by + bh / 2.0
                        if tx <= cxp < tx + 640 and ty <= cyp < ty + 640:
                            ncx, ncy, nw, nh, _ = TP.clip_box_to_tile(bx, by, bw, bh, tx, ty, 640)
                            gx1, gy1 = max(bx, tx), max(by, ty)
                            gx2, gy2 = min(bx + bw, tx + 640), min(by + bh, ty + 640)
                            self.assertAlmostEqual(tx + (ncx - nw / 2.0) * 640, gx1, places=5)
                            self.assertAlmostEqual(ty + (ncy - nh / 2.0) * 640, gy1, places=5)
                            self.assertAlmostEqual(tx + (ncx + nw / 2.0) * 640, gx2, places=5)
                            self.assertAlmostEqual(ty + (ncy + nh / 2.0) * 640, gy2, places=5)
                            checked += 1
        self.assertGreater(checked, 1000)

    def test_per_class_nms_does_not_suppress_different_classes(self):
        preds = [
            (100, 100, 150, 150, 0.90, 0),
            (102, 102, 152, 152, 0.85, 1),
        ]
        merged = TP.merge_tile_detections(preds, 1000, 1000, iou_thr=0.5)
        self.assertEqual(len(merged), 2)
        self.assertEqual({m[5] for m in merged}, {0, 1})

    def test_clamp_and_drop_degenerate_boxes(self):
        preds = [
            (-10, -5, 50, 40, 0.80, 0),
            (100, 100, 100.2, 120, 0.90, 0),  # 宽度 < 1px 应丢弃
            (980, 990, 1050, 1020, 0.75, 0),
        ]
        merged = TP.merge_tile_detections(preds, 1000, 1000)
        self.assertEqual(len(merged), 2)
        self.assertEqual(merged[0][:2], [0.0, 0.0])
        self.assertEqual(merged[1][2:4], [1000.0, 1000.0])

    def test_truncated_border_box_never_beats_complete_interior_box(self):
        # 场景：真实缺陷 [590, 200, 680, 240]
        # 切片 A (tx=0, tw=640) 检出截断半框 [590, 200, 640, 240]，且置信度高达 0.92
        # 切片 B (tx=512, tw=640) 检出完整内部框 [590, 200, 680, 240]，置信度 0.62
        # 旧 NMS 会让高分半框反杀完整框或双框共存；新逻辑必须输出完整框且保留最高分
        preds = [
            (590, 200, 640, 240, 0.92, 0, 0, 0, 640, 640, "orig"),
            (590, 200, 680, 240, 0.62, 0, 512, 0, 640, 640, "orig"),
        ]
        for mode in ("nms", "wbf"):
            merged = TP.merge_tile_detections(preds, 5120, 5120, iou_thr=0.5, ios_thr=0.75, merge_mode=mode)
            self.assertEqual(len(merged), 1, f"mode={mode} should merge to 1 box")
            self.assertAlmostEqual(merged[0][0], 590.0, places=2)
            self.assertAlmostEqual(merged[0][2], 680.0, places=2)
            self.assertAlmostEqual(merged[0][4], 0.92, places=3)

    def test_edge_only_detection_still_survives_zero_recall_loss(self):
        # 若邻块漏检，切边单框仍以原始真实置信度保留（绝不因 edge_penalty 掉召回）
        preds = [(590, 200, 640, 240, 0.42, 0, 0, 0, 640, 640, "orig")]
        merged = TP.merge_tile_detections(preds, 5120, 5120, conf=0.40)
        self.assertEqual(len(merged), 1)
        self.assertAlmostEqual(merged[0][4], 0.42, places=4)

    def test_long_cross_edge_defect_stitching(self):
        # 长度 250px > 128px 重叠宽的长条缺陷 [450, 200, 700, 240]，两块均被截断
        preds = [
            (450, 200, 640, 240, 0.72, 0, 0, 0, 640, 640, "orig"),
            (512, 200, 700, 240, 0.78, 0, 512, 0, 640, 640, "orig"),
        ]
        merged = TP.merge_tile_detections(preds, 5120, 5120, stitch_edge=True)
        self.assertEqual(len(merged), 1)
        self.assertAlmostEqual(merged[0][0], 450.0, places=2)
        self.assertAlmostEqual(merged[0][2], 700.0, places=2)
        self.assertAlmostEqual(merged[0][4], 0.78, places=3)

    def test_ios_removes_pseudo_nested_duplicates_with_zero_manual_loss(self):
        lbl_dir = os.path.join(ROOT, "dataset", "标注")
        man_file = os.path.join(lbl_dir, "_人工标注.txt")
        if not os.path.isfile(man_file):
            self.skipTest("dataset/标注/_人工标注.txt 不存在")
        with open(man_file, encoding="utf-8") as f:
            man = {ln.strip() for ln in f if ln.strip()}
        W = H = 5120
        man_in = man_out = pse_in = pse_out = 0
        for fn in sorted(os.listdir(lbl_dir)):
            if not T.is_label_file(fn) or "_冲突_" in fn:
                continue
            boxes = T.read_boxes(os.path.join(lbl_dir, fn), W, H)
            raw = [(bx, by, bx + bw, by + bh, 0.8 - i * 1e-4, cls) for i, (cls, bx, by, bw, bh) in enumerate(boxes)]
            out = TP.merge_tile_detections(raw, W, H, iou_thr=0.5, ios_thr=0.75, stitch_edge=False)
            if fn[:-4] in man:
                man_in += len(raw)
                man_out += len(out)
            else:
                pse_in += len(raw)
                pse_out += len(out)
        self.assertEqual(man_in, man_out, "人工真值图绝不能有误抑制")
        self.assertGreater(pse_in - pse_out, 50, "应清除伪标签里的大量嵌套重复框")

    def test_roi_box_level_filtering(self):
        # ROI: x in [0.35, 0.65], y in [0.20, 0.80] on 1000x1000
        preds = [
            (480, 480, 520, 520, 0.80, 0),  # 中心在 ROI 内 -> 保留
            (100, 100, 160, 160, 0.95, 0),  # 完全在 ROI 外（光纤端面/底座误报）-> 剔除
            (320, 480, 360, 520, 0.85, 0),  # 中心 x=340 < 350 -> center 模式剔除
        ]
        kept = TP.merge_tile_detections(preds, 1000, 1000, roi=[0.35, 0.20, 0.65, 0.80], roi_strict=True)
        self.assertEqual(len(kept), 1)
        self.assertAlmostEqual(kept[0][0], 480.0)

    def test_per_class_conf_and_consensus_boost(self):
        # 按类阈值：class 0 需 >= 0.45，class 1 只需 >= 0.25
        preds = [
            (100, 100, 130, 130, 0.40, 0, 0, 0, 640, 640, "orig"),
            (200, 200, 230, 230, 0.30, 1, 0, 0, 640, 640, "orig"),
        ]
        out = TP.merge_tile_detections(preds, 1000, 1000, conf=0.45, class_conf="1:0.25")
        self.assertEqual(len(out), 1)
        self.assertEqual(out[0][5], 1)

        # 跨切片共识召回：同一个弱缺陷在两块不同切片分别检出 0.34 与 0.33（均低于 0.40）
        # 单块孤立噪声 0.34 不应被拯救，两块共识目标应被拯救！
        preds_cons = [
            (540, 200, 580, 240, 0.34, 0, 0, 0, 640, 640, "orig"),
            (541, 201, 581, 239, 0.33, 0, 512, 0, 640, 640, "orig"),
            (100, 100, 130, 130, 0.34, 0, 0, 0, 640, 640, "orig"),  # 单块孤立噪声
        ]
        rescued = TP.merge_tile_detections(preds_cons, 5120, 5120, conf=0.40, consensus_boost=True)
        self.assertEqual(len(rescued), 1)
        self.assertGreaterEqual(rescued[0][4], 0.40)
        self.assertAlmostEqual(rescued[0][0], 540.0, delta=2.0)

    def test_tta_flip_unflip_roundtrip(self):
        tile = np.arange(64 * 64 * 3, dtype=np.uint8).reshape(64, 64, 3)
        for view in ("orig", "h", "v"):
            ft = TP.flip_tile(tile, view)
            self.assertEqual(ft.shape, tile.shape)
            # 模拟框 [10, 15, 25, 35] 翻转后再逆变换必须完全还原
            x1, y1, x2, y2 = 10.0, 15.0, 25.0, 35.0
            fx1, fy1, fx2, fy2 = TP.unflip_box_in_tile(x1, y1, x2, y2, 64, 64, view)
            rx1, ry1, rx2, ry2 = TP.unflip_box_in_tile(fx1, fy1, fx2, fy2, 64, 64, view)
            self.assertEqual((rx1, ry1, rx2, ry2), (x1, y1, x2, y2))


if __name__ == "__main__":
    unittest.main()
