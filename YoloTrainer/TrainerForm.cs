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

namespace YoloTrainer
{
    /// <summary>
    /// YOLO 训练工具：选数据集 -> 预检 -> 切片 -> 训练（实时轮次/指标）-> 导出/部署。
    /// 训练本体在 Python 侧 train_server.py 跑，本界面只发请求、读 JSON 进度行。
    /// </summary>
    public partial class TrainerForm : Form
    {
        private Process _proc;
        private StreamWriter _in;      // UTF-8 包装后的 stdin
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private bool _running;
        private string _best;          // 训练完成的 best.pt
        private string _onnx;
        private string _ov;
        private Dictionary<string, object> _hw;    // 硬件探测结果（ready 阶段带回）

        // ---- 动态创建的第二行参数控件（Designer 不动，运行时 Add 到 cardParam） ----
        private ComboBox _cboImgsz, _cboDevice, _cboOptimizer;
        private NumericUpDown _numWorkers, _numLr0;
        private CheckBox _chkCosAnneal;
        private Label _lblHw, _lblImgsz, _lblDevice, _lblOpt, _lblWorkers, _lblLr0;
        private UiButton _btnPreset;
        private Label _lblModelDesc, _lblParamTip;
        private ToolTip _tip;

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
            BuildExtraControls();
            ApplyResponsiveLayout();

            cboModel.SelectedIndex = 0;
            FormClosing += (s, e) => KillProc();
            PlaceOnPrimaryScreen();
        }

        /// <summary>
        /// 主屏工作区居中；放不下时退到左上角，保证标题栏始终可拖动。
        /// 避免 CenterScreen 在多屏 / 已断开副屏的情况下把窗口算到屏幕外。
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

        // ============================================================
        // 第二行参数控件（动态创建，保持 Designer 文件零改动）
        // ============================================================

