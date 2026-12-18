# YOLO-POC 光纤缺陷检测工作台

Windows 桌面版（C# WinForms）+ Python/YOLO 推理训练管线，用于光纤暗场图像（5120×5120）的微小缺陷检测、标注、训练与闭环迭代。

## 仓库结构

| 路径 | 说明 |
| :--- | :--- |
| `yolotest/` | C# WinForms 工作台源码（检测 / 训练 / 数据集·伪标签 / 运行环境四页） |
| `detect.py` `detect_server.py` | 单图检测与常驻检测服务（切块 640、FP16、batch、ROI、空白预筛、分段计时） |
| `infer_full.py` | 在人工真值集上做 GT 回归评估（gt/pred/matched/fp/missed） |
| `tiling.py` `train_server.py` `auto_pseudo_label.py` | 切片、训练服务、伪标签 |
| `export_tensorrt.py` `env_check.py` | TensorRT 导出（Windows 暂不可用）、环境检查 |
| `server/` | FastAPI 账号服务（邀请码注册 / 设备码登录 / 上传检测 API） |
| `PLAN.md` `使用说明.md` | 原始加速方案与新手使用说明 |
| `docs/优化方案与工作纪要_2026-12-18.md` | 本轮优化改动、实测数据、下一步路线 |
| `docs/聊天记录_2026-12-17_18.md` | 本轮会话聊天记录（2026-12-17 ～ 12-18） |
| `docs/training/ui_opt_20261217_yolo11n/` | 新模型训练参数、results.csv、PR 曲线、混淆矩阵、服务端日志 |
| `weights/best.pt` | 当前部署的 yolo11n 缺陷模型（5.5 MB） |
| `dataset/` | 标注快照（118 个 .txt / 756 框 / 单类 class0）与图片清单 |

## 当前状态（2026-12-18）

- 模型：`yolo11n`，最佳第 112 轮，验证集（25 张人工标注图）mAP50 **0.536**，mAP50-95 0.262，Recall 0.617
- 单图检测：约 **815 ms**（decode 574 + tile 35 + infer 200），FP16、batch 16、100 块
- GT 回归（`data/标注-样品`，20 框）：Recall 0.80，Precision 0.14（conf 0.40，推荐阈值）
- 工作台：浅色主题、检测页置信度可调（默认 0.40）、置信度角标持久化、模型列表简化、训练完自动部署、检测服务热重载

## 未入库的大文件

详见 `docs/未入库大文件说明.md`（含清单、大小与恢复方式）：

- `数据集/图片` 118 张原图（约 3.3 GB）
- `train_runs/` 各次训练的 tiled 切片（约 3.0 GB）
- `.venv/` 虚拟环境（约 7.2 GB）、`yolo*.pt` 预训练权重、旧模型权重（`runs/poc/old_weights/`）、`检测结果/`（约 90 MB）
- 受 Gitee 免费仓库 1 GB 容量与单文件 100 MB 限制，这些文件仅保留在本地。
