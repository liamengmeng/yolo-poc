# YOLO-POC 工业级推理加速与工作台优化方案

> **目标硬件**：Windows + NVIDIA RTX 4070 Super（12GB GDDR6X，Ada Lovelace `sm_89`，FP16 Tensor Core 理论峰值 ~142 TFLOPS，FP32 ~35.5 TFLOPS）
> **业务场景**：光纤暗场高分辨率缺陷检测，单图 `5120×5120`（26.2 MP），缺陷尺寸实测约 `20×23 px ~ 243×88 px`（见 `data/标注-样品/*.txt` 实证），当前单图耗时 `5~7s`。
> **核心目标**：单图 `5120×5120` 端到端检测耗时（不含模型冷启动）降至 **`≤ 1000 ms`**，力争 **`≤ 500 ms`**，且保证真值集 **零新增漏检（Zero Missed Regression）**；同时将 C# WinForms 工作台统一升级为 **简约几何 + Microsoft Fluent + Apple HIG + NVIDIA 深色风格**。
> **声明**：本方案中的耗时数据均为基于目标硬件算力、内存带宽与当前代码路径的**静态工程估算值**（非无 GPU 环境实测值），实机数值请以第 5 节的 RTX 4070 Super 分段计时验证命令为准。

---

## 一、现状瓶颈定量分析（基于代码实证）

### 1.1 逐文件代码瓶颈实证清单

对当前仓库全量源码审计后，定位出导致 4070 Super 上仍需 5~7s 的 **9 个直接根因**（含 3 处隐藏功能/性能缺陷）：

| 序号 | 代码位置 | 现状问题实证 | 性能/精度影响 |
| :--- | :--- | :--- | :--- |
| **1** | `infer_full.py:83` | `model.predict(tiles, ..., device="cpu", imgsz=TILE)` **硬编码 CPU + FP32**，完全未调用 GPU 与半精度 | 4070S 显卡闲置，100 块 640×640 纯 CPU 推理占 4~15s（随模型 n/s/l 放大） |
| **2** | `detect.py:63-73` | `pick_device()` 仅在 `p.endswith(".pt")` 时返回 GPU `0`；`pick_weights()` 未检查 `.engine` | 加载 `.engine`（TensorRT）或 `.onnx` 时被强制降级到 `"cpu"`，无法享受 TensorRT 加速 |
| **3** | `detect.py:168-169`<br>`infer_full.py:83`<br>`auto_pseudo_label.py:70` | 一次性将 `100` 个 tile 列表直接送入 `model.predict(tiles)`，**未做可控分批（batch=16/32）** | Ultralytics `LoadPilAndNumpy` 将整列表拼成 `bs=100` 单大包：① CPU 串行预处理 100 块并产生 **491.5 MB** float32（`100×3×640×640×4B`）单次 H2D 拷贝，GPU 长时间空等；② 对 `yolo26l`（`TrainerForm.cs:79` 默认模型）显存激活峰值暴涨触发 CUDA allocator 抖动；③ 与 TensorRT `maxBatch=16/32` 不兼容；若改为逐块循环调用（`bs=1`）则触发 **100 次 Python→PyTorch→CUDA kernel launch 往返** |
| **4** | `detect.py:148-150`<br>`infer_full.py:72-74` | 使用 `PIL.Image.open(path)` + `.convert("RGB")` + `np.asarray(...)` 解码 5120×5120 PNG | 26.2MP PNG 单线程 zlib 解压 + 强制分配 78.6MB 新数组拷贝；此外 `detect.py:164` 切出的 `arr[ty:ty+640, tx:tx+640]` 为**非连续内存步长视图**（行跨度 15360B），迫使后续预处理二次逐行拷贝 |
| **5** | `detect.py:152-165`<br>`infer_full.py:76-80` | **无暗场空白 tile 预筛**（仅 `detect.py` 支持手工 ROI） | 审计 `data/标注-样品/*.txt` 可知所有缺陷集中在 `x∈[0.39,0.62], y∈[0.13,0.67]`，光纤暗场图四周 40%~70% 为纯黑/低纹理背景，当前 100 块全部送 GPU 空算 |
| **6** | `detect.py:182-203`<br>`infer_full.py:112-146` | **可视化画图与 PNG 编码写盘耦合在推理主路径**（`cv2.resize` 5120→1600 + `cv2.cvtColor` + `cv2.imwrite` 总览图 + N 张裁块） | 同步消耗 **300~650 ms**；而实查 `DetectForm.cs:742-763` 发现上位机**直接在 `ImageViewer` 矢量叠框，根本不展示总览图和裁块**！此外还存在两处 Bug：① `detect.py:187` 与 `200` 行 `label` 未在第二个循环重新赋值，导致多框时全部覆盖为最后一框类别名；② Windows 下 `cv2.imwrite` 遇中文路径（`_总览.png` / `_检出`）静默写失败 |
| **7** | `detect.py:170-174`<br>`infer_full.py:84-88` | 后处理循环内逐框调用 `b.xyxy[0].tolist()`、`float(b.conf)`、`int(b.cls)` | 对有检出的 tile 触发多次零碎 GPU→CPU 同步与 Python 对象装箱开销 |
| **8** | `detect_server.py:28-29`<br>`DetectForm.cs:776` | 常驻进程仅按 **`batch=1`** 预热空图；失败回退 `RunDetectOnce` 每次重启 Python 进程 | 首次真实大 batch 请求仍会触发 cuDNN workspace 重分配与算子 autotune 抖动；一次性进程冷启动直接增加 **3~6s** |
| **9** | `tiling.py:220`<br>`auto_pseudo_label.py:112` | 训练切片内循环**对每个保留块重复 `Image.open(path)`**；伪标签画图内循环重复 `img.convert("RGB")` | 虽不在单图实时检测路径，但会严重拖慢训练数据准备与伪标签批处理速度（单图重复解码数十次 5120×5120 PNG） |