        private void BuildExtraControls()
        {
            // ---- 先把原来在行 1 的 batch/patience 挪到行 2 右侧（行 1 现在让给 imgsz + device） ----
            lblBatch.Location = new Point(16, 86);
            numBatch.Location = new Point(54, 82);

            lblPatience.Location = new Point(126, 86);
            numPatience.Location = new Point(168, 82);

            // ---- 行 2 中间：imgsz ----
            _lblImgsz = new Label { Text = "尺寸", AutoSize = true,
                Location = new Point(246, 86), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Font = Ui.Font(9F) };
            _cboImgsz = new ComboBox
            {
                FlatStyle = FlatStyle.Flat,
                Font = Ui.Font(9F),
                Location = new Point(282, 81),
                Size = new Size(72, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cboImgsz.Items.AddRange(new object[] { 640, 960, 1280, 1920, 2560 });
            _cboImgsz.SelectedIndex = 0;   // 默认 640

            // ---- 行 2 右侧：device ----
            _lblDevice = new Label { Text = "设备", AutoSize = true,
                Location = new Point(366, 86), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Font = Ui.Font(9F) };
            _cboDevice = new ComboBox
            {
                FlatStyle = FlatStyle.Flat,
                Font = Ui.Font(9F),
                Location = new Point(402, 81),
                Size = new Size(120, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cboDevice.Items.Add("auto");       // ready 之后根据探测动态填充
            _cboDevice.SelectedIndex = 0;

            // ---- 推荐按钮 ----
            _btnPreset = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "自动推荐",
                Location = new Point(532, 80),
                Size = new Size(100, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnPreset.Click += (s, e) => RequestPreset();

            // ---- workers ----
            _lblWorkers = new Label { Text = "进程", AutoSize = true,
                Location = new Point(644, 86), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Font = Ui.Font(9F) };
            _numWorkers = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle,
                Font = Ui.Font(9F),
                Location = new Point(680, 82),
                Size = new Size(54, 23),
                Minimum = 0, Maximum = 16, Value = 4
            };

            // ---- lr0 ----
            _lblLr0 = new Label { Text = "LR", AutoSize = true,
                Location = new Point(742, 86), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Font = Ui.Font(9F) };
            _numLr0 = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle,
                Font = Ui.Font(9F),
                Location = new Point(770, 82),
                Size = new Size(68, 23),
                DecimalPlaces = 4, Increment = 0.001M,
                Minimum = 0.0001M, Maximum = 0.1M, Value = 0.01M
            };

            // ---- cos annealing ----
            _chkCosAnneal = new CheckBox
            {
                Text = "余弦退火",
                AutoSize = true,
                Location = new Point(848, 84),
                ForeColor = Ui.Text, BackColor = Color.Transparent,
                Font = Ui.Font(9F)
            };

            // ---- optimizer：藏在右下角一个小下拉（默认 auto，大部分人不用改） ----
            _lblOpt = new Label { Text = "优化器", AutoSize = true,
                Location = new Point(126, 50), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Font = Ui.Font(9F), Visible = false };   // 先隐藏，有需要再开
            _cboOptimizer = new ComboBox
            {
                FlatStyle = FlatStyle.Flat,
                Font = Ui.Font(9F),
                Location = new Point(176, 45),
                Size = new Size(96, 25),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Visible = false
            };
            _cboOptimizer.Items.AddRange(new object[] { "auto", "SGD", "AdamW", "Adam" });
            _cboOptimizer.SelectedIndex = 0;

            // ---- 全部加到 cardParam ----
            cardParam.Controls.AddRange(new Control[] {
                _lblImgsz, _cboImgsz,
                _lblDevice, _cboDevice,
                _btnPreset,
                _lblWorkers, _numWorkers,
                _lblLr0, _numLr0,
                _chkCosAnneal,
                _lblOpt, _cboOptimizer,
            });

            // ---- 硬件信息标签（放在标题下面） ----
            _lblHw = new Label
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                Font = Ui.Font(9F),
                ForeColor = Ui.Accent,
                Location = new Point(22, 66),
                Text = "点击“开始训练”将自动探测硬件…"
            };
            this.Controls.Add(_lblHw);

            // ---- 参数卡底部常驻说明：左边跟着模型变，右边是固定要点 ----
            _lblModelDesc = new Label
            {
                AutoSize = false,
                Size = new Size(516, 16),
                Location = new Point(16, 108),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                Font = Ui.Font(8F),
                AutoEllipsis = true,
            };
            _lblParamTip = new Label
            {
                AutoSize = false,
                Size = new Size(400, 16),
                Location = new Point(538, 108),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                Font = Ui.Font(8F),
                AutoEllipsis = true,
                Text = "尺寸 = 训练时把图缩放到的边长，越大越准越慢 · 余弦退火 = 学习率平滑衰减",
            };
            cardParam.Controls.AddRange(new Control[] { _lblModelDesc, _lblParamTip });

            cboModel.SelectedIndexChanged += (s, e) => UpdateModelDesc();
            UpdateModelDesc();

            // ---- 悬停说明 ----
            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 200, ReshowDelay = 100 };
            _tip.SetToolTip(cboModel,
                "n / s = 小模型，速度快，适合 K230 等边缘设备\n" +
                "m = 中等，精度与速度平衡\n" +
                "l / x = 大模型，精度最高，但需要大显存\n" +
                "YOLO11 与 YOLOv8 用法相同，同规模下 YOLO11 精度通常更好");
            _tip.SetToolTip(_cboImgsz,
                "尺寸 imgsz：训练/推理时把图像缩放到的边长（像素）。\n" +
                "图像会先等比缩放到 imgsz×imgsz 再送进网络。\n" +
                "640：最快，小目标容易糊\n" +
                "960 / 1280：针脚这类小目标更清晰，推荐\n" +
                "1920 / 2560：细节最全，但速度慢、显存占用成倍增加");
            _tip.SetToolTip(_chkCosAnneal,
                "余弦退火 cos_lr：学习率按余弦曲线从 lr0 平滑衰减到很小。\n" +
                "训练前期步子大、收敛快；后期步子小、更精细。\n" +
                "一般比阶梯式衰减收敛更稳，建议勾选。");
            _tip.SetToolTip(_numLr0,
                "初始学习率 lr0：控制每步更新幅度。\n" +
                "0.01 = 常用起点；太大容易发散，太小收敛很慢。");
            _tip.SetToolTip(numBatch,
                "批大小 batch：一次喂给网络多少张图，凑满一批才更新一次权重。\n" +
                "大一点：梯度更稳、吞吐更高，但显存占用成倍增加\n" +
                "小一点：显存省，但每步噪声大、训练更慢\n" +
                "显存不足报 OOM 时，第一个就降它。");
            _tip.SetToolTip(numPatience,
                "耐心值 patience（早停）：连续多少轮 mAP 没有变好就自动停训。\n" +
                "例如设 20、总轮数 60：第 15 轮出现最好成绩，之后 20 轮都没超过，\n" +
                "就在第 35 轮自动停止，省下剩余时间，也避免过拟合。\n" +
                "样本少（几十张）时前期波动大，别设太小，20~30 比较稳。");
            _tip.SetToolTip(_numWorkers,
                "数据加载进程数 workers。Windows 上 GPU 训练 8 左右够用，CPU 训练建议 4。");
            _tip.SetToolTip(_btnPreset,
                "根据本机显卡/CPU 自动推荐 batch、尺寸、进程数和学习率");
            _tip.SetToolTip(btnProbe,
                "重新探测本机是否可用 CUDA、显卡型号与显存，结果会显示在标题下方");
        }

        private void ApplyResponsiveLayout()
        {
            // cardParam 从单行 84px 扩展到两行 128px
            cardParam.Height = 132;

            // cardParam 下面的控件整体下移 +48px，让出第二行
            progressBar.Top += 48;
            lblEpoch.Top += 48;
            lblEta.Top += 48;
            cardEpochs.Top += 48;
            cardLog.Top += 48;

            // cardEpochs / cardLog 高度相应缩短，避开底部按钮
            cardEpochs.Height -= 44;
            cardLog.Height -= 44;

            // Form 整体加高
            this.ClientSize = new Size(this.ClientSize.Width, this.ClientSize.Height + 48);
            // 最小尺寸放宽到 1366x768 也能打开（原 1000x828 在低分屏会超出工作区）
            this.MinimumSize = new Size(880, 600);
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
                AppendLog("配置缺失：请在 App.config 设置 YoloPython / YoloTrainScript");
                return false;
            }
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = "-B -X utf8 \"" + script + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            _proc = new Process { StartInfo = psi };
            _proc.Start();
            _in = new StreamWriter(_proc.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
            _proc.StandardError.ReadToEndAsync();

            Thread reader = new Thread(ReaderLoop) { IsBackground = true };
            reader.Start();
            return true;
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
            catch { }
            BeginInvoke((Action)(() =>
            {
                if (_running)
                {
                    _running = false;
                    SetBusy(false);
                    AppendLog("训练进程已退出（可能被取消）");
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

        /// <summary>
        /// 项目根目录：从 exe 所在目录向上查找包含 train_server.py 的目录。
        /// 这样整个 yolo-poc 目录可以随意搬迁/改名，无需改配置。
        /// </summary>
        internal static string AppRoot
        {
            get
            {
                if (_appRoot != null) return _appRoot;
                // 优先用 exe 实际所在目录（BaseDirectory 在宿主加载场景下可能是宿主目录）
                string start = null;
                try { start = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
                catch { }
                if (string.IsNullOrEmpty(start)) start = AppDomain.CurrentDomain.BaseDirectory;

                DirectoryInfo dir = new DirectoryInfo(start);
                for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "train_server.py")))
                    {
                        _appRoot = dir.FullName;
                        return _appRoot;
                    }
                }
                _appRoot = AppDomain.CurrentDomain.BaseDirectory;
                return _appRoot;
            }
        }
        private static string _appRoot;

        private static string Cfg(string key, string fallback)
        {
            string v = ConfigurationManager.AppSettings[key];
            if (string.IsNullOrEmpty(v)) v = fallback;
            if (string.IsNullOrEmpty(v)) return v;
            // 绝对路径直接用；相对路径按项目根解析
            if (Path.IsPathRooted(v)) return Path.GetFullPath(v);
            return Path.GetFullPath(Path.Combine(AppRoot, v));
        }

        private static string S(object o) { return o == null ? null : o.ToString(); }
        private static double D(object o) { double v; return double.TryParse(S(o), out v) ? v : 0; }
        private static int I(object o) { return (int)Math.Round(D(o)); }

        /// <summary>
        /// JavaScriptSerializer 把 JSON 数组反序列化成 object[]，不是 List&lt;object&gt;。
        /// 统一转成 List，避免 as List&lt;object&gt; 恒为 null。
        /// </summary>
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

        // ============================================================
        // 进度行处理（新增 ready/preset/device 阶段）
        // ============================================================

        private void HandleLine(Dictionary<string, object> m)
        {
            object stageObj;
            m.TryGetValue("stage", out stageObj);
            string stage = S(stageObj);
            switch (stage)
            {
                case "hw":
                {
                    // 「检测设备」按钮的返回
                    _hw = m.ContainsKey("hw") ? m["hw"] as Dictionary<string, object> : null;
                    _lblHw.Text = FormatHw(_hw);
                    PopulateDeviceCombo(_hw);
                    AppendLog("设备检测：" + FormatHw(_hw));
                    break;
                }

                case "ready":
                {
                    _hw = m["hw"] as Dictionary<string, object>;
                    _lblHw.Text = FormatHw(_hw);
                    PopulateDeviceCombo(_hw);
                    AppendLog("训练服务就绪：" + FormatHw(_hw));
                    break;
                }

                case "preset":
                {
                    ApplyPreset(m);
                    AppendLog("自动推荐：" + (m.ContainsKey("reason") ? S(m["reason"]) : ""));
                    break;
                }

                case "device":
                {
                    string info = string.Format("实际使用 device={0} amp={1} imgsz={2} batch={3} workers={4} optimizer={5} lr0={6}",
                        S(m["device"]), S(m["amp"]), S(m["imgsz"]), S(m["batch"]),
                        S(m["workers"]), S(m["optimizer"]), S(m["lr0"]));
                    AppendLog("训练配置：" + info);
                    break;
                }

                case "scan":
                    PrintScan(m["report"] as Dictionary<string, object>);
                    break;

                case "split":
                    AppendLog("划分完成：train " + I(m["train"]) + " 张 / val " + I(m["val"]) + " 张（按整图划分，防泄漏）");
                    break;

                case "tile":
                    AppendLog("切片完成：" + I(m["tiles"]) + " 块（正 " + I(m["pos"]) + " / 负 " + I(m["neg"]) + "），共 " + I(m["boxes"]) + " 个框实例");
                    break;

                case "train_start":
                    progressBar.Maximum = Math.Max(1, I(m["epochs"]));
                    progressBar.Value = 0;
                    lvEpochs.Items.Clear();
                    AppendLog("训练开始，共 " + I(m["epochs"]) + " 轮…");
                    break;

                case "epoch":
                {
                    int ep = I(m["epoch"]);
                    double sec = D(m["seconds"]);
                    double eta = D(m["eta_min"]);
                    string lossTxt = m["box_loss"] == null ? "-" : D(m["box_loss"]).ToString("F3");
                    string mapTxt = m["map50"] == null ? "-" : D(m["map50"]).ToString("F3");
                    progressBar.Value = Math.Min(ep, progressBar.Maximum);
                    lblEpoch.Text = "第 " + ep + "/" + I(m["total"]) + " 轮";
                    lblEta.Text = "本轮 " + sec.ToString("F0") + "s  预计剩余 " + eta.ToString("F1") + " 分钟";
                    lvEpochs.Items.Add(new ListViewItem(new[]
                    {
                        ep.ToString(), lossTxt, mapTxt, sec.ToString("F0"), eta.ToString("F1"),
                    }));
                    break;
                }

                case "done":
                {
                    _running = false;
                    SetBusy(false);
                    _best = S(m["best"]);
                    btnExport.Enabled = true;
                    btnDeploy.Enabled = true;
                    var met = m["metrics"] as Dictionary<string, object>;
                    if (met != null)
                    {
                        AppendLog("训练完成：mAP50=" + D(met["map50"]).ToString("F3") +
                                  "  mAP50-95=" + D(met["map50_95"]).ToString("F3"));
                        var per = met["per_class"] as List<object>;
                        if (per != null)
                            foreach (var pc in per.OfType<Dictionary<string, object>>())
                                AppendLog("  类 " + S(pc["name"]) + ": mAP50=" + D(pc["map50"]).ToString("F3"));
                    }
                    lblResult.Text = "完成：" + _best + "（device=" + S(m["device"]) + "）";
                    AppendLog("权重：" + _best);
                    break;
                }

                case "exported":
                    _onnx = S(m["onnx"]);
                    _ov = S(m["openvino"]);
                    AppendLog("导出完成：" + _onnx + (_ov == null ? "" : " / " + _ov));
                    break;

                case "error":
                    _running = false;
                    SetBusy(false);
                    AppendLog("错误：" + S(m["error"]));
                    break;

                default:
                    AppendLog("未知行：" + string.Join(" ", m.Select(kv => kv.Key + "=" + kv.Value)));
                    break;
            }
        }

        /// <summary>
        /// 把后端探测结果格式化成一行文字。所有字段都按"可能缺失"处理：
        /// 早期版本 probe_hw 在 CPU 机器上不返回 gpus，直接取键会抛 KeyNotFoundException。
        /// </summary>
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

            string torch = S(hw.ContainsKey("torch") ? hw["torch"] : "?");

            if (cuda && gpus != null && gpus.Count > 0)
            {
                var g = gpus[0] as Dictionary<string, object>;
                string name = g != null && g.ContainsKey("name") ? S(g["name"]) : "GPU";
                string mem = g != null && g.ContainsKey("mem_gb") ? S(g["mem_gb"]) : "?";
                string more = gpus.Count > 1 ? "（共 " + gpus.Count + " 块）" : "";
                return "CUDA ✓ | " + name + " | " + mem + "GB" + more + " | Torch " + torch;
            }
            return "CPU 模式（未检测到 CUDA） | Torch " + torch;
        }

        private void PopulateDeviceCombo(Dictionary<string, object> hw)
        {
            _cboDevice.Items.Clear();
            _cboDevice.Items.Add("auto");
            _cboDevice.Items.Add("CPU");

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
                        _cboDevice.Items.Add(string.Format("GPU {0}: {1} ({2}GB)",
                            i,
                            g.ContainsKey("name") ? S(g["name"]) : "GPU",
                            g.ContainsKey("mem_gb") ? S(g["mem_gb"]) : "?"));
                    }
            }
            _cboDevice.SelectedIndex = 0;
        }

