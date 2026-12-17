using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 数据集 / 伪标签页：查看图片与标注的配对情况；
    /// 用已训练模型对未标注图片跑 auto_pseudo_label.py 生成 YOLO 伪标签，人工核对后并入训练集。
    /// </summary>
    public class DatasetPage : Form
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        private UiCard _cardData, _cardPseudo, _cardLog;
        private UiTextBox _txtImages, _txtLabels, _txtOut, _txtWeights;
        private NumericUpDown _numConf, _numLimit;
        private CheckBox _chkVis, _chkOverwrite;
        private ComboBox _cboDevice;
        private UiButton _btnPickImages, _btnPickLabels, _btnPickOut, _btnPickWeights, _btnScan;
        private UiButton _btnStart, _btnStop, _btnClearLog, _btnReview, _btnMerge;
        private Label _lblDataSummary, _lblPseudoStatus, _lblTitle, _lblSubtitle;
        private TextBox _txtLog;
        private ToolTip _tip;

        private Process _proc;
        private bool _running;
        private bool _loading;
        private string _logPath;

        public DatasetPage()
        {
            BuildUi();
            LoadSettings();
            FillDefaultPaths();

            _btnPickImages.Click += (s, e) => PickFolder(_txtImages, "选择图片目录", true);
            _btnPickLabels.Click += (s, e) => PickFolder(_txtLabels, "选择标注目录（YOLO .txt，文件名与图片同名）", false);
            _btnPickOut.Click += (s, e) => PickFolder(_txtOut, "选择伪标签输出目录", false);
            _btnPickWeights.Click += (s, e) => PickWeights();
            _btnScan.Click += (s, e) => RunScan();
            _btnStart.Click += (s, e) => StartPseudo(false);
            _btnMerge.Click += (s, e) => StartPseudo(true);
            _btnStop.Click += (s, e) => StopPseudo(true);
            _btnClearLog.Click += (s, e) => _txtLog.Clear();
            _btnReview.Click += (s, e) => OpenReview();

            _txtImages.TextChanged += (s, e) => OnSettingChanged();
            _txtLabels.TextChanged += (s, e) => OnSettingChanged();
            _txtOut.TextChanged += (s, e) => OnSettingChanged();
            _txtWeights.TextChanged += (s, e) => OnSettingChanged();
            _numConf.ValueChanged += (s, e) => OnSettingChanged();
            _numLimit.ValueChanged += (s, e) => OnSettingChanged();
            _chkVis.CheckedChanged += (s, e) => OnSettingChanged();
            _chkOverwrite.CheckedChanged += (s, e) => OnSettingChanged();
            _cboDevice.SelectedIndexChanged += (s, e) => OnSettingChanged();

            FormClosing += (s, e) => StopPseudo(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tip != null) { _tip.Dispose(); _tip = null; }
            base.Dispose(disposing);
        }

        // ============================================================
        // 界面
        // ============================================================

        private void BuildUi()
        {
            Text = "数据集 / 伪标签";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            ClientSize = new Size(1052, 792);

            _lblTitle = new Label
            {
                Text = "步骤 1-2 · 准备图片与标注（含伪标签自动标）",
                Font = Ui.Font(15F, FontStyle.Bold),
                ForeColor = Ui.Text, BackColor = Color.Transparent, AutoSize = true, Location = new Point(24, 14),
            };
            _lblSubtitle = new Label
            {
                Text = "这一步干什么：检查图片与人工标注是否配对（标注图片 = 在图上框出缺陷并告诉电脑这是什么，每张图对应一个同名 .txt）。\r\n" +
                       "已有初版权重 best.pt 后，可用下方「伪标签」（模型先替未标图自动画框，你再人工改错）省人工，并自动合出「标注-训练」。",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent, AutoSize = false,
                Location = new Point(25, 43), Size = new Size(1004, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            // ---------- 01 数据集概况 ----------
            _cardData = new UiCard
            {
                Location = new Point(24, 82), Size = new Size(1004, 154),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            AddCardTitle(_cardData, "01   步骤 1：准备图片并检查标注配对", 20, 13);

            _cardData.Controls.Add(MakeLabel("图片目录", 20, 47));
            _txtImages = MakeTextBox(86, 40, 772, true);
            _btnPickImages = MakeButton("选择图片目录", 872, 40, 116, 30, false);
            _cardData.Controls.Add(_txtImages);
            _cardData.Controls.Add(_btnPickImages);

            _cardData.Controls.Add(MakeLabel("标注目录", 20, 87));
            _txtLabels = MakeTextBox(86, 80, 772, true);
            _btnPickLabels = MakeButton("选择标注目录", 872, 80, 116, 30, false);
            _cardData.Controls.Add(_txtLabels);
            _cardData.Controls.Add(_btnPickLabels);

            _lblDataSummary = new Label
            {
                Text = "尚未检查：请点右侧「选择图片目录」和「选择标注目录」，再点「检查配对情况」（首次使用需先手工标注约 20~50 张）",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Location = new Point(20, 120), Size = new Size(840, 20), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _btnScan = MakeButton("检查配对情况", 872, 113, 116, 26, false);
            _cardData.Controls.Add(_lblDataSummary);
            _cardData.Controls.Add(_btnScan);

            // ---------- 02 伪标签自动标注 ----------
            _cardPseudo = new UiCard
            {
                Location = new Point(24, 246), Size = new Size(1004, 254),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            AddCardTitle(_cardPseudo, "02   步骤 2（进阶省力）：用模型生成伪标签并人工核对", 20, 13);

            _cardPseudo.Controls.Add(MakeLabel("模型权重", 20, 47));
            _txtWeights = MakeTextBox(86, 40, 772, true);
            _btnPickWeights = MakeButton("选择权重 .pt", 872, 40, 116, 30, false);
            _cardPseudo.Controls.Add(_txtWeights);
            _cardPseudo.Controls.Add(_btnPickWeights);

            _cardPseudo.Controls.Add(MakeLabel("输出目录", 20, 87));
            _txtOut = MakeTextBox(86, 80, 772, true);
            _btnPickOut = MakeButton("选择输出目录", 872, 80, 116, 30, false);
            _cardPseudo.Controls.Add(_txtOut);
            _cardPseudo.Controls.Add(_btnPickOut);

            _cardPseudo.Controls.Add(MakeLabel("置信度", 20, 131));
            _numConf = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle, Font = Ui.Font(9F),
                BackColor = Ui.InputBg, ForeColor = Ui.Text,
                DecimalPlaces = 2, Increment = new decimal(new[] { 5, 0, 0, 131072 }),
                Minimum = new decimal(new[] { 5, 0, 0, 131072 }),
                Maximum = new decimal(new[] { 95, 0, 0, 131072 }),
                Value = new decimal(new[] { 25, 0, 0, 131072 }),
                Location = new Point(86, 124), Size = new Size(70, 23),
            };
            _cardPseudo.Controls.Add(_numConf);
            var lblConfHint = new Label
            {
                Text = "把握阈值（建议 0.25，偏低防漏标）",
                Font = Ui.Font(8F), ForeColor = Ui.Muted, BackColor = Color.Transparent, AutoSize = true,
                Location = new Point(166, 130),
            };
            _cardPseudo.Controls.Add(lblConfHint);

            _chkVis = new CheckBox
            {
                Text = "同时生成原分辨率核对图", Font = Ui.Font(9F), ForeColor = Ui.TextSecondary,
                BackColor = Color.Transparent, AutoSize = true, Checked = true, Location = new Point(390, 128),
            };
            _cardPseudo.Controls.Add(_chkVis);

            _cardPseudo.Controls.Add(MakeLabel("设备", 660, 131));
            _cboDevice = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                Font = Ui.Font(9F), BackColor = Ui.InputBg, ForeColor = Ui.Text,
                Location = new Point(700, 124), Size = new Size(116, 25),
            };
            _cboDevice.Items.AddRange(new object[] { "GPU 0（较快）", "CPU" });
            _cboDevice.SelectedIndex = 0;
            _cardPseudo.Controls.Add(_cboDevice);

            // 第四行：试跑张数 + 换模型重跑时覆盖上次结果
            _cardPseudo.Controls.Add(MakeLabel("先试跑", 20, 163));
            _numLimit = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle, Font = Ui.Font(9F),
                BackColor = Ui.InputBg, ForeColor = Ui.Text,
                Minimum = 0, Maximum = 9999, Value = 0,
                Location = new Point(86, 156), Size = new Size(64, 23),
            };
            _cardPseudo.Controls.Add(_numLimit);
            _cardPseudo.Controls.Add(new Label
            {
                Text = "张（0 = 全部未标图都标；初次可先填 5 张试效果）", Font = Ui.Font(8F), ForeColor = Ui.Muted,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(156, 162),
            });
            _chkOverwrite = new CheckBox
            {
                Text = "覆盖上次自动结果（换新模型重跑用；绝不动你人工标的）",
                Font = Ui.Font(8.5F), ForeColor = Ui.TextSecondary,
                BackColor = Color.Transparent, AutoSize = true, Checked = true, Location = new Point(458, 160),
            };
            _cardPseudo.Controls.Add(_chkOverwrite);

            _lblPseudoStatus = new Label
            {
                Text = "还没有模型 best.pt？先去左侧「3. 训练模型」训出初版；已有则点右侧「开始生成伪标签」（正常图会生成空 .txt，勿删）",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Location = new Point(20, 209), Size = new Size(432, 20), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _btnMerge = MakeButton("合并到标注-训练", 464, 200, 140, 40, false);
            _btnStop = MakeButton("停止生成", 612, 200, 84, 40, false);
            _btnStop.Enabled = false;
            _btnStop.Click += (s, e) => StopPseudo(true);
            _btnReview = MakeButton("核对并修改标注框", 704, 200, 138, 40, false);
            _btnStart = new UiButton
            {
                Kind = UiButtonKind.Primary, Text = "开始生成伪标签", Font = Ui.Font(9.5F, FontStyle.Bold),
                Location = new Point(850, 200), Size = new Size(138, 40),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };
            _cardPseudo.Controls.Add(_lblPseudoStatus);
            _cardPseudo.Controls.Add(_btnMerge);
            _cardPseudo.Controls.Add(_btnStop);
            _cardPseudo.Controls.Add(_btnReview);
            _cardPseudo.Controls.Add(_btnStart);

            // ---------- 运行日志 ----------
            _cardLog = new UiCard
            {
                Location = new Point(24, 510), Size = new Size(1004, 258),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            AddCardTitle(_cardLog, "运行日志", 18, 14);
            _btnClearLog = MakeButton("清空日志", 890, 8, 96, 24, false);
            _btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _txtLog = new TextBox
            {
                Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg, ForeColor = Ui.TextSecondary, Font = Ui.MonoFont(9F),
                ScrollBars = ScrollBars.Vertical, WordWrap = false,
                Location = new Point(14, 44), Size = new Size(976, 200),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            _cardLog.Controls.Add(_btnClearLog);
            _cardLog.Controls.Add(_txtLog);

            Controls.Add(_cardData);
            Controls.Add(_cardPseudo);
            Controls.Add(_cardLog);
            Controls.Add(_lblSubtitle);
            Controls.Add(_lblTitle);

            SetupTooltips();
        }

        private void SetupTooltips()
        {
            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            _tip.SetToolTip(_btnPickImages, "选择存放所有原始图片的文件夹（支持 png / jpg / bmp）。");
            _tip.SetToolTip(_btnPickLabels,
                "选择存放人工标注 .txt 的文件夹。\n" +
                "标注图片 = 在图上框出缺陷并记录类别，每张图对应一个同名 YOLO .txt 文件；没有缺陷的正常图对应空 .txt。\n" +
                "第一轮选「人工标注目录」；第二轮起（有新图片要补标）可以选已有的「标注-训练」，\n" +
                "同时把下方输出目录选成新目录（如「伪标签2」），已有标注不会被覆盖，只标新图。");
            _tip.SetToolTip(_btnScan, "统计图片与标注 .txt 的配对情况，检查是否有缺框、缺图或未标注图片。");
            _tip.SetToolTip(_btnPickWeights,
                "选择已训练好的权重文件 best.pt（训练页产出的成绩最好的一版模型）。\n" +
                "如果还没有训练过模型，请先去左侧「3. 训练模型」用人工标注训出初版模型。");
            _tip.SetToolTip(_btnPickOut,
                "模型自动画框（伪标签）的输出目录，不会修改你原来的人工标注。\n" +
                "跑完后会自动在同级生成「标注-训练」（人工标注 + 伪标签合并目录）供下一步重训。");
            _tip.SetToolTip(_numConf, "置信度阈值（0~1）：模型有多大把握才画框。伪标签阶段建议 0.25 偏低一些，防漏标。");
            _tip.SetToolTip(_btnStart, "用选定的权重 best.pt 给还没标过的图片自动画框生成伪标签，不会覆盖人工标注。");
            _tip.SetToolTip(_btnMerge, "只把输出目录里已有的伪标签（例如先试跑 10 张并核对完的）与标注目录合并成「标注-训练」，不生成新伪标签。");
            _tip.SetToolTip(_btnReview, "逐张打开模型自动画好框的图片，手动挪框、补框、删错框或标为正常，改完自动同步进「标注-训练」。");
        }

        private static void AddCardTitle(Control card, string text, int x, int y)
        {
            card.Controls.Add(new Label
            {
                Text = text, Font = Ui.Font(10F, FontStyle.Bold), ForeColor = Ui.Text,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(x, y),
            });
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            return new Label
            {
                Text = text, Font = Ui.Font(9F), ForeColor = Ui.Muted,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(x, y),
            };
        }

        private static UiTextBox MakeTextBox(int x, int y, int w, bool readOnly)
        {
            return new UiTextBox
            {
                Location = new Point(x, y), Size = new Size(w, 30), ReadOnly = readOnly,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
        }

        private static UiButton MakeButton(string text, int x, int y, int w, int h, bool primary)
        {
            return new UiButton
            {
                Kind = primary ? UiButtonKind.Primary : UiButtonKind.Secondary,
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };
        }

        // ============================================================
        // 设置持久化（%APPDATA%\YoloPOC\dataset.json）
        // ============================================================

        private static string SettingsPath
        {
            get { return Path.Combine(AppEnv.SettingsDir, "dataset.json"); }
        }

        private void LoadSettings()
        {
            _loading = true;
            try
            {
                string images = null, labels = null;
                // 先读训练页的共享设置，拿到上次用的图片/标注目录
                string trainSettings = Path.Combine(AppEnv.SettingsDir, "settings.json");
                if (File.Exists(trainSettings))
                {
                    try
                    {
                        var t = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(trainSettings, Encoding.UTF8));
                        if (t != null)
                        {
                            object v;
                            if (t.TryGetValue("images", out v) && v != null) images = v.ToString();
                            if (t.TryGetValue("labels", out v) && v != null) labels = v.ToString();
                        }
                    }
                    catch { }
                }

                if (File.Exists(SettingsPath))
                {
                    var d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                    if (d != null)
                    {
                        object v;
                        if (d.TryGetValue("images", out v) && v != null && v.ToString() != "") images = v.ToString();
                        if (d.TryGetValue("labels", out v) && v != null && v.ToString() != "") labels = v.ToString();
                        if (d.TryGetValue("out", out v) && v != null) _txtOut.Text = v.ToString();
                        if (d.TryGetValue("weights", out v) && v != null) _txtWeights.Text = v.ToString();
                        if (d.TryGetValue("conf", out v)) _numConf.Value = Clamp(ToDouble(v), _numConf.Minimum, _numConf.Maximum);
                        if (d.TryGetValue("limit", out v)) _numLimit.Value = Clamp(ToDouble(v), _numLimit.Minimum, _numLimit.Maximum);
                        if (d.TryGetValue("vis", out v)) _chkVis.Checked = ToDouble(v) > 0;
                        if (d.TryGetValue("overwrite", out v)) _chkOverwrite.Checked = ToDouble(v) > 0;
                        if (d.TryGetValue("device", out v)) _cboDevice.SelectedIndex = ToDouble(v) > 0 ? 1 : 0;
                    }
                }
                if (!string.IsNullOrEmpty(images)) _txtImages.Text = images;
                if (!string.IsNullOrEmpty(labels)) _txtLabels.Text = labels;
            }
            catch { }
            finally { _loading = false; }
        }

        private void SaveSettings()
        {
            if (_loading) return;
            try
            {
                var d = new Dictionary<string, object>
                {
                    { "images", _txtImages.Text },
                    { "labels", _txtLabels.Text },
                    { "out", _txtOut.Text },
                    { "weights", _txtWeights.Text },
                    { "conf", (double)_numConf.Value },
                    { "limit", (double)_numLimit.Value },
                    { "vis", _chkVis.Checked ? 1 : 0 },
                    { "overwrite", _chkOverwrite.Checked ? 1 : 0 },
                    { "device", _cboDevice.SelectedIndex },
                };
                File.WriteAllText(SettingsPath, _json.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        private void OnSettingChanged()
        {
            if (_loading) return;
            SaveSettings();
        }

        /// <summary>首次打开时补齐默认目录 / 默认权重：优先从项目同级目录里找图片与标注</summary>
        private void FillDefaultPaths()
        {
            _loading = true;
            try
            {
                if (string.IsNullOrEmpty(_txtImages.Text))
                {
                    try
                    {
                        DirectoryInfo rootParent = Directory.GetParent(AppEnv.Root);
                        if (rootParent != null)
                        {
                            foreach (var d in rootParent.GetDirectories().OrderBy(x => x.Name))
                            {
                                if (ListImages(d.FullName).Count >= 5) { _txtImages.Text = d.FullName; break; }
                            }
                        }
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(_txtLabels.Text) && !string.IsNullOrEmpty(_txtImages.Text))
                    TryAutoFillLabels(_txtImages.Text);

                if (string.IsNullOrEmpty(_txtOut.Text) && Directory.Exists(_txtImages.Text))
                {
                    DirectoryInfo parent = Directory.GetParent(_txtImages.Text);
                    if (parent != null) _txtOut.Text = Path.Combine(parent.FullName, "标注-伪标签");
                }
                if (string.IsNullOrEmpty(_txtWeights.Text))
                {
                    string w = FindDefaultWeights();
                    if (w != null) _txtWeights.Text = w;
                }
            }
            catch { }
            finally { _loading = false; }
            SaveSettings();
        }

        private static string FindDefaultWeights()
        {
            try
            {
                string deployed = Path.Combine(AppEnv.WeightsDir, "best.pt");
                if (File.Exists(deployed)) return deployed;
                string trainRuns = Path.Combine(AppEnv.Root, "train_runs");
                if (!Directory.Exists(trainRuns)) return null;
                var files = Directory.GetFiles(trainRuns, "best.pt", SearchOption.AllDirectories)
                                     .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
                return files.Count > 0 ? files[0] : null;
            }
            catch { return null; }
        }

        // ============================================================
        // 目录选择与扫描
        // ============================================================

        private void PickFolder(UiTextBox target, string description, bool isImages)
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = description,
                SelectedPath = Directory.Exists(target.Text) ? target.Text : null,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                target.Text = dlg.SelectedPath;
                if (isImages)
                {
                    if (string.IsNullOrEmpty(_txtLabels.Text) || !Directory.Exists(_txtLabels.Text))
                        TryAutoFillLabels(dlg.SelectedPath);
                    if (string.IsNullOrEmpty(_txtOut.Text) || !Directory.Exists(Path.GetDirectoryName(_txtOut.Text)))
                    {
                        DirectoryInfo parent = Directory.GetParent(dlg.SelectedPath);
                        if (parent != null && string.IsNullOrEmpty(_txtOut.Text))
                        {
                            _txtOut.Text = Path.Combine(parent.FullName, "标注-伪标签");
                            SaveSettings();
                        }
                    }
                }
                RunScan();
            }
        }

        private void PickWeights()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "选择模型权重",
                Filter = "YOLO 权重|*.pt;*.onnx|所有文件|*.*",
                InitialDirectory = Directory.Exists(Path.GetDirectoryName(_txtWeights.Text))
                    ? Path.GetDirectoryName(_txtWeights.Text) : AppEnv.WeightsDir,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _txtWeights.Text = dlg.FileName;
            }
        }

        private static readonly string[] ImgExts = { ".png", ".jpg", ".jpeg", ".bmp" };

        private static HashSet<string> ListImages(string dir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return set;
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (ImgExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        set.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            return set;
        }

        private static HashSet<string> ListLabels(string dir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return set;
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (string.Equals(Path.GetExtension(f), ".txt", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(f).StartsWith("_")
                        && !ClassNames.IsClassFile(f))
                        set.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            return set;
        }

        private void TryAutoFillLabels(string imagesDir)
        {
            try
            {
                var imgs = ListImages(imagesDir);
                string best = null; int bestScore = 0;
                string sub = Path.Combine(imagesDir, "labels");
                int sc = ListLabels(sub).Intersect(imgs).Count();
                if (sc > 0) { best = sub; bestScore = sc; }
                DirectoryInfo parent = Directory.GetParent(imagesDir);
                if (parent != null)
                {
                    foreach (var d in parent.GetDirectories())
                    {
                        if (string.Equals(d.FullName, imagesDir, StringComparison.OrdinalIgnoreCase)) continue;
                        string name = d.Name.ToLowerInvariant();
                        if (!name.Contains("label") && !d.Name.Contains("标注")) continue;
                        int score = ListLabels(d.FullName).Intersect(imgs).Count();
                        if (score > bestScore) { best = d.FullName; bestScore = score; }
                    }
                }
                if (best != null)
                {
                    _txtLabels.Text = best;
                    SaveSettings();
                }
            }
            catch { }
        }

        /// <summary>扫描图片与标注配对情况（纯 C#，不启动 Python），日志与摘要一起更新</summary>
        private void RunScan()
        {
            if (_running) return;
            string imgDir = _txtImages.Text, lblDir = _txtLabels.Text;
            if (!Directory.Exists(imgDir) || !Directory.Exists(lblDir))
            {
                _lblDataSummary.Text = "尚未选全目录：请点右侧「选择图片目录」和「选择标注目录」，再点「检查配对情况」";
                _lblDataSummary.ForeColor = Ui.Muted;
                return;
            }

            HashSet<string> imgs = ListImages(imgDir);
            HashSet<string> lbls = ListLabels(lblDir);
            List<string> clsNames = ClassNames.Load(lblDir);

            int labeled = 0, empty = 0, missing = 0;
            var clsCount = new Dictionary<int, int>();
            int totalBoxes = 0;

            foreach (string lb in lbls)
            {
                if (!imgs.Contains(lb)) { missing++; continue; }
                string p = Path.Combine(lblDir, lb + ".txt");
                int boxes = 0;
                try
                {
                    foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (t.Length == 0) continue;
                        string[] parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 5) continue;
                        int c;
                        if (!int.TryParse(parts[0], out c)) continue;
                        int n;
                        clsCount.TryGetValue(c, out n);
                        clsCount[c] = n + 1;
                        boxes++;
                    }
                }
                catch { }
                if (boxes > 0) { labeled++; totalBoxes += boxes; }
                else empty++;
            }
            int unlabeled = imgs.Count - lbls.Intersect(imgs).Count();

            AppendLog(string.Format("数据检查：图片目录 {0} 张 · 标注文件 {1} 个 → 有框缺陷图 {2} 张（{3} 个框），空标签正常图 {4} 张，缺图片 {5} 张，未标注 {6} 张",
                imgs.Count, lbls.Count, labeled, totalBoxes, empty, missing, unlabeled));
            if (empty > 0)
                AppendLog("  说明：空标签（" + empty + " 张）= 确认无缺陷的正常图，请保留，它们能教模型少误报");
            if (unlabeled > 0)
                AppendLog("  说明：有 " + unlabeled + " 张图片还没有对应 .txt 标注，不会参与训练（有初版模型后可用下方「开始生成伪标签」自动标）");
            if (missing > 0)
                AppendLog("  警告：" + missing + " 个标注找不到同名图片，训练时会被忽略");
            foreach (var kv in clsCount.OrderBy(k => k.Key))
            {
                AppendLog("  类别 " + ClassNames.Display(clsNames, kv.Key) + "：" + kv.Value + " 个框" + (kv.Value < 5 ? "   ← 框数过少，该类几乎学不会" : ""));
            }
            if (clsCount.Count > 0 && !ClassNames.Exists(lblDir))
            {
                AppendLog("  提示：标注里只有数字 0/1，还没写类别名。在标注目录 " + lblDir + " 里新建一个 classes.txt，");
                AppendLog("        第一行写 class0 是什么缺陷、第二行写 class1 是什么缺陷（例如：划痕 / 断纤），保存后重新检查即可显示真实名字。");
            }

            _lblDataSummary.Text = string.Format("图片 {0} 张 · 已标缺陷 {1} 张({2} 框) · 正常图空标签 {3} 张 · 未标注 {4} 张 → 可去「3. 训练模型」",
                imgs.Count, labeled, totalBoxes, empty, unlabeled);
            _lblDataSummary.ForeColor = labeled > 0 ? Ui.Accent : Ui.Danger;
            if (labeled == 0)
                _lblDataSummary.Text = "未找到带框标注（标注 = 在图上框出缺陷生成的同名 .txt）：请检查标注目录，或先手工标注首批图片";
        }

        // ============================================================
        // 伪标签生成
        // ============================================================

        private void AppendLog(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)(() => AppendLog(s))); } catch { }
                return;
            }
            string line = DateTime.Now.ToString("HH:mm:ss ") + s;
            _txtLog.AppendText(line + Environment.NewLine);
            if (!string.IsNullOrEmpty(_logPath))
            {
                try { File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8); }
                catch { }
            }
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }

        private void StartPseudo(bool mergeOnly)
        {
            if (_running) return;

            string py = AppEnv.PythonExe;
            string script = AppEnv.PseudoScript;
            string weights = _txtWeights.Text.Trim();
            string imgDir = _txtImages.Text.Trim();
            string lblDir = _txtLabels.Text.Trim();
            string outDir = _txtOut.Text.Trim();

            if (!File.Exists(py)) { AppendLog("✖ 找不到 Python：" + AppEnv.PythonHint + "，请先到左侧「0. 运行环境」一键安装"); return; }
            if (!File.Exists(script)) { AppendLog("✖ 找不到脚本：" + script); return; }
            if (!mergeOnly && !File.Exists(weights)) { AppendLog("✖ 找不到模型权重 best.pt：" + weights + "（请先到「3. 训练模型」训出初版，或点「选择权重 .pt」）"); return; }
            if (!mergeOnly && !Directory.Exists(imgDir)) { AppendLog("✖ 图片目录不存在：" + imgDir + "（请点上方「选择图片目录」）"); return; }
            if (!Directory.Exists(lblDir)) { AppendLog("✖ 标注目录不存在：" + lblDir + "（请点上方「选择标注目录」）"); return; }
            if (string.IsNullOrEmpty(outDir)) { AppendLog("✖ 请先点「选择输出目录」设置伪标签保存位置"); return; }
            if (!Path.IsPathRooted(outDir)) outDir = Path.GetFullPath(Path.Combine(AppEnv.Root, outDir));

            double conf = (double)_numConf.Value;
            string device = _cboDevice.SelectedIndex == 1 ? "cpu" : "0";
            int limit = (int)_numLimit.Value;
            // 增量模式（第二轮起）：标注目录选已有的「标注-训练」、输出选新目录（如 伪标签2），
            // 只给还没标注的新图生成伪标签，已人工标/已核对改过的绝不覆盖，最后并回标注-训练。
            // 真正要防的是输出目录和标注目录/标注-训练重合，那样会直接覆盖已有标注。
            string lblFull = Path.GetFullPath(lblDir).TrimEnd('\\', '/');
            // 合并后的训练标注目录：标注目录本身就是「标注-训练」时并回它自己（哪怕和输出不在同一父目录），
            // 否则是输出目录的同级「标注-训练」= 人工标注 + 自动标注
            string outParent = Path.GetDirectoryName(outDir.TrimEnd('\\'));
            if (string.IsNullOrEmpty(outParent)) outParent = AppEnv.Root;
            string mergeDir = string.Equals(Path.GetFileName(lblFull), "标注-训练", StringComparison.OrdinalIgnoreCase)
                ? lblFull
                : Path.Combine(outParent, "标注-训练");
            string mergeFull = Path.GetFullPath(mergeDir).TrimEnd('\\', '/');
            string outFull = Path.GetFullPath(outDir).TrimEnd('\\', '/');
            bool incremental = string.Equals(lblFull, mergeFull, StringComparison.OrdinalIgnoreCase);
            if (string.Equals(outFull, lblFull, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(outFull, mergeFull, StringComparison.OrdinalIgnoreCase))
            {
                AppendLog("✖ 输出目录不能和标注目录/「标注-训练」是同一个目录：" + outDir);
                AppendLog("  请给本轮伪标签选一个新目录（例如 " + Path.Combine(Path.GetDirectoryName(mergeFull), "伪标签2") + "），已有标注才不会被覆盖。");
                _lblPseudoStatus.Text = "输出目录选错了：请选一个新目录，例如「伪标签2」";
                _lblPseudoStatus.ForeColor = Ui.Danger;
                return;
            }

            var sb = new StringBuilder();
            sb.Append("-B -u -X utf8 \"").Append(script).Append("\"");
            sb.Append(" --weights \"").Append(weights).Append("\"");
            sb.Append(" --img-dir \"").Append(imgDir).Append("\"");
            sb.Append(" --labeled-dir \"").Append(lblDir).Append("\"");
            sb.Append(" --out-dir \"").Append(outDir).Append("\"");
            sb.Append(" --conf ").Append(conf.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(" --device ").Append(device);
            sb.Append(" --merge-to \"").Append(mergeDir).Append("\"");
            if (mergeOnly) sb.Append(" --merge-only");
            else
            {
                if (limit > 0) sb.Append(" --limit ").Append(limit);
                if (_chkOverwrite.Checked) sb.Append(" --overwrite");
                if (_chkVis.Checked) sb.Append(" --vis");
            }

            Directory.CreateDirectory(outDir);
            _logPath = Path.Combine(outDir, "伪标签运行.log");
            SaveSettings();

            AppendLog("────────── " + (mergeOnly ? "合并到标注-训练" : "开始自动标注") + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ──────────");
            if (!mergeOnly)
            {
                AppendLog("用这个模型猜：" + weights);
                AppendLog("要标哪些图：" + imgDir);
            }
            AppendLog(incremental
                ? "增量模式：标注目录是「标注-训练」，已有标注（人工+已核对）全部保留，只标还没标注的新图"
                : "已经人工标过的：" + lblDir + "（这些图不会被覆盖）");
            AppendLog("自动标注结果放到：" + outDir);
            if (!mergeOnly) AppendLog("参数：conf=" + conf.ToString("0.##") + " · 设备=" + (device == "cpu" ? "CPU" : "GPU")
                + (limit > 0 ? " · 只试跑前 " + limit + " 张" : " · 全部没标过的图")
                + (_chkOverwrite.Checked ? " · 覆盖上次结果" : " · 保留上次结果，只补没标过的图")
                + (_chkVis.Checked ? " · 生成核对图" : ""));
            if (!mergeOnly) AppendLog("提示：没缺陷的图也会生成空 .txt 标签，核对时不要删");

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
            AppEnv.ApplyPythonLaunch(psi, py);
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) AppendLog(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendLog("  " + e.Data); };
            p.Exited += (s, e) =>
            {
                int code = -1;
                try { code = p.ExitCode; } catch { }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_proc != p) return;
                        _proc = null;
                        _running = false;
                        SetBusy(false);
                        if (code == 0)
                        {
                            AppendLog(mergeOnly ? "════════ 合并完成 ════════" : "════════ 自动标注完成 ════════");
                            if (!mergeOnly) AppendLog("自动标注结果：" + outDir + "（_核对清单.csv 可逐张核对；_核对图 下是缩略图与原分辨率裁块）");
                            AppendLog("已自动合并成训练用的标注目录：" + mergeDir + (incremental ? "（原有标注保留 + 本次新增伪标签）" : "（你人工标的 + 模型自动标的）"));
                            AppendLog(mergeOnly
                                ? "下一步：去左侧「3. 训练模型」，标注目录选「" + Path.GetFileName(mergeDir) + "」再点「开始训练模型」"
                                : "下一步：点「核对并修改标注框」逐张改错 → 改完去左侧「3. 训练模型」，标注目录选「" + Path.GetFileName(mergeDir) + "」再点「开始训练模型」");
                            _lblPseudoStatus.Text = mergeOnly
                                ? "✓ 已合并到「" + Path.GetFileName(mergeDir) + "」；下一步：去「3. 训练模型」，标注目录选「" + Path.GetFileName(mergeDir) + "」开始训练"
                                : "✓ 伪标签已生成并合并到「" + Path.GetFileName(mergeDir) + "」；下一步：点「核对并修改标注框」→ 去「3. 训练模型」重训";
                            _lblPseudoStatus.ForeColor = Ui.Accent;
                        }
                        else
                        {
                            AppendLog("✖ 脚本退出码 " + code + "（看日志上方报错）");
                            _lblPseudoStatus.Text = (mergeOnly ? "合并失败" : "生成失败") + "，查看日志末尾";
                            _lblPseudoStatus.ForeColor = Ui.Danger;
                        }
                    }));
                }
                catch { }
            };

            _proc = p;
            _running = true;
            SetBusy(true);
            _lblPseudoStatus.Text = "正在自动标注…";
            _lblPseudoStatus.ForeColor = Ui.Muted;
            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                _proc = null;
                _running = false;
                SetBusy(false);
                AppendLog("✖ 启动失败：" + ex.Message);
            }
        }

        private void StopPseudo(bool log)
        {
            Process p = _proc;
            if (p == null) return;
            try
            {
                if (!p.HasExited)
                {
                    using (var k = Process.Start(new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    }))
                    {
                        if (k != null) k.WaitForExit(5000);
                    }
                }
            }
            catch { }
            _proc = null;
            _running = false;
            if (!IsDisposed)
            {
                SetBusy(false);
                if (log)
                {
                    AppendLog("已停止伪标签生成");
                    _lblPseudoStatus.Text = "已停止";
                    _lblPseudoStatus.ForeColor = Ui.Muted;
                }
            }
        }

        private void SetBusy(bool busy)
        {
            _btnStart.Enabled = !busy;
            _btnStop.Enabled = busy;
            _btnReview.Enabled = !busy;
            _btnMerge.Enabled = !busy;
            _btnScan.Enabled = !busy;
            _btnPickImages.Enabled = !busy;
            _btnPickLabels.Enabled = !busy;
            _btnPickOut.Enabled = !busy;
            _btnPickWeights.Enabled = !busy;
            _txtImages.Enabled = !busy;
            _txtLabels.Enabled = !busy;
            _txtOut.Enabled = !busy;
            _txtWeights.Enabled = !busy;
            _numConf.Enabled = !busy;
            _numLimit.Enabled = !busy;
            _chkVis.Enabled = !busy;
            _chkOverwrite.Enabled = !busy;
            _cboDevice.Enabled = !busy;
        }

        /// <summary>打开伪标签核对编辑器：逐张看大图，挪框/加框/删框，标正常，保存回 .txt</summary>
        private void OpenReview()
        {
            if (_running)
            {
                MessageBox.Show(this, "自动标注还在跑，等它跑完再核对。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string imgDir = _txtImages.Text.Trim();
            string lblDir = _txtLabels.Text.Trim();
            string outDir = _txtOut.Text.Trim();
            if (!string.IsNullOrEmpty(outDir) && !Path.IsPathRooted(outDir))
                outDir = Path.GetFullPath(Path.Combine(AppEnv.Root, outDir));
            if (!Directory.Exists(imgDir))
            {
                MessageBox.Show(this, "图片目录不存在，请先选好图片目录。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int n = 0;
            try
            {
                if (Directory.Exists(outDir))
                    n = Directory.GetFiles(outDir, "*.txt")
                                 .Count(f => !Path.GetFileName(f).StartsWith("_") &&
                                             !string.Equals(Path.GetFileName(f), "classes.txt", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            if (n == 0)
            {
                MessageBox.Show(this,
                    "当前还没有可核对的伪标签。\n\n下一步操作：\n1. 先确认「模型权重」已选好训练出的 best.pt；\n2. 点击「开始生成伪标签」让模型先自动画框；\n3. 跑完后再点「核对并修改标注框」逐张改错。",
                    "尚无伪标签", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var form = new PseudoReviewForm(imgDir, lblDir, outDir);
            form.StartPosition = FormStartPosition.CenterScreen;
            form.Show();
            form.BringToFront();
        }

        private static double ToDouble(object o)
        {
            double v;
            return o != null && double.TryParse(o.ToString(), out v) ? v : 0;
        }

        private static decimal Clamp(double v, decimal min, decimal max)
        {
            decimal d;
            try { d = (decimal)v; } catch { d = min; }
            if (d < min) return min;
            if (d > max) return max;
            return d;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_running && Directory.Exists(_txtImages.Text) && Directory.Exists(_txtLabels.Text))
                RunScan();
        }
    }
}