> **额外发现（通道顺序隐患）**：`tiling.py` 存 PNG → Ultralytics 训练以 OpenCV **BGR** 读取并在内部转 RGB；而 `detect.py:150` 传给 `model.predict(tiles)` 的是 Pillow **RGB** `ndarray`，Ultralytics 按 OpenCV 惯例默认把 `ndarray` 当作 BGR 再做一次 `[..., ::-1]` 通道翻转。暗场灰度图（R=G=B）下表现无差异，但若后续换彩色光源会导致 R/B 通道互换。改用 `cv2.imdecode` 保持全程 BGR 与 Ultralytics 约定一致，既省掉所有 `cv2.cvtColor` 拷贝又消除通道错位风险。

---

### 1.2 单图 5120×5120（100 个 Tile）耗时拆解估算

`5120×5120` 按 `TILE=640, STRIDE=512` 滑窗：`range(0, 4481, 512)` 补齐末位 `4480`，得到 `10×10 = 100` 个 tile，总像素面积 `100 × 640² = 40.96 MP`（原图 26.21 MP 的 **1.56×** 冗余覆盖）。

下表对比三种现状典型运行路径的分段耗时估算（**均为静态估算，单位 ms**，基于 5120×5120 8-bit/24-bit PNG、RTX 4070 Super + 主流桌面 CPU、中等/大型模型如 `yolo26l`/`yolov8m` 与轻量 `yolov8n` 范围）：

| 阶段 | 现状 A：`infer_full.py`（硬编码 CPU FP32，100 块） | 现状 B：逐 Tile GPU 推理（`bs=1` 循环 100 次，FP32 PyTorch） | 现状 C：`detect_server.py` 现状（PyTorch `.pt` 一次传 100 块，大模型 + 同步可视化） | 估算依据 |
| :--- | :---: | :---: | :---: | :--- |
| **1. 读盘与 PNG 解码** | 300 ~ 550 ms | 300 ~ 550 ms | 300 ~ 550 ms | 26.2MP PNG 单线程 Pillow zlib 解压 + `.convert("RGB")` 78.6MB 全量拷贝 |
| **2. 切块 + 预处理 + H2D** | 250 ~ 450 ms | 450 ~ 700 ms | 350 ~ 600 ms | 100 个非连续切片拷贝 + Ultralytics Python 循环 LetterBox/通道翻转/float32 转换 + ~123~492MB PCIe H2D |
| **3. 模型前向推理** | **4,500 ~ 18,000 ms** | **2,200 ~ 4,500 ms** | **1,200 ~ 3,500 ms**（含 `yolo26l` 大 batch 显存分配/首帧抖动，若退化为 `.onnx` CPU 则 5,000+ ms） | `bs=1`×100 时 4070S 利用率不足 15%，每块 Python/CUDA 调度 + FP32 约 22~45ms；`bs=100` 对 `l` 模型产生数 GB 激活峰致 allocator 抖动；CPU 路径单块 45~180ms×100 |
| **4. 后处理与全局 NMS** | 30 ~ 80 ms | 80 ~ 180 ms | 40 ~ 100 ms | 100 个 `Results` 对象构建 + 逐框 `.tolist()` CPU/GPU 同步；全局 `torchvision.ops.nms`（<50 框）仅 <2ms |
| **5. 可视化与 PNG 写盘** | 350 ~ 650 ms | 350 ~ 650 ms | 350 ~ 650 ms | 5120→1600 `cv2.resize`（~80ms）+ 1600×1600 PNG zlib 编码写盘（~200~350ms）+ N 个检出裁块 PNG 编码（~30~80ms/张） |
| **合计（不含冷启动）** | **~5.4 ~ 19.7 s** | **~3.4 ~ 6.6 s** | **~2.2 ~ 5.4 s**（若走一次性 `detect.py` 加冷启动 **+3~6s → 5.5~11s**） | 与现场反馈的 **5~7 秒** 高度吻合 |