        /// <summary>模型下拉变化时更新底部说明文字。</summary>
        private void UpdateModelDesc()
        {
            string m = S(cboModel.SelectedItem);
            if (m == null || _lblModelDesc == null) return;
            string desc;
            _lblModelDesc.Text = ModelDesc.TryGetValue(m, out desc)
                ? desc
                : m + " · 自定义模型";
        }

        private void ApplyPreset(Dictionary<string, object> p)
        {
            // batch / imgsz / workers / lr / cos / optimizer 全部由 Python 端推荐
            numBatch.Value = Clamp(D(p["batch"]), numBatch.Minimum, numBatch.Maximum);
            _cboImgsz.Text = S(p["imgsz"]);
            _numWorkers.Value = Clamp(D(p["workers"]), _numWorkers.Minimum, _numWorkers.Maximum);
            _numLr0.Value = Clamp(D(p["lr0"]), _numLr0.Minimum, _numLr0.Maximum);

            if (p.ContainsKey("device") && S(p["device"]) == "cpu")
            {
                _cboDevice.SelectedIndex = _cboDevice.Items.IndexOf("CPU");
            }
            else if (p.ContainsKey("device"))
            {
                // GPU 0 / GPU 1 ...
                string s = "GPU " + S(p["device"]);
                int idx = _cboDevice.Items.Cast<string>().ToList().FindIndex(x => x.StartsWith(s));
                if (idx < 0) idx = 0;
                _cboDevice.SelectedIndex = idx;
            }

            _chkCosAnneal.Checked = D(p.ContainsKey("cos_lr") ? p["cos_lr"] : false) > 0;
        }

