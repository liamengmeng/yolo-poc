using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
                if (_proc != null && !_proc.HasExited) _proc.Kill();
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

        private const string DefaultPython = @"D:\Users\PC\WorkSpace\workspace_2.2.0\yolo_poc\.venv\Scripts\python.exe";
        private const string DefaultTrainScript = @"D:\Users\PC\WorkSpace\workspace_2.2.0\yolo_poc\train_server.py";
        private const string DefaultWeightsDir = @"D:\Users\PC\WorkSpace\workspace_2.2.0\yolo_poc\runs\poc\weights";

        private static string Cfg(string key, string fallback)
        {
            string v = ConfigurationManager.AppSettings[key];
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        private static string S(object o) { return o == null ? null : o.ToString(); }
        private static double D(object o) { double v; return double.TryParse(S(o), out v) ? v : 0; }
        private static int I(object o) { return (int)Math.Round(D(o)); }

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

        private string FormatHw(Dictionary<string, object> hw)
        {
            if (hw == null) return "未知硬件";
            if (hw.ContainsKey("torch_error")) return "PyTorch 未安装：" + S(hw["torch_error"]);
            var gpus = hw["gpus"] as List<object>;
            if ((bool)hw["cuda_available"] && gpus != null && gpus.Count > 0)
            {
                var g = gpus[0] as Dictionary<string, object>;
                return string.Format("CUDA ✓ | {0} | {1} | Torch {2}",
                    S(g["name"]), S(g["mem_gb"]) + "GB", S(hw["torch"]));
            }
            return "CPU 模式 | Torch " + S(hw["torch"]);
        }

        private void PopulateDeviceCombo(Dictionary<string, object> hw)
        {
            _cboDevice.Items.Clear();
            _cboDevice.Items.Add("auto");
            _cboDevice.Items.Add("CPU");
            if (hw != null && (bool)hw["cuda_available"])
            {
                var gpus = hw["gpus"] as List<object>;
                if (gpus != null)
                    for (int i = 0; i < gpus.Count; i++)
                    {
                        var g = gpus[i] as Dictionary<string, object>;
                        _cboDevice.Items.Add(string.Format("GPU {0}: {1} ({2}GB)",
                            i, S(g["name"]), S(g["mem_gb"])));
                    }
            }
            _cboDevice.SelectedIndex = 0;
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