**为什么 4070 Super（142 TFLOPS FP16）还会跑到 5~7 秒？一句话总结：**
> **不是 GPU 算不动，而是 GPU 90% 的时间在等 CPU、等 Python、等写盘，或者根本没用到 GPU/TensorRT！**
> 1. `infer_full.py` 与 `detect.py`（加载 `.onnx`/`.engine` 时）直接把任务丢给了 CPU；
> 2. 即便上了 GPU，PyTorch Eager + 逐块或 100 块无节制塞包 + Python 循环预处理，把算力卡死在 Host 端；
> 3. 暗场图大量纯黑背景 tile 照单全收，无谓浪费 40%~70% 算力；
> 4. 每次识别同步做 5120 缩略图 + PNG 写盘，白白吞掉 ~0.5 秒（上位机甚至不显示这些图）；
> 5. 触发回退路径时，Python + PyTorch 冷启动独占 3~6 秒。

---

## 二、三档提速方案设计

### 档 1：零训练改动（推理工程极致优化，立即可落地）

**核心思想**：不动数据集、不重新训练权重，完全通过推理引擎、批处理调度、暗场预筛、IO/可视化解耦释放 RTX 4070 Super 硬件潜力。

| 优化项 | 具体做法 | 预期节省（估算） | 精度影响 | 改动量 |
| :--- | :--- | :---: | :---: | :---: |
| **1. 可控批量推理（`batch=16/32`）** | 按固定块大小（默认 `batch=16`，可配 `32`）将 `tiles` 分批送入 `model.predict(batch_tiles)`，兼顾 Tensor Core 吞吐与显存平滑，并兼容 TensorRT 动态 batch 上限 | 较逐块推理提速 **3~5×**；消除 `bs=100` 显存抖动 | **无损（0 变化）** | 小（已落地） |
| **2. FP16 半精度推理** | CUDA 路径默认启用 `half=True`（Ada `sm_89` FP16 吞吐 4× 于 FP32），支持 `--no-fp16` 回退对比 | GPU 推理耗时再降 **40%~60%** | 极微（框偏移 <0.5px，需回归验证） | 小（已落地） |
| **3. TensorRT `.engine` 导出与优先加载** | 新增 `export_tensorrt.py` 导出 FP16 + 动态 batch（`min=1, opt=16, max=16/32`）`.engine`；`detect.py:pick_weights()` 在 CUDA 环境优先选 `best.engine`，修复 `pick_device()` 支持 `.engine` 上 GPU | 较 PyTorch FP16 推理再快 **2~3.5×**（算子融合 + 零 Python 逐层调度） | 极微（需与 `.pt` 做 GT 回归对照） | 小~中（已落地） |
| **4. 解码与预处理向量化** | 用 `cv2.imdecode(np.fromfile(...))` 替代 Pillow `.convert("RGB")`（原生支持 Windows 中文路径且免去 RGB↔BGR 反复转换）；批量读取 `boxes.xyxy.cpu().numpy()` 消除逐框同步 | 解码+预处理省 **150~350 ms** | **无损** | 小（已落地） |
| **5. 暗场空白 Tile 预筛（可开关）** | 每块 4×4 `INTER_AREA` 降采样后计算灰度标准差 `std` 与最大邻域梯度 `edge_max`；仅当 `std < 3.0` **且** `edge_max < 12.0` 时判定为空白背景跳过。4×4 区域平均可压制单像素噪点，同时让 `20×20` 微小缺陷保留为 `5×5` 高对比目标，避免漏检 | 光纤暗场图跳过 **40%~70%** 纯黑背景块，推理耗时直降 **40%~65%**（预筛自身仅 5~10ms） | 保守阈值下目标零漏检（**必须用 GT 验证后开启**） | 小（已落地） |
| **6. 可视化与推理分离（`--no-vis`）** | 支持 `--no-vis` / JSON `"vis": false` 关闭总览图和裁块写盘；开启时用 `cv2.imencode` + `IMWRITE_PNG_COMPRESSION=1` 提速并修复 Windows 中文路径静默失败 | 主路径直省 **300~650 ms** | **无损** | 小（已落地） |
| **7. 常驻服务 + 同 Batch 预热** | `detect_server.py` 常驻加载 `.engine`/`.pt`，启动与切换模型时按实际 `batch=16` 预热并 `cuda.synchronize()` | 彻底消除 3~6s 冷启动与首图抖动 | **无损** | 小（已落地） |

**档 1 预期单图耗时估算（RTX 4070 Super，5120×5120，不含冷启动）**：

