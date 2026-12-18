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
    /// 数据集 / 伪标签页：检查当前数据集「图片 / 标注」配对情况；
    /// 用已训练模型对未标注图片跑 auto_pseudo_label.py 生成 YOLO 伪标签（中间结果隐藏存放于 数据集/.工作区/伪标签），
    /// 人工核对后直接并回 数据集/标注，绝不覆盖人工标注。
    /// </summary>
    public class DatasetPage : Form
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        private UiCard _cardData, _cardPseudo, _cardLog;
        private Panel _pnlAdvanced;
        private UiTextBox _txtImages, _txtLabels, _txtOut, _txtWeights;
        private NumericUpDown _numConf, _numLimit;
        private CheckBox _chkVis, _chkOverwrite;
        private ComboBox _cboDevice;
        private UiButton _btnPickImages, _btnPickLabels, _btnPickOut, _btnResetDefault, _btnToggleAdv, _btnPickWeights, _btnScan;
        private UiButton _btnStart, _btnStop, _btnClearLog, _btnReview, _btnMerge;
        private Label _lblDatasetBinding, _lblDataSummary, _lblPseudoStatus, _lblTitle, _lblSubtitle;
        private TextBox _txtLog;
        private ToolTip _tip;

        private Process _proc;
        private bool _running;
        private bool _loading;
        private bool _advancedExpanded;
        private bool _usingCustomDirs;
        private string _logPath;

        public DatasetPage()
        {
            BuildUi();
            LoadSettings();
            SyncFromDatasetManager(false);

            _btnPickImages.Click += (s, e) => PickCustomFolder(_txtImages, "临时改选图片目录（不影响全局数据集设置）");
            _btnPickLabels.Click += (s, e) => PickCustomFolder(_txtLabels, "临时改选标注目录（不影响全局数据集设置）");
            _btnPickOut.Click += (s, e) => PickCustomFolder(_txtOut, "临时改选伪标签中间输出目录（默认使用隐藏 .工作区）");
            _btnResetDefault.Click += (s, e) => ResetToGlobalDataset();
            _btnToggleAdv.Click += (s, e) => ToggleAdvancedPanel();
            _btnPickWeights.Click += (s, e) => PickWeights();
            _btnScan.Click += (s, e) => RunScan();
            _btnStart.Click += (s, e) => StartPseudo(false);
            _btnMerge.Click += (s, e) => StartPseudo(true);
            _btnStop.Click += (s, e) => StopPseudo(true);
            _btnClearLog.Click += (s, e) => _txtLog.Clear();
            _btnReview.Click += (s, e) => OpenReview();

            _txtWeights.TextChanged += (s, e) => OnSettingChanged();
            _numConf.ValueChanged += (s, e) => OnSettingChanged();
            _numLimit.ValueChanged += (s, e) => OnSettingChanged();
            _chkVis.CheckedChanged += (s, e) => OnSettingChanged();
            _chkOverwrite.CheckedChanged += (s, e) => OnSettingChanged();
            _cboDevice.SelectedIndexChanged += (s, e) => OnSettingChanged();

            Resize += (s, e) => RelayoutCards();
            DatasetManager.DatasetChanged += OnGlobalDatasetChanged;
            FormClosing += (s, e) => StopPseudo(false);

            RelayoutCards();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DatasetManager.DatasetChanged -= OnGlobalDatasetChanged;
                if (_tip != null) { _tip.Dispose(); _tip = null; }
            }
            base.Dispose(disposing);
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
                AppendLog("提示：全局数据集已切换，本次伪标签任务结束后请点「检查配对情况」刷新。");
                return;
            }
            SyncFromDatasetManager(Visible);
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
            ClientSize = new Size(1052, 748);

            _lblTitle = new Label
            {
                Text = "步骤 1-2 · 准备图片与标注（含伪标签自动标）",
                Font = Ui.Font(15F, FontStyle.Bold),
                ForeColor = Ui.Text, BackColor = Color.Transparent, AutoSize = true, Location = new Point(24, 12),
            };
            _lblSubtitle = new Label
            {
                Text = "这一步干什么：自动读取全局数据集的「图片 / 标注」检查配对（每张图对应一个同名 .txt，正常图对应空 .txt）。\r\n" +
                       "已有初版权重 best.pt 后，可用下方「伪标签」替未标图自动画框，中间结果自动隐藏存放，核对完直接并入数据集「标注」。",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent, AutoSize = false,
                Location = new Point(25, 40), Size = new Size(1004, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            // ---------- 01 数据集概况（默认精简，高级自定义目录折叠）----------
            _cardData = new UiCard
            {
                Location = new Point(24, 78), Size = new Size(1004, 98),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            AddCardTitle(_cardData, "01   步骤 1：检查数据集图片与标注配对", 20, 13);

            _btnToggleAdv = MakeButton("高级目录选项 ▾", 748, 9, 116, 26, false);
            _btnScan = MakeButton("检查配对情况", 872, 9, 116, 26, false);
            _cardData.Controls.Add(_btnToggleAdv);
            _cardData.Controls.Add(_btnScan);

            _lblDatasetBinding = new Label
            {
                Text = "",
                Font = Ui.Font(8.5F), ForeColor = Ui.TextSecondary, BackColor = Color.Transparent,
                Location = new Point(20, 44), Size = new Size(968, 20), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _cardData.Controls.Add(_lblDatasetBinding);

            _lblDataSummary = new Label
            {
                Text = "尚未检查：请先在顶部选择数据集文件夹，再点「检查配对情况」",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Location = new Point(20, 68), Size = new Size(968, 20), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _cardData.Controls.Add(_lblDataSummary);

            // 折叠的高级自定义目录区（默认隐藏，日常单数据集流程完全无需展开）
            _pnlAdvanced = new Panel
            {
                Location = new Point(0, 94), Size = new Size(1004, 120),
                BackColor = Color.Transparent, Visible = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _pnlAdvanced.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(Ui.Divider))
                    e.Graphics.DrawLine(pen, 18, 0, _pnlAdvanced.Width - 18, 0);
            };

            _pnlAdvanced.Controls.Add(MakeLabel("图片目录", 20, 15));
            _txtImages = MakeTextBox(108, 9, 776, true);
            _btnPickImages = MakeButton("临时改选", 892, 9, 96, 30, false);
            _pnlAdvanced.Controls.Add(_txtImages);
            _pnlAdvanced.Controls.Add(_btnPickImages);

            _pnlAdvanced.Controls.Add(MakeLabel("标注目录", 20, 51));
            _txtLabels = MakeTextBox(108, 45, 776, true);
            _btnPickLabels = MakeButton("临时改选", 892, 45, 96, 30, false);
            _pnlAdvanced.Controls.Add(_txtLabels);
            _pnlAdvanced.Controls.Add(_btnPickLabels);

            _pnlAdvanced.Controls.Add(MakeLabel("伪标签工作区", 20, 87));
            _txtOut = MakeTextBox(108, 81, 680, true);
            _btnPickOut = MakeButton("临时改选", 796, 81, 90, 30, false);
            _btnResetDefault = MakeButton("恢复默认", 892, 81, 96, 30, false);
            _pnlAdvanced.Controls.Add(_txtOut);
            _pnlAdvanced.Controls.Add(_btnPickOut);
            _pnlAdvanced.Controls.Add(_btnResetDefault);

            _cardData.Controls.Add(_pnlAdvanced);

            // ---------- 02 伪标签自动标注 ----------
            _cardPseudo = new UiCard
            {
                Location = new Point(24, 186), Size = new Size(1004, 212),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            AddCardTitle(_cardPseudo, "02   步骤 2（进阶省力）：用模型生成伪标签并人工核对", 20, 13);

            _cardPseudo.Controls.Add(MakeLabel("模型权重", 20, 47));
            _txtWeights = MakeTextBox(86, 40, 778, true);
            _btnPickWeights = MakeButton("选择权重 .pt", 872, 40, 116, 30, false);
            _cardPseudo.Controls.Add(_txtWeights);
            _cardPseudo.Controls.Add(_btnPickWeights);

            _cardPseudo.Controls.Add(MakeLabel("置信度", 20, 87));
            _numConf = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle, Font = Ui.Font(9F),
                BackColor = Ui.InputBg, ForeColor = Ui.Text,
                DecimalPlaces = 2, Increment = new decimal(new[] { 5, 0, 0, 131072 }),
                Minimum = new decimal(new[] { 5, 0, 0, 131072 }),
                Maximum = new decimal(new[] { 95, 0, 0, 131072 }),
                Value = new decimal(new[] { 25, 0, 0, 131072 }),
                Location = new Point(86, 81), Size = new Size(70, 23),
            };
            _cardPseudo.Controls.Add(_numConf);
            _cardPseudo.Controls.Add(new Label
            {
                Text = "把握阈值（建议 0.25，偏低防漏标）",
                Font = Ui.Font(8F), ForeColor = Ui.Muted, BackColor = Color.Transparent, AutoSize = true,
                Location = new Point(164, 87),
            });

            _chkVis = new CheckBox
            {
                Text = "同时生成原分辨率核对图", Font = Ui.Font(9F), ForeColor = Ui.TextSecondary,
                BackColor = Color.Transparent, AutoSize = true, Checked = true, Location = new Point(386, 85),
            };
            _cardPseudo.Controls.Add(_chkVis);

            _cardPseudo.Controls.Add(MakeLabel("设备", 630, 87));
            _cboDevice = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                Font = Ui.Font(9F), BackColor = Ui.InputBg, ForeColor = Ui.Text,
                Location = new Point(668, 81), Size = new Size(124, 25),
            };
            _cboDevice.Items.AddRange(new object[] { "GPU 0（较快）", "CPU" });
            _cboDevice.SelectedIndex = 0;
            _cardPseudo.Controls.Add(_cboDevice);

            // 第三行：试跑张数 + 覆盖上次结果
            _cardPseudo.Controls.Add(MakeLabel("先试跑", 20, 121));
            _numLimit = new NumericUpDown
            {
                BorderStyle = BorderStyle.FixedSingle, Font = Ui.Font(9F),
                BackColor = Ui.InputBg, ForeColor = Ui.Text,
                Minimum = 0, Maximum = 9999, Value = 0,
                Location = new Point(86, 115), Size = new Size(64, 23),
            };
            _cardPseudo.Controls.Add(_numLimit);
            _cardPseudo.Controls.Add(new Label
            {
                Text = "张（0 = 全部未标图；初次可先填 5 张试效果）", Font = Ui.Font(8F), ForeColor = Ui.Muted,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(156, 121),
            });
            _chkOverwrite = new CheckBox
            {
                Text = "覆盖上次自动结果（换新模型重跑用；绝不动人工标的）",
                Font = Ui.Font(8.5F), ForeColor = Ui.TextSecondary,
                BackColor = Color.Transparent, AutoSize = true, Checked = true, Location = new Point(444, 119),
            };
            _cardPseudo.Controls.Add(_chkOverwrite);

            _lblPseudoStatus = new Label
            {
                Text = "还没有模型 best.pt？先去「3. 训练模型」训出初版；已有则点右侧「开始生成伪标签」",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                Location = new Point(20, 167), Size = new Size(444, 20), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _btnMerge = MakeButton("合并伪标签到标注", 476, 158, 134, 38, false);
            _btnStop = MakeButton("停止生成", 618, 158, 78, 38, false);
            _btnStop.Enabled = false;
            _btnReview = MakeButton("核对并修改标注框", 704, 158, 134, 38, false);
            _btnStart = new UiButton
            {
                Kind = UiButtonKind.Primary, Text = "开始生成伪标签", Font = Ui.Font(9.5F, FontStyle.Bold),
                Location = new Point(846, 158), Size = new Size(142, 38),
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
                Location = new Point(24, 408), Size = new Size(1004, 320),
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
                Location = new Point(14, 44), Size = new Size(976, 262),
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

        private void RelayoutCards()
        {
            if (_cardData == null || _cardPseudo == null || _cardLog == null) return;
            int w = Math.Max(400, ClientSize.Width - 48);
            int cardDataH = _advancedExpanded ? 218 : 98;
            _cardData.SetBounds(24, 78, w, cardDataH);
            if (_pnlAdvanced != null)
            {
                _pnlAdvanced.Visible = _advancedExpanded;
                _pnlAdvanced.SetBounds(0, 94, w, 120);
            }
            int pseudoTop = _cardData.Bottom + 10;
            _cardPseudo.SetBounds(24, pseudoTop, w, 212);
            int logTop = _cardPseudo.Bottom + 10;
            int logH = Math.Max(120, ClientSize.Height - logTop - 16);
            _cardLog.SetBounds(24, logTop, w, logH);
        }

        private void ToggleAdvancedPanel()
        {
            _advancedExpanded = !_advancedExpanded;
            _btnToggleAdv.Text = _advancedExpanded ? "收起高级选项 ▴" : "高级目录选项 ▾";
            RelayoutCards();
        }

        private void SetupTooltips()
        {
            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            _tip.SetToolTip(_btnToggleAdv, "日常使用单数据集无需展开；如需临时检查其他目录或查看隐藏工作区路径，可展开高级选项。");
            _tip.SetToolTip(_btnPickImages, "临时改选图片目录（仅作用于本页本次会话，不修改全局数据集设置）。");
            _tip.SetToolTip(_btnPickLabels, "临时改选标注目录（仅作用于本页本次会话，不修改全局数据集设置）。");
            _tip.SetToolTip(_btnPickOut, "伪标签中间结果默认存放在隐藏的「数据集/.工作区/伪标签」，一般无需手动修改。");
            _tip.SetToolTip(_btnResetDefault, "恢复为全局数据集默认目录（图片 / 标注 / .工作区/伪标签）。");
            _tip.SetToolTip(_btnScan, "统计图片与标注 .txt 的配对情况，检查是否有缺框、缺图或未标注图片。");
            _tip.SetToolTip(_btnPickWeights,
                "选择已训练好的权重文件 best.pt（训练页产出的成绩最好的一版模型）。\n" +
                "如果还没有训练过模型，请先去左侧「3. 训练模型」用人工标注训出初版模型。");
            _tip.SetToolTip(_numConf, "置信度阈值（0~1）：模型有多大把握才画框。伪标签阶段建议 0.25 偏低一些，防漏标。");
            _tip.SetToolTip(_btnStart, "用选定的权重 best.pt 给还没标过的图片自动画框生成伪标签（存放在隐藏工作区，绝不覆盖人工标注），完成后自动并入数据集「标注」。");
            _tip.SetToolTip(_btnMerge, "将隐藏工作区里已有的伪标签（例如先试跑 5 张并核对完的）合并进数据集「标注」，不重新生成新伪标签。");
            _tip.SetToolTip(_btnReview, "逐张打开模型自动画好框的图片，手动挪框、补框、删错框或标为正常，改完自动同步进数据集「标注」。");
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
        // 设置持久化（仅保存伪标签参数，目录统一由 DatasetManager 管理）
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
                if (File.Exists(SettingsPath))
                {
                    var d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                    if (d != null)
                    {
                        object v;
                        if (d.TryGetValue("weights", out v) && v != null) _txtWeights.Text = v.ToString();
                        if (d.TryGetValue("conf", out v)) _numConf.Value = Clamp(ToDouble(v), _numConf.Minimum, _numConf.Maximum);
                        if (d.TryGetValue("limit", out v)) _numLimit.Value = Clamp(ToDouble(v), _numLimit.Minimum, _numLimit.Maximum);
                        if (d.TryGetValue("vis", out v)) _chkVis.Checked = ToDouble(v) > 0;
                        if (d.TryGetValue("overwrite", out v)) _chkOverwrite.Checked = ToDouble(v) > 0;
                        if (d.TryGetValue("device", out v)) _cboDevice.SelectedIndex = ToDouble(v) > 0 ? 1 : 0;
                    }
                }
                if (string.IsNullOrEmpty(_txtWeights.Text))
                {
                    string w = FindDefaultWeights();
                    if (w != null) _txtWeights.Text = w;
                }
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
                    { "images", DatasetManager.IsRootReady ? DatasetManager.ImagesDir : _txtImages.Text },
                    { "labels", DatasetManager.IsRootReady ? DatasetManager.LabelsDir : _txtLabels.Text },
                    { "out", DatasetManager.IsRootReady ? DatasetManager.PseudoWorkDir : _txtOut.Text },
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

        private void SyncFromDatasetManager(bool runScanIfReady)
        {
            _loading = true;
            try
            {
                if (DatasetManager.IsRootReady)
                {
                    _usingCustomDirs = false;
                    _txtImages.Text = DatasetManager.ImagesDir;
                    _txtLabels.Text = DatasetManager.LabelsDir;
                    _txtOut.Text = DatasetManager.PseudoWorkDir;
                }
                else if (!_usingCustomDirs)
                {
                    _txtImages.Text = "";
                    _txtLabels.Text = "";
                    _txtOut.Text = "";
                }
            }
            finally
            {
                _loading = false;
            }

            UpdateBindingDisplay();
            if (runScanIfReady && Directory.Exists(_txtImages.Text) && Directory.Exists(_txtLabels.Text))
                RunScan();
        }

        private void UpdateBindingDisplay()
        {
            if (_lblDatasetBinding == null) return;
            if (_usingCustomDirs)
            {
                _lblDatasetBinding.Text = string.Format("高级自定义目录（临时覆盖，不改全局设置）：图片={0}  |  标注={1}",
                    _txtImages.Text, _txtLabels.Text);
                _lblDatasetBinding.ForeColor = Ui.Warning;
                _btnResetDefault.Enabled = DatasetManager.IsRootReady;
            }
            else if (DatasetManager.IsRootReady)
            {
                _lblDatasetBinding.Text = string.Format(
                    "已绑定数据集：{0}（图片 → 图片/ · 标注与合并 → 标注/ · 伪标签中间文件自动隐藏存放在 .工作区）",
                    DatasetManager.Root);
                _lblDatasetBinding.ForeColor = Ui.TextSecondary;
                _btnResetDefault.Enabled = false;
            }
            else
            {
                _lblDatasetBinding.Text = "尚未设置数据集文件夹：请先点击顶部「选择数据集」选定目录，或点「迁移旧目录」导入旧数据";
                _lblDatasetBinding.ForeColor = Ui.Warning;
                _lblDataSummary.Text = "未设置数据集时不会自动扫描旧目录，避免指错文件夹；设置完成后自动检查图片与标注配对。";
                _lblDataSummary.ForeColor = Ui.Muted;
                _btnResetDefault.Enabled = false;
            }
        }

        private void ResetToGlobalDataset()
        {
            if (_running) return;
            if (!DatasetManager.IsRootReady)
            {
                MessageBox.Show(this, "尚未设置全局数据集文件夹，请先点击顶部「选择数据集」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _usingCustomDirs = false;
            SyncFromDatasetManager(true);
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

        private void PickCustomFolder(UiTextBox target, string description)
        {
            if (_running) return;
            using (var dlg = new FolderBrowserDialog
            {
                Description = description,
                SelectedPath = Directory.Exists(target.Text) ? target.Text : (DatasetManager.IsRootReady ? DatasetManager.Root : null),
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                target.Text = dlg.SelectedPath;
                _usingCustomDirs = true;
                UpdateBindingDisplay();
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

        /// <summary>扫描图片与标注配对情况（纯 C#，不启动 Python），日志与摘要一起更新</summary>
        private void RunScan()
        {
            if (_running) return;
            string imgDir = _txtImages.Text, lblDir = _txtLabels.Text;
            if (!Directory.Exists(imgDir) || !Directory.Exists(lblDir))
            {
                _lblDataSummary.Text = "尚未设置有效数据集：请先点击顶部「选择数据集」或「迁移旧目录」";
                _lblDataSummary.ForeColor = Ui.Warning;
                return;
            }

            HashSet<string> imgs = ListImages(imgDir);
            HashSet<string> lbls = ListLabels(lblDir);
            List<string> clsNames = ClassNames.Load(lblDir);
            HashSet<string> pendingImgs = DatasetManager.IsRootReady ? ListImages(DatasetManager.PendingDir) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int labeled = 0, empty = 0, missing = 0, missingInPending = 0;
            var clsCount = new Dictionary<int, int>();
            int totalBoxes = 0;

            foreach (string lb in lbls)
            {
                if (!imgs.Contains(lb))
                {
                    missing++;
                    if (pendingImgs.Contains(lb)) missingInPending++;
                    continue;
                }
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

            AppendLog(string.Format("数据检查：图片 {0} 张 · 标注文件 {1} 个 → 有框缺陷图 {2} 张（{3} 个框），空标签正常图 {4} 张，缺图片 {5} 张，未标注 {6} 张",
                imgs.Count, lbls.Count, labeled, totalBoxes, empty, missing, unlabeled));
            if (empty > 0)
                AppendLog("  说明：空标签（" + empty + " 张）= 确认无缺陷的正常图，请保留，它们能教模型少误报");
            if (unlabeled > 0)
                AppendLog("  说明：有 " + unlabeled + " 张图片还没有对应 .txt 标注，不会参与训练（有初版模型后可用下方「开始生成伪标签」自动标）");
            if (missing > 0)
            {
                AppendLog("  提示：" + missing + " 个标注在「图片/」中找不到同名图片，训练时会被忽略"
                    + (missingInPending > 0 ? "（其中 " + missingInPending + " 个对应「待检/」中的图，可在检测页点「合并到训练集」拷入「图片/」）" : ""));
            }
            foreach (var kv in clsCount.OrderBy(k => k.Key))
            {
                AppendLog("  类别 " + ClassNames.Display(clsNames, kv.Key) + "：" + kv.Value + " 个框" + (kv.Value < 5 ? "   ← 框数过少，该类几乎学不会" : ""));
            }
            if (clsCount.Count > 0 && !ClassNames.Exists(lblDir))
            {
                AppendLog("  提示：标注里只有数字 0/1，还没写类别名。在标注目录 " + lblDir + " 里新建 classes.txt，");
                AppendLog("        每行写一个缺陷名（第1行=0类，第2行=1类），保存后重新检查即可显示真实名字。");
            }

            if (imgs.Count == 0)
            {
                _lblDataSummary.Text = "「图片/」里还没有图片：请先点顶部「打开目录」，把训练图片放入「图片」子目录后再点「检查配对情况」";
                _lblDataSummary.ForeColor = Ui.Warning;
            }
            else if (labeled == 0)
            {
                _lblDataSummary.Text = string.Format("图片 {0} 张，但尚未找到带框标注：请先把首批人工标注 .txt 放入「标注/」目录", imgs.Count);
                _lblDataSummary.ForeColor = Ui.Danger;
            }
            else
            {
                _lblDataSummary.Text = string.Format("✓ 图片 {0} 张 · 已标缺陷 {1} 张({2} 框) · 正常图空标签 {3} 张 · 未标注 {4} 张 → 可去「3. 训练模型」",
                    imgs.Count, labeled, totalBoxes, empty, unlabeled);
                _lblDataSummary.ForeColor = Ui.AccentText;
            }

            DatasetManager.NotifyCountsInvalidated();
        }

        // ============================================================
        // 伪标签生成（中间输出自动写进 数据集/.工作区/伪标签，合并写回 数据集/标注）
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

        private string ResolveMergeTargetDir(string lblDir, string outDir)
        {
            string lblFull = DatasetManager.NormalizeDir(lblDir);
            string outFull = DatasetManager.NormalizeDir(outDir);
            if (!_usingCustomDirs && DatasetManager.IsRootReady)
                return DatasetManager.LabelsDir;

            if (!string.IsNullOrEmpty(lblFull))
            {
                string name = Path.GetFileName(lblFull);
                if (string.Equals(name, DatasetManager.SubLabels, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "标注-训练", StringComparison.OrdinalIgnoreCase) ||
                    File.Exists(Path.Combine(lblFull, DatasetManager.ManualListFileName)))
                {
                    return lblFull;
                }
            }

            string outParent = string.IsNullOrEmpty(outFull) ? null : Path.GetDirectoryName(outFull);
            if (string.IsNullOrEmpty(outParent)) outParent = AppEnv.Root;
            return Path.Combine(outParent, "标注-训练");
        }

        private void StartPseudo(bool mergeOnly)
        {
            if (_running) return;

            if (!_usingCustomDirs && !DatasetManager.IsRootReady)
            {
                AppendLog("✖ 尚未设置数据集文件夹：请先点击顶部「选择数据集」或「迁移旧目录」");
                _lblPseudoStatus.Text = "请先点击顶部「选择数据集」选定数据集文件夹";
                _lblPseudoStatus.ForeColor = Ui.Warning;
                return;
            }

            string py = AppEnv.PythonExe;
            string script = AppEnv.PseudoScript;
            string weights = _txtWeights.Text.Trim();
            string imgDir = _txtImages.Text.Trim();
            string lblDir = _txtLabels.Text.Trim();
            string outDir = _txtOut.Text.Trim();

            if (!File.Exists(py)) { AppendLog("✖ 找不到 Python：" + AppEnv.PythonHint + "，请先到左侧「0. 运行环境」一键安装"); return; }
            if (!File.Exists(script)) { AppendLog("✖ 找不到脚本：" + script); return; }
            if (!mergeOnly && !File.Exists(weights)) { AppendLog("✖ 找不到模型权重 best.pt：" + weights + "（请先到「3. 训练模型」训出初版，或点「选择权重 .pt」）"); return; }
            if (!mergeOnly && !Directory.Exists(imgDir)) { AppendLog("✖ 图片目录不存在：" + imgDir); return; }
            if (!Directory.Exists(lblDir)) { AppendLog("✖ 标注目录不存在：" + lblDir); return; }
            if (string.IsNullOrEmpty(outDir)) { AppendLog("✖ 伪标签中间工作区路径为空，请确认已设置数据集文件夹"); return; }
            if (!Path.IsPathRooted(outDir)) outDir = Path.GetFullPath(Path.Combine(AppEnv.Root, outDir));

            double conf = (double)_numConf.Value;
            string device = _cboDevice.SelectedIndex == 1 ? "cpu" : "0";
            int limit = (int)_numLimit.Value;

            string lblFull = DatasetManager.NormalizeDir(lblDir);
            string mergeDir = ResolveMergeTargetDir(lblDir, outDir);
            string mergeFull = DatasetManager.NormalizeDir(mergeDir);
            string outFull = DatasetManager.NormalizeDir(outDir);
            bool incremental = DatasetManager.IsSamePath(lblFull, mergeFull);

            if (DatasetManager.IsSamePath(outFull, lblFull) || DatasetManager.IsSamePath(outFull, mergeFull))
            {
                AppendLog("✖ 伪标签中间目录不能与标注目录重合：" + outDir);
                _lblPseudoStatus.Text = "中间输出目录不能与标注目录相同，请点「恢复默认」使用隐藏工作区";
                _lblPseudoStatus.ForeColor = Ui.Danger;
                return;
            }

            // 创建工作区（若属于数据集 .工作区 则自动隐藏 .工作区 属性）
            if (DatasetManager.IsRootReady &&
                outFull.StartsWith(DatasetManager.WorkspaceDir, StringComparison.OrdinalIgnoreCase))
            {
                DatasetManager.EnsureWorkspaceSubdir(outFull);
            }
            else
            {
                Directory.CreateDirectory(outFull);
            }

            // 关键保护：统一目录模式（labeled_dir == merge_dir == 数据集/标注）首次跑伪标签前，
            // 若尚无 _人工标注.txt，必须先把现有手工标注登记进去，防止 auto_pseudo_label.py 清空人工验证名单。
            if (incremental)
            {
                int initedManual = DatasetManager.EnsureManualListInitialized(mergeFull);
                if (initedManual > 0)
                {
                    AppendLog("已初始化人工标注保护名单（_人工标注.txt）：登记现有 " + initedManual + " 张人工标注，后续伪标签绝不覆盖且验证集仅用人工标注");
                }
            }

            var sb = new StringBuilder();
            sb.Append("-B -u -X utf8 \"").Append(script).Append("\"");
            sb.Append(" --weights \"").Append(weights).Append("\"");
            sb.Append(" --img-dir \"").Append(imgDir).Append("\"");
            sb.Append(" --labeled-dir \"").Append(lblDir).Append("\"");
            sb.Append(" --out-dir \"").Append(outFull).Append("\"");
            sb.Append(" --conf ").Append(conf.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(" --device ").Append(device);
            sb.Append(" --merge-to \"").Append(mergeFull).Append("\"");
            if (mergeOnly) sb.Append(" --merge-only");
            else
            {
                if (limit > 0) sb.Append(" --limit ").Append(limit);
                if (_chkOverwrite.Checked) sb.Append(" --overwrite");
                if (_chkVis.Checked) sb.Append(" --vis");
            }

            _logPath = Path.Combine(outFull, "伪标签运行.log");
            SaveSettings();

            string mergeDisplayName = Path.GetFileName(mergeFull);
            AppendLog("────────── " + (mergeOnly ? "合并伪标签到「" + mergeDisplayName + "」" : "开始生成伪标签") + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ──────────");
            if (!mergeOnly)
            {
                AppendLog("模型权重：" + weights);
                AppendLog("图片目录：" + imgDir);
            }
            AppendLog("标注目录（人工优先，已有标注全部保留）：" + mergeFull);
            AppendLog("内部工作区（中间文件自动管理）：" + outFull);
            if (!mergeOnly) AppendLog("参数：conf=" + conf.ToString("0.##") + " · 设备=" + (device == "cpu" ? "CPU" : "GPU")
                + (limit > 0 ? " · 先试跑前 " + limit + " 张（不自动合并）" : " · 全部未标注图")
                + (_chkOverwrite.Checked ? " · 覆盖上次自动结果" : " · 保留上次自动结果，仅补新图")
                + (_chkVis.Checked ? " · 生成核对图" : ""));
            if (!mergeOnly) AppendLog("提示：无缺陷正常图会生成 0 字节空 .txt，请勿删除");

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
                            AppendLog(mergeOnly ? "════════ 合并完成 ════════" : "════════ 伪标签生成完成 ════════");
                            bool trialOnly = !mergeOnly && limit > 0;
                            if (trialOnly)
                            {
                                AppendLog("试跑完成：请点「核对并修改标注框」查看效果，满意后点「合并伪标签到标注」或将试跑改回 0 全量运行。");
                                _lblPseudoStatus.Text = "✓ 试跑完成（未自动合并）：点「核对并修改标注框」检查，满意后点「合并伪标签到标注」";
                            }
                            else
                            {
                                AppendLog("已同步写入数据集标注目录：" + mergeFull + "（原有人工标注全部保留）");
                                AppendLog(mergeOnly
                                    ? "下一步：直接去左侧「3. 训练模型」点「开始训练模型」（目录已自动填好）"
                                    : "下一步：点「核对并修改标注框」逐张改错 → 改完直接去左侧「3. 训练模型」开始训练");
                                _lblPseudoStatus.Text = mergeOnly
                                    ? "✓ 已合并进数据集「" + mergeDisplayName + "」；直接去「3. 训练模型」即可训练"
                                    : "✓ 已生成并合并进数据集「" + mergeDisplayName + "」；可点「核对并修改标注框」或直接去训练";
                            }
                            _lblPseudoStatus.ForeColor = Ui.AccentText;
                            RunScan();
                        }
                        else
                        {
                            AppendLog("✖ 脚本退出码 " + code + "（请查看日志上方报错）");
                            _lblPseudoStatus.Text = (mergeOnly ? "合并失败" : "生成失败") + "，请查看下方日志";
                            _lblPseudoStatus.ForeColor = Ui.Danger;
                        }
                    }));
                }
                catch { }
            };

            _proc = p;
            _running = true;
            SetBusy(true);
            _lblPseudoStatus.Text = mergeOnly ? "正在合并伪标签到标注目录…" : "正在自动生成伪标签…";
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
            _btnToggleAdv.Enabled = !busy;
            _btnPickImages.Enabled = !busy;
            _btnPickLabels.Enabled = !busy;
            _btnPickOut.Enabled = !busy;
            _btnResetDefault.Enabled = !busy && _usingCustomDirs && DatasetManager.IsRootReady;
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

        /// <summary>打开伪标签核对编辑器：逐张看大图，挪框/加框/删框/标正常，保存后自动同步进数据集「标注」</summary>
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
                MessageBox.Show(this, "尚未找到有效图片目录，请先点击顶部「选择数据集」。", "提示",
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
            string mergeDir = ResolveMergeTargetDir(lblDir, outDir);
            var form = new PseudoReviewForm(imgDir, lblDir, outDir, mergeDir);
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
