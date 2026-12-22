using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// YOLO 训练工具：自动绑定全局数据集「图片 + 标注」-> 自动预检 -> 自动推荐参数 -> 切片 -> 训练（实时指标/日志）-> 导出/部署。
    /// 训练本体在 Python 侧 train_server.py 跑，本界面只发请求、读 JSON 进度行；支持临时改选其他目录且不影响全局数据集设置。
    /// </summary>
    public partial class TrainerForm : Form
    {
        private Process _proc;
        private StreamWriter _in;      // UTF-8 包装后的 stdin
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private bool _running;
        private Process _kmodelProc;   // 一键生成 kmodel 的转换进程
        private bool _kmodelRunning;
        private string _best;          // 训练完成的 best.pt
        private string _onnx;
        private string _ov;
        private string _workDir;       // 本次训练输出目录
        private string _logPath;       // 本次训练日志文件
        private Dictionary<string, object> _hw;      // 硬件探测结果
        private Dictionary<string, object> _lastScan; // 最近一次数据集检查报告
        private bool _scanOk;
        private bool _serviceReady;
        private int _svcRetries;      // 服务刚启动就退出时的自动重试次数
        private int _svcSlowRetries;  // 连续失败后转为慢速自动重连的次数
        private bool _svcSlowLogged;  // 慢速重连只提示一次，避免刷屏
        private bool _closing;        // 窗体正在关闭（此时不自动重启服务）
        private int _presetSeq;
        private DateTime _t0;          // 本次训练开始时间
        private DateTime _phaseT0;     // 当前阶段开始时间
        private int _savedDeviceIdx = -1;
        private bool _loading;
        private bool _usingCustomDirs;           // 是否处于临时改选目录模式（不影响全局数据集设置）
        private bool _pendingDatasetSyncAfterRun;
        private readonly System.Windows.Forms.Timer _presetTimer = new System.Windows.Forms.Timer { Interval = 350 };
        private ToolTip _tip;
        private CheckBox chkAutoDeploy;   // 训练完成后自动部署到检测页
        private double? _lastMap50;       // 本次训练验证集 mAP50（用于自动部署防退化保护）
        private double? _lastMap95;       // 本次训练验证集 mAP50-95

        /// <summary>是否正在训练（主窗口关闭前用来确认）</summary>
        public bool IsTraining { get { return _running; } }

        /// <summary>各模型的规模/速度/显存特点，选中时显示在参数卡底部。</summary>
        private static readonly Dictionary<string, string> ModelDesc =
            new Dictionary<string, string>
            {
                { "yolov8n", "YOLOv8n · 3.2M 参数 · 速度最快、精度最低，K230 等边缘设备首选" },
                { "yolov8s", "YOLOv8s · 11.2M 参数 · 速度与精度平衡，GPU 上的通用选择" },
                { "yolov8m", "YOLOv8m · 25.9M 参数 · 精度更高，建议 8GB+ 显存" },
                { "yolov8l", "YOLOv8l · 43.7M 参数 · 高精度，建议 12GB+ 显存" },
                { "yolov8x", "YOLOv8x · 68.2M 参数 · 最高精度，建议 16GB+ 显存" },
                { "yolo11n", "YOLO11n · 2.6M 参数 · 同级别精度优于 v8n，K230 可部署" },
                { "yolo11s", "YOLO11s · 9.4M 参数 · 速度与精度平衡，4070 这类卡起步推荐" },
                { "yolo11m", "YOLO11m · 20.1M 参数 · 精度高，建议 8GB+ 显存" },
                { "yolo11l", "YOLO11l · 25.3M 参数 · 高精度，建议 12GB+ 显存" },
                { "yolo11x", "YOLO11x · 56.9M 参数 · 最高精度，建议 16GB+ 显存" },
                { "yolo26n", "YOLO26n · NMS-Free 端到端 · 最快；K230 工具链尚未跑通，量产先用 yolo11n" },
                { "yolo26s", "YOLO26s · NMS-Free 端到端 · 速度与精度平衡，CPU 上比 v8s 快" },
                { "yolo26m", "YOLO26m · NMS-Free 端到端 · 精度更高，建议 8GB+ 显存" },
                { "yolo26l", "YOLO26l · NMS-Free 端到端 · 高精度，建议 12GB+ 显存" },
                { "yolo26x", "YOLO26x · NMS-Free 端到端 · 最高精度，建议 16GB+ 显存" },
            };

        public TrainerForm()
        {
            InitializeComponent();
            btnStart.Enabled = false;   // 等训练服务 ready 后才允许开始
            btnCancel.Enabled = false;

            // 训练完成自动部署勾选框：位于按钮行上方独立状态条最左侧，与 lblResult 并排不重叠
            chkAutoDeploy = new CheckBox
            {
                Text = "训练完成后自动部署到检测页",
                AutoSize = true,
                Checked = true,
                BackColor = Color.Transparent,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(9f),
                Location = new Point(Ui.PagePad, ClientSize.Height - 80),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            chkAutoDeploy.CheckedChanged += (s, e) => { if (!_loading) SaveSettings(); };
            Controls.Add(chkAutoDeploy);

            // 下拉默认值（稍后可能被上次保存的设置覆盖）
            cboModel.SelectedItem = "yolo11n";
            cboImgsz.SelectedItem = "640";
            cboDevice.SelectedIndex = 0;
            cboOptimizer.SelectedIndex = 0;

            LoadSettings();
            SyncDatasetDirsFromGlobal(false);

            cboModel.SelectedIndexChanged += (s, e) =>
            {
                UpdateModelDesc();
                if (_loading) return;
                SchedulePreset();
                SaveSettings();
            };
            _presetTimer.Tick += (s, e) =>
            {
                _presetTimer.Stop();
                RequestPreset();
            };
            DatasetManager.DatasetChanged += OnGlobalDatasetChanged;
            FormClosing += OnFormClosing;
            Resize += (s, e) => LayoutBottomCards();
            UpdateModelDesc();
            SetupTooltips();
            PlaceOnPrimaryScreen();
            LayoutBottomCards();
        }

        private void DisposeTrainerExtras()
        {
            DatasetManager.DatasetChanged -= OnGlobalDatasetChanged;
            if (_presetTimer != null)
            {
                try { _presetTimer.Stop(); _presetTimer.Dispose(); } catch { }
            }
            if (_tip != null)
            {
                try { _tip.Dispose(); } catch { }
                _tip = null;
            }
        }

        private void OnGlobalDatasetChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)(() => OnGlobalDatasetChanged(sender, e))); } catch { }
                return;
            }
            if (_running)
            {
                _pendingDatasetSyncAfterRun = true;
                AppendLog("提示：全局数据集已切换，本次训练结束后将自动同步新数据集目录。");
                return;
            }
            SyncDatasetDirsFromGlobal(Visible);
        }

        private static bool IsMatchingGlobalDataset(string imagesDir, string labelsDir)
        {
            if (!DatasetManager.IsRootReady) return false;
            return DatasetManager.IsSamePath(imagesDir, DatasetManager.ImagesDir) &&
                   DatasetManager.IsSamePath(labelsDir, DatasetManager.LabelsDir);
        }

        private void SyncDatasetDirsFromGlobal(bool triggerScan)
        {
            if (DatasetManager.IsRootReady)
            {
                _loading = true;
                try
                {
                    txtImages.Text = DatasetManager.ImagesDir;
                    txtLabels.Text = DatasetManager.LabelsDir;
                }
                finally { _loading = false; }
                _usingCustomDirs = false;
                UpdateDatasetModeUi();
                if (triggerScan && Directory.Exists(txtImages.Text) && Directory.Exists(txtLabels.Text))
                    RequestScan();
            }
            else if (!_usingCustomDirs)
            {
                _loading = true;
                try
                {
                    txtImages.Text = "";
                    txtLabels.Text = "";
                }
                finally { _loading = false; }
                _lastScan = null;
                _scanOk = false;
                UpdateDatasetModeUi();
                lblStatus.Text = "尚未设置数据集文件夹：请先点击顶部「选择数据集」或「迁移旧目录」（也可点右侧临时改选目录）";
                lblStatus.ForeColor = Ui.Warning;
                lblEta.Text = "请先点击顶部「选择数据集」，训练页将自动填入 图片 + 标注 并检查配对";
            }
        }

        internal void UpdateDatasetModeUi()
        {
            if (lblDataTitle == null) return;
            _usingCustomDirs = !string.IsNullOrEmpty(txtImages.Text) || !string.IsNullOrEmpty(txtLabels.Text)
                ? !IsMatchingGlobalDataset(txtImages.Text, txtLabels.Text)
                : false;

            if (_usingCustomDirs)
            {
                lblDataTitle.Text = "01   训练数据集（临时自定义目录）";
                lblDataTitle.ForeColor = Ui.Warning;
                if (btnUseDataset != null)
                {
                    btnUseDataset.Visible = DatasetManager.IsRootReady;
                    btnUseDataset.Enabled = !_running && DatasetManager.IsRootReady;
                }
            }
            else if (DatasetManager.IsRootReady)
            {
                lblDataTitle.Text = "01   训练数据集（自动同步全局数据集）";
                lblDataTitle.ForeColor = Ui.Text;
                if (btnUseDataset != null) btnUseDataset.Visible = false;
            }
            else
            {
                lblDataTitle.Text = "01   训练数据集（尚未设置全局数据集）";
                lblDataTitle.ForeColor = Ui.Warning;
                if (btnUseDataset != null) btnUseDataset.Visible = false;
            }
        }

        private void btnUseDataset_Click(object sender, EventArgs e)
        {
            if (_running || !DatasetManager.IsRootReady) return;
            SyncDatasetDirsFromGlobal(true);
            AppendLog("已恢复全局数据集目录：" + DatasetManager.ImagesDir + " / " + DatasetManager.LabelsDir);
        }

        /// <summary>响应窗体缩放，按 48% / 52% 平衡分配「每轮指标」与「运行日志」卡片宽度，并保持底栏零重叠。</summary>
        private void LayoutBottomCards()
        {
            if (cardEpochs == null || cardLog == null) return;
            int pad = Ui.PagePad;
            int gap = Ui.CardGap;
            int availW = Math.Max(400, ClientSize.Width - pad * 2 - gap);
            int leftW = (int)(availW * 0.48);
            int rightW = availW - leftW;
            int top = cardEpochs.Top;
            int h = Math.Max(120, ClientSize.Height - top - 88);
            cardEpochs.SetBounds(pad, top, leftW, h);
            cardLog.SetBounds(pad + leftW + gap, top, rightW, h);

            // 动态避让不同 Windows DPI 下的 chkAutoDeploy 实际宽度，保证与 lblResult 永不重叠
            if (chkAutoDeploy != null && lblResult != null)
            {
                int statusY = ClientSize.Height - 80;
                chkAutoDeploy.Location = new Point(pad, statusY);
                int resLeft = chkAutoDeploy.Right + 16;
                int resW = Math.Max(120, ClientSize.Width - resLeft - pad);
                lblResult.SetBounds(resLeft, statusY + 1, resW, 20);
            }
        }

        /// <summary>
        /// 主屏工作区居中；放不下时退到左上角，保证标题栏始终可拖动。
        /// </summary>
        private void PlaceOnPrimaryScreen()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            WindowState = FormWindowState.Normal;
            StartPosition = FormStartPosition.Manual;

            int w = Math.Min(Width, wa.Width);
            int h = Math.Min(Height, wa.Height);
            Size = new Size(w, h);

            if (Width <= wa.Width && Height <= wa.Height)
                Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
            else
                Location = new Point(wa.Left, wa.Top);
        }

        private void SetupTooltips()
        {
            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            _tip.SetToolTip(btnPickImages,
                "临时改选其他图片目录（仅作用于本次训练页，不修改顶部全局数据集设置）。");
            _tip.SetToolTip(btnPickLabels,
                "临时改选其他标注目录（仅作用于本次训练页，不修改顶部全局数据集设置；默认自动使用 数据集/标注）。");
            _tip.SetToolTip(btnUseDataset,
                "取消临时改选，恢复为顶部当前全局数据集的「图片 + 标注」目录。");
            _tip.SetToolTip(cboModel,
                "选择模型结构与大小（训练起点）：\n" +
                "n / s = 小模型，速度快，适合边缘设备\n" +
                "m = 中等，精度与速度平衡\n" +
                "l / x = 大模型，精度最高，需要 12GB+ 显存\n" +
                "切换模型后会自动按本机显存重新推荐 Batch 等参数");
            _tip.SetToolTip(numEpochs,
                "训练轮数（epochs）：把全部训练集图片从头到尾学几遍。\n" +
                "默认 60 轮适合多数场景；样本较少可适当加大，配合早停不会白跑。");
            _tip.SetToolTip(cboImgsz,
                "尺寸 imgsz：模型每次看的单张图块边长（像素）。\n" +
                "640 = 默认，精度与速度均衡；320 = 更快、更省内存，适合 K230 实时场景（小目标精度可能下降）。\n" +
                "本项目会自动把大图切成 640×640 小块再训练，新手保持 640 即可。");
            _tip.SetToolTip(cboDevice,
                "计算设备：有 NVIDIA 独立显卡时选「自动（推荐）」或 GPU 0（比 CPU 快几十倍）。");
            _tip.SetToolTip(cboOptimizer,
                "优化器：训练时调整模型参数的方法，新手保持 auto 自动选择即可。");
            _tip.SetToolTip(chkCosAnneal,
                "余弦退火 cos_lr：学习率按余弦曲线从 lr0 平滑衰减到很小。\n" +
                "前期步子大收敛快，后期步子小更精细，一般比阶梯衰减更稳。");
            _tip.SetToolTip(chkValManual,
                "训练集 = 平时做练习题（用来学特征）；验证集 = 期末考试卷（用来打分并挑选 best.pt）。\n" +
                "勾上后：验证集只用你亲手标过的图，不拿模型自己猜的伪标签当考卷，成绩更真实。\n" +
                "目录里有「_人工标注.txt」时自动生效，否则自动按整图随机划分。");
            _tip.SetToolTip(numLr0,
                "初始学习率 lr0：控制每步调整幅度。0.01 为常用起点，新手保持推荐值即可。");
            _tip.SetToolTip(numBatch,
                "批大小 Batch：一次同时喂给显卡多少张切片。\n" +
                "越大越稳越快但更占显存；显存不足报错时第一个调小它，点「恢复硬件推荐参数」会自动算好。");
            _tip.SetToolTip(numPatience,
                "早停耐心值 patience：连续多少轮验证集成绩 mAP 没再提高就提前结束训练，省时间防过拟合。\n" +
                "例如设 20：若第 15 轮成绩最好、后面 20 轮没超过，则在第 35 轮自动停训并保留第 15 轮的 best.pt。");
            _tip.SetToolTip(numWorkers,
                "数据读取进程数 workers。Windows 上 GPU 训练一般 4~8 即可。");
            _tip.SetToolTip(btnPreset, "按当前模型 + 本机显卡显存，一键恢复推荐的 Batch / 尺寸 / 进程数 / 学习率");
            _tip.SetToolTip(btnEnv, "打开「0. 运行环境」检查或一键安装 Python、PyTorch、CUDA、YOLO 依赖");
            _tip.SetToolTip(btnScan, "重新核对图片目录和标注目录，统计可用样本与类别分布");
            _tip.SetToolTip(btnClearLog, "清空界面上的日志文字（已写入磁盘的日志文件不受影响）");
            _tip.SetToolTip(lvEpochs,
                "每轮验证成绩表：\n" +
                "· 框损 / 类损：定位误差与分类误差，越训练越小说明在学进去\n" +
                "· 查准 P：报出来的缺陷里有多少是真的（越高误报越少）\n" +
                "· 查全 R：真实缺陷里找到了多少（越高漏检越少）\n" +
                "· mAP50：综合准确度（0~1，越高越好），最高那一轮会自动保存成最佳权重 best.pt");
            _tip.SetToolTip(btnDeploy, "把本次训练出的最佳权重 best.pt 复制到检测页默认权重目录，点完即可去「4. 缺陷检测」使用");
            if (chkAutoDeploy != null)
                _tip.SetToolTip(chkAutoDeploy, "勾上后：训练一结束就把 best.pt 自动部署到检测页，不用再手动点「部署到检测页」；\n取消勾选则训练完只保存权重，由你手动决定是否部署。");
            _tip.SetToolTip(btnExport, "把 best.pt 导出为 ONNX / OpenVINO 格式，供无独显电脑或工控机加速推理（常规在本机检测无需导出）");
            _tip.SetToolTip(btnKmodel,
                "一键把当前训练出的 best.pt 转成 K230 可运行的 kmodel：\n" +
                "自动导出 ONNX → 量化校准 → 编译 kmodel，输入尺寸取上方「尺寸」当前选择（推荐 320 或 640）。\n" +
                "需要已安装 nncase 与 nncase-kpu 2.11.0。");
            _tip.SetToolTip(btnOpenWork, "打开本次训练结果文件夹（内含最佳权重 best.pt、曲线图 results.png 与日志）");
            _tip.SetToolTip(btnStart, "自动拆分训练集与验证集、切块并开始训练，完成后生成最优权重 best.pt");
            _tip.SetToolTip(btnCancel, "立即终止当前正在运行的训练任务");
        }

        // ============================================================
        // 记住上次的参数（目录统一由全局 DatasetManager 管理，临时改选不改全局）
        // ============================================================

        private static string SettingsPath
        {
            get
            {
                string p = Path.Combine(AppEnv.SettingsDir, "settings.json");
                if (!File.Exists(p))
                {
                    try
                    {
                        string old = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            "YoloTrainer", "settings.json");
                        if (File.Exists(old)) File.Copy(old, p, false);
                    }
                    catch { }
                }
                return p;
            }
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                var d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                if (d == null) return;
                _loading = true;
                object v;

                if (d.TryGetValue("model", out v) && v != null && cboModel.Items.Contains(S(v)))
                    cboModel.SelectedItem = S(v);

                if (d.TryGetValue("epochs", out v)) numEpochs.Value = Clamp(D(v), numEpochs.Minimum, numEpochs.Maximum);
                if (d.TryGetValue("batch", out v)) numBatch.Value = Clamp(D(v), numBatch.Minimum, numBatch.Maximum);
                if (d.TryGetValue("lr0", out v)) numLr0.Value = Clamp(D(v), numLr0.Minimum, numLr0.Maximum);
                if (d.TryGetValue("workers", out v)) numWorkers.Value = Clamp(D(v), numWorkers.Minimum, numWorkers.Maximum);
                if (d.TryGetValue("patience", out v)) numPatience.Value = Clamp(D(v), numPatience.Minimum, numPatience.Maximum);

                if (d.TryGetValue("imgsz", out v) && v != null && cboImgsz.Items.Contains(S(v)))
                    cboImgsz.SelectedItem = S(v);

                if (d.TryGetValue("optimizer", out v) && v != null && cboOptimizer.Items.Contains(S(v)))
                    cboOptimizer.SelectedItem = S(v);

                if (d.TryGetValue("cos", out v)) chkCosAnneal.Checked = D(v) > 0;
                if (d.TryGetValue("autoDeploy", out v) && chkAutoDeploy != null) chkAutoDeploy.Checked = D(v) > 0;
                if (d.TryGetValue("savedDeviceIdx", out v)) _savedDeviceIdx = I(v);
            }
            catch { }
            finally { _loading = false; }
        }

        private void SaveSettings()
        {
            if (_loading) return;
            try
            {
                // 临时自定义目录不覆盖全局设置，持久化目录仅在遵循全局数据集时写入
                string saveImg = DatasetManager.IsRootReady ? DatasetManager.ImagesDir : (_usingCustomDirs ? "" : txtImages.Text);
                string saveLbl = DatasetManager.IsRootReady ? DatasetManager.LabelsDir : (_usingCustomDirs ? "" : txtLabels.Text);
                var d = new Dictionary<string, object>
                {
                    { "images", saveImg },
                    { "labels", saveLbl },
                    { "model", S(cboModel.SelectedItem) },
                    { "epochs", (int)numEpochs.Value },
                    { "batch", (int)numBatch.Value },
                    { "imgsz", S(cboImgsz.SelectedItem) },
                    { "lr0", (double)numLr0.Value },
                    { "workers", (int)numWorkers.Value },
                    { "patience", (int)numPatience.Value },
                    { "optimizer", S(cboOptimizer.SelectedItem) },
                    { "cos", chkCosAnneal.Checked ? 1 : 0 },
                    { "autoDeploy", (chkAutoDeploy == null || chkAutoDeploy.Checked) ? 1 : 0 },
                    { "savedDeviceIdx", _savedDeviceIdx >= 0 ? _savedDeviceIdx : (cboDevice.SelectedIndex < 0 ? 0 : cboDevice.SelectedIndex) },
                };
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                File.WriteAllText(SettingsPath, _json.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        // ============================================================
        // 日志
        // ============================================================

        private void AppendLog(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss ") + s;
            txtLog.AppendText(line + Environment.NewLine);
            if (!string.IsNullOrEmpty(_logPath))
            {
                try { File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8); }
                catch { }
            }
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        // ============================================================
        // 进程与协议
        // ============================================================

        private void KillProc()
        {
            try
            {
                if (_proc != null && !_proc.HasExited)
                {
                    // 训练时 ultralytics 会派生多个 worker 子进程，只 Kill 父进程会留下孤儿
                    using (var k = Process.Start(new ProcessStartInfo(
                        "taskkill", "/PID " + _proc.Id + " /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    }))
                    {
                        if (k != null) k.WaitForExit(5000);
                    }
                    _proc.WaitForExit(3000);
                }
            }
            catch { }
        }

        private bool EnsureProc()
        {
            if (_proc != null && !_proc.HasExited) return true;
            KillProc();
            string py = Cfg("YoloPython", DefaultPython);
            string script = Cfg("YoloTrainScript", DefaultTrainScript);
            if (string.IsNullOrEmpty(py) || !File.Exists(py) ||
                string.IsNullOrEmpty(script) || !File.Exists(script))
            {
                AppendLog("配置缺失：找不到 Python 或 train_server.py（请检查 App.config 的 YoloPython / YoloTrainScript）");
                return false;
            }
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = "-B -X utf8 \"" + script + "\"",
                WorkingDirectory = AppEnv.Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            AppEnv.ApplyPythonLaunch(psi, py);
            Dbg("launch file=" + psi.FileName + " args=" + psi.Arguments
                + " cwd=" + psi.WorkingDirectory
                + " envL=" + (psi.EnvironmentVariables.ContainsKey("__PYVENV_LAUNCHER__")
                              ? psi.EnvironmentVariables["__PYVENV_LAUNCHER__"] : "(none)"));
            _proc = new Process { StartInfo = psi };
            _proc.ErrorDataReceived += (s, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                try { BeginInvoke((Action)(() => AppendLog("  [py] " + e.Data))); } catch { }
            };
            _proc.Start();
            _in = new StreamWriter(_proc.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
            _proc.BeginErrorReadLine();
            _proc.EnableRaisingEvents = true;
            _proc.Exited += (s, e) => Dbg("process exited, code=" + SafeExitCode());

            Thread reader = new Thread(ReaderLoop) { IsBackground = true };
            reader.Start();
            AppendLog("已启动训练服务（Python 进程 pid=" + _proc.Id + "），正在探测硬件…");
            _serviceReady = false;
            UpdateStartEnabled();
            return true;
        }

        private void ScheduleEnsure(int ms)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s2, e2) =>
            {
                t.Stop();
                t.Dispose();
                if (_closing || _serviceReady) return;
                if (_proc == null || _proc.HasExited) EnsureProc();
            };
            t.Start();
        }

        private int SafeExitCode()
        {
            try { return _proc != null && _proc.HasExited ? _proc.ExitCode : int.MinValue; } catch { return int.MinValue; }
        }

        private void UpdateStartEnabled()
        {
            btnStart.Enabled = _serviceReady && !_running && !_kmodelRunning;
        }

        private static void Dbg(string s)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppEnv.SettingsDir, "svc_debug.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private void ReaderLoop()
        {
            try
            {
                string line;
                while ((line = _proc.StandardOutput.ReadLine()) != null)
                {
                    if (!line.StartsWith("{")) continue;
                    Dictionary<string, object> msg =
                        _json.Deserialize<Dictionary<string, object>>(line);
                    BeginInvoke((Action)(() => HandleLine(msg)));
                }
            }
            catch (Exception ex) { Dbg("ReaderLoop exception: " + ex); }
            int exitCode = -1;
            try { if (_proc != null) exitCode = _proc.ExitCode; } catch { }
            bool wasReady = _serviceReady;
            bool wasRunning = _running;
            BeginInvoke((Action)(() =>
            {
                if (IsDisposed) return;
                _serviceReady = false;
                UpdateStartEnabled();
                if (wasRunning || _running)
                {
                    _running = false;
                    SetBusy(false);
                    AppendLog("训练进程意外退出（退出码 " + exitCode + "，可能被取消或崩溃），请查看日志末尾的报错");
                    lblEta.Text = "训练中断";
                    if (_pendingDatasetSyncAfterRun)
                    {
                        _pendingDatasetSyncAfterRun = false;
                        SyncDatasetDirsFromGlobal(Visible);
                    }
                }
                else if (!wasReady && !_closing)
                {
                    if (_svcRetries < 3)
                    {
                        _svcRetries++;
                        AppendLog("训练服务启动失败（退出码 " + exitCode + "），0.8 秒后自动重试（第 " + _svcRetries + "/3 次）…");
                        ScheduleEnsure(800);
                    }
                    else if (_svcSlowRetries < 20)
                    {
                        _svcSlowRetries++;
                        if (!_svcSlowLogged)
                        {
                            _svcSlowLogged = true;
                            AppendLog("训练服务连续启动失败（退出码 " + exitCode + "），转为每 3 秒自动重连（最多约 1 分钟），无需操作；也可到「运行环境」页确认 Python 正常");
                        }
                        lblHw.Text = "训练服务未连接，正在自动重连…";
                        lblHw.ForeColor = Ui.Danger;
                        ScheduleEnsure(3000);
                    }
                    else
                    {
                        AppendLog("训练服务已退出（退出码 " + exitCode + "），自动重连已停止；点「检查数据集」可重新连接");
                        lblHw.Text = "训练服务未连接";
                        lblHw.ForeColor = Ui.Danger;
                    }
                }
                else
                {
                    AppendLog("训练服务已退出（退出码 " + exitCode + "）" +
                              (exitCode != 0 ? "，请查看日志中的 [py] 报错，或到「运行环境」页检查 Python / Torch" : ""));
                    if (!wasReady)
                    {
                        lblHw.Text = "训练服务未连接";
                        lblHw.ForeColor = Ui.Danger;
                    }
                }
            }));
        }

        private void Send(Dictionary<string, object> req)
        {
            _in.WriteLine(_json.Serialize(req));
        }

        // ============================================================
        // 配置与工具方法
        // ============================================================

        private const string DefaultPython = @".venv\Scripts\python.exe";
        private const string DefaultTrainScript = "train_server.py";
        private const string DefaultWeightsDir = @"runs\poc\weights";

        internal static string AppRoot
        {
            get { return AppEnv.Root; }
        }

        private static string Cfg(string key, string fallback)
        {
            return AppEnv.Cfg(key, fallback);
        }

        private static string S(object o) { return o == null ? null : o.ToString(); }
        private static double D(object o) { double v; return double.TryParse(S(o), out v) ? v : 0; }
        private static int I(object o) { return (int)Math.Round(D(o)); }

        internal static List<object> AsList(object o)
        {
            if (o == null) return null;
            var list = o as List<object>;
            if (list != null) return list;
            var arr = o as object[];
            if (arr != null) return arr.ToList();
            var ienum = o as System.Collections.IEnumerable;
            if (ienum != null && !(o is string)) return ienum.Cast<object>().ToList();
            return null;
        }

        private static string Fmt(object o, string fmt)
        {
            if (o == null || S(o) == "") return "-";
            return D(o).ToString(fmt);
        }

        // ============================================================
        // 进度行处理
        // ============================================================

        private void HandleLine(Dictionary<string, object> m)
        {
            object stageObj;
            m.TryGetValue("stage", out stageObj);
            string stage = S(stageObj);
            switch (stage)
            {
                case "ready":
                case "hw":
                {
                    _hw = m.ContainsKey("hw") ? m["hw"] as Dictionary<string, object> : null;
                    lblHw.Text = FormatHw(_hw);
                    lblHw.ForeColor = Ui.AccentText;
                    LogEnv(_hw, stage == "hw");
                    PopulateDeviceCombo(_hw);
                    if (!_serviceReady)
                    {
                        _serviceReady = true;
                        _svcRetries = 0;
                        _svcSlowRetries = 0;
                        _svcSlowLogged = false;
                        UpdateStartEnabled();
                        // 第一次连上且没有历史参数：自动按硬件推荐一次
                        if (!File.Exists(SettingsPath)) RequestPreset();
                    }
                    break;
                }

                case "preset":
                {
                    ApplyPreset(m);
                    string reason = m.ContainsKey("reason") ? S(m["reason"]) : "";
                    AppendLog("自动推荐参数：" + reason);
                    AppendLog(string.Format("  → Batch {0} · 尺寸 {1} · 进程 {2} · 学习率 {3} · 设备 {4}",
                        S(m["batch"]), S(m["imgsz"]), S(m["workers"]), S(m["lr0"]), S(m["device"])));
                    break;
                }

                case "device":
                {
                    string uiBatch = ((int)numBatch.Value).ToString();
                    string uiImgsz = S(cboImgsz.SelectedItem);
                    bool changed = uiBatch != S(m["batch"]) || uiImgsz != S(m["imgsz"]);
                    AppendLog("实际训练配置：device=" + S(m["device"]) + " · amp=" + S(m["amp"]) +
                              " · imgsz=" + S(m["imgsz"]) + " · batch=" + S(m["batch"]) +
                              " · workers=" + S(m["workers"]) + " · optimizer=" + S(m["optimizer"]) +
                              " · lr0=" + S(m["lr0"]) + " · patience=" + S(m["patience"]) +
                              " · close_mosaic=" + S(m["close_mosaic"]) + " · cos_lr=" + S(m["cos_lr"]));
                    if (changed)
                        AppendLog("  注意：为适配显存，后端把界面参数自动调整为 Batch " + uiBatch + "→" + S(m["batch"]) +
                                  "，尺寸 " + uiImgsz + "→" + S(m["imgsz"]));
                    break;
                }

                case "info":
                {
                    bool exists = m.ContainsKey("weights_exists") && m["weights_exists"] is bool && (bool)m["weights_exists"];
                    AppendLog("模型权重：" + S(m["weights"]) + (exists ? "（已找到）" : "（本地没有，训练时将自动下载）"));
                    var names = AsList(m.ContainsKey("names") ? m["names"] : null);
                    if (names != null && names.Count > 0)
                        AppendLog("类别：" + string.Join(" / ", names.Select(S).ToArray()));
                    break;
                }

                case "scan":
                    PrintScan(m["report"] as Dictionary<string, object>);
                    break;

                case "split":
                {
                    int tr = I(m["train"]), va = I(m["val"]);
                    bool manual = m.ContainsKey("mode") && S(m["mode"]) == "manual";
                    if (manual)
                        AppendLog("数据划分：训练集 " + tr + " 张（用来学习特征）/ 验证集 " + va + " 张（只用人工标注图打分，成绩更可信）");
                    else
                        AppendLog("数据划分：训练集 " + tr + " 张（用来学习特征）/ 验证集 " + va + " 张（按整图随机划分做考试打分，同一张图的切片不会串集）");
                    if (va == 0) AppendLog("  警告：验证集为空，训练后无法评估 mAP，建议至少标注 2 张以上图片");
                    _phaseT0 = DateTime.Now;
                    lblEta.Text = "正在切片（640×640，重叠 128）…";
                    break;
                }

                case "tile_progress":
                {
                    int done = I(m["done"]), total = I(m["total"]);
                    AppendLog(string.Format("切片 {0}/{1}：{2}（{3}，{4} 框）→ 保留正块 {5}，累计 {6} 块",
                        done, total, S(m["image"]), m.ContainsKey("split") && S(m["split"]) == "val" ? "验证" : "训练",
                        I(m["img_boxes"]), I(m["img_pos"]), I(m["tiles"])));
                    lblEta.Text = "正在切片 " + done + "/" + total + " 张，已生成 " + I(m["tiles"]) + " 块…";
                    break;
                }

                case "tile":
                {
                    double sec = (DateTime.Now - _phaseT0).TotalSeconds;
                    AppendLog(string.Format("切片完成：共 {0} 块（正样本 {1} / 负样本 {2}），{3} 个框实例，用时 {4:F1}s",
                        I(m["tiles"]), I(m["pos"]), I(m["neg"]), I(m["boxes"]), sec));
                    break;
                }

                case "train_start":
                    progressBar.Maximum = Math.Max(1, I(m["epochs"]));
                    progressBar.Value = 0;
                    lvEpochs.Items.Clear();
                    AppendLog("开始训练：共 " + I(m["epochs"]) + " 轮（首轮含初始化，会稍慢）…");
                    lblEpoch.Text = "第 0/" + I(m["epochs"]) + " 轮";
                    lblEta.Text = "第 1 轮进行中…";
                    break;

                case "epoch":
                {
                    int ep = I(m["epoch"]);
                    int total = I(m["total"]);
                    double sec = D(m["seconds"]);
                    double etaMin = D(m["eta_min"]);
                    bool best = m.ContainsKey("best") && m["best"] is bool && (bool)m["best"];
                    string boxTxt = Fmt(m.ContainsKey("box_loss") ? m["box_loss"] : null, "F3");
                    string clsTxt = Fmt(m.ContainsKey("cls_loss") ? m["cls_loss"] : null, "F3");
                    string pTxt = Fmt(m.ContainsKey("precision") ? m["precision"] : null, "F2");
                    string rTxt = Fmt(m.ContainsKey("recall") ? m["recall"] : null, "F2");
                    string mapTxt = Fmt(m.ContainsKey("map50") ? m["map50"] : null, "F3");
                    string map95Txt = Fmt(m.ContainsKey("map50_95") ? m["map50_95"] : null, "F3");

                    progressBar.Value = Math.Min(ep, progressBar.Maximum);
                    lblEpoch.Text = "第 " + ep + "/" + total + " 轮";
                    lblEta.Text = "本轮 " + sec.ToString("F1") + "s · 已用 " + ((DateTime.Now - _t0).TotalMinutes).ToString("F1") +
                                  " min · 预计剩余 " + etaMin.ToString("F1") + " min";
                    lvEpochs.BeginUpdate();
                    var item = new ListViewItem(new[]
                    {
                        ep.ToString(), boxTxt, clsTxt, pTxt, rTxt, mapTxt, map95Txt,
                        sec.ToString("F1"), etaMin.ToString("F1"),
                    });
                    lvEpochs.Items.Add(item);
                    lvEpochs.EndUpdate();
                    lvEpochs.EnsureVisible(lvEpochs.Items.Count - 1);

                    AppendLog(string.Format("第 {0}/{1} 轮 | box {2} cls {3} | P {4} R {5} | mAP50 {6} mAP50-95 {7} | {8:F1}s | 余 {9:F1} min{10}",
                        ep, total, boxTxt, clsTxt, pTxt, rTxt, mapTxt, map95Txt, sec, etaMin, best ? "  ★最佳" : ""));
                    break;
                }

                case "done":
                {
                    _running = false;
                    SetBusy(false);
                    _best = S(m["best"]);
                    btnExport.Enabled = true;
                    btnDeploy.Enabled = true;
                    btnKmodel.Enabled = !_kmodelRunning && !string.IsNullOrEmpty(_best) && File.Exists(_best);
                    btnOpenWork.Enabled = !string.IsNullOrEmpty(_workDir);

                    double totalSec = (DateTime.Now - _t0).TotalSeconds;
                    int epRun = m.ContainsKey("epochs_run") ? I(m["epochs_run"]) : 0;
                    int epPlan = m.ContainsKey("epochs_planned") ? I(m["epochs_planned"]) : 0;
                    int bestEp = m.ContainsKey("best_epoch") && m["best_epoch"] != null ? I(m["best_epoch"]) : 0;
                    var met = m["metrics"] as Dictionary<string, object>;
                    double map50 = met != null && met.ContainsKey("map50") ? D(met["map50"]) : 0;
                    double map95 = met != null && met.ContainsKey("map50_95") ? D(met["map50_95"]) : 0;
                    _lastMap50 = (met != null && met.ContainsKey("map50") && met["map50"] != null) ? (double?)map50 : null;
                    _lastMap95 = (met != null && met.ContainsKey("map50_95") && met["map50_95"] != null) ? (double?)map95 : null;

                    AppendLog("════════ 训练结束 ════════");
                    if (epRun > 0)
                        AppendLog(string.Format("轮次：实际完成 {0}/{1} 轮（{2}）· 最佳第 {3} 轮 · 总用时 {4:F0}s",
                            epRun, epPlan, epRun < epPlan ? "提前停止 / 早停" : "全部跑完", bestEp, totalSec));
                    if (met != null)
                    {
                        AppendLog("验证结果：mAP50 = " + map50.ToString("F3") + " · mAP50-95 = " + map95.ToString("F3"));
                        var per = AsList(met.ContainsKey("per_class") ? met["per_class"] : null);
                        if (per != null)
                        {
                            foreach (var o in per)
                            {
                                var pc = o as Dictionary<string, object>;
                                if (pc == null) continue;
                                AppendLog("  类别 " + S(pc["name"]) + "：mAP50 = " + Fmt(pc["map50"], "F3"));
                            }
                        }
                        if (met.ContainsKey("val_error") && met["val_error"] != null)
                            AppendLog("  验证阶段异常：" + S(met["val_error"]));
                    }
                    AppendLog("最佳权重 best.pt（所有轮次中验证集成绩最好的那版模型）：" + _best);
                    AppendLog("输出目录：" + _workDir + "（runs\\train 下有 results.png、混淆矩阵、PR 曲线）");
                    bool autoDeployed = false;
                    bool autoBlocked = false;
                    if (chkAutoDeploy != null && chkAutoDeploy.Checked && !string.IsNullOrEmpty(_best))
                    {
                        AppendLog("已勾选「训练完成后自动部署到检测页」，正在执行安全部署检查 …");
                        autoDeployed = DeployBest(false);
                        autoBlocked = !autoDeployed;
                    }
                    else
                    {
                        AppendLog("下一步：点左下角「部署到检测页」，然后切到左侧「4. 缺陷检测」试试识别效果！");
                    }
                    string deployHint = autoDeployed
                        ? "已安全部署（旧权重已自动备份），可去「4. 缺陷检测」试用"
                        : (autoBlocked ? "已拦截自动部署（见日志），如需覆盖请点「部署到检测页」" : "下一步点左下角「部署到检测页」");
                    lblResult.Text = string.Format("✓ 完成 · mAP50 {0:F3}（最佳第 {1} 轮）· {2}", map50, bestEp, deployHint);
                    lblEta.Text = autoDeployed
                        ? "训练完成并已安全自动部署！可去「4. 缺陷检测」查新图"
                        : (autoBlocked ? "训练完成（已拦截自动部署以保护原模型，详情见日志）" : "训练完成！下一步：点左下角「部署到检测页」→ 去「4. 缺陷检测」查新图");
                    if (_pendingDatasetSyncAfterRun)
                    {
                        _pendingDatasetSyncAfterRun = false;
                        SyncDatasetDirsFromGlobal(Visible);
                    }
                    break;
                }

                case "exported":
                {
                    _onnx = S(m["onnx"]);
                    _ov = S(m["openvino"]);
                    AppendLog("导出完成：");
                    AppendLog("  ONNX：" + _onnx);
                    if (!string.IsNullOrEmpty(_ov)) AppendLog("  OpenVINO：" + _ov);
                    else AppendLog("  OpenVINO 未导出" + (m.ContainsKey("ov_error") && m["ov_error"] != null ? "：" + S(m["ov_error"]) : ""));
                    lblEta.Text = "导出完成";
                    break;
                }

                case "error":
                {
                    _running = false;
                    SetBusy(false);
                    AppendLog("✖ 错误：" + S(m["error"]));
                    lblEta.Text = "出错了，看日志末尾";
                    if (lblEpoch.Text == "准备中…" || lblEpoch.Text == "未开始")
                        lblEpoch.Text = "已中止";
                    if (_pendingDatasetSyncAfterRun)
                    {
                        _pendingDatasetSyncAfterRun = false;
                        SyncDatasetDirsFromGlobal(Visible);
                    }
                    break;
                }

                default:
                    AppendLog("[" + stage + "] " + string.Join(" ", m.Select(kv => kv.Key + "=" + kv.Value).ToArray()));
                    break;
            }
        }

        private string FormatHw(Dictionary<string, object> hw)
        {
            if (hw == null) return "未知硬件";

            object err;
            if (hw.TryGetValue("torch_error", out err) && err != null)
                return "PyTorch 未安装：" + S(err);

            bool cuda = false;
            object cv;
            if (hw.TryGetValue("cuda_available", out cv) && cv is bool) cuda = (bool)cv;

            List<object> gpus = null;
            object gv;
            if (hw.TryGetValue("gpus", out gv)) gpus = AsList(gv);

            string torch = hw.ContainsKey("torch") && hw["torch"] != null ? S(hw["torch"]) : "?";
            string ul = hw.ContainsKey("ultralytics") && hw["ultralytics"] != null ? S(hw["ultralytics"]) : null;

            if (cuda && gpus != null && gpus.Count > 0)
            {
                var g = gpus[0] as Dictionary<string, object>;
                string name = g != null && g.ContainsKey("name") ? S(g["name"]) : "GPU";
                string mem = g != null && g.ContainsKey("mem_gb") ? S(g["mem_gb"]) : "?";
                string more = gpus.Count > 1 ? "（共 " + gpus.Count + " 块）" : "";
                return "CUDA ✓  " + name + " " + mem + "GB" + more + "  ·  Torch " + torch +
                       (ul != null ? "  ·  Ultralytics " + ul : "");
            }
            return "CPU 模式（未检测到 CUDA）  ·  Torch " + torch + (ul != null ? "  ·  Ultralytics " + ul : "");
        }

        private void LogEnv(Dictionary<string, object> hw, bool reprobe)
        {
            if (hw == null) return;
            AppendLog((reprobe ? "重新检测设备：" : "训练服务就绪：") + FormatHw(hw));
            string py = hw.ContainsKey("python") ? S(hw["python"]) : null;
            string exe = hw.ContainsKey("python_exe") ? S(hw["python_exe"]) : null;
            if (!string.IsNullOrEmpty(py)) AppendLog("  Python " + py + (exe != null ? "（" + exe + "）" : ""));
            string ul = hw.ContainsKey("ultralytics") ? S(hw["ultralytics"]) : null;
            string torch = hw.ContainsKey("torch") ? S(hw["torch"]) : null;
            string cu = hw.ContainsKey("cuda_version") ? S(hw["cuda_version"]) : null;
            AppendLog("  Torch " + (torch ?? "未安装") + (cu != null ? "（CUDA " + cu + "）" : "") +
                      (ul != null ? " · Ultralytics " + ul : ""));
            var gpus = hw.ContainsKey("gpus") ? AsList(hw["gpus"]) : null;
            if (gpus != null)
                foreach (var o in gpus)
                {
                    var g = o as Dictionary<string, object>;
                    if (g == null) continue;
                    AppendLog("  GPU " + S(g["idx"]) + "：" + S(g["name"]) + " · " + S(g["mem_gb"]) + "GB");
                }
        }

        private void PopulateDeviceCombo(Dictionary<string, object> hw)
        {
            int keep = cboDevice.SelectedIndex;
            if (_savedDeviceIdx >= 0) { keep = _savedDeviceIdx; _savedDeviceIdx = -1; }

            cboDevice.Items.Clear();
            cboDevice.Items.Add("自动（推荐）");
            cboDevice.Items.Add("CPU");

            bool cuda = false;
            object cv;
            if (hw != null && hw.TryGetValue("cuda_available", out cv) && cv is bool)
                cuda = (bool)cv;

            if (cuda)
            {
                object gv;
                var gpus = (hw != null && hw.TryGetValue("gpus", out gv)) ? AsList(gv) : null;
                if (gpus != null)
                    for (int i = 0; i < gpus.Count; i++)
                    {
                        var g = gpus[i] as Dictionary<string, object>;
                        if (g == null) continue;
                        string gname = g.ContainsKey("name") ? S(g["name"]) : "GPU";
                        if (gname.StartsWith("NVIDIA ")) gname = gname.Substring(7);
                        if (gname.StartsWith("GeForce ")) gname = gname.Substring(8);
                        cboDevice.Items.Add(string.Format("GPU {0} · {1} {2}GB",
                            i, gname, g.ContainsKey("mem_gb") ? S(g["mem_gb"]).Replace(".0", "") : "?"));
                    }
            }
            if (keep < 0 || keep >= cboDevice.Items.Count) keep = 0;
            cboDevice.SelectedIndex = keep;
        }

        private void UpdateModelDesc()
        {
            string m = S(cboModel.SelectedItem);
            if (m == null || lblModelDesc == null) return;
            string desc;
            lblModelDesc.Text = ModelDesc.TryGetValue(m, out desc) ? desc : m + " · 自定义模型";
        }

        private void ApplyPreset(Dictionary<string, object> p)
        {
            numBatch.Value = Clamp(D(p["batch"]), numBatch.Minimum, numBatch.Maximum);
            SetCombo(cboImgsz, S(p["imgsz"]));
            numWorkers.Value = Clamp(D(p["workers"]), numWorkers.Minimum, numWorkers.Maximum);
            numLr0.Value = Clamp(D(p["lr0"]), numLr0.Minimum, numLr0.Maximum);
            chkCosAnneal.Checked = D(p.ContainsKey("cos_lr") ? p["cos_lr"] : false) > 0;
            if (p.ContainsKey("optimizer"))
            {
                string opt = S(p["optimizer"]);
                if (cboOptimizer.Items.Contains(opt)) cboOptimizer.SelectedItem = opt;
            }

            if (p.ContainsKey("device") && S(p["device"]) == "cpu")
            {
                int idx = cboDevice.Items.IndexOf("CPU");
                if (idx >= 0) cboDevice.SelectedIndex = idx;
            }
            else if (p.ContainsKey("device"))
            {
                string s = "GPU " + S(p["device"]);
                int idx = cboDevice.Items.Cast<object>().Select(S).ToList().FindIndex(x => x.StartsWith(s));
                cboDevice.SelectedIndex = idx < 0 ? 0 : idx;
            }
            SaveSettings();
        }

        private static void SetCombo(ComboBox cb, string text)
        {
            if (text == null) return;
            int idx = cb.Items.Cast<object>().Select(S).ToList().IndexOf(text);
            if (idx >= 0) cb.SelectedIndex = idx;
            else if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static decimal Clamp(double v, decimal min, decimal max)
        {
            decimal d;
            try { d = (decimal)v; } catch { d = min; }
            if (d < min) return min;
            if (d > max) return max;
            return d;
        }

        // ============================================================
        // 数据集检查结果展示
        // ============================================================

        private void PrintScan(Dictionary<string, object> r)
        {
            if (r == null) return;
            _lastScan = r;
            int dirImages = r.ContainsKey("dir_images") ? I(r["dir_images"]) : I(r["images"]);
            int labelFiles = r.ContainsKey("label_files") ? I(r["label_files"]) : 0;
            int labeled = I(r["labeled"]);
            int emptyCnt = AsList(r.ContainsKey("empty_label") ? r["empty_label"] : null) != null
                ? AsList(r["empty_label"]).Count : 0;
            int unlabeledCnt = AsList(r.ContainsKey("unlabeled") ? r["unlabeled"] : null) != null
                ? AsList(r["unlabeled"]).Count : 0;
            var missing = AsList(r.ContainsKey("missing_image") ? r["missing_image"] : null);
            int missingCnt = missing != null ? missing.Count : 0;

            AppendLog(string.Format("数据检查：图片目录 {0} 张 · 标注文件 {1} 个 → 有框可用 {2} 张，空标签 {3} 张，缺图片 {4} 张",
                dirImages, labelFiles, labeled, emptyCnt, missingCnt));
            if (unlabeledCnt > 0)
                AppendLog("  有 " + unlabeledCnt + " 张图片没有对应标注，不会参与训练（可在「1-2. 准备与标注」用伪标签补标）");
            if (missingCnt > 0)
                AppendLog("  提示：" + missingCnt + " 个标注找不到同名图片，已被忽略，例如：" + S(missing[0]));

            var cls = r["classes"] as Dictionary<string, object>;
            int totalBoxes = 0;
            List<string> clsNames = ClassNames.Load(txtLabels.Text);
            if (cls != null && cls.Count > 0)
            {
                foreach (var kv in cls.OrderBy(k => I(k.Value)))
                {
                    int n = I(kv.Value);
                    totalBoxes += n;
                    string warn = n < 30 ? "   ← 框数偏少（建议 ≥50 个，否则该类学不好；可合并类别或补标图片）" : "";
                    AppendLog("  类别 " + ClassNames.Display(clsNames, I(kv.Key)) + "：" + n + " 个框" + warn);
                }
                if (!ClassNames.Exists(txtLabels.Text))
                    AppendLog("  提示：标注里只有数字 0/1，还没写类别名。在标注目录里新建 classes.txt，第一行写 class0 的缺陷名、第二行写 class1 的缺陷名，保存后重新扫描即可显示真实名字。");
            }
            var bwList = AsList(r.ContainsKey("box_w") ? r["box_w"] : null);
            var bhList = AsList(r.ContainsKey("box_h") ? r["box_h"] : null);
            if (bwList != null && bwList.Count > 0)
            {
                var bw = bwList.Select(D).ToList();
                string hTxt = "";
                if (bhList != null && bhList.Count > 0)
                {
                    var bh = bhList.Select(D).ToList();
                    hTxt = "，高 " + bh.Min().ToString("F0") + "~" + bh.Max().ToString("F0") + "px";
                }
                AppendLog("  框尺寸：宽 " + bw.Min().ToString("F0") + "~" + bw.Max().ToString("F0") + "px" + hTxt);
            }

            _scanOk = labeled > 0;
            if (_scanOk)
            {
                lblStatus.Text = string.Format("✓ 图片 {0} 张 · 有标注 {1} 张({2} 框) · 正常图空标签 {3} 张 · 未标注 {4} 张",
                    dirImages, labeled, totalBoxes, emptyCnt, unlabeledCnt);
                lblStatus.ForeColor = Ui.AccentText;
                lblEta.Text = "数据就绪！可直接点右下角「开始训练模型」（完成后产出权重 best.pt）";
            }
            else
            {
                lblStatus.Text = "未找到可用的带框标注：请确认数据集「图片/」与「标注/」已放入配对文件";
                lblStatus.ForeColor = Ui.Danger;
                lblEta.Text = "没有可用于训练的标注：请先完成标注或在「1-2. 准备与标注」页检查";
            }
            DatasetManager.NotifyCountsInvalidated();
        }

        // ============================================================
        // 界面动作
        // ============================================================

        private void SetBusy(bool busy)
        {
            btnStart.Enabled = !busy && _serviceReady && !_kmodelRunning;
            btnScan.Enabled = !busy;
            btnCancel.Enabled = busy;
            btnPickImages.Enabled = !busy;
            btnPickLabels.Enabled = !busy;
            if (btnKmodel != null)
                btnKmodel.Enabled = !busy && !_kmodelRunning && !string.IsNullOrEmpty(_best) && File.Exists(_best);
            if (btnUseDataset != null)
                btnUseDataset.Enabled = !busy && _usingCustomDirs && DatasetManager.IsRootReady;
            numEpochs.Enabled = !busy;
            numBatch.Enabled = !busy;
            numPatience.Enabled = !busy;
            cboModel.Enabled = !busy;
            cboImgsz.Enabled = !busy;
            cboDevice.Enabled = !busy;
            numWorkers.Enabled = !busy;
            numLr0.Enabled = !busy;
            chkCosAnneal.Enabled = !busy;
            chkValManual.Enabled = !busy;
            if (chkAutoDeploy != null) chkAutoDeploy.Enabled = !busy;
            cboOptimizer.Enabled = !busy;
            btnPreset.Enabled = !busy;
        }

        private void OnPathsChanged()
        {
            UpdateDatasetModeUi();
            SaveSettings();
            _lastScan = null;
            _scanOk = false;
            if (Directory.Exists(txtImages.Text) && Directory.Exists(txtLabels.Text))
            {
                RequestScan();
            }
            else
            {
                _scanOk = false;
                lblStatus.Text = DatasetManager.IsRootReady
                    ? "目录不存在：请点「恢复数据集」或重新选择有效目录"
                    : "尚未设置数据集文件夹：请先点击顶部「选择数据集」或「迁移旧目录」";
                lblStatus.ForeColor = Ui.Warning;
            }
        }

        private void RequestScan()
        {
            if (_running) return;
            if (!Directory.Exists(txtImages.Text) || !Directory.Exists(txtLabels.Text))
            {
                AppendLog("尚未找到有效的图片目录和标注目录：请先点击顶部「选择数据集」");
                return;
            }
            if (!EnsureProc()) return;
            AppendLog("正在检查数据集…");
            lblEta.Text = "正在检查数据集…";
            Send(new Dictionary<string, object>
            {
                { "cmd", "scan" },
                { "images", txtImages.Text },
                { "labels", txtLabels.Text },
            });
        }

        private void btnScan_Click(object sender, EventArgs e)
        {
            RequestScan();
        }

        private void btnPickImages_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "临时改选训练图片目录（不影响顶部全局数据集设置）",
                SelectedPath = Directory.Exists(txtImages.Text) ? txtImages.Text : (DatasetManager.IsRootReady ? DatasetManager.Root : null),
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                txtImages.Text = dlg.SelectedPath;
                if (!LooksLikeLabelDir(txtLabels.Text))
                    TryAutoFillLabels(dlg.SelectedPath);
                OnPathsChanged();
            }
        }

        private void btnPickLabels_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "临时改选训练标注目录（不影响顶部全局数据集设置）",
                SelectedPath = Directory.Exists(txtLabels.Text) ? txtLabels.Text : (DatasetManager.IsRootReady ? DatasetManager.Root : null),
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                txtLabels.Text = dlg.SelectedPath;
                if (!LooksLikeImageDir(txtImages.Text))
                    TryAutoFillImages(dlg.SelectedPath);
                OnPathsChanged();
            }
        }

        private static bool LooksLikeImageDir(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp") return true;
                }
            }
            catch { }
            return false;
        }

        private static bool LooksLikeLabelDir(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (string.Equals(Path.GetExtension(f), ".txt", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        private static HashSet<string> ImageBases(string dir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                        set.Add(Path.GetFileNameWithoutExtension(f));
                }
            }
            catch { }
            return set;
        }

        private static HashSet<string> LabelBases(string dir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (string.Equals(Path.GetExtension(f), ".txt", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(f).StartsWith("_")
                        && !ClassNames.IsClassFile(f))
                        set.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            return set;
        }

        /// <summary>临时选了图片目录后，自动找同名/同级标注目录。</summary>
        private void TryAutoFillLabels(string imagesDir)
        {
            try
            {
                var imgs = ImageBases(imagesDir);
                string best = null; int bestScore = 0;

                string sub = Path.Combine(imagesDir, "labels");
                int sc = LabelBases(sub).Intersect(imgs).Count();
                if (sc > 0) { best = sub; bestScore = sc; }

                DirectoryInfo parent = Directory.GetParent(imagesDir);
                if (parent != null)
                {
                    foreach (var d in parent.GetDirectories())
                    {
                        if (string.Equals(d.FullName, imagesDir, StringComparison.OrdinalIgnoreCase)) continue;
                        string name = d.Name.ToLowerInvariant();
                        bool looks = name.Contains("label") || d.Name.Contains("标注");
                        if (!looks) continue;
                        int score = LabelBases(d.FullName).Intersect(imgs).Count();
                        if (score > bestScore) { best = d.FullName; bestScore = score; }
                    }
                }
                if (best != null)
                {
                    txtLabels.Text = best;
                    AppendLog("已自动识别标注目录：" + best + "（匹配 " + bestScore + " 个同名标注）");
                }
            }
            catch { }
        }

        /// <summary>临时选了标注目录后，若图片目录还没定，自动找同级图片目录。</summary>
        private void TryAutoFillImages(string labelsDir)
        {
            try
            {
                var lbls = LabelBases(labelsDir);
                string best = null; int bestScore = 0;
                DirectoryInfo parent = Directory.GetParent(labelsDir);
                if (parent != null)
                {
                    foreach (var d in parent.GetDirectories())
                    {
                        if (string.Equals(d.FullName, labelsDir, StringComparison.OrdinalIgnoreCase)) continue;
                        int score = ImageBases(d.FullName).Intersect(lbls).Count();
                        if (score > bestScore) { best = d.FullName; bestScore = score; }
                    }
                }
                if (best != null)
                {
                    txtImages.Text = best;
                    AppendLog("已自动识别图片目录：" + best + "（匹配 " + bestScore + " 张图片）");
                }
            }
            catch { }
        }

        private void btnEnv_Click(object sender, EventArgs e)
        {
            using (var f = new EnvForm())
                f.ShowDialog(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureProc();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!EnvForm.MissingRequired()) return;
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        using (var f = new EnvForm())
                            f.ShowDialog(this);
                    }));
                }
                catch { }
            });

            if (!_usingCustomDirs && DatasetManager.IsRootReady)
            {
                SyncDatasetDirsFromGlobal(true);
            }
            else if (Directory.Exists(txtImages.Text) && Directory.Exists(txtLabels.Text))
            {
                RequestScan();
            }
        }

        private void SchedulePreset()
        {
            if (!EnsureProc()) return;
            _presetTimer.Stop();
            _presetTimer.Start();
        }

        private void RequestPreset(bool resetImgsz = false)
        {
            if (_running) return;
            if (!EnsureProc()) return;
            _presetSeq++;
            AppendLog("根据当前硬件和模型重新计算推荐参数…");
            // 自动推荐时保留界面已选尺寸；点「恢复硬件推荐参数」时才重置为 640
            int curImgsz = I(cboImgsz.SelectedItem);
            Send(new Dictionary<string, object>
            {
                { "cmd", "preset" },
                { "model", S(cboModel.SelectedItem) },
                { "imgsz", resetImgsz ? 640 : curImgsz },
            });
        }

        private void btnPreset_Click(object sender, EventArgs e)
        {
            RequestPreset(true);
        }

        private void btnClearLog_Click(object sender, EventArgs e)
        {
            txtLog.Clear();
        }

        private void btnOpenWork_Click(object sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_workDir) && Directory.Exists(_workDir))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _workDir + "\"") { UseShellExecute = true });
                else
                    AppendLog("还没有可打开的输出目录（先训练一次）");
            }
            catch (Exception ex)
            {
                AppendLog("打开目录失败：" + ex.Message);
            }
        }

        private string CurrentDeviceArg()
        {
            string device = cboDevice.SelectedItem == null ? "auto" : cboDevice.SelectedItem.ToString();
            if (device.StartsWith("GPU"))
            {
                int colon = device.IndexOf(':');
                if (colon > 4) device = device.Substring(4, colon - 4).Trim();
                else device = "0";
            }
            else if (device.StartsWith("CPU"))
            {
                device = "cpu";
            }
            else
            {
                device = "auto";
            }
            return device;
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (_running) return;
            if (!Directory.Exists(txtImages.Text) || !Directory.Exists(txtLabels.Text))
            {
                AppendLog("尚未设置有效的图片目录和标注目录：请先点击顶部「选择数据集」或临时改选目录");
                return;
            }
            if (_lastScan != null && !_scanOk)
            {
                MessageBox.Show(this,
                    "当前数据集检查没有发现可用的带框标注，无法训练。\n请确认数据集「图片/」与「标注/」已放入配对的 YOLO .txt 标注。",
                    "无法开始", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!EnsureProc()) return;

            string scriptDir = Path.GetDirectoryName(Cfg("YoloTrainScript", DefaultTrainScript));
            string work = Path.Combine(scriptDir, "train_runs", "ui_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(work);
            _workDir = work;
            _logPath = Path.Combine(work, "train.log");

            _running = true;
            _lastMap50 = null;
            _lastMap95 = null;
            _t0 = DateTime.Now;
            SetBusy(true);
            btnExport.Enabled = false;
            btnDeploy.Enabled = false;
            btnKmodel.Enabled = false;
            btnOpenWork.Enabled = true;
            lblResult.Text = "";
            progressBar.Value = 0;
            lblEpoch.Text = "准备中…";
            lblEta.Text = "正在检查数据集并切片…";
            lvEpochs.Items.Clear();

            AppendLog("────────── 开始训练 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ──────────");
            AppendLog("工作目录：" + work);
            AppendLog("日志文件：" + _logPath);
            AppendLog(string.Format("界面参数：模型 {0} · 轮数 {1} · Batch {2} · 尺寸 {3} · 设备 {4} · 学习率 {5} · 进程 {6} · 早停 {7} · 优化器 {8} · 余弦退火 {9}",
                S(cboModel.SelectedItem), (int)numEpochs.Value, (int)numBatch.Value, S(cboImgsz.SelectedItem),
                cboDevice.SelectedItem, numLr0.Value, (int)numWorkers.Value, (int)numPatience.Value,
                S(cboOptimizer.SelectedItem), chkCosAnneal.Checked ? "开" : "关"));

            var req = new Dictionary<string, object>
            {
                { "cmd", "train" },
                { "images", txtImages.Text },
                { "labels", txtLabels.Text },
                { "work", work },
                { "epochs", (int)numEpochs.Value },
                { "model", S(cboModel.SelectedItem) },
                { "batch", (int)numBatch.Value },
                { "patience", (int)numPatience.Value },
                { "device", CurrentDeviceArg() },
                { "imgsz", I(cboImgsz.SelectedItem) },
                { "workers", (int)numWorkers.Value },
                { "lr0", (double)numLr0.Value },
                { "cos_lr", chkCosAnneal.Checked },
                { "val_manual", chkValManual.Checked },
                { "names", null },
            };
            string opt = S(cboOptimizer.SelectedItem);
            if (!string.IsNullOrEmpty(opt) && opt != "auto") req["optimizer"] = opt;

            Send(req);
            SaveSettings();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            if (!_running)
            {
                SetBusy(false);
                return;
            }
            if (MessageBox.Show(this,
                    "确定要取消当前训练吗？\n已完成的轮次不会保留（本次输出目录会留下半成品）。",
                    "取消训练", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            KillProc();
            _proc = null;
            _running = false;
            SetBusy(false);
            AppendLog("已取消训练（手动终止）");
            lblEpoch.Text = "已取消";
            lblEta.Text = "训练已取消";
            if (_pendingDatasetSyncAfterRun)
            {
                _pendingDatasetSyncAfterRun = false;
                SyncDatasetDirsFromGlobal(Visible);
            }
        }

        private void btnExport_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_best)) return;
            if (!EnsureProc()) return;
            AppendLog("开始导出 ONNX（动态 batch）与 OpenVINO，可能需要半分钟到两分钟…");
            lblEta.Text = "正在导出模型…";
            Send(new Dictionary<string, object> { { "cmd", "export" }, { "weights", _best }, { "imgsz", 640 } });
        }

        private string ResolveKmodelCalibDir()
        {
            // 优先用本次训练生成的验证集切片；没有则退回训练切片或原始图片目录
            if (!string.IsNullOrEmpty(_workDir))
            {
                string val = Path.Combine(_workDir, "tiled", "images", "val");
                if (Directory.Exists(val)) return val;
                string train = Path.Combine(_workDir, "tiled", "images", "train");
                if (Directory.Exists(train)) return train;
            }
            if (!string.IsNullOrEmpty(_best) && File.Exists(_best))
            {
                try
                {
                    DirectoryInfo weightsDir = new FileInfo(_best).Directory;
                    if (weightsDir != null && weightsDir.Parent != null &&
                        weightsDir.Parent.Parent != null && weightsDir.Parent.Parent.Parent != null)
                    {
                        string work = weightsDir.Parent.Parent.Parent.FullName;
                        string val = Path.Combine(work, "tiled", "images", "val");
                        if (Directory.Exists(val)) return val;
                        string train = Path.Combine(work, "tiled", "images", "train");
                        if (Directory.Exists(train)) return train;
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(txtImages.Text) && Directory.Exists(txtImages.Text))
                return txtImages.Text;
            return null;
        }

        private void SetKmodelBusy(bool busy)
        {
            _kmodelRunning = busy;
            bool hasBest = !string.IsNullOrEmpty(_best) && File.Exists(_best);
            btnKmodel.Enabled = !busy && !_running && hasBest;
            btnExport.Enabled = !busy && !_running && hasBest;
            btnDeploy.Enabled = !busy && !_running && hasBest;
            btnStart.Enabled = !busy && !_running && _serviceReady;
            btnCancel.Enabled = !busy && _running;
            btnOpenWork.Enabled = !busy && !_running && !string.IsNullOrEmpty(_workDir);
            cboImgsz.Enabled = !busy && !_running;
            btnScan.Enabled = !busy && !_running;
            btnPreset.Enabled = !busy && !_running;
            btnPickImages.Enabled = !busy && !_running;
            btnPickLabels.Enabled = !busy && !_running;
            if (btnUseDataset != null)
                btnUseDataset.Enabled = !busy && !_running && _usingCustomDirs && DatasetManager.IsRootReady;
        }

        private void KillKmodelProc()
        {
            try
            {
                Process p = _kmodelProc;
                if (p != null && !p.HasExited)
                {
                    using (var k = Process.Start(new ProcessStartInfo(
                        "taskkill", "/PID " + p.Id + " /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    }))
                    {
                        if (k != null) k.WaitForExit(5000);
                    }
                    p.WaitForExit(3000);
                }
            }
            catch { }
        }

        private void btnKmodel_Click(object sender, EventArgs e)
        {
            if (_kmodelRunning) return;
            if (_running)
            {
                AppendLog("训练进行中，请等训练结束后再生成 kmodel");
                return;
            }
            if (string.IsNullOrEmpty(_best) || !File.Exists(_best))
            {
                AppendLog("尚未找到训练好的 best.pt：请先完成一次训练");
                return;
            }

            string py = Cfg("YoloPython", DefaultPython);
            if (string.IsNullOrEmpty(py) || !File.Exists(py))
            {
                AppendLog("找不到 Python 解释器：" + py + "（请先到「0. 运行环境」检查）");
                return;
            }
            string script = Path.Combine(AppEnv.Root, "export_kmodel.py");
            if (!File.Exists(script))
            {
                AppendLog("找不到 kmodel 转换脚本：" + script);
                return;
            }

            string imgszTxt = S(cboImgsz.SelectedItem);
            int imgsz;
            if (string.IsNullOrEmpty(imgszTxt) || !int.TryParse(imgszTxt, out imgsz) ||
                imgsz <= 0 || imgsz % 32 != 0)
            {
                AppendLog("当前尺寸无效：" + imgszTxt + "（K230 要求输入边长为 32 的倍数，例如 320 或 640）");
                return;
            }
            string calib = ResolveKmodelCalibDir();
            if (string.IsNullOrEmpty(calib) || !Directory.Exists(calib))
            {
                AppendLog("找不到量化校准图片目录（需要本次训练生成的 tiled\\images\\val 或数据集图片目录）");
                return;
            }

            var sb = new StringBuilder();
            sb.Append("-B -u -X utf8 \"").Append(script).Append("\"");
            sb.Append(" --weights \"").Append(_best).Append("\"");
            sb.Append(" --imgsz ").Append(imgsz);
            sb.Append(" --calib-dir \"").Append(calib).Append("\"");
            // 不传 --skip-export：保证 ONNX 的输入尺寸与本次选择的 imgsz 一致

            var psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = sb.ToString(),
                WorkingDirectory = AppEnv.Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            // nncase 需要 .NET 7 运行时；本机只装了更高版本时允许向上滚动
            psi.EnvironmentVariables["DOTNET_ROLL_FORWARD"] = "Major";
            AppEnv.ApplyPythonLaunch(psi, py);

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, ev) =>
            {
                if (ev.Data == null) return;
                try { BeginInvoke((Action)(() => AppendLog("  [kmodel] " + ev.Data))); } catch { }
            };
            p.ErrorDataReceived += (s, ev) =>
            {
                if (string.IsNullOrEmpty(ev.Data)) return;
                try { BeginInvoke((Action)(() => AppendLog("  [kmodel:err] " + ev.Data))); } catch { }
            };
            p.Exited += (s, ev) =>
            {
                try { p.WaitForExit(); } catch { }
                int code = -1;
                try { code = p.ExitCode; } catch { }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_kmodelProc != p) return;
                        _kmodelProc = null;
                        SetKmodelBusy(false);
                        if (code == 0)
                        {
                            string km = Path.ChangeExtension(_best, ".kmodel");
                            if (File.Exists(km))
                            {
                                long bytes = new FileInfo(km).Length;
                                AppendLog("════════ K230 kmodel 生成完成 ════════");
                                AppendLog("kmodel 路径：" + km + "（" + (bytes / 1024.0).ToString("F1") + " KB）");
                                lblEta.Text = "kmodel 已生成：" + km;
                            }
                            else
                            {
                                AppendLog("转换脚本已结束，但未找到 kmodel 输出：" + km);
                                lblEta.Text = "kmodel 未找到，请看日志";
                            }
                        }
                        else
                        {
                            AppendLog("✖ kmodel 生成失败（退出码 " + code +
                                      "），请查看上方日志；常见原因：nncase / nncase-kpu 未安装或版本不一致" +
                                      "；若卡在 onnxslim 崩溃（-1073741819），直接重新点击生成即可（新版已跳过 simplify）");
                            lblEta.Text = "kmodel 生成失败，看日志末尾";
                        }
                    }));
                }
                catch { }
            };

            _kmodelProc = p;
            SetKmodelBusy(true);
            AppendLog("────────── 生成 K230 kmodel " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ──────────");
            AppendLog("权重：" + _best);
            AppendLog("输入尺寸：" + imgsz + "×" + imgsz + " · 校准图目录：" + calib);
            AppendLog("流程：best.pt → ONNX → 量化校准 → kmodel，可能需要 1~3 分钟…");
            lblEta.Text = "正在生成 K230 kmodel（ONNX → 校准 → 编译）…";
            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                _kmodelProc = null;
                SetKmodelBusy(false);
                AppendLog("✖ 启动 kmodel 转换失败：" + ex.Message);
                lblEta.Text = "kmodel 转换启动失败";
            }
        }

        private void btnDeploy_Click(object sender, EventArgs e)
        {
            DeployBest(true);
        }

        private double? ReadDeployedMap50(string weightsDir)
        {
            try
            {
                string metaPath = Path.Combine(weightsDir, "best_meta.json");
                if (!File.Exists(metaPath)) return null;
                var d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(metaPath, Encoding.UTF8));
                object v;
                if (d != null && d.TryGetValue("map50", out v) && v != null)
                    return D(v);
            }
            catch { }
            return null;
        }

        private void WriteDeployedMeta(string weightsDir)
        {
            try
            {
                var meta = new Dictionary<string, object>
                {
                    { "map50", _lastMap50.HasValue ? (object)Math.Round(_lastMap50.Value, 4) : null },
                    { "map50_95", _lastMap95.HasValue ? (object)Math.Round(_lastMap95.Value, 4) : null },
                    { "model", S(cboModel.SelectedItem) },
                    { "deployed_at", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                    { "source_work", _workDir ?? "" },
                };
                string metaPath = Path.Combine(weightsDir, "best_meta.json");
                File.WriteAllText(metaPath, _json.Serialize(meta), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>同目录临时文件 + 原子替换，防止 detect_server.py 热重载读到半截权重。</summary>
        private static void AtomicCopyFile(string src, string dst)
        {
            string dir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = dst + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(src, tmp, true);
                if (File.Exists(dst))
                    File.Replace(tmp, dst, null, true);
                else
                    File.Move(tmp, dst);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        /// <summary>覆盖前自动备份旧 best.pt 到同级 old_weights/ 目录（滚动保留最近 5 份，便于随时回滚）。</summary>
        private string BackupExistingBest(string weightsDir)
        {
            string dstBest = Path.Combine(weightsDir, "best.pt");
            if (!File.Exists(dstBest)) return null;
            try
            {
                string parent = Directory.GetParent(weightsDir) != null
                    ? Directory.GetParent(weightsDir).FullName
                    : weightsDir;
                string bakDir = Path.Combine(parent, "old_weights");
                Directory.CreateDirectory(bakDir);
                string bakPath = Path.Combine(bakDir, "best_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".pt");
                File.Copy(dstBest, bakPath, true);
                // 仅保留最新 5 份备份，避免长期积累占用过多磁盘
                var olds = Directory.GetFiles(bakDir, "best_*.pt")
                    .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                    .Skip(5)
                    .ToList();
                foreach (var old in olds)
                {
                    try { File.Delete(old); } catch { }
                }
                return bakPath;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 把本次最佳权重安全部署到检测页默认权重目录（旧权重自动备份 + 原子替换 + 自动部署精度退化拦截）。
        /// confirm=true 时先弹窗确认（手动点按钮）；自动部署传 false，返回是否实际完成部署。
        /// </summary>
        private bool DeployBest(bool confirm)
        {
            if (string.IsNullOrEmpty(_best) || !File.Exists(_best)) return false;
            string weightsDir = Cfg("YoloWeightsDir", DefaultWeightsDir);
            double? prevMap50 = ReadDeployedMap50(weightsDir);

            // 自动部署防退化保护：新模型 mAP50 为 0 或较当前线上模型大幅退化 ≥ 0.05 时，拒绝静默覆盖
            if (!confirm && File.Exists(Path.Combine(weightsDir, "best.pt")))
            {
                if (_lastMap50.HasValue && _lastMap50.Value <= 0.001)
                {
                    AppendLog("⚠ 自动部署已拦截：本次验证 mAP50 = 0.000（疑似数据或训练异常），为保护线上 best.pt 未自动覆盖；如确认要替换请手动点击「部署到检测页」。");
                    return false;
                }
                if (_lastMap50.HasValue && prevMap50.HasValue && prevMap50.Value >= 0.10
                    && _lastMap50.Value < prevMap50.Value - 0.05)
                {
                    AppendLog(string.Format(
                        "⚠ 自动部署已拦截：本次 mAP50 = {0:F3} 较当前线上模型（{1:F3}）下降超过 0.05，已保护旧 best.pt；如确需覆盖请手动点击「部署到检测页」。",
                        _lastMap50.Value, prevMap50.Value));
                    return false;
                }
            }

            if (confirm)
            {
                string cmp = "";
                if (_lastMap50.HasValue)
                {
                    cmp = prevMap50.HasValue
                        ? string.Format("\n精度对比：当前线上 mAP50 = {0:F3} → 本次训练 mAP50 = {1:F3}", prevMap50.Value, _lastMap50.Value)
                        : string.Format("\n本次训练验证 mAP50 = {0:F3}", _lastMap50.Value);
                }
                if (MessageBox.Show(this,
                        "将把本次训练的权重安全部署到检测页使用的权重目录：\n" + weightsDir + cmp +
                        "\n\n将原子替换：best.pt" + (_onnx != null && File.Exists(_onnx) ? "、best.onnx" : "") +
                        "\n旧版 best.pt 会自动备份到 old_weights 目录（可随时回滚）。检测页下次识别即自动生效。继续？",
                        "部署到检测页", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return false;
            }
            try
            {
                Directory.CreateDirectory(weightsDir);
                string bakPath = BackupExistingBest(weightsDir);
                if (!string.IsNullOrEmpty(bakPath))
                    AppendLog("已自动备份旧权重 → " + bakPath);
                string dstBest = Path.Combine(weightsDir, "best.pt");
                AtomicCopyFile(_best, dstBest);
                WriteDeployedMeta(weightsDir);
                AppendLog("已原子部署 best.pt → " + dstBest);
                if (_onnx != null && File.Exists(_onnx))
                {
                    string dstOnnx = Path.Combine(weightsDir, "best.onnx");
                    AtomicCopyFile(_onnx, dstOnnx);
                    AppendLog("已原子部署 best.onnx → " + dstOnnx);
                }
                if (_ov != null && Directory.Exists(_ov))
                {
                    string dst = Path.Combine(weightsDir, "best_openvino_model");
                    CopyDir(_ov, dst);
                    AppendLog("已部署 OpenVINO 目录 → " + dst);
                }
                AppendLog("✓ 部署完成：请切到左侧「4. 缺陷检测」，检测服务将自动热重载新权重 best.pt！");
                lblEta.Text = "✓ 已安全部署 best.pt（旧权重已备份），可去「4. 缺陷检测」试用";
                return true;
            }
            catch (Exception ex)
            {
                AppendLog("部署失败：" + ex.Message);
                return false;
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_running)
            {
                if (MessageBox.Show(this, "训练仍在进行，关闭窗口会立即终止训练。确定关闭？",
                        "正在训练", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                {
                    e.Cancel = true;
                    return;
                }
            }
            if (_kmodelRunning)
            {
                if (MessageBox.Show(this, "kmodel 仍在生成，关闭窗口会立即终止转换。确定关闭？",
                        "正在生成 kmodel", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                {
                    e.Cancel = true;
                    return;
                }
            }
            _closing = true;
            SaveSettings();
            KillProc();
            KillKmodelProc();
        }

        private static void CopyDir(string src, string dst)
        {
            if (Directory.Exists(dst)) Directory.Delete(dst, true);
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }
    }
}