| 场景组合（均为估算） | 轻量模型（`yolov8n` / `yolo11n` / `yolo26n`） | 中大型模型（`yolov8m` / `yolo11l` / `yolo26l`） | 相对 5~7s 提速倍数 |
| :--- | :---: | :---: | :---: |
| PyTorch `.pt` FP16 + `batch=16` + `--no-vis`（全量 100 块） | **~450 ~ 700 ms**（含 ~220ms PNG 解码） | **~750 ~ 1,200 ms** | **5× ~ 12×** |
| **TensorRT `.engine` FP16 + `batch=16` + `--no-vis`（全量 100 块）** | **~320 ~ 480 ms**（推理仅 ~80~140ms） | **~480 ~ 780 ms**（推理 ~220~420ms） | **8× ~ 18×** |
| **TensorRT `.engine` FP16 + `batch=16` + 空白预筛（跳过 55%）+ `--no-vis`** | **~270 ~ 390 ms**（解码已成最大头） | **~350 ~ 550 ms** | **12× ~ 22×** |

> **关键洞察**：档 1 落地后，GPU 推理时间将从数秒压到 **100~350 ms**，此时 **5120×5120 PNG 磁盘解码（~180~280 ms）会反超 GPU 成为第一大瓶颈**！若原图从 PNG 改为无压缩 BMP 或相机内存直传，档 1 即可逼近 **200~350 ms**。

---

### 档 2：参数与算法结构优化（中改动，需评估/重训）

当档 1 仍需进一步压低大型模型（如 `yolo26l`）耗时，或需要提升大尺寸跨界缺陷召回率时启用。

#### 2.1 Tile 尺寸与步长权衡定量分析（针对 5120×5120 & 20~243px 缺陷）

| 切块方案（`tile / stride`） | 重叠宽度 `overlap` | 网格数与 Tile 总数 | 总推理像素（冗余倍数） | 若 `imgsz = tile`（1:1 原分辨率） | 若缩放 `imgsz = 640` | 缺陷覆盖与工程评价 |
| :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| **`640 / 512`（现状）** | 128 px | `10×10 = 100` | 40.96 MP（1.56×） | 20px 缺陷保持 20px（最优小目标保真） | 同左 | Tile 数量多、批次/NMS 开销高；128px 重叠对 `243px` 大框略紧，跨界大框可能被截断 |
| **`1024 / 896`（推荐平衡）** | 128 px | `6×6 = 36`（降 **64%**） | 37.75 MP（1.44×） | 20px 缺陷仍 20px；TensorRT 下 **6 批→3 批（`batch=16`）**，特征图开销少，总耗时预计降 **20%~35%** | 20px 缺陷缩为 12.5px，**微缺陷漏检风险高，不推荐** | **强烈推荐尝试 `tile=1024, stride=896, imgsz=1024` 重训**：Tile 数少 64%、总像素更少、小目标不缩水 |
| **`1024 / 800`** | 224 px | `7×7 = 49`（降 51%） | 51.38 MP（1.96×） | 1:1 保真，且 224px 重叠几乎完整包住 243px 大缺陷 | 不推荐 | 精度上限高，计算量略高于 `1024/896` |
| **`1280 / 1024`** | 256 px | `5×5 = 25`（降 **75%**） | 40.96 MP（1.56×） | 1:1 保真，256px 重叠完全覆盖最大 243px 缺陷；仅 25 块（`batch=16` 只需 2 批），大上下文显著降低背景误报 | 20px 缺陷缩为 **10px**，极易漏检，**严禁缩放** | 适合 `yolo11n/s` 或 `yolo26s/m` 在 `imgsz=1280` 重训；大模型 `l/x` 在 `1280` 显存/算力增长需实测 |

> **切块架构原则**：对最小仅 20px 的光纤微缺陷，**严禁靠下采样缩小 `imgsz` 换速度**（下采样 2× 会把 20px 目标压到 10px，经 3 次步长 2 卷积下采样到 P3 特征图仅剩 ~1.2 个网格单元，召回会断崖下跌）。正确姿势是 **增大 `tile` 同时保持 `imgsz == tile`（1:1 像素）**，减少切片数量与边界冗余！

#### 2.2 推理超参、NMS 与两阶段粗筛优化

1. **推理前级参数优化**：
   - `conf`：在保证 GT Recall 不降前提下，将前级阈值从 `0.25` 校准到最佳 F1/高召回工作点（如 `0.25~0.35`），配合 `max_det=50`（单 640 块内不可能出现数百缺陷），减少 NMS 输入候选数。
   - **NMS 优化**：当前 `detect.py:179` 使用跨类别 `torchvision.ops.nms`，若不同类别缺陷紧邻可能互相误抑；建议多类场景升级为 `torchvision.ops.batched_nms(boxes, scores, class_ids, NMS_IOU)`。若采用 **YOLO26** 系列（端到端 NMS-Free），单 tile 内已免去 NMS，仅需极轻量的跨 tile 边界去重（仅对落在重叠带 `overlap` 边缘的框做跨块 NMS，非重叠区直接透传！）。
