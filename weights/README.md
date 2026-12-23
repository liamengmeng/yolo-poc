# 部署权重

权重文件名统一带产出日期时间（`best_YYYYMMDD_HHMM.*`），同一模型的不同格式共用同一时间戳：

| 文件 | 说明 |
| :--- | :--- |
| `best_20261218_1621.pt` | 2026-12-18 训练的 `yolo11n` 缺陷检测模型（旧 640 版，单类 `class0`，最佳第 112 轮，验证集 mAP50 0.536 / mAP50-95 0.262） |
| `best_20261221_2353.pt` | 2026-12-21 320 尺寸训练的 `yolo11n`，**当前部署版本**，与 `runs/poc/weights/best.pt` 一致 |
| `best_20261221_2353.kmodel` | 上面 320 模型经 nncase PTQ 转换的 K230 部署模型（320×320，3.0 MB） |
| `best_20261223_1612.engine` | 320 模型导出的 TensorRT FP16 引擎（动态 batch 1~32，绑定 RTX 4070 Super / CUDA 12 / TensorRT 11.5，换机需重新导出） |

- 工作台「缺陷检测」页默认加载 `runs/poc/weights/best.pt`（本地部署目录），本目录是随仓兜底：`runs/poc/weights` 缺失时自动取最新的 `best_*.pt`
- 训练配置与曲线见 `docs/training/ui_opt_20261217_yolo11n/`
- 其它大权重（`yolo26l.pt` 53 MB、旧 yolo26l best.pt 157 MB、`.onnx` 99 MB 等）未入库，留在本地 `runs/` 与 `runs/poc/old_weights/`
