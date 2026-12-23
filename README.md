# YOLO-POC 光纤缺陷检测工作台

Windows 桌面版（C# WinForms）+ Python/YOLO 推理训练管线，用于光纤暗场图像（5120×5120）的微小缺陷检测、标注、训练与闭环迭代。

## 仓库结构

| 路径 | 说明 |
| :--- | :--- |
| `yolotest/` | C# WinForms 工作台源码（检测 / 训练 / 数据集·伪标签 / 运行环境四页） |
| `tile_postprocess.py` | 跨切片几何裁切、边界感知 NMS/WBF、IoS 嵌套去重、长缺陷拼接、框级 ROI 与翻转 TTA 引擎 |
| `detect.py` `detect_server.py` | 单图检测与常驻检测服务（切块 640、FP16、batch、框级 ROI、空白预筛、防竞态热重载、分段计时） |
| `infer_full.py` | 在人工真值集上做 GT 回归评估（gt/pred/matched/fp/missed，支持 WBF/TTA/ROI 对比） |
| `tiling.py` `train_server.py` `auto_pseudo_label.py` | 精确切片（含难负样本增强）、暗场小缺陷训练服务、伪标签质量门槛与合并 |
| `export_tensorrt.py` `env_check.py` | TensorRT 导出（FP16、动态 batch，Windows 已实测可用）、环境检查 |
| `server/` | FastAPI 账号服务（环境变量邀请码 / 设备码一次性登录 / 令牌过期与吊销 / 上传校验与限流） |
| `tests/` | Python 自动化单元测试（跨切片合并、切片裁切、验证集隔离、服务端安全） |
| `PLAN.md` `使用说明.md` | 原始加速方案与新手使用说明 |
| `docs/优化方案与工作纪要_2026-12-18.md` | 优化改动、实测数据、下一步路线 |
| `docs/聊天记录_2026-12-17_18.md` | 2026-12-17 ～ 12-18 会话记录 |
| `docs/training/ui_opt_20261217_yolo11n/` | yolo11n 训练参数、results.csv、PR 曲线、混淆矩阵、服务端日志 |
| `weights/best_<日期>_<时间>.pt` / `.kmodel` / `.engine` | 随仓附带的版本化权重（文件名含产出时间）：`best_20261218_1621.pt`（旧 640 版）、`best_20261221_2353.pt`（320 训练版，当前部署）、`best_20261221_2353.kmodel`（K230 320 版）、`best_20261223_1612.engine`（TensorRT FP16 引擎，绑定 4070 Super/CUDA12/TRT11.5）；`runs/poc/weights/best.pt` 缺失时自动兜底最新 `.pt` |
| `dataset/` | 标注快照（118 个 .txt / 756 框 / 单类 class0）与图片清单 |

## 快速使用与常用命令

- **启动工作台**：运行 `启动工作台.bat`（或编译后运行 `yolotest/bin/Debug/yolotest.exe`）。首次在顶部点击「选择数据集」即可四页共用 `图片 / 标注 / 待检`。
- **单图/批量检测与高召回模式**：
  - 标准检测（克隆即用，自动兜底 `weights/best_*.pt` 最新一份）：`python detect.py 待检目录 --conf 0.40`
  - 框级 ROI + WBF + 翻转 TTA / 共识召回对比：`python infer_full.py --img-dir <原图目录> --lbl-dir data/标注-样品 --conf 0.40 --merge-mode wbf --tta h --consensus --no-vis`
- **启动账号服务端**：设置 `YOLO_INVITE_CODE` 后运行 `启动服务端.bat`（未设置时启动会自动生成临时随机邀请码并打印在终端；公网 HTTPS 隧道部署请设置 `YOLO_COOKIE_SECURE=1`）。
- **运行单元测试**：`python -m unittest discover -s tests -v`

## 当前状态（2026-12-18）

- 模型：`yolo11n`，最佳第 112 轮，验证集（25 张人工标注图）mAP50 **0.536**，mAP50-95 0.262，Recall 0.617
- 单图检测：约 **815 ms**（decode 574 + tile 35 + infer 200），FP16、batch 16、100 块
- GT 回归（`data/标注-样品`，20 框）：Recall 0.80，Precision 0.14（conf 0.40，推荐阈值）
- 工作台：浅色主题、检测页置信度可调（默认 0.40）、置信度角标持久化、模型列表简化、训练完安全自动部署（原子替换 + 旧权重滚动备份 + 精度防退化拦截）、检测服务防竞态热重载

## 未入库的大文件

详见 `docs/未入库大文件说明.md`（含清单、大小与恢复方式）：

- `数据集/图片` 118 张原图（约 3.3 GB）
- `train_runs/` 各次训练的 tiled 切片（约 3.0 GB）
- `.venv/` 虚拟环境（约 7.2 GB）、`yolo*.pt` 预训练权重、旧模型权重（`runs/poc/old_weights/`）、`检测结果/`（约 90 MB）
- 受 Gitee 免费仓库 1 GB 容量与单文件 100 MB 限制，这些文件仅保留在本地。