2. **两阶段「光纤前景粗筛 + 精检」（最契合本业务！）**：
   - 现状分析：`data/标注-样品` 全部缺陷落在画面中部的光纤/器件区域，四周大片暗场黑背景。手工框 ROI 在夹具偏移时会失效，而**自动粗筛**鲁棒得多：
   - **Stage 1（< 15 ms）**：将 5120×5120 降采样至 `640×640`（或直接复用 `1/8` 缩略图），用传统 CV（Otsu / 自适应阈值 + 最大连通域外接矩形外扩 128px）或轻量 `yolov8n` 定位光纤本体外接框（动态自动 ROI）。
   - **Stage 2（~100~220 ms）**：仅在动态前景框内生成滑窗 tile（通常从 100 块直降到 **16~32 块**），1~2 个 batch 直接完成精检！
3. **训练与数据准备顺手修复**：
   - 修复 `tiling.py:220` 在双层循环内反复 `Image.open(path)` 的问题（整图只打开一次，切片速度提速 **10×+**）。

**档 2 预期单图耗时估算（叠加档 1）**：
- 若仍读 PNG 文件：**~220 ~ 380 ms**（含 ~180ms 解码 + ~10ms 粗筛 + ~50~160ms TensorRT 精检）。
- 若配合 BMP/内存图像：**~80 ~ 200 ms**。
- **改动量**：中等（改切块尺寸需用 `tiling.py` 重切块 + 重训模型；动态前景粗筛需针对暗场样本调参并做全量漏检验证）。

---

### 档 3：工业级产线架构（面向 100ms 级高节拍在线检测）

适合从 POC 转向 **7×24 产线机台部署**（如节拍要求 ≥ 5~10 FPS），各方案收益与工程代价如下：

| 工业级方案 | 核心技术机制 | 预期单图耗时（估算） | 工程改动量与维护代价 |
| :--- | :--- | :---: | :--- |
| **3A. TensorRT + CUDA Stream 异步双缓冲流水线** | 锁页内存（Pinned Memory）+ 2 条 CUDA Stream：Batch *k* 在 GPU 执行 TRT 推理的同时，Stream 2 异步 H2D 传输 Batch *k+1*；将切块、BGR→RGB、`/255.0`、HWC→CHW 写成自定义 CUDA Kernel（或 DALI/cvcuda），CPU 零图像像素循环 | **推理+预处理压至 ~60 ~ 140 ms** | **中~高**：需 C++ / pycuda / cupy 编写 CUDA 预处理 kernel 与显存池，调试门槛较高 |
| **3B. TensorRT INT8 量化校准（PTQ / 混合精度）** | 采集 300~500 张覆盖所有缺陷类型、光照、工装角度的代表性 tile 做 Entropy/MinMax 校准；对首层卷积与检测头敏感层强制回退 FP16（混合精度） | 较 FP16 推理再快 **1.4× ~ 1.8×**（~40~90 ms 推理） | **高（精度风险）**：20px 小目标对激活量化敏感，必须建立完备真值验证集，每次换模型都需重新校准 |
| **3C. C# 直连 TensorRT / ONNX Runtime（去掉 Python 进程）** | 用 C++ 封装薄层 `yolo_trt.dll`（P/Invoke 给 C#）或 C# `Microsoft.ML.OnnxRuntime.Gpu`（启用 `TensorrtExecutionProvider`）；彻底去掉 Python 虚拟环境、进程间 stdin/stdout JSON 管道与二次读盘 | 消除 IPC + 重复读图开销（再省 **100~300 ms**），部署包体从 ~4GB 降至 ~200MB | **高**：脱离 Ultralytics Python 生态，后处理（尤其 YOLO26 vs v8/v11 解码）需在 C++/C# 独立维护 |
| **3D. 工业相机 SDK 直采零拷贝** | 接入海康 MVS / 大恒 / Basler C#/.NET SDK，回调直接获取 `IntPtr` 原始 Mono8/RGB 缓冲区，不写 PNG、不解码，直接交给 GPU 显存切块与推理 | **彻底消灭 200~500 ms 磁盘 IO + PNG 解码**，全链路端到端可达 **80 ~ 180 ms** | **高（绑定硬件）**：与具体相机品牌/触发模式（软触发/IO 硬触发/光源同步）强耦合，离线图片复测需保留兼容旁路 |

---

## 三、推荐实施路线与验收标准

### 3.1 分阶段推荐路线

1. **阶段 1（本周立刻上线 — 档 1，本次代码已落地）**：
   - 在 4070 Super 上运行 `export_tensorrt.py` 导出 `best.engine`（FP16 + 动态 batch=16）；
   - 使用改造后的 `detect.py` / `infer_full.py` / `detect_server.py`（自动优先加载 `.engine` + `batch=16` + FP16 + 分段计时）；
   - 先在真值集用 `infer_full.py` 对比 `.pt` FP32 基线 vs `.engine` FP16，验证零回退后再开启 `--blank-filter` 做第二次回归；
   - **预期成果**：单图从 5~7s 降至 **0.35~0.75s**，立刻跨过「≤ 1 秒」门槛！