        private static decimal Clamp(double v, decimal min, decimal max)
        {
            decimal d = (decimal)v;
            if (d < min) return min;
            if (d > max) return max;
            return d;
        }

        // ============================================================
        // 扫描结果展示
        // ============================================================

        private void PrintScan(Dictionary<string, object> r)
        {
            if (r == null) return;
            AppendLog("预检：图片 " + I(r["images"]) + " 张，有标注 " + I(r["labeled"]) + " 张");
            var cls = r["classes"] as Dictionary<string, object>;
            if (cls != null)
            {
                foreach (var kv in cls.OrderBy(k => I(k.Value)))
                {
                    string warn = I(kv.Value) < 5 ? "  <- 警告：框数过少，该类几乎学不会" : "";
                    AppendLog("  类 " + kv.Key + ": " + I(kv.Value) + " 个框" + warn);
                }
            }
            var mw = r["missing_image"] as List<object>;
            if (mw != null && mw.Count > 0)
                AppendLog("  警告：" + mw.Count + " 个标注找不到对应图片");
            var bwList = r["box_w"] as List<object>;
            if (bwList != null && bwList.Count > 0)
            {
                var bw = bwList.Select(D).ToList();
                AppendLog("  框尺寸：宽 " + bw.Min().ToString("F0") + "~" + bw.Max().ToString("F0") + "px（小目标将自动切块训练）");
            }
        }

