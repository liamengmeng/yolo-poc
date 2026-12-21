# -*- coding: utf-8 -*-
"""推理段 4473ms 根因修复回归测试（定形分桶、直连 GPU 路径与回退、细粒度埋点、C#7 静态检查）。"""
import ast
import os
import re
import sys
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

import tile_postprocess as TP


def _strip_cs_strings_and_comments(src):
    """剥离 C# 注释、逐字字符串、普通字符串与字符字面量，供静态语法与括号配平检查。"""
    pattern = re.compile(
        r"//[^\n]*|/\*.*?\*/|@\"(?:\"\"|[^\"])*\"|\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'",
        re.S,
    )
    return pattern.sub(" ", src)


class TestInferPipelineFixes(unittest.TestCase):

    def test_plan_fixed_batches_covers_all_counts_within_warm_buckets(self):
        self.assertEqual(TP.plan_fixed_batches(0), [])
        self.assertEqual(TP.format_batch_plan([]), "0")

        # 56 块（用户截图实测块数）：16×3 + 8，零填充且 100% 命中预热桶 {4, 8, 16}
        p56 = TP.plan_fixed_batches(56, max_batch=16)
        self.assertEqual(p56, [(0, 16, 16), (16, 16, 16), (32, 16, 16), (48, 8, 8)])
        self.assertEqual(TP.format_batch_plan(p56), "16×3+8")

        # 100 块（5120×5120 全图）：16×6 + 4，零填充
        p100 = TP.plan_fixed_batches(100, max_batch=16)
        self.assertEqual(TP.format_batch_plan(p100), "16×6+4")

        # 53 块（非整除随机尾批）：末批 5 向上对齐到预热桶 8，仅填 3 块
        p53 = TP.plan_fixed_batches(53, max_batch=16)
        self.assertEqual(p53[-1], (48, 5, 8))
        self.assertEqual(TP.format_batch_plan(p53), "16×3+5(→8)")

        # 1..128 任意块数全覆盖校验
        allowed = set(TP.DEFAULT_WARM_BUCKETS)
        for n in range(1, 129):
            plan = TP.plan_fixed_batches(n, max_batch=16)
            self.assertGreater(len(plan), 0)
            cursor = 0
            for start, valid, pad_b in plan:
                self.assertEqual(start, cursor)
                self.assertGreater(valid, 0)
                self.assertLessEqual(valid, pad_b)
                self.assertIn(pad_b, allowed, f"n={n} 出现未预热批次大小 {pad_b}")
                cursor += valid
            self.assertEqual(cursor, n)

    def test_fast_preset_aligns_with_warm_buckets(self):
        fast = TP.resolve_speed_preset("fast")
        bal = TP.resolve_speed_preset("balanced")
        self.assertEqual(fast["batch_size"], 16)
        self.assertLessEqual(fast["batch_size"], max(TP.DEFAULT_WARM_BUCKETS))
        self.assertEqual(bal["batch_size"], 16)
        self.assertNotIn("batch=32", fast["label"])

    def test_detect_py_fast_gpu_and_substage_timings_structure(self):
        path = os.path.join(ROOT, "detect.py")
        with open(path, encoding="utf-8") as fp:
            src = fp.read()
        tree = ast.parse(src, filename=path)
        fn_names = {n.name for n in tree.body if isinstance(n, ast.FunctionDef)}
        for expected in ("_fast_pt_batch_forward", "_inspect_runtime", "_can_use_fast_pt", "_get_nms_fn", "warmup_model"):
            self.assertIn(expected, fn_names)

        # Ultralytics 8.3/8.4 NMS 兼容导入
        self.assertIn("ultralytics.utils.nms", src)
        self.assertIn("ultralytics.utils.ops", src)
        # 显存与真实 FP16 运行时校验
        self.assertIn("mem_get_info", src)
        self.assertIn("actual_device", src)
        self.assertIn("actual_fp16", src)
        # 细分子段键名全部就位
        for key in ('"prep_ms"', '"fwd_ms"', '"post_ms"', '"d2h_ms"', '"batches"', '"infer_path"',
                    '"vram_used_mb"', '"vram_free_mb"', '"vram_total_mb"'):
            self.assertIn(key, src)
        # 启动预热覆盖 {16, 8, 4} 且不开启 cudnn.benchmark=True
        self.assertIn("(16, 8, 4)", src)
        self.assertNotIn("cudnn.benchmark = True", src)
        # detect_one 的 fallback model.predict 外层不应再多套 inference_mode
        m_fb = re.search(r"if not use_fast_pt:(.*?)cuda_sync\(device\)", src, re.S)
        self.assertIsNotNone(m_fb)
        self.assertNotIn("inference_mode", m_fb.group(1))

        # 用 AST 抽取 format_timing_line 实跑新旧两版 timings 字典，确认无 KeyError 或格式错误
        ns = {}
        for node in tree.body:
            if isinstance(node, ast.FunctionDef) and node.name == "format_timing_line":
                exec(compile(ast.Module(body=[node], type_ignores=[]), path, "exec"), ns)
        fmt = ns["format_timing_line"]
        line_new = fmt({
            "total_ms": 210.5, "decode_ms": 0.0, "decode_backend": "cache",
            "filter_ms": 12.1, "tile_ms": 18.4, "infer_ms": 175.0,
            "prep_ms": 8.2, "fwd_ms": 160.3, "post_ms": 5.1, "d2h_ms": 1.2,
            "infer_path": "fast_gpu", "batches": "16×3+8",
            "nms_ms": 0.3, "vis_ms": 0.0, "tiles_run": 56, "tiles_total": 100,
            "actual_device": "cuda:0", "actual_fp16": True,
        })
        self.assertIn("fwd=160.3", line_new)
        self.assertIn("via=fast_gpu", line_new)
        self.assertIn("b=16×3+8", line_new)
        self.assertIn("cuda:0/FP16", line_new)

        line_legacy = fmt({
            "total_ms": 815.0, "decode_ms": 574.0, "cache_hit": False,
            "filter_ms": 0.0, "tile_ms": 35.0, "infer_ms": 200.0,
            "nms_ms": 0.2, "vis_ms": 0.0, "tiles_run": 100, "tiles_total": 100,
            "device": "GPU", "fp16": True,
        })
        self.assertIn("infer=200.0", line_legacy)
        self.assertIn("GPU/FP16", line_legacy)

    def test_detect_server_ready_reports_runtime_health(self):
        path = os.path.join(ROOT, "detect_server.py")
        with open(path, encoding="utf-8") as fp:
            src = fp.read()
        for key in ('"actual_device"', '"actual_fp16"', '"fast_gpu"', '"vram_free_mb"', '"vram_total_mb"'):
            self.assertIn(key, src)

    def test_detect_form_cs_substage_display_and_csharp7_hygiene(self):
        cs_path = os.path.join(ROOT, "yolotest", "DetectForm.cs")
        with open(cs_path, encoding="utf-8-sig") as fp:
            src = fp.read()

        # 不再残留旧的 batch=32 文案
        self.assertNotIn("batch=32", src)

        # DetTimings 字段与 Python 端对齐
        for field in ("prep_ms", "fwd_ms", "post_ms", "d2h_ms", "batches", "infer_path",
                      "actual_device", "actual_fp16", "vram_used_mb", "vram_free_mb", "vram_total_mb"):
            self.assertIn(field, src)

        # 状态栏细分子段 + 异常亮灯 + 启动就绪日志
        for token in ("预处理{0:F0}ms", "前向{0:F0}ms", "后处理{0:F0}ms",
                      "⚠实际CPU", "GPU/⚠FP32", "⚠显存余{0}MB", "调度{0:F0}ms", "服务就绪"):
            self.assertIn(token, src)

        # C# 7 静态红线与括号配平
        clean = _strip_cs_strings_and_comments(src)
        self.assertNotIn("using var ", clean)
        self.assertIsNone(re.search(r"\bnew\s*\(", clean), "C# 7 不支持 target-typed new()")
        self.assertEqual(clean.count("{"), clean.count("}"), "花括号数量不配平")
        self.assertEqual(clean.count("("), clean.count(")"), "圆括号数量不配平")
        self.assertEqual(clean.count("["), clean.count("]"), "方括号数量不配平")

    def test_btn_redetect_all_wiring_state_machine_and_finally_recovery(self):
        designer_path = os.path.join(ROOT, "yolotest", "DetectForm.Designer.cs")
        cs_path = os.path.join(ROOT, "yolotest", "DetectForm.cs")
        with open(designer_path, encoding="utf-8-sig") as fp:
            designer = fp.read()
        with open(cs_path, encoding="utf-8-sig") as fp:
            cs = fp.read()

        # 1) Designer 事件绑定完整存在，未丢失或被覆盖
        self.assertIn("this.btnRedetectAll.Click += new System.EventHandler(this.btnRedetectAll_Click);", designer)
        self.assertIn("this.cardTop.Controls.Add(this.btnRedetectAll);", designer)

        # 2) UpdateActionButtons: 检测中禁用，空闲态必须恢复 Enabled=true（绝不因全 Pending/全保护/无图静默禁用）
        m_upd = re.search(r"private void UpdateActionButtons\(\)(.*?)\n        // ---- 批量流式检测", cs, re.S)
        self.assertIsNotNone(m_upd)
        upd_body = m_upd.group(1)
        self.assertIn("btnRedetectAll.Enabled = false;", upd_body)
        self.assertIn("btnRedetectAll.Enabled = true;", upd_body)
        self.assertNotIn("btnRedetectAll.Enabled = anyRedetectable;", upd_body)
        self.assertNotIn("btnRedetectAll.Enabled = _items.Any(", upd_body)

        # 3) btnRedetectAll_Click / TriggerRedetectAll: 全部强制重检（含已标注/混合），确认默认按钮必须为 Button1（确定）
        self.assertIn("private void btnRedetectAll_Click(object sender, EventArgs e)", cs)
        self.assertIn("TriggerRedetectAll();", cs)
        m_trig = re.search(r"private void TriggerRedetectAll\(\)(.*?)\n        private void btnRedetectCurrent_Click", cs, re.S)
        self.assertIsNotNone(m_trig)
        trig_body = m_trig.group(1)
        self.assertIn("MessageBoxDefaultButton.Button1", trig_body)
        self.assertNotIn("MessageBoxDefaultButton.Button2", trig_body)
        self.assertIn("viewer.CancelActiveEdit();", trig_body)
        self.assertIn("StartBatchDetect(true);", trig_body)
        self.assertNotIn("StartBatchDetect(true, -1, false)", trig_body)
        self.assertIn("不会删除、也不会覆写", trig_body)
        self.assertIn("自动还原为原标注快照", trig_body)

        # 3b) StartBatchDetect 中 redetectAll 分支必须 targets == 全部（0.._items.Count-1），严禁因 IsAnnotationProtected continue 跳过
        m_redet = re.search(r"else if \(redetectAll\)\s*\{(.*?)\n            \}\s*\n            else\s*\{", cs, re.S)
        self.assertIsNotNone(m_redet, "未找到 StartBatchDetect 的 redetectAll 分支")
        redet_body = m_redet.group(1)
        self.assertNotIn("continue;", redet_body, "redetectAll 严禁跳过已标注/受保护图")
        self.assertNotIn("protectedSkipped", redet_body, "redetectAll 不应计入 protectedSkipped")
        self.assertIn("protectedSnapshots[i] = CaptureItemSnapshot(_items[i]);", redet_body)
        self.assertIn("_items[i].HasSavedLabel = false;", redet_body)
        self.assertIn("_items[i].AnnotationsModified = false;", redet_body)
        self.assertIn("_items[i].MarkedAsNormal = false;", redet_body)
        self.assertIn("targets.Add(i);", redet_body)

        # 3c) 三按钮语义隔离：「开始检测」保持只检待检（else 分支仍按 NeedsDetect 跳过已标注），「重检当前图」不变
        m_else = re.search(r"else if \(redetectAll\)\s*\{.*?\n            \}\s*\n            else\s*\{(.*?)\n            \}", cs, re.S)
        self.assertIsNotNone(m_else)
        self.assertIn("if (_items[i].NeedsDetect) targets.Add(i);", m_else.group(1))
        self.assertIn("else if (_items[i].IsAnnotationProtected) protectedSkipped++;", m_else.group(1))
        self.assertIn("正在重新检测全部 第 {0}/共 {1} 张", cs)

        # 4) StartBatchDetect 必须有 try/catch/finally 保证 _detecting=false 与 UpdateActionButtons() 永不卡死
        m_start = re.search(r"private async void StartBatchDetect\(.*?(?=\n        private async Task<bool> RunBatchDetectCoreAsync)", cs, re.S)
        self.assertIsNotNone(m_start)
        start_body = m_start.group(0)
        self.assertIn("try", start_body)
        self.assertIn("catch (Exception ex)", start_body)
        self.assertIn("finally", start_body)
        self.assertIn("_detecting = false;", start_body)
        self.assertIn("UpdateActionButtons();", start_body)
        self.assertIn("检测异常", start_body)
        # 延迟数据集切换必须在 finally 复位 _detecting=false 之后执行
        self.assertGreater(
            start_body.find("OnGlobalDatasetChanged(this, EventArgs.Empty)"),
            start_body.find("finally"),
        )

        # 5) RunBatchDetectCoreAsync (Task<bool>) 不得残留裸 return;
        m_core = re.search(r"private async Task<bool> RunBatchDetectCoreAsync.*?(?=\n        private static DetectItemSnapshot CaptureItemSnapshot)", cs, re.S)
        self.assertIsNotNone(m_core)
        self.assertEqual(re.findall(r"\breturn\s*;", m_core.group(0)), [])
        self.assertIn("TryRestoreProtectedSnapshot", m_core.group(0))


if __name__ == "__main__":
    unittest.main()