2. **阶段 2（下轮迭代 — 档 2）**：
   - 将前端采集图改为无压缩 BMP 或内存传递（若仍走文件），先砍掉 ~200ms PNG 解码；
   - 基于人工标注数据集对比重训 `tile=1024, stride=896, imgsz=1024`（36 块）与 `yolo11s` / `yolo26s`（替代过重的 `yolo26l` 若精度持平）；
   - 视暗场稳定性上线「自动光纤前景粗筛」；
   - **预期成果**：稳定在 **180~350 ms**。
3. **阶段 3（量产机台 — 档 3）**：
   - 上线前再考虑 C# P/Invoke 直连 TensorRT C++ DLL + 相机 SDK 零拷贝直采，冲击 **< 150 ms**。

### 3.2 RTX 4070 Super 验收目标与标准

| 指标类别 | 验收项 | 档 1 验收红线 | 档 1+2 目标 |
| :--- | :--- | :--- | :--- |
| **性能（不含冷启动）** | `5120×5120` 单图端到端耗时（`--no-vis`，含读图） | **≤ 1000 ms**（全量 100 块）/ **≤ 600 ms**（开预筛或 ROI） | **≤ 350 ms** |
| **纯推理性能** | `infer_ms`（100 块或预筛后，TensorRT FP16 `batch=16`） | **≤ 450 ms**（`l` 模型）/ **≤ 180 ms**（`n/s` 模型） | **≤ 150 ms** |
| **稳定性** | 连续推理 20 张 P95 抖动 | `P95 / P50 ≤ 1.15`，无显存泄漏（`nvidia-smi` 显存平稳） | 同左 |
| **精度不回退** | 人工真值集（`data/标注-样品`）`missed` 漏检数 | **新增漏检 = 0**（绝对红线） | 同左 |
| **精度不回退** | `matched` 召回率与 `FP` 误报数 | Recall **不低于基线**；FP 波动 ≤ ±1 框；同框 IoU ≥ 0.95 | Recall 持平或更高 |

### 3.3 科学测速规范

1. **必须 Warmup**：连续预热至少 `3` 轮同 batch 形状推理（`--warmup 3`），消除 CUDA 上下文初始化、cuDNN workspace 分配与 TensorRT engine 反序列化开销。
2. **必须 `torch.cuda.synchronize()`**：CUDA kernel 默认异步发射，不加同步会把 GPU 推理时间错误记到后续 `nms_ms` 或 `vis_ms` 中。本次落地代码已在 `detect.py` 每个分段起止点插入 `cuda_sync(device)`。
3. **分段计时 + 多次统计**：使用 `--repeat 10 --warmup 3 --no-vis` 记录 `decode / tile / filter / infer / nms / vis / total`（ms），汇报 **Mean / P50 / P95**，避免单次磁盘缓存波动误导判断。

### 3.4 精度不回退验证方法

1. **真值集纪律**：**仅使用纯人工标注真值图**（`data/标注-样品/*.txt` 对应原图），禁止拿伪标签当考卷。
2. **三组对照实验**（均由 `infer_full.py` 输出逐图 `gt / pred / matched / fp / missed`）：
   - **基线组**：`--weights runs/poc/weights/best.pt --no-fp16 --no-vis`（FP32，全量 100 块）
   - **引擎组**：`--weights runs/poc/weights/best.engine --batch 16 --no-vis`（TensorRT FP16，全量 100 块）
   - **预筛组**：`--weights runs/poc/weights/best.engine --batch 16 --blank-filter --no-vis`（叠加空白预筛）
3. **空白预筛安全裕度核查**：若预筛组出现任何 1 处 `missed` 增加，立即下调 `--blank-std`（如 `3.0 → 1.5`）和 `--blank-edge`（如 `12.0 → 6.0`）或对该工位关闭预筛，并检查被跳过 tile 的统计值。

---

## 四、UI 界面改进清单（简约几何 + Fluent + HIG + NVIDIA 深色风）

### 4.1 现状问题审计