        // ============================================================
        // 界面动作
        // ============================================================

        private void AppendLog(string s)
        {
            txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine);
        }

        private void SetBusy(bool busy)
        {
            btnStart.Enabled = !busy;
            btnScan.Enabled = !busy;
            btnCancel.Enabled = busy;
            btnPickImages.Enabled = !busy;
            btnPickLabels.Enabled = !busy;
            numEpochs.Enabled = !busy;
            numBatch.Enabled = !busy;
            numPatience.Enabled = !busy;
            cboModel.Enabled = !busy;
            // 新增控件
            _cboImgsz.Enabled = !busy;
            _cboDevice.Enabled = !busy;
            _numWorkers.Enabled = !busy;
            _numLr0.Enabled = !busy;
            _chkCosAnneal.Enabled = !busy;
            _cboOptimizer.Enabled = !busy;
            _btnPreset.Enabled = !busy;
            btnProbe.Enabled = !busy;
        }

        private void btnPickImages_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog { Description = "选择图片文件夹" })
                if (dlg.ShowDialog(this) == DialogResult.OK) txtImages.Text = dlg.SelectedPath;
        }

        private void btnPickLabels_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog { Description = "选择标注文件夹（YOLO txt）" })
                if (dlg.ShowDialog(this) == DialogResult.OK) txtLabels.Text = dlg.SelectedPath;
        }

        private bool CheckPaths()
        {
            if (!Directory.Exists(txtImages.Text) || !Directory.Exists(txtLabels.Text))
            {
                AppendLog("请先选择有效的图片文件夹和标注文件夹");
                return false;
            }
            return true;
        }

        private void btnScan_Click(object sender, EventArgs e)
        {
            if (!CheckPaths() || !EnsureProc()) return;
            AppendLog("开始检查数据集…");
            Send(new Dictionary<string, object>
            {
                { "cmd", "scan" },
                { "images", txtImages.Text },
                { "labels", txtLabels.Text },
            });
        }

        private void btnProbe_Click(object sender, EventArgs e)
        {
            if (!EnsureProc()) return;
            AppendLog("正在检测设备（CUDA / 显卡 / 显存）…");
            Send(new Dictionary<string, object> { { "cmd", "probe" } });
        }

        private void btnEnv_Click(object sender, EventArgs e)
        {
            using (var f = new EnvForm())
                f.ShowDialog(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 后台静默体检：缺环境才弹窗引导（新电脑第一次打开的主要入口）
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
        }

        private void RequestPreset()
        {
            if (!EnsureProc()) return;
            AppendLog("请求自动推荐…");
            Send(new Dictionary<string, object>
            {
                { "cmd", "preset" },
                { "model", S(cboModel.SelectedItem) },
            });
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (!CheckPaths() || !EnsureProc()) return;
            string scriptDir = Path.GetDirectoryName(Cfg("YoloTrainScript", DefaultTrainScript));
            string work = Path.Combine(scriptDir, "train_runs", "ui_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(work);

            _running = true;
            SetBusy(true);
            btnExport.Enabled = false;
            btnDeploy.Enabled = false;
            lblResult.Text = "";
            txtLog.Clear();
            lvEpochs.Items.Clear();
            AppendLog("工作目录：" + work);

            // device 下拉的"auto"、"CPU"、"GPU X: 名称(GB)"全部映射成 Python 端能解析的字符串
            string device = _cboDevice.SelectedIndex < 0 ? "auto" : _cboDevice.SelectedItem.ToString();
            if (device.StartsWith("GPU"))
            {
                // "GPU 0: RTX 4070 (12GB)" -> "0"
                int colon = device.IndexOf(':');
                if (colon > 4) device = device.Substring(4, colon - 4).Trim();
                else device = "0";
            }
            else if (device.StartsWith("CPU"))
            {
                device = "cpu";
            }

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
                { "device", device },
                { "imgsz", (int)_cboImgsz.SelectedItem },
                { "workers", (int)_numWorkers.Value },
                { "lr0", (double)_numLr0.Value },
                { "cos_lr", _chkCosAnneal.Checked },
                { "names", null },
            };
            // optimizer 只有非 auto 才带过去
            string opt = _cboOptimizer.SelectedItem.ToString();
            if (opt != "auto") req["optimizer"] = opt;

            Send(req);
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            KillProc();
            _proc = null;
            _running = false;
            SetBusy(false);
            AppendLog("已取消训练");
        }

        private void btnExport_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_best) || !EnsureProc()) return;
            AppendLog("导出中（ONNX + OpenVINO，约半分钟）…");
            Send(new Dictionary<string, object> { { "cmd", "export" }, { "weights", _best } });
        }

        private void btnDeploy_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_best)) return;
            string weightsDir = Cfg("YoloWeightsDir", DefaultWeightsDir);
            if (MessageBox.Show(this,
                    "将把本次训练的权重覆盖到检测页使用的权重目录：" + weightsDir +
                    "\n\n检测页下次识别即启用新模型。继续？",
                    "部署确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;
            try
            {
                Directory.CreateDirectory(weightsDir);
                File.Copy(_best, Path.Combine(weightsDir, "best.pt"), true);
                if (_onnx != null && File.Exists(_onnx))
                    File.Copy(_onnx, Path.Combine(weightsDir, "best.onnx"), true);
                if (_ov != null && Directory.Exists(_ov))
                    CopyDir(_ov, Path.Combine(weightsDir, "best_openvino_model"));
                AppendLog("部署完成：检测页下次识别使用新权重");
            }
            catch (Exception ex)
            {
                AppendLog("部署失败：" + ex.Message);
            }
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
