# 部署权重

`best.pt` = 2026-12-17 训练的 `yolo11n` 缺陷检测模型（单类 `class0`，最佳第 112 轮，验证集 mAP50 0.536 / mAP50-95 0.262）。

- 与 `runs/poc/weights/best.pt` 内容一致，是工作台「缺陷检测」页默认加载的模型
- 训练配置与曲线见 `docs/training/ui_opt_20261217_yolo11n/`
- 其它大权重（`yolo26l.pt` 53 MB、旧 yolo26l best.pt 157 MB、`.onnx` 99 MB 等）未入库，留在本地 `runs/` 与 `runs/poc/old_weights/`