| 文件 | 当前问题 | 与目标风格的差距 | 改法 |
| :--- | :--- | :--- | :--- |
| `yolotest/UiTheme.cs` | ① 整体是浅灰白底（`#F5F5F7` / `#FFFFFF`），包围暗场深色图像查看器（`#141517`），在工业暗室环境中割裂且刺眼；② `UiCard` 左上角用黑线、主按钮用纯黑，未形成深色体系下的 NVIDIA 绿（`#76B900`）克制视觉焦点；③ 圆角不统一（卡片 0px、按钮 2px、输入框 0px）；④ `UiListView.OnDrawColumnHeader` 每次重绘都 `new Font(...)` 未释放（GDI 句柄泄漏），`OnDrawSubItem` 三元表达式冗余 | 违背深色工业视觉主题、缺乏 Fluent 层次与 HIG 对比度体系 | 重构为四层深灰石墨色系（`Bg #0F1115` → `Sidebar #13161B` → `Card #171A21` → `Surface #1E222B` + 凹陷输入框 `InputBg #12141A`）；主按钮采用 `#76B900` 实心 + `#0B0D0F` 深墨字（WCAG AAA 8.4:1）；统一圆角 Token（卡片 `4px`、控件 `3px`）、8px 间距常量、字体层级；`UiCard` 顶部 2px 绿锚点线 + Fluent 1px 顶部微光；`UiTextBox` 聚焦底部 2px 绿条；`UiListView` 选中态暗绿底 + 左侧 3px 绿指示条并修复 Font 泄漏 |
| `yolotest/MainForm.cs` | 侧栏宽 `188px` 偏紧凑；品牌区为黑色竖线；激活导航项用黑线+浅灰底，缺少 Fluent 标志性的主题色激活条与区块发丝分隔线；底部环境状态无状态指示点 | 导航层次弱、缺乏精致工业仪表盘秩序感 | 侧栏扩至 `204px`（`Ui.Sidebar`）；品牌区左侧 3px NVIDIA 绿竖条 + 标题层级优化 + 上下发丝分隔线；`NavItem` 改为内缩 8px 几何胶囊态 + 左侧 3px NVIDIA 绿指示条；底部状态增加 6px 几何状态点并修复 Font 释放 |
| `yolotest/DetectForm.Designer.cs`<br>`yolotest/DetectForm.cs` | ① `cboModel` 与 `lstDetections` 硬编码 `BackColor = Color.White`，切深色后会白块刺眼；② `cardTop` 高 `176px` 但顶部留了 38px 无标题空白，浪费大图浏览区垂直空间；③ 三行控件垂直基线未对齐；④ 检出列表项高 30px 偏挤，选中态缺少左侧几何强调线 | 控件色彩断层、空间利用率与对齐精度不足 | 统一 `cboModel`/`lstDetections` 深色配色，`viewer` 背景加深至 `#0A0C0F` 突出暗场光学画面；`cardTop` 精简为 `152px` 紧凑三行网格（释放 24px 给大图查看器），严格按 8px 网格与中心线对齐；`lstDetections` 行高扩至 `34px`，选中态增加左侧 3px NVIDIA 绿指示条与细分隔线 |
| `yolotest/TrainerForm.Designer.cs`<br>`yolotest/TrainerForm.cs` | ① `ComboBox`/`NumericUpDown` 未设深色背景、`txtLog` 硬编码浅灰白底；② `cardEpochs`（固定宽）与 `cardLog`（拉伸）在宽屏缩放时比例失衡；③ 底部 5 个按钮高度不一（34px vs 40px）导致底边不齐；④ 参数区两行标签/输入基线存在 2~3px 抖动 | 深色断层、响应缩放不均、底栏未对齐 | 全量输入框/下拉框/日志框接入 `Ui.InputBg` + `Ui.Text`；新增 `LayoutBottomCards()` 响应缩放按 48%/52% 平衡分配指标表与日志卡宽度；统一底栏按钮高度为 `36px` 同水平线对齐；精细化 `cardData`/`cardParam` 的 8px 间距与垂直基线 |
| `DatasetPage.cs` / `EnvForm.cs` / `PseudoReviewForm.cs` | 多处硬编码 `BackColor = Color.White`（`_cboDevice` / `_list` / `_cboCls`）与 `NumericUpDown` 默认白底，直接切换深色 `Ui.Text` 会造成白字白底不可读 | 切深色主题后的严重可读性隐患 | 仅同步修正相关控件的背景/前景色为 `Ui.Card`/`Ui.InputBg`/`Ui.Text`/`Ui.Warning`，**不改任何业务逻辑与交互入口** |

### 4.2 统一设计 Token 规范（已落地至 `UiTheme.cs`）

- **色彩层次**：`Bg #0F1115` / `Sidebar #13161B` / `Card #171A21` / `Surface #1E222B` / `SurfaceHover #262B36` / `InputBg #12141A`
- **发丝边框**：`Border #262B35` / `BorderStrong #373E4C` / `Divider #20242D`
- **文字层级**：`Text #F2F4F7` / `TextSecondary #B4BCC8` / `Muted #858E9E` / `DisabledText #555D6B`
- **克制点缀**：`Accent #76B900`（主按钮、激活指示条、进度条、聚焦底线、卡片几何锚点、CUDA 硬件状态），禁止大面积铺底
- **圆角与间距**：卡片 `4px`、按钮/输入框/进度条 `3px`；页面边距 `24px`、卡片间距 `12px`、卡片内边距 `20px`、控件组间距 `8px`
- **字体层级**：页面标题 `15pt Bold`、卡片标题 `10pt Bold`、正文/控件 `9pt Regular`、辅助说明 `8.5pt Regular`、日志/数值 `Consolas 9pt`

---

## 五、RTX 4070 Super 实机验证步骤

> 所有命令在仓库根目录 `yolo-poc` 下执行（使用项目自带虚拟环境 `.venv\Scripts\python.exe`）。

### 步骤 1：导出 TensorRT FP16 动态 Batch 引擎

先检查环境（确认 PyTorch CUDA、TensorRT 可用，未安装 `tensorrt` 时脚本会给出安装提示）：

```powershell
.venv\Scripts\python.exe export_tensorrt.py --check-only
```

导出 `best.engine`（默认读 `runs/poc/weights/best.pt`，FP16、动态 batch `1~32`、imgsz=640，并自动校验动态批推理）：

```powershell
.venv\Scripts\python.exe export_tensorrt.py --weights runs\poc\weights\best.pt --imgsz 640 --batch 32 --workspace 4 --verify
```

> 默认导出支持 `1 ~ 32` 动态 batch（显存紧张也可改 `--batch 16`；推理时的 `--batch` 必须 `≤` 导出时的 `--batch`）。导出成功后会在同目录生成 `runs\poc\weights\best.engine`，此后 `detect.py` 与 `detect_server.py` 默认将**自动优先加载 `.engine`**。

### 步骤 2：单图分段计时与提速对比测速

对同一张 `5120×5120` 样品图（替换 `<测试图.png>` 为实际路径），依次跑三组测速（预热 3 轮 + 连续 10 轮取平均/P50/P95）：

```powershell
# 1) 基线：PyTorch .pt + FP32 + 全量 100 块 + 同步可视化（复现优化前阻塞写盘体验）
.venv\Scripts\python.exe detect.py "<测试图.png>" --weights runs\poc\weights\best.pt --no-fp16 --batch 16 --vis-sync --warmup 1 --repeat 5

# 2) 档1 核心：TensorRT .engine + FP16 + batch=16 + 关闭写盘可视化（全量 100 块）
.venv\Scripts\python.exe detect.py "<测试图.png>" --weights runs\poc\weights\best.engine --batch 16 --no-vis --warmup 3 --repeat 10

# 3) 档1 全开：TensorRT .engine + FP16 + batch=16 + 暗场空白预筛 + 关闭可视化
.venv\Scripts\python.exe detect.py "<测试图.png>" --weights runs\poc\weights\best.engine --batch 16 --blank-filter --no-vis --warmup 3 --repeat 10
```

观察控制台输出的分段耗时行：
`[计时] total=xxx.xms (decode=xx.x | tile=xx.x | filter=x.x | infer=xxx.x | nms=x.x | vis=x.x) | tiles=42/100`
分段计时解读要点：
- **`decode`**：读盘 + PNG 解码；若占比超 40%（常见 180~280ms），说明 GPU 已被释放，阶段 2 优先改无压缩 BMP 或相机内存直传；
- **`tile` / `filter`**：切块连续化与空白预筛开销（正常合计应 `< 45 ms`）；`tiles=M/N` 反映预筛跳过比例（如 `42/100` 表示跳过 58% 暗场空白块）；
- **`infer`**：含 CUDA 同步的纯模型前向推理；若 `.engine` 仍 >500ms，核对输出首行是否显示 `GPU(0)` 与 `TRT-native`，并对比 `--batch 16` vs `--batch 32`；
- **`nms`**：全局框去重（正常 `< 5 ms`）；若异常偏高，检查 `--conf` 是否过低导致海量候选框；
- **`vis`**：主路径可视化耗时（`--no-vis` 或默认后台异步时应为 `0.0ms`；`--vis-sync` 下可见原同步写盘真实代价）。

### 步骤 3：真值集精度不回退回归测试

使用 `infer_full.py` 在人工标注真值图（`data/标注-样品`）上对照基线与加速方案（请按实际图片目录修改 `--img-dir`）：

```powershell
# 基线真值指标（FP32 .pt，全量 100 块）
.venv\Scripts\python.exe infer_full.py --img-dir "<样品原图目录>" --lbl-dir data\标注-样品 --weights runs\poc\weights\best.pt --no-fp16 --no-vis

# TensorRT FP16 回归（验证与 FP32 一致）
.venv\Scripts\python.exe infer_full.py --img-dir "<样品原图目录>" --lbl-dir data\标注-样品 --weights runs\poc\weights\best.engine --batch 16 --no-vis

# 叠加空白预筛回归（验证 missed 漏检数绝不增加！）
.venv\Scripts\python.exe infer_full.py --img-dir "<样品原图目录>" --lbl-dir data\标注-样品 --weights runs\poc\weights\best.engine --batch 16 --blank-filter --no-vis
```

检查三组输出的 `ALL: gt=... pred=... matched=... recall=... precision=...` 以及每张图的 `missed=[...]`：确保引擎组和预筛组 **`missed` 列表没有新增任何一项**。

### 步骤 4：重新编译并验证 WinForms 工作台

```powershell
.\编译工作台.bat
.\启动工作台.bat
```

进入工作台后检查：
1. 四个导航页（缺陷检测 / 模型训练 / 数据集·伪标签 / 运行环境）均为统一深色几何风、无白底刺眼或文字看不清的问题；
2. 在「缺陷检测」页默认模型下识别同一张 5120×5120 图，状态栏耗时显著缩短（且后台 `detect_server.py` 自动加载 `best.engine` 常驻，二次点击免冷启动）。
