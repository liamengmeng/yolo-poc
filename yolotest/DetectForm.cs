using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 缺陷检测页：默认读取全局数据集「待检/」（也支持单选/多选/任意文件夹）→ 标注保存默认写入数据集「标注/」→
    /// 逐张流式调 detect_server.py（常驻）或 detect.py（回退）→ 边检边看边标注、切图自动保存、多场景竞态保护、
    /// 隐藏已标注过滤、单图重检、一键合并到训练集。
    /// </summary>
    public partial class DetectForm : Form
    {
        private static readonly string[] SupportedExts = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" };

        private readonly List<DetectImageItem> _items = new List<DetectImageItem>();
        private int _currentIndex = -1;
        private string _loadedViewerPath;
        private string _lastImageFolder;
        private bool _detecting;
        private bool _suppressImageListSelect;
        private CancellationTokenSource _batchCts;
        private int _batchGeneration;
        private float[] _roiNorm;          // 归一化检测区域 [x1,y1,x2,y2]，null = 全图
        private Font _listBoldFont;
        private NumericUpDown numConf;     // 置信度阈值控件（默认 0.40）
        private Label lblConf;
        private double _conf = 0.40;       // 置信度阈值：越高越严格（误报少），越低越宽松（检出多）
        private ComboBox cboPreset;        // 推理速度/召回模式预设：均衡 / 极速 / 高召回
        private Label lblPreset;
        private string _preset = "balanced";
        private bool _suppressPresetEvent;

        // 标注保存目录、类别与编辑联动（单数据集模式下默认绑定 数据集/标注）
        private string _labelSaveDir;
        private bool _userPickedLabelDir;
        private string _legacyRememberedLabelDir;
        private bool _initialPendingLoaded;
        private bool _pendingDatasetRefreshAfterDetect;
        private List<string> _classNames = new List<string>();
        private bool _hasSaveDirClassesFile;
        private readonly Dictionary<int, string> _modelClassNames = new Dictionary<int, string>();
        private bool _suppressClassSelect;
        private bool _suppressDetListSelect;

        // 过滤开关：隐藏已标注图片（仅影响列表显示与导航，不影响批量检测与合并范围）
        private bool _hideAnnotated;
        private bool _suppressFilterToggle;
        private readonly List<int> _visibleIndices = new List<int>();
        private int _lastActiveItemIndex = -1;

        private DetectImageItem CurrentItem
        {
            get { return (_currentIndex >= 0 && _currentIndex < _items.Count) ? _items[_currentIndex] : null; }
        }

        // ---- 检测区域（ROI）持久化：存在项目根目录的 roi.json，重启后仍在 ----

        private string RoiFilePath()
        {
            return Path.Combine(AppEnv.Root, "roi.json");
        }

        // ---- 检测页过滤与临时目录偏好持久化：存在 %APPDATA%\YoloPOC\detect_settings.json ----

        private string DetectSettingsPath()
        {
            return Path.Combine(AppEnv.SettingsDir, "detect_settings.json");
        }

        public DetectForm()
        {
            InitializeComponent();
            _listBoldFont = Ui.Font(8.5F, FontStyle.Bold);

            // 置信度阈值控件（可调，默认 0.40：实测与 0.25 召回相同但误报少 40 多个）
            lblConf = new Label
            {
                Text = "置信度",
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(9f),
            };
            numConf = new NumericUpDown
            {
                Minimum = 0.05m,
                Maximum = 0.95m,
                DecimalPlaces = 2,
                Increment = 0.05m,
                Width = 62,
                Font = Ui.Font(9f),
                BackColor = Ui.InputBg,
                ForeColor = Ui.Text,
                BorderStyle = BorderStyle.FixedSingle,
                TextAlign = HorizontalAlignment.Center,
            };
            cardTop.Controls.Add(lblConf);
            cardTop.Controls.Add(numConf);

            // 推理模式预设控件（默认「均衡」保持精度零损失；可选「极速」跳过暗背景或「高召回」TTA+WBF）
            lblPreset = new Label
            {
                Text = "模式",
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(9f),
            };
            cboPreset = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Width = 74,
                Font = Ui.Font(9f),
                BackColor = Ui.InputBg,
                ForeColor = Ui.Text,
            };
            cboPreset.Items.AddRange(new object[] { "均衡", "极速", "高召回" });
            cboPreset.SelectedIndex = 0;
            cardTop.Controls.Add(lblPreset);
            cardTop.Controls.Add(cboPreset);

            // 确保顶部分页条与底部分标条先停靠、大图视口填充中间区域
            viewer.BringToFront();
            viewer.EditMode = true;
            viewer.RoiSelected += Viewer_RoiSelected;
            viewer.BoxSelected += Viewer_BoxSelected;
            viewer.BoxesModified += Viewer_BoxesModified;

            pnlViewBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Ui.Divider))
                    e.Graphics.DrawLine(pen, 0, pnlViewBar.Height - 1, pnlViewBar.Width, pnlViewBar.Height - 1);
            };
            pnlAnnotBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Ui.Divider))
                    e.Graphics.DrawLine(pen, 0, 0, pnlAnnotBar.Width, 0);
            };
            pnlViewBar.Resize += (s, e) => LayoutViewBar();
            pnlAnnotBar.Resize += (s, e) => LayoutAnnotBar();
            LayoutViewBar();
            LayoutAnnotBar();

            // 检测区域（ROI）：读回上次保存的区域
            LoadRoi();
            btnClearRoi.Enabled = _roiNorm != null;

            // 标注保存目录、过滤开关与类别名
            LoadDetectSettings();
            ReloadClassNames();
            numConf.ValueChanged += NumConf_ValueChanged;
            if (cboPreset != null) cboPreset.SelectedIndexChanged += CboPreset_SelectedIndexChanged;

            // 模型下拉框：扫描已有权重 + 读回上次导入/选择的模型
            cboModel.DropDown += cboModel_DropDown;
            LoadModels();

            // 顶栏与右侧双区排布用代码计算（避免 Anchor 挤压或溢出）
            cardTop.Resize += (s, e) => LayoutTop();
            cardList.Resize += (s, e) => LayoutRightCard();
            LayoutTop();
            LayoutRightCard();
            SetupTooltips();
            lblImagesEmpty.BringToFront();
            lblListEmpty.BringToFront();
            UpdateEmptyStateHints();
            UpdateSummaryBar();
            UpdateActionButtons();
            UpdateAnnotControls();
            UpdateAnnotHint();

            DatasetManager.DatasetChanged += OnGlobalDatasetChanged;

            // 后台预先把常驻检测进程（含模型与 GPU 预热）拉起来，
            // 这样第一次点「开始检测缺陷」不用再等 8~10 秒的冷启动
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (AppEnv.HasPython && File.Exists(Path.Combine(AppEnv.Root, "detect_server.py")))
                    {
                        EnsureWorker(AppEnv.PythonExe, AppEnv.Root);
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try { BeginInvoke((Action)TriggerPrefetchPending); } catch { }
                        }
                    }
                }
                catch { }
            });
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_initialPendingLoaded)
            {
                _initialPendingLoaded = true;
                TryAutoLoadDatasetPending(false);
            }
        }

        private void DisposeExtraResources()
        {
            DatasetManager.DatasetChanged -= OnGlobalDatasetChanged;
            if (_batchCts != null)
            {
                try { _batchCts.Cancel(); } catch { }
                try { _batchCts.Dispose(); } catch { }
                _batchCts = null;
            }
            if (_listBoldFont != null)
            {
                _listBoldFont.Dispose();
                _listBoldFont = null;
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
            if (_detecting)
            {
                _pendingDatasetRefreshAfterDetect = true;
                SetStatus("全局数据集已切换，待当前检测完成后将自动切换到新数据集");
                return;
            }

            // 切换数据集前先自动保存当前未落盘的改动
            viewer.CancelActiveEdit();
            AutoSaveIfModified(CurrentItem, _currentIndex);

            _userPickedLabelDir = false;
            _labelSaveDir = DatasetManager.IsRootReady ? DatasetManager.LabelsDir : null;
            _legacyRememberedLabelDir = null;
            UpdateLabelDirDisplay();
            SaveDetectSettings();
            ReloadClassNames();

            if (DatasetManager.IsRootReady)
            {
                TryAutoLoadDatasetPending(true);
            }
            else
            {
                ClearCurrentBatchToEmptyState();
                SetStatus("尚未设置数据集文件夹：请先点击顶部「选择数据集」或「迁移旧目录」");
            }
        }

        private void ClearCurrentBatchToEmptyState()
        {
            _batchGeneration++;
            _items.Clear();
            _visibleIndices.Clear();
            _currentIndex = -1;
            _lastActiveItemIndex = -1;
            _loadedViewerPath = null;

            viewer.CancelActiveEdit();
            viewer.ClearImage();
            viewer.RoiRect = null;
            viewer.Markers.Clear();
            viewer.AnnotBoxes.Clear();
            viewer.SelectedBoxIndex = -1;
            viewer.Invalidate();

            _suppressImageListSelect = true;
            try { lstImages.Items.Clear(); }
            finally { _suppressImageListSelect = false; }

            _suppressDetListSelect = true;
            try { lstDetections.Items.Clear(); }
            finally { _suppressDetListSelect = false; }

            txtImagePath.Text = "";
            lblPageIndex.Text = "未导入";
            btnPrev.Enabled = false;
            btnNext.Enabled = false;
            lblCurrentFile.Text = "";
            lblListTitle.Text = "当前图缺陷明细（点击定位）";
            lblListEmpty.Text = "导入并检测后，此处显示当前图片的缺陷列表。\r\n点击任意一条，左侧大图会自动放大定位到该缺陷处。";
            lblListEmpty.Visible = true;
            UpdateEmptyStateHints();
            UpdateSummaryBar();
            UpdateActionButtons();
            UpdateAnnotControls();
            UpdateAnnotHint();
        }

        private void UpdateEmptyStateHints()
        {
            if (_items.Count > 0) return;
            if (DatasetManager.IsRootReady)
            {
                lblImagesEmpty.Text =
                    "数据集「待检/」目录暂无待检图片\r\n\r\n" +
                    "· 把新图放入「" + DatasetManager.PendingDir + "」后点「载入待检」\r\n" +
                    "· 或点「选择待检图片 / 选择文件夹」导入任意位置图片";
            }
            else
            {
                lblImagesEmpty.Text =
                    "尚未设置数据集文件夹\r\n\r\n" +
                    "· 推荐先点击顶部「选择数据集」或「迁移旧目录」\r\n" +
                    "· 也可直接点「选择待检图片 / 选择文件夹」临时看图检测";
            }
            lblImagesEmpty.Visible = true;
        }

        private void TryAutoLoadDatasetPending(bool clearIfEmpty)
        {
            if (!DatasetManager.IsRootReady)
            {
                UpdateEmptyStateHints();
                if (!string.IsNullOrEmpty(_legacyRememberedLabelDir))
                {
                    SetStatus("检测到旧版标注保存目录「" + Path.GetFileName(_legacyRememberedLabelDir) +
                              "」，为防指错目录已停用默认写入；请先点顶部「迁移旧目录」或「选择数据集」");
                }
                return;
            }

            List<string> pendingImgs = DatasetManager.ListImageFiles(DatasetManager.PendingDir);
            if (pendingImgs.Count > 0)
            {
                _lastImageFolder = DatasetManager.PendingDir;
                ImportImages(pendingImgs, true);
                if (!string.IsNullOrEmpty(_legacyRememberedLabelDir))
                {
                    SetStatus(lblDetectStatus.Text + "｜提示：检测到旧目录「" + Path.GetFileName(_legacyRememberedLabelDir) + "」仍有历史标注，可点顶部「迁移旧目录」安全并入");
                    _legacyRememberedLabelDir = null;
                }
            }
            else
            {
                if (clearIfEmpty) ClearCurrentBatchToEmptyState();
                else UpdateEmptyStateHints();

                string legacyNote = !string.IsNullOrEmpty(_legacyRememberedLabelDir)
                    ? "｜提示：旧目录「" + Path.GetFileName(_legacyRememberedLabelDir) + "」仍有历史标注，可点顶部「迁移旧目录」并入"
                    : "";
                _legacyRememberedLabelDir = null;
                SetStatus("已绑定数据集「待检/」与「标注/」：当前「待检/」暂无图片，放入新图后点「载入待检」或选择任意图片" + legacyNote);
            }
        }

        private void SetupTooltips()
        {
            if (components == null) components = new System.ComponentModel.Container();
            var tip = new ToolTip(components) { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            tip.SetToolTip(btnLoadPending, "一键载入当前数据集「待检/」目录中的全部图片（按文件名自然排序）。");
            tip.SetToolTip(btnPickImage, "打开待检图片：默认定位到数据集「待检/」，也可单选或按 Ctrl/Shift 多选任意位置图片。");
            tip.SetToolTip(btnPickFolder, "选择任意文件夹，导入该文件夹顶层全部图片（不扫描子文件夹，按文件名自然排序）。");
            tip.SetToolTip(txtLabelDir, "标注 .txt 的保存目录：默认绑定全局数据集「标注/」目录（与训练、伪标签和隐藏已标注过滤统一）。");
            tip.SetToolTip(btnPickLabelDir, "临时更换本页标注保存目录（默认使用全局数据集「标注/」，切换全局数据集后自动恢复同步）。");
            tip.SetToolTip(btnPrev, "切换到上一张图片（也可按键盘 ← 左方向键；若当前图已改框会自动保存）。");
            tip.SetToolTip(btnNext, "切换到下一张图片（也可按键盘 → 右方向键；若当前图已改框会自动保存）。");
            tip.SetToolTip(cboModel,
                "模型权重（best.pt）= 在「3. 训练模型」页训出的缺陷识别模型。\n" +
                "默认选「默认模型」即当前部署的 best.pt；下方按时间从新到旧列出最近 8 个训练结果（含 mAP50），\n" +
                "已隐藏 last.pt、ONNX 和预训练起点权重（这些不能直接用来识别缺陷）。");
            tip.SetToolTip(btnPickModel, "选择一个存放 best.pt 或 best.onnx 的文件夹，自动导入最新最优模型。");
            if (numConf != null)
                tip.SetToolTip(numConf,
                    "置信度阈值：越高越严格（误报少、可能漏检），越低越宽松（检出多、误报多）。\n" +
                    "建议 0.40：实测与 0.25 召回相同、误报少 40 多个；改完立即记住，下次检测生效。");
            if (cboPreset != null)
                tip.SetToolTip(cboPreset,
                    "推理模式预设（记住上次选择）：\n" +
                    "· 均衡（默认）：零精度损失，配合后台预读流水线提升批量速度；\n" +
                    "· 极速：自动跳过纯黑背景切片 + 定形 batch=16，显著提速（极微弱暗缺陷有轻微漏检风险）；\n" +
                    "· 高召回：WBF 融合 + 水平翻转 TTA + 跨块共识提权，检出更多但耗时约增加一倍。");
            tip.SetToolTip(btnSetRoi, "可选提速：在左图上拉出一个绿色方框，以后只检测框内区域（自动记住，速度约快 3 倍）。");
            tip.SetToolTip(btnClearRoi, "清除已保存的绿色检测区域，恢复检查整张图片。");
            tip.SetToolTip(btnDetect, "逐张检测待检图片并实时出结果；已有标注或已编辑过的图片会自动受保护跳过，不会被覆盖。");
            tip.SetToolTip(btnStop, "停止当前批量检测（等待当前这一张完成后停下，已完成的结果和你的标注修改会保留）。");
            tip.SetToolTip(btnRedetectCurrent, "只用当前模型与检测区域重新检测当前界面这一张图，其余图片保持不变；若当前图已有人工标注会先弹窗确认。");
            tip.SetToolTip(btnRedetectAll, "对当前列表全部图片强制重新检测（包含已有标注的图片，不跳过；界面框会替换为新结果，磁盘 .txt 在你保存前不会删除或覆写）。");
            tip.SetToolTip(chkHideAnnotated, "开启后右侧清单和翻页只显示尚未在「数据集/标注」中标注的图片；批量检测和「合并到训练集」仍按全部图片处理。");
            tip.SetToolTip(lstImages, "显示每张图片的检测与标注状态；点击任意一行可切换查看（切走前会自动保存改动）。");
            tip.SetToolTip(lstDetections, "点击任意一条缺陷记录，左侧大图会自动放大定位到该缺陷处。");
            tip.SetToolTip(cboEditClass, "设置新画框的缺陷类别；若已选中某个框，切换后会同步修改该框类别（顺序与 classes.txt 一致）。");
            tip.SetToolTip(btnDeleteBox, "删除当前选中的标注框（也可按键盘 Delete / Backspace）。");
            tip.SetToolTip(btnMarkNormal, "清空当前图全部框并保存为空 .txt，标记为「正常·无缺陷」，后续检测不会再覆盖它。");
            tip.SetToolTip(btnSaveAnnot, "立即把当前图的标注框保存为同名 YOLO .txt（切图、重导入或关闭窗口时也会自动保存改动；快捷键 Ctrl+S）。");
            tip.SetToolTip(btnToggleMode, "切换左键交互：「编辑框:开」时左键画框/移框/缩角、右键平移；「仅拖看图」时左键直接拖动看图。");
        }

        /// <summary>顶栏四行紧凑 8px 网格布局：待检导入 / 标注保存与合并 / 模型+区域 / 状态+重检当前图+重检全部+停止+开始</summary>
        private void LayoutTop()
        {
            if (cardTop == null || btnPickImage == null) return;
            int W = cardTop.ClientSize.Width;
            int padX = Ui.CardPad;
            int right = W - padX;
            int fieldLeft = 84;

            // 第一行：待检图片 + 载入待检 + 选择待检图片 + 选择文件夹
            int row1 = 14;
            btnPickFolder.Top = row1;
            btnPickFolder.Left = right - btnPickFolder.Width;
            btnPickImage.Top = row1;
            btnPickImage.Left = btnPickFolder.Left - Ui.SpaceSm - btnPickImage.Width;
            btnLoadPending.Top = row1;
            btnLoadPending.Left = btnPickImage.Left - Ui.SpaceSm - btnLoadPending.Width;
            txtImagePath.Top = row1;
            txtImagePath.Left = fieldLeft;
            txtImagePath.Width = Math.Max(100, btnLoadPending.Left - Ui.SpaceSm - txtImagePath.Left);
            lblImage.Left = padX;
            lblImage.Top = row1 + (txtImagePath.Height - lblImage.Height) / 2;

            // 第二行：标注保存目录 + 选择保存目录（MergeLoad 会并排加入 合并到训练集）
            int row2 = 50;
            btnPickLabelDir.Top = row2;
            btnPickLabelDir.Left = right - btnPickLabelDir.Width;
            txtLabelDir.Top = row2;
            txtLabelDir.Left = fieldLeft;
            txtLabelDir.Width = Math.Max(120, btnPickLabelDir.Left - Ui.SpaceSm - txtLabelDir.Left);
            lblLabelDir.Left = padX;
            lblLabelDir.Top = row2 + (txtLabelDir.Height - lblLabelDir.Height) / 2;

            // 第三行：模型下拉 + 导入模型目录 / 框选检测区域 / 恢复全图检测
            int row3 = 86;
            int x = right;
            btnClearRoi.Top = row3;
            btnClearRoi.Left = x - btnClearRoi.Width; x = btnClearRoi.Left - Ui.SpaceSm;
            btnSetRoi.Top = row3;
            btnSetRoi.Left = x - btnSetRoi.Width; x = btnSetRoi.Left - Ui.SpaceSm;
            btnPickModel.Top = row3;
            btnPickModel.Left = x - btnPickModel.Width; x = btnPickModel.Left - Ui.SpaceSm;
            // 模型下拉右侧按实际控件宽度留出「置信度 + 模式预设」区域（适配 100%~150% DPI 与 1120×780）
            int confBlockW = (lblConf != null && numConf != null)
                ? Math.Max(124, lblConf.Width + numConf.Width + 16)
                : 0;
            int presetBlockW = (lblPreset != null && cboPreset != null)
                ? Math.Max(114, lblPreset.Width + cboPreset.Width + 16)
                : 0;
            cboModel.Top = row3 + (btnPickModel.Height - cboModel.Height) / 2;
            cboModel.Left = fieldLeft;
            cboModel.Width = Math.Max(110, x - confBlockW - presetBlockW - cboModel.Left);
            int curRight = cboModel.Right;
            if (lblConf != null && numConf != null)
            {
                lblConf.Left = curRight + 8;
                lblConf.Top = row3 + (btnPickModel.Height - lblConf.Height) / 2;
                numConf.Left = lblConf.Right + 4;
                numConf.Top = row3 + (btnPickModel.Height - numConf.Height) / 2;
                curRight = numConf.Right;
            }
            if (lblPreset != null && cboPreset != null)
            {
                lblPreset.Left = curRight + 8;
                lblPreset.Top = row3 + (btnPickModel.Height - lblPreset.Height) / 2;
                cboPreset.Left = lblPreset.Right + 4;
                cboPreset.Top = row3 + (btnPickModel.Height - cboPreset.Height) / 2;
            }
            lblModel.Left = padX;
            lblModel.Top = row3 + (btnPickModel.Height - lblModel.Height) / 2;

            // 第四行：状态 + 重检当前图 + 重新检测全部 + 停止检测 + 开始检测缺陷
            int row4 = 124;
            btnDetect.Top = row4;
            btnDetect.Left = right - btnDetect.Width;
            btnStop.Top = row4;
            btnStop.Left = btnDetect.Left - Ui.SpaceSm - btnStop.Width;
            btnRedetectAll.Top = row4;
            btnRedetectAll.Left = btnStop.Left - Ui.SpaceSm - btnRedetectAll.Width;
            btnRedetectCurrent.Top = row4;
            btnRedetectCurrent.Left = btnRedetectAll.Left - Ui.SpaceSm - btnRedetectCurrent.Width;
            lblDetectStatus.Top = row4;
            lblDetectStatus.Height = btnDetect.Height;
            lblDetectStatus.Left = padX;
            lblDetectStatus.Width = Math.Max(100, btnRedetectCurrent.Left - 12 - lblDetectStatus.Left);
        }

        private void LayoutViewBar()
        {
            if (pnlViewBar == null || lblCurrentFile == null) return;
            int w = pnlViewBar.ClientSize.Width;
            btnPrev.SetBounds(12, 7, 86, 28);
            lblPageIndex.SetBounds(102, 7, 88, 28);
            btnNext.SetBounds(194, 7, 86, 28);
            int fileLeft = 292;
            lblCurrentFile.SetBounds(fileLeft, 7, Math.Max(40, w - fileLeft - 12), 28);
        }

        private void LayoutAnnotBar()
        {
            if (pnlAnnotBar == null || lblAnnotHint == null) return;
            int w = pnlAnnotBar.ClientSize.Width;
            if (w <= 80) return;

            int padX = 12;
            int gap = 6;
            int toggleW = 86;
            int btnW = 76;
            int rightX = w - padX;

            btnToggleMode.SetBounds(rightX - toggleW, 7, toggleW, 28);

            lblEditClass.Left = padX;
            lblEditClass.Top = 13;

            int clsLeft = lblEditClass.Right + 6;
            int buttonsNeed = btnW * 3 + gap * 3 + toggleW + padX + 8;
            int clsW = Math.Max(88, Math.Min(148, w - clsLeft - buttonsNeed));
            cboEditClass.SetBounds(clsLeft, 8, clsW, 24);

            int x = cboEditClass.Right + gap;
            btnDeleteBox.SetBounds(x, 7, btnW, 28); x += btnW + gap;
            btnMarkNormal.SetBounds(x, 7, btnW, 28); x += btnW + gap;
            btnSaveAnnot.SetBounds(x, 7, btnW, 28);

            lblAnnotHint.SetBounds(padX, 39, Math.Max(60, w - padX * 2), 22);
        }

        private void LayoutRightCard()
        {
            if (cardList == null || lstImages == null || lstDetections == null) return;
            int W = cardList.ClientSize.Width;
            int H = cardList.ClientSize.Height;
            if (W <= 40 || H <= 240) return;

            int padX = 14;
            int innerW = Math.Max(80, W - padX * 2);
            int topH = Math.Max(206, Math.Min(H - 170, (int)(H * 0.54)));

            lblImagesTitle.SetBounds(padX, 11, innerW, 20);
            if (chkHideAnnotated != null)
                chkHideAnnotated.Location = new Point(padX, 33);
            lblBatchSummary.SetBounds(padX, 56, innerW, 18);
            pbBatch.SetBounds(padX, 77, innerW, 6);

            int imgListTop = 89;
            int imgListH = Math.Max(60, topH - imgListTop - 8);
            lstImages.SetBounds(padX - 2, imgListTop, innerW + 4, imgListH);
            lblImagesEmpty.SetBounds(padX, imgListTop + 2, innerW, Math.Max(40, imgListH - 4));

            pnlListDivider.SetBounds(padX, topH, innerW, 1);

            int detTitleTop = topH + 10;
            lblListTitle.SetBounds(padX, detTitleTop, innerW, 20);
            int detListTop = detTitleTop + 24;
            int detListH = Math.Max(60, H - detListTop - 10);
            lstDetections.SetBounds(padX - 2, detListTop, innerW + 4, detListH);
            lblListEmpty.SetBounds(padX, detListTop + 2, innerW, Math.Max(40, detListH - 4));
        }

        private void SetStatus(string text, bool error = false)
        {
            lblDetectStatus.Text = text;
            lblDetectStatus.ForeColor = error ? Ui.Danger : Ui.Muted;
        }

        // ---- 标注保存目录与过滤偏好读写（单数据集下默认写 数据集/标注，退役旧「标注-检测修正」）----

        private void LoadDetectSettings()
        {
            _labelSaveDir = null;
            _userPickedLabelDir = false;
            _legacyRememberedLabelDir = null;
            _hideAnnotated = false;
            _conf = 0.40;
            _preset = "balanced";

            string oldRememberedDir = null;
            try
            {
                string p = DetectSettingsPath();
                if (File.Exists(p))
                {
                    Dictionary<string, object> d = new JavaScriptSerializer()
                        .Deserialize<Dictionary<string, object>>(File.ReadAllText(p, Encoding.UTF8));
                    if (d != null)
                    {
                        object v;
                        if (d.TryGetValue("labelDir", out v) && v != null)
                        {
                            string dir = DatasetManager.NormalizeDir(v.ToString());
                            if (!string.IsNullOrEmpty(dir)) oldRememberedDir = dir;
                        }
                        if (d.TryGetValue("hideAnnotated", out v) && v != null)
                        {
                            bool h;
                            if (bool.TryParse(v.ToString(), out h)) _hideAnnotated = h;
                        }
                        if (d.TryGetValue("conf", out v) && v != null)
                        {
                            double c;
                            if (double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out c))
                                _conf = Math.Max(0.05, Math.Min(0.95, c));
                        }
                        if (d.TryGetValue("preset", out v) && v != null)
                        {
                            _preset = NormalizePresetKey(v.ToString());
                        }
                    }
                }
            }
            catch
            {
                _hideAnnotated = false;
            }

            if (DatasetManager.IsRootReady)
            {
                // 全局数据集就绪时统一默认写入 数据集/标注；若旧配置记住的目录（如 标注-检测修正）仍有 .txt，提示迁移而非继续写入旧目录
                _labelSaveDir = DatasetManager.LabelsDir;
                _userPickedLabelDir = false;
                if (!string.IsNullOrEmpty(oldRememberedDir) &&
                    !DatasetManager.IsSamePath(oldRememberedDir, _labelSaveDir) &&
                    Directory.Exists(oldRememberedDir) &&
                    DatasetManager.ListLabelFiles(oldRememberedDir).Count > 0)
                {
                    _legacyRememberedLabelDir = oldRememberedDir;
                }
            }
            else
            {
                // 未设全局数据集时，绝不静默指回退役的「标注-检测修正」目录；有历史标注则记住用于提示迁移
                _labelSaveDir = null;
                _userPickedLabelDir = false;
                if (!string.IsNullOrEmpty(oldRememberedDir) &&
                    Directory.Exists(oldRememberedDir) &&
                    DatasetManager.ListLabelFiles(oldRememberedDir).Count > 0)
                {
                    _legacyRememberedLabelDir = oldRememberedDir;
                }
            }

            SyncFilterCheckBoxUi();
            if (numConf != null) numConf.Value = (decimal)_conf;
            SyncPresetComboUi();
            UpdateLabelDirDisplay();
        }

        private static string NormalizePresetKey(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "fast" || s == "极速") return "fast";
            if (s == "recall" || s == "高召回") return "recall";
            return "balanced";
        }

        private void SyncPresetComboUi()
        {
            if (cboPreset == null) return;
            _suppressPresetEvent = true;
            try
            {
                int idx = _preset == "fast" ? 1 : (_preset == "recall" ? 2 : 0);
                if (idx >= 0 && idx < cboPreset.Items.Count) cboPreset.SelectedIndex = idx;
            }
            finally { _suppressPresetEvent = false; }
        }

        private void CboPreset_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressPresetEvent || cboPreset == null) return;
            int idx = cboPreset.SelectedIndex;
            _preset = idx == 1 ? "fast" : (idx == 2 ? "recall" : "balanced");
            SaveDetectSettings();
            if (!_detecting && _items.Count > 0)
            {
                string tipText = _preset == "fast"
                    ? "已切换为「极速」模式（跳过纯黑背景切片 + 定形 batch=16），可点「重检当前图」或「重新检测全部」生效"
                    : (_preset == "recall"
                        ? "已切换为「高召回」模式（WBF + 水平翻转 TTA + 跨块共识），可点「重检当前图」或「重新检测全部」生效"
                        : "已切换为「均衡」模式（默认零精度损失），可点「重检当前图」或「重新检测全部」生效");
                SetStatus(tipText);
            }
        }

        private void NumConf_ValueChanged(object sender, EventArgs e)
        {
            if (numConf == null) return;
            _conf = (double)numConf.Value;
            SaveDetectSettings();
        }

        private void SyncFilterCheckBoxUi()
        {
            if (chkHideAnnotated == null) return;
            _suppressFilterToggle = true;
            try
            {
                chkHideAnnotated.Checked = _hideAnnotated;
                chkHideAnnotated.ForeColor = _hideAnnotated ? Ui.AccentText : Ui.TextSecondary;
            }
            finally
            {
                _suppressFilterToggle = false;
            }
        }

        private void SaveDetectSettings()
        {
            try
            {
                string persistedDir = DatasetManager.IsRootReady
                    ? DatasetManager.LabelsDir
                    : (_userPickedLabelDir ? (_labelSaveDir ?? "") : "");
                Dictionary<string, object> d = new Dictionary<string, object>
                {
                    { "labelDir", persistedDir },
                    { "userPickedLabelDir", _userPickedLabelDir },
                    { "hideAnnotated", _hideAnnotated },
                    { "conf", _conf },
                    { "preset", _preset },
                };
                File.WriteAllText(DetectSettingsPath(), new JavaScriptSerializer().Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        private void UpdateLabelDirDisplay()
        {
            if (txtLabelDir == null) return;
            if (!string.IsNullOrEmpty(_labelSaveDir))
            {
                txtLabelDir.Text = _labelSaveDir;
            }
            else if (DatasetManager.IsRootReady)
            {
                txtLabelDir.Text = DatasetManager.LabelsDir;
            }
            else
            {
                txtLabelDir.Text = "（请先在顶部选择「数据集文件夹」或「迁移旧目录」；也可点右侧临时选保存目录）";
            }
        }

        private bool EnsureLabelSaveDirReady(bool promptIfMissing)
        {
            if (_userPickedLabelDir && !string.IsNullOrWhiteSpace(_labelSaveDir))
                return true;

            if (DatasetManager.IsRootReady)
            {
                _labelSaveDir = DatasetManager.LabelsDir;
                UpdateLabelDirDisplay();
                return true;
            }

            if (!string.IsNullOrWhiteSpace(_labelSaveDir))
                return true;

            if (!promptIfMissing)
                return false;

            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "尚未设置全局「数据集文件夹」：请为本次标注选择一个保存目录（推荐先在顶部「选择数据集」统一管理）";
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
                    return false;
                _labelSaveDir = DatasetManager.NormalizeDir(dlg.SelectedPath);
                _userPickedLabelDir = true;
                UpdateLabelDirDisplay();
                SaveDetectSettings();
                return true;
            }
        }

        /// <summary>解析单张图片对应的标注 .txt 路径（供 Rescan / Save / Merge 全链路统一使用，防同名不同图覆盖）。</summary>
        internal string ResolveLabelPathForItem(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || string.IsNullOrWhiteSpace(_labelSaveDir))
                return null;
            DetectLabelResolution res = DatasetManager.ResolveDetectLabelPath(imagePath, _labelSaveDir);
            return res == null ? null : res.LabelPath;
        }

        private void btnPickLabelDir_Click(object sender, EventArgs e)
        {
            if (_detecting) return;

            // 切目录前先把当前未保存的修改落盘到原目录，避免丢失
            AutoSaveIfModified(CurrentItem, _currentIndex);

            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "临时选择标注 .txt 保存目录（默认自动同步全局数据集「标注/」目录）";
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(_labelSaveDir))
                {
                    try
                    {
                        if (Directory.Exists(_labelSaveDir))
                            dlg.SelectedPath = _labelSaveDir;
                        else
                        {
                            string parent = Path.GetDirectoryName(_labelSaveDir);
                            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                                dlg.SelectedPath = parent;
                        }
                    }
                    catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string chosen = DatasetManager.NormalizeDir(dlg.SelectedPath);
                if (string.IsNullOrWhiteSpace(chosen)) return;

                _labelSaveDir = chosen;
                _userPickedLabelDir = !(DatasetManager.IsRootReady && DatasetManager.IsSamePath(chosen, DatasetManager.LabelsDir));
                UpdateLabelDirDisplay();
                SaveDetectSettings();

                ReloadClassNames();
                int loadedCount = RescanLabelDirForItems();
                RebuildVisibleList(true, false);
                if (_currentIndex >= 0)
                    ShowImageAt(_currentIndex, false);
                UpdateSummaryBar();
                UpdateActionButtons();

                string note = loadedCount > 0
                    ? string.Format("（已从该目录载入 {0} 张已有标注 .txt，不会被检测覆盖）", loadedCount)
                    : "";
                SetStatus("✓ 已设置标注保存目录：" + _labelSaveDir + note);
            }
        }

        // ---- 类别名称加载（classes.txt 优先，其次全局数据集标注目录与模型元数据）----

        private void AddCandidateLabelDirs(List<string> dirs, string jsonPath, params string[] keys)
        {
            try
            {
                if (!File.Exists(jsonPath)) return;
                Dictionary<string, object> d = new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(File.ReadAllText(jsonPath, Encoding.UTF8));
                if (d == null) return;
                for (int i = 0; i < keys.Length; i++)
                {
                    object v;
                    if (d.TryGetValue(keys[i], out v) && v != null)
                    {
                        string s = v.ToString().Trim();
                        if (!string.IsNullOrEmpty(s)) dirs.Add(s);
                    }
                }
            }
            catch { }
        }

        private void ReloadClassNames()
        {
            _hasSaveDirClassesFile = false;
            List<string> resolved = new List<string>();

            // 1. 优先读取保存目录内的 classes.txt（已有绝不覆盖，作为唯一权威顺序）
            if (!string.IsNullOrEmpty(_labelSaveDir) && ClassNames.Exists(_labelSaveDir))
            {
                List<string> fromSave = ClassNames.Load(_labelSaveDir);
                if (fromSave.Count > 0)
                {
                    _hasSaveDirClassesFile = true;
                    resolved = fromSave;
                }
            }

            // 2. 保存目录尚无 classes.txt 时，优先从全局数据集「标注/」再从项目候选目录继承
            if (!_hasSaveDirClassesFile)
            {
                List<string> candidates = new List<string>();
                if (DatasetManager.IsRootReady)
                    candidates.Add(DatasetManager.LabelsDir);

                if (_items.Count > 0 && !string.IsNullOrEmpty(_items[0].FilePath))
                {
                    try
                    {
                        string imgDir = Path.GetDirectoryName(_items[0].FilePath);
                        DirectoryInfo parent = string.IsNullOrEmpty(imgDir) ? null : Directory.GetParent(imgDir);
                        if (parent != null)
                        {
                            candidates.Add(Path.Combine(parent.FullName, DatasetManager.SubLabels));
                            candidates.Add(Path.Combine(parent.FullName, "标注-训练"));
                            candidates.Add(Path.Combine(parent.FullName, "标注-人工"));
                        }
                    }
                    catch { }
                }

                AddCandidateLabelDirs(candidates, Path.Combine(AppEnv.SettingsDir, "dataset.json"), "labels", "out");
                AddCandidateLabelDirs(candidates, Path.Combine(AppEnv.SettingsDir, "settings.json"), "labels");
                candidates.Add(AppEnv.Root);

                for (int i = 0; i < candidates.Count; i++)
                {
                    string dir = candidates[i];
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    List<string> loaded = ClassNames.Load(dir);
                    if (loaded.Count > 0)
                    {
                        resolved = loaded;
                        break;
                    }
                }
            }

            // 3. 计算所需最大类别索引，并用模型推理返回的类别名补齐空位
            int maxCls = Math.Max(1, resolved.Count - 1);
            foreach (KeyValuePair<int, string> kv in _modelClassNames)
            {
                if (kv.Key > maxCls) maxCls = kv.Key;
            }
            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem it = _items[i];
                if (it.Boxes != null)
                {
                    for (int j = 0; j < it.Boxes.Count; j++)
                        if (it.Boxes[j].cls > maxCls) maxCls = it.Boxes[j].cls;
                }
                if (it.PendingNormBoxes != null)
                {
                    for (int j = 0; j < it.PendingNormBoxes.Count; j++)
                        if (it.PendingNormBoxes[j].Cls > maxCls) maxCls = it.PendingNormBoxes[j].Cls;
                }
            }
            for (int i = 0; i < viewer.AnnotBoxes.Count; i++)
            {
                if (viewer.AnnotBoxes[i].Cls > maxCls) maxCls = viewer.AnnotBoxes[i].Cls;
            }

            while (resolved.Count <= maxCls)
                resolved.Add("");

            foreach (KeyValuePair<int, string> kv in _modelClassNames)
            {
                if (kv.Key >= 0 && kv.Key < resolved.Count && string.IsNullOrEmpty(resolved[kv.Key]) && !string.IsNullOrEmpty(kv.Value))
                    resolved[kv.Key] = kv.Value;
            }

            _classNames = resolved;
            viewer.LabelNames = _classNames;
            RefreshClassComboBox();
        }

        private void RefreshClassComboBox()
        {
            if (cboEditClass == null) return;
            int prevSel = cboEditClass.SelectedIndex;
            int count = Math.Max(2, _classNames.Count);

            _suppressClassSelect = true;
            try
            {
                cboEditClass.Items.Clear();
                for (int i = 0; i < count; i++)
                    cboEditClass.Items.Add(ClassNames.Display(_classNames, i));

                int targetSel = (prevSel >= 0 && prevSel < count) ? prevSel : 0;
                if (viewer.SelectedBoxIndex >= 0 && viewer.SelectedBoxIndex < viewer.AnnotBoxes.Count)
                {
                    int boxCls = viewer.AnnotBoxes[viewer.SelectedBoxIndex].Cls;
                    if (boxCls >= 0 && boxCls < count) targetSel = boxCls;
                }
                cboEditClass.SelectedIndex = targetSel;
                viewer.CurrentClass = Math.Max(0, targetSel);
            }
            finally
            {
                _suppressClassSelect = false;
            }
        }

        private void LearnModelClasses(List<DetBox> boxes)
        {
            if (boxes == null || boxes.Count == 0) return;
            bool changed = false;
            for (int i = 0; i < boxes.Count; i++)
            {
                DetBox b = boxes[i];
                if (b.cls < 0) continue;
                if (!string.IsNullOrWhiteSpace(b.name))
                {
                    string existing;
                    if (!_modelClassNames.TryGetValue(b.cls, out existing) || existing != b.name)
                    {
                        _modelClassNames[b.cls] = b.name.Trim();
                        changed = true;
                    }
                }
                else if (b.cls >= _classNames.Count)
                {
                    changed = true;
                }
            }
            if (changed)
            {
                ReloadClassNames();
                viewer.Invalidate();
            }
        }

        private void LoadRoi()
        {
            _roiNorm = null;
            try
            {
                string p = RoiFilePath();
                if (!File.Exists(p)) return;
                List<double> arr = new JavaScriptSerializer()
                    .Deserialize<List<double>>(File.ReadAllText(p, Encoding.UTF8));
                if (arr != null && arr.Count == 4)
                    _roiNorm = arr.Select(v => (float)v).ToArray();
            }
            catch { _roiNorm = null; }
        }

        private void SaveRoi()
        {
            try
            {
                string p = RoiFilePath();
                if (_roiNorm == null)
                {
                    if (File.Exists(p)) File.Delete(p);
                }
                else
                {
                    File.WriteAllText(p, new JavaScriptSerializer()
                        .Serialize(_roiNorm.Select(f => (double)f).ToList()), Encoding.UTF8);
                }
            }
            catch { }
        }

        /// <summary>把归一化区域换算成当前图像的像素矩形画到查看器上</summary>
        private void ApplyRoiToViewer()
        {
            if (_roiNorm == null || !viewer.HasImage) { viewer.RoiRect = null; return; }
            Size sz = viewer.ImageSize;
            viewer.RoiRect = new RectangleF(_roiNorm[0] * sz.Width, _roiNorm[1] * sz.Height,
                                            (_roiNorm[2] - _roiNorm[0]) * sz.Width,
                                            (_roiNorm[3] - _roiNorm[1]) * sz.Height);
        }

        private void Viewer_RoiSelected(RectangleF r)
        {
            Size sz = viewer.ImageSize;
            _roiNorm = new[]
            {
                r.X / sz.Width, r.Y / sz.Height,
                (r.X + r.Width) / sz.Width, (r.Y + r.Height) / sz.Height,
            };
            SaveRoi();
            btnClearRoi.Enabled = !_detecting;
            btnSetRoi.Text = "框选检测区域";
            UpdateAnnotControls();
            string extra = _items.Any(it => it.Status == DetectItemStatus.Done || it.IsAnnotationProtected)
                ? "（如需用新区域重测，可点「重检当前图」只测这一张，或点「重新检测全部」测整批）"
                : (_items.Count > 0 ? "（可点「重检当前图」先测这一张，或点「开始检测缺陷」测整批）" : "");
            SetStatus("✓ 检测区域已保存：之后只检绿框内，速度约快 3 倍（点「恢复全图检测」可取消）" + extra);
        }

        // ---- 模型导入/选择：已选模型持久化在项目根目录的 model.json ----

        private string ModelSettingPath()
        {
            return Path.Combine(AppEnv.Root, "model.json");
        }

        private string LoadSelectedModelPath()
        {
            try
            {
                string p = ModelSettingPath();
                if (!File.Exists(p)) return null;
                return new JavaScriptSerializer().Deserialize<string>(File.ReadAllText(p, Encoding.UTF8));
            }
            catch { return null; }
        }

        private void SaveSelectedModelPath(string path)
        {
            try
            {
                string p = ModelSettingPath();
                if (string.IsNullOrEmpty(path))
                {
                    if (File.Exists(p)) File.Delete(p);
                }
                else
                {
                    File.WriteAllText(p, new JavaScriptSerializer().Serialize(path), Encoding.UTF8);
                }
            }
            catch { }
        }

        private void AddModelItem(string display, string path)
        {
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                ModelItem it = cboModel.Items[i] as ModelItem;
                if (it != null && string.Equals(it.Path, path, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            cboModel.Items.Add(new ModelItem { Display = display, Path = path });
        }

        private void SelectModel(string path)
        {
            if (string.IsNullOrEmpty(path)) { cboModel.SelectedIndex = 0; return; }
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                ModelItem it = cboModel.Items[i] as ModelItem;
                if (it != null && string.Equals(it.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    cboModel.SelectedIndex = i;
                    return;
                }
            }
            cboModel.SelectedIndex = 0;
        }

        // 扫描时跳过的目录：虚拟环境/缓存里没有可用模型，递归进去只会拖慢界面
        private static readonly string[] ModelSkipDirs = new[] { ".venv", "__pycache__", ".git", "检测结果", ".工作区" };

        /// <summary>递归扫描 root 下所有 .pt / .onnx 模型文件</summary>
        private static void CollectModelFiles(string dir, List<string> files)
        {
            string[] subDirs;
            try { subDirs = Directory.GetDirectories(dir); }
            catch { return; }
            for (int i = 0; i < subDirs.Length; i++)
            {
                string name = Path.GetFileName(subDirs[i]);
                // OpenVINO 模型是目录（*_openvino_model），直接把目录作为可选项，不再向下递归
                if (name.EndsWith("_openvino_model", StringComparison.OrdinalIgnoreCase)) { files.Add(subDirs[i]); continue; }
                bool skip = false;
                for (int k = 0; k < ModelSkipDirs.Length; k++)
                    if (string.Equals(name, ModelSkipDirs[k], StringComparison.OrdinalIgnoreCase)) { skip = true; break; }
                if (!skip) CollectModelFiles(subDirs[i], files);
            }

            string[] fs;
            try { fs = Directory.GetFiles(dir); }
            catch { return; }
            for (int i = 0; i < fs.Length; i++)
            {
                string ext = Path.GetExtension(fs[i]).ToLowerInvariant();
                if (ext == ".pt" || ext == ".onnx") files.Add(fs[i]);
            }
        }

        /// <summary>下拉列表宽度按最长路径撑开，保证能看清 best.pt 前面的目录</summary>
        private void AdjustModelDropDownWidth()
        {
            int w = cboModel.Width;
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                string t = cboModel.Items[i].ToString();
                int tw = TextRenderer.MeasureText(t, cboModel.Font).Width + 24;
                if (tw > w) w = tw;
            }
            cboModel.DropDownWidth = Math.Min(w, 1400);
        }

        /// <summary>初始化/刷新模型下拉框：默认模型 + 自动扫描 yolo-poc 下所有模型 + 上次选中的模型</summary>
        private void LoadModels()
        {
            ModelItem cur = cboModel.SelectedItem as ModelItem;
            string keepPath = cur == null ? null : cur.Path;

            cboModel.Items.Clear();
            cboModel.Items.Add(new ModelItem { Display = "默认模型（runs\\poc\\weights 自动选择）", Path = null });

            string scriptDir = AppEnv.Root;
            if (Directory.Exists(scriptDir))
            {
                List<string> files = new List<string>();
                CollectModelFiles(scriptDir, files);
                files.Sort((a, b) =>
                {
                    int c = ModelRank(a, scriptDir).CompareTo(ModelRank(b, scriptDir));
                    if (c != 0) return c;
                    // 同一组里：按修改时间从新到旧，避免旧轮次排在新模型前面
                    c = File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a));
                    if (c != 0) return c;
                    c = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                    return c;
                });

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                const int maxHistoryModels = 8;   // 历史训练轮次最多列出 8 个，其余隐藏，避免下拉框刷屏
                int historyAdded = 0;
                for (int j = 0; j < files.Count; j++)
                {
                    string fileName = Path.GetFileName(files[j]);
                    string lowName = fileName.ToLowerInvariant();
                    // 简化列表：last.pt / .onnx / 预训练起点权重 对检测无用，直接隐藏，避免「到底选哪个」的困惑
                    if (lowName.StartsWith("last")) continue;
                    if (lowName.EndsWith(".onnx")) continue;
                    if (IsPretrainedBase(files[j], scriptDir)) continue;

                    string md5 = FileMd5(files[j]);
                    if (!seen.Add(md5)) continue;

                    bool deployed = IsDeployedDir(files[j]);
                    if (!deployed && historyAdded >= maxHistoryModels) continue;

                    string rel = files[j].Substring(scriptDir.Length).TrimStart('\\', '/');
                    string info = File.GetLastWriteTime(files[j]).ToString("MM-dd HH:mm");
                    string map = ReadRunMap(files[j]);
                    if (map != "") info += " · " + map;
                    if (deployed) info += " · 默认部署";
                    else historyAdded++;

                    string display = rel + "（" + info + "）";
                    cboModel.Items.Add(new ModelItem { Display = display, Path = files[j] });
                }
            }

            string saved = LoadSelectedModelPath();
            bool savedMissing = false;
            if (!string.IsNullOrEmpty(keepPath))
            {
                if (ModelExists(keepPath)) AddModelItem(keepPath, keepPath);
                SelectModel(keepPath);
            }
            else if (!string.IsNullOrEmpty(saved))
            {
                if (ModelExists(saved)) AddModelItem(saved, saved);
                else savedMissing = true;
                SelectModel(saved);
            }
            else
            {
                SelectModel(null);
            }
            if (savedMissing)
                SetStatus("上次选择的模型不存在：" + saved + "（已回退默认模型）", true);
            else if (_items.Count == 0 &&
                     !File.Exists(Path.Combine(AppEnv.WeightsDir, "best.pt")) &&
                     cboModel.Items.Count <= 1)
                SetStatus("提示：尚未发现训练好的权重 best.pt；若首次使用，请先按左侧 0 → 1-2 → 3 完成装环境、标注和训练并部署模型。");
            AdjustModelDropDownWidth();
        }

        private static readonly Dictionary<string, string> _md5Cache = new Dictionary<string, string>();

        /// <summary>文件 MD5（缓存结果）：用于识别内容完全相同的重复权重</summary>
        private static string FileMd5(string path)
        {
            if (Directory.Exists(path))
            {
                // OpenVINO 模型目录：不读内容，用路径做唯一键（避免与同名 .pt 互相去重）
                try { return "dir|" + path.ToLowerInvariant() + "|" + Directory.GetLastWriteTimeUtc(path).Ticks; }
                catch { return "dir|" + path.ToLowerInvariant(); }
            }
            FileInfo fi = new FileInfo(path);
            string key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            string val;
            lock (_md5Cache)
            {
                if (_md5Cache.TryGetValue(key, out val)) return val;
            }
            try
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                using (var fs = File.OpenRead(path))
                {
                    byte[] hash = md5.ComputeHash(fs);
                    val = BitConverter.ToString(hash).Replace("-", "");
                }
            }
            catch { val = key; }
            lock (_md5Cache) { _md5Cache[key] = val; }
            return val;
        }

        /// <summary>模型路径存在性：.pt/.onnx 是文件，OpenVINO 模型是目录</summary>
        private static bool ModelExists(string path)
        {
            return !string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path));
        }

        /// <summary>位于 runs\poc\weights 下的权重 = 检测页默认使用的部署模型</summary>
        private static bool IsDeployedDir(string path)
        {
            string dir = Path.GetDirectoryName(path) ?? "";
            return string.Equals(dir.TrimEnd('\\'), Path.Combine(AppEnv.Root, "runs", "poc", "weights"),
                                 StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>根目录下的 yolov8n.pt / yolo26l.pt 这类 COCO 预训练基础权重（训练起点，不是缺陷模型）</summary>
        private static bool IsPretrainedBase(string path, string root)
        {
            string dir = (Path.GetDirectoryName(path) ?? "").TrimEnd('\\');
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (!string.Equals(dir, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
            return name.StartsWith("yolo") && !name.StartsWith("yolo-poc");
        }

        /// <summary>排序权重：默认部署(0) < 其它训练结果(1) < 预训练基础权重(2)；同类里 best 在 last 前，pt 在 onnx 前</summary>
        private static int ModelRank(string path, string root)
        {
            int grp = IsPretrainedBase(path, root) ? 2 : (IsDeployedDir(path) ? 0 : 1);
            string name = Path.GetFileName(path).ToLowerInvariant();
            int kind = name.StartsWith("best") ? 0 : (name.StartsWith("last") ? 2 : 1);
            int fmt = name.EndsWith(".pt") ? 0 : 1;
            return grp * 100 + kind * 10 + fmt;
        }

        /// <summary>从训练目录的 results.csv 读 mAP50：best.pt 取历史最高，last.pt 取最后一轮</summary>
        private static string ReadRunMap(string weightsPath)
        {
            try
            {
                string wdir = Path.GetDirectoryName(weightsPath);
                string runDir = wdir == null ? null : Path.GetDirectoryName(wdir);
                if (runDir == null) return "";
                string csv = Path.Combine(runDir, "results.csv");
                if (!File.Exists(csv)) return "";
                string[] lines = File.ReadAllLines(csv);
                if (lines.Length < 2) return "";
                string[] head = lines[0].Split(',').Select(h => h.Trim()).ToArray();
                int col = Array.FindIndex(head, h => h == "metrics/mAP50(B)");
                if (col < 0) return "";
                bool isLast = Path.GetFileName(weightsPath).ToLowerInvariant().StartsWith("last");
                double best = double.NaN, lastVal = double.NaN;
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] cells = lines[i].Split(',');
                    if (col >= cells.Length) continue;
                    double v;
                    if (!double.TryParse(cells[col].Trim(), NumberStyles.Float,
                                         CultureInfo.InvariantCulture, out v)) continue;
                    lastVal = v;
                    if (double.IsNaN(best) || v > best) best = v;
                }
                double use = isLast ? lastVal : best;
                if (double.IsNaN(use)) return "";
                return (isLast ? "末轮 mAP50 " : "mAP50 ") + use.ToString("0.00", CultureInfo.InvariantCulture);
            }
            catch { return ""; }
        }

        private void cboModel_DropDown(object sender, EventArgs e)
        {
            LoadModels();
        }

        /// <summary>在所选文件夹里找模型：优先 best.pt，其次 best.onnx，再次任意 .pt/.onnx（多个取最新修改）</summary>
        private string FindModelInFolder(string folder)
        {
            List<string> files = new List<string>();
            CollectModelFiles(folder, files);
            if (files.Count == 0) return null;

            List<string> best = new List<string>();
            for (int i = 0; i < files.Count; i++)
                if (string.Equals(Path.GetFileName(files[i]), "best.pt", StringComparison.OrdinalIgnoreCase))
                    best.Add(files[i]);
            if (best.Count == 0)
                for (int i = 0; i < files.Count; i++)
                    if (string.Equals(Path.GetFileName(files[i]), "best.onnx", StringComparison.OrdinalIgnoreCase))
                        best.Add(files[i]);
            List<string> pool = best.Count > 0 ? best : files;

            string newest = pool[0];
            DateTime newestTime = File.GetLastWriteTime(newest);
            for (int i = 1; i < pool.Count; i++)
            {
                DateTime t = File.GetLastWriteTime(pool[i]);
                if (t > newestTime) { newest = pool[i]; newestTime = t; }
            }
            return newest;
        }

        private void btnPickModel_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择模型所在文件夹（自动查找其中的 best.pt 等模型文件）";
                dlg.ShowNewFolderButton = false;
                ModelItem cur = cboModel.SelectedItem as ModelItem;
                if (cur != null && !string.IsNullOrEmpty(cur.Path) && ModelExists(cur.Path))
                    dlg.SelectedPath = Directory.Exists(cur.Path) ? cur.Path : Path.GetDirectoryName(cur.Path);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string path = FindModelInFolder(dlg.SelectedPath);
                if (string.IsNullOrEmpty(path))
                {
                    SetStatus("该文件夹下未找到模型文件（.pt / .onnx）：" + dlg.SelectedPath, true);
                    return;
                }
                AddModelItem(path, path);
                SelectModel(path);
                SaveSelectedModelPath(path);
                SetStatus("已导入模型：" + path);
            }
        }

        private void cboModel_SelectedIndexChanged(object sender, EventArgs e)
        {
            ModelItem it = cboModel.SelectedItem as ModelItem;
            if (it == null) return;
            string extra = _items.Any(x => x.Status == DetectItemStatus.Done || x.IsAnnotationProtected)
                ? "（可点「重检当前图」只测这一张，或点「重新检测全部」测整批）"
                : (_items.Count > 0 ? "（可点「重检当前图」先测这一张，或点「开始检测缺陷」测整批）" : "");
            SetStatus((string.IsNullOrEmpty(it.Path)
                ? "当前模型：默认模型（runs\\poc\\weights 自动选择）"
                : "当前模型：" + it.Path) + extra);
        }

        private void btnSetRoi_Click(object sender, EventArgs e)
        {
            if (!viewer.HasImage)
            {
                SetStatus("请先选择图片再框区域", true);
                return;
            }
            viewer.RoiMode = !viewer.RoiMode;
            btnSetRoi.Text = viewer.RoiMode ? "取消框选" : "框选检测区域";
            UpdateAnnotControls();
            if (viewer.RoiMode)
                SetStatus("框选模式：在左侧大图上按住左键拖出要检测的区域，松开鼠标即自动保存");
        }

        private void btnClearRoi_Click(object sender, EventArgs e)
        {
            _roiNorm = null;
            viewer.RoiRect = null;
            viewer.Invalidate();
            SaveRoi();
            btnClearRoi.Enabled = false;
            string extra = _items.Any(x => x.Status == DetectItemStatus.Done || x.IsAnnotationProtected)
                ? "（如需全图重测，可点「重检当前图」只测这一张，或点「重新检测全部」测整批）"
                : (_items.Count > 0 ? "（可点「重检当前图」先测这一张，或点「开始检测缺陷」测整批）" : "");
            SetStatus("已清除检测区域，恢复全图检测" + extra);
        }

        // 常驻检测进程（懒启动，全窗体共用一个）
        private static Process _worker;
        private static StreamWriter _workerIn;
        private static StreamReader _workerOut;
        private static volatile bool _workerReady;
        private static readonly object _workerLock = new object();
        private static readonly object _timingLogLock = new object();

        private static string TimingLogPath()
        {
            return Path.Combine(AppEnv.SettingsDir, "detect_timing.log");
        }

        private static void KillWorker()
        {
            _workerReady = false;
            try
            {
                if (_workerIn != null) { _workerIn.Dispose(); _workerIn = null; }
                if (_workerOut != null) { _workerOut.Dispose(); _workerOut = null; }
                if (_worker != null)
                {
                    if (!_worker.HasExited) _worker.Kill();
                    _worker.Dispose();
                }
            }
            catch { }
            _worker = null;
        }

        /// <summary>启动常驻检测进程并等到 ready 行（跳过 ultralytics 的启动日志）</summary>
        private static void EnsureWorker(string py, string scriptDir)
        {
            lock (_workerLock)
            {
                if (_worker != null && !_worker.HasExited)
                {
                    _workerReady = true;
                    return;
                }
                KillWorker();
                string script = Path.Combine(scriptDir, "detect_server.py");
                if (!File.Exists(script)) throw new Exception("找不到 detect_server.py：" + script);

                Exception last = null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = py,
                            Arguments = "-B -X utf8 \"" + script + "\"",
                            WorkingDirectory = scriptDir,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = true,
                            StandardOutputEncoding = Encoding.UTF8,
                        };
                        AppEnv.ApplyPythonLaunch(psi, py);
                        _worker = new Process { StartInfo = psi };
                        _worker.Start();
                        _workerIn = new StreamWriter(_worker.StandardInput.BaseStream,
                            new UTF8Encoding(false)) { AutoFlush = true };
                        _workerOut = _worker.StandardOutput;

                        while (true)
                        {
                            Task<string> read = _workerOut.ReadLineAsync();
                            if (!read.Wait(180000)) { KillWorker(); throw new TimeoutException("检测服务启动超时"); }
                            if (read.Result == null) { KillWorker(); throw new Exception("检测服务意外退出"); }
                            if (read.Result.StartsWith("{") && read.Result.Contains("\"ready\""))
                            {
                                _workerReady = true;
                                AppendTimingLogLine(string.Format(CultureInfo.InvariantCulture,
                                    "{0} | 服务就绪 | {1}{2}",
                                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                    read.Result.Trim(), Environment.NewLine));
                                return;
                            }
                        }
                    }
                    catch (TimeoutException) { KillWorker(); throw; }
                    catch (Exception ex)
                    {
                        last = ex;
                        KillWorker();
                        if (attempt < 2) Thread.Sleep(400);
                    }
                }
                throw last ?? new Exception("检测服务启动失败");
            }
        }

        /// <summary>向已就绪的常驻进程发送非阻塞预读指令（若服务未就绪或正在推理则直接跳过；一旦读超时立刻 KillWorker 防止流损坏）</summary>
        private static void TryRequestPrefetch(List<string> paths)
        {
            if (paths == null || paths.Count == 0 || !_workerReady) return;
            if (!Monitor.TryEnter(_workerLock, 0)) return;
            try
            {
                if (_worker == null || _worker.HasExited || _workerIn == null || _workerOut == null)
                    return;
                Dictionary<string, object> req = new Dictionary<string, object>
                {
                    { "cmd", "prefetch" },
                    { "images", paths },
                };
                _workerIn.WriteLine(new JavaScriptSerializer().Serialize(req));
                _workerIn.Flush();

                while (true)
                {
                    Task<string> read = _workerOut.ReadLineAsync();
                    if (!read.Wait(5000))
                    {
                        // 绝不能遗留悬空 ReadLineAsync 占用 _workerOut，否则后续 RequestDetect 全部抛 InvalidOperationException 静默降级！
                        KillWorker();
                        return;
                    }
                    if (read.Result == null) { KillWorker(); return; }
                    if (!read.Result.StartsWith("{")) continue;
                    return;
                }
            }
            catch
            {
                KillWorker();
            }
            finally { Monitor.Exit(_workerLock); }
        }

        private void TriggerPrefetchPending()
        {
            if (_detecting || _items.Count == 0 || !_workerReady) return;
            List<string> paths = new List<string>();
            for (int i = 0; i < _items.Count && paths.Count < 2; i++)
            {
                if (_items[i].NeedsDetect && File.Exists(_items[i].FilePath))
                    paths.Add(_items[i].FilePath);
            }
            if (paths.Count == 0 && _currentIndex >= 0 && _currentIndex < _items.Count && File.Exists(_items[_currentIndex].FilePath))
                paths.Add(_items[_currentIndex].FilePath);
            if (paths.Count == 0) return;
            ThreadPool.QueueUserWorkItem(_ => TryRequestPrefetch(paths));
        }

        private void TriggerPrefetchSingle(string imagePath)
        {
            if (_detecting || !_workerReady || string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return;
            List<string> paths = new List<string> { imagePath };
            ThreadPool.QueueUserWorkItem(_ => TryRequestPrefetch(paths));
        }

        /// <summary>向常驻进程发一个检测请求，同时输出等锁/启动耗时 waitMs 与管道往返耗时 ipcMs</summary>
        private static string RequestDetect(
            string py, string scriptDir, string image, double conf, string outDir,
            float[] roi, string model, string preset, List<string> prefetchPaths,
            out double waitMs, out double ipcMs)
        {
            Stopwatch swWait = Stopwatch.StartNew();
            EnsureWorker(py, scriptDir);
            lock (_workerLock)
            {
                if (_worker == null || _worker.HasExited || _workerIn == null || _workerOut == null)
                    EnsureWorker(py, scriptDir);
                swWait.Stop();
                waitMs = swWait.Elapsed.TotalMilliseconds;

                Stopwatch swIpc = Stopwatch.StartNew();
                try
                {
                    Dictionary<string, object> req = new Dictionary<string, object>
                    {
                        { "images", new List<string> { image } },
                        { "conf", conf },
                        { "out", outDir },
                        { "model", string.IsNullOrEmpty(model) ? null : model },
                        { "preset", string.IsNullOrEmpty(preset) ? "balanced" : preset },
                        { "roi", roi == null ? null : (object)new List<double>
                            { roi[0], roi[1], roi[2], roi[3] } },
                    };
                    if (prefetchPaths != null && prefetchPaths.Count > 0)
                        req["prefetch"] = prefetchPaths;
                    _workerIn.WriteLine(new JavaScriptSerializer().Serialize(req));
                    _workerIn.Flush();

                    while (true)
                    {
                        Task<string> read = _workerOut.ReadLineAsync();
                        if (!read.Wait(300000)) { KillWorker(); throw new TimeoutException("检测超时"); }
                        if (read.Result == null) { KillWorker(); throw new Exception("检测服务意外退出"); }
                        if (!read.Result.StartsWith("{")) continue;
                        swIpc.Stop();
                        ipcMs = swIpc.Elapsed.TotalMilliseconds;
                        return read.Result;
                    }
                }
                catch
                {
                    swIpc.Stop();
                    ipcMs = swIpc.Elapsed.TotalMilliseconds;
                    KillWorker();
                    throw;
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            viewer.CancelActiveEdit();
            AutoSaveIfModified(CurrentItem, _currentIndex);
            if (_batchCts != null)
            {
                try { _batchCts.Cancel(); } catch { }
            }
            KillWorker();
            base.OnFormClosing(e);
        }

        // ---- 批量导入、已有标注扫描、过滤映射、导航与切图 ----

        private static bool IsSupportedImageFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            for (int i = 0; i < SupportedExts.Length; i++)
                if (string.Equals(ext, SupportedExts[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private string GetPreferredBrowseDir()
        {
            if (!string.IsNullOrEmpty(_lastImageFolder) && Directory.Exists(_lastImageFolder))
                return _lastImageFolder;
            if (DatasetManager.IsRootReady && Directory.Exists(DatasetManager.PendingDir))
                return DatasetManager.PendingDir;
            return null;
        }

        private void btnLoadPending_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            if (!DatasetManager.IsRootReady)
            {
                SetStatus("尚未设置数据集文件夹：请先点击顶部「选择数据集」或「迁移旧目录」", true);
                MainForm host = FindHostMainForm();
                if (host != null)
                {
                    DialogResult ans = MessageBox.Show(
                        this,
                        "尚未设置数据集文件夹，无法定位「待检/」目录。\n\n是否现在选择数据集文件夹？",
                        "尚未设置数据集",
                        MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Information);
                    if (ans == DialogResult.OK)
                        host.PromptSelectDataset();
                }
                return;
            }

            string pendingDir = DatasetManager.PendingDir;
            if (!Directory.Exists(pendingDir))
                DatasetManager.EnsureStandardDirs(DatasetManager.Root);

            List<string> imgs = DatasetManager.ListImageFiles(pendingDir);
            if (imgs.Count == 0)
            {
                SetStatus("数据集「待检/」目录暂无图片（" + pendingDir + "）：请先放入待检新图，或点「选择待检图片 / 选择文件夹」", true);
                DatasetManager.NotifyCountsInvalidated();
                return;
            }

            _lastImageFolder = pendingDir;
            ImportImages(imgs, true);
            DatasetManager.NotifyCountsInvalidated();
        }

        private void btnPickImage_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件|*.*";
                dlg.Title = "选择待检测图片（可按 Ctrl / Shift 多选）";
                dlg.Multiselect = true;
                string initDir = GetPreferredBrowseDir();
                if (!string.IsNullOrEmpty(initDir))
                    dlg.InitialDirectory = initDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                if (dlg.FileNames != null && dlg.FileNames.Length > 0)
                {
                    try { _lastImageFolder = Path.GetDirectoryName(dlg.FileNames[0]); } catch { }
                }
                ImportImages(dlg.FileNames, false);
            }
        }

        private void btnPickFolder_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择待检图片所在文件夹（仅导入顶层 png / jpg / jpeg / bmp 图片，不扫描子文件夹）";
                dlg.ShowNewFolderButton = false;
                string initDir = GetPreferredBrowseDir();
                if (!string.IsNullOrEmpty(initDir))
                    dlg.SelectedPath = initDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string folder = dlg.SelectedPath;
                _lastImageFolder = folder;

                string[] allFiles;
                try
                {
                    allFiles = Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex)
                {
                    SetStatus("读取文件夹失败：" + ex.Message, true);
                    return;
                }

                List<string> imgs = new List<string>();
                for (int i = 0; i < allFiles.Length; i++)
                {
                    if (IsSupportedImageFile(allFiles[i]))
                        imgs.Add(allFiles[i]);
                }

                if (imgs.Count == 0)
                {
                    SetStatus("该文件夹顶层没有找到图片（支持 png / jpg / jpeg / bmp，不自动扫描子文件夹）：" + folder, true);
                    return;
                }

                ImportImages(imgs, true);
            }
        }

        /// <summary>
        /// 轻量扫描保存目录内的已有同名 .txt（只读几百字节文本，不解码 5120×5120 大图）。
        /// 结合 DatasetManager.ResolveDetectLabelPath 避开与「图片/」同名不同图的标注误读。
        /// </summary>
        private int RescanLabelDirForItems()
        {
            int loadedCount = 0;
            if (_items.Count == 0) return 0;

            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem item = _items[i];
                if (item.AnnotationsModified) continue;

                string txtPath = ResolveLabelPathForItem(item.FilePath);
                if (!string.IsNullOrEmpty(txtPath) && File.Exists(txtPath))
                {
                    try
                    {
                        List<YoloNormBox> norm = YoloLabelIO.ReadNormalized(txtPath);
                        if (item.ImageWidth > 0 && item.ImageHeight > 0)
                        {
                            item.Boxes = YoloLabelIO.ToDetBoxes(norm, item.ImageWidth, item.ImageHeight, _classNames);
                            item.PendingNormBoxes = null;
                            DetConfStore.Attach(txtPath, item.Boxes, item.ImageWidth, item.ImageHeight);
                        }
                        else
                        {
                            item.Boxes.Clear();
                            item.PendingNormBoxes = norm;
                        }
                        item.HasSavedLabel = true;
                        item.SavedLabelPath = txtPath;
                        item.MarkedAsNormal = (norm.Count == 0);
                        item.Status = DetectItemStatus.Done;
                        item.ErrorMessage = null;
                        loadedCount++;
                    }
                    catch { }
                }
                else
                {
                    item.HasSavedLabel = false;
                    item.SavedLabelPath = null;
                    if (!item.DetectedByModel)
                    {
                        item.Boxes.Clear();
                        item.PendingNormBoxes = null;
                        item.MarkedAsNormal = false;
                        item.Status = DetectItemStatus.Pending;
                    }
                }
            }
            return loadedCount;
        }

        /// <summary>过滤口径完全复用已有保护口径：已有 .txt（含空标签）、本轮已编辑或已标正常</summary>
        private static bool IsAnnotatedForFilter(DetectImageItem item)
        {
            return item != null && item.IsAnnotationProtected;
        }

        private int ItemIndexToVisibleIndex(int itemIdx)
        {
            if (itemIdx < 0) return -1;
            for (int i = 0; i < _visibleIndices.Count; i++)
            {
                if (_visibleIndices[i] == itemIdx) return i;
            }
            return -1;
        }

        private int VisibleIndexToItemIndex(int visIdx)
        {
            if (visIdx < 0 || visIdx >= _visibleIndices.Count) return -1;
            return _visibleIndices[visIdx];
        }

        private int FindNearestVisibleItemIndex(int fromItemIdx)
        {
            if (_visibleIndices.Count == 0) return -1;
            if (fromItemIdx < 0) return _visibleIndices[0];
            for (int i = 0; i < _visibleIndices.Count; i++)
            {
                if (_visibleIndices[i] >= fromItemIdx)
                    return _visibleIndices[i];
            }
            for (int i = _visibleIndices.Count - 1; i >= 0; i--)
            {
                if (_visibleIndices[i] < fromItemIdx)
                    return _visibleIndices[i];
            }
            return _visibleIndices[0];
        }

        private void chkHideAnnotated_CheckedChanged(object sender, EventArgs e)
        {
            if (_suppressFilterToggle) return;
            _hideAnnotated = chkHideAnnotated.Checked;
            chkHideAnnotated.ForeColor = _hideAnnotated ? Ui.AccentText : Ui.TextSecondary;
            SaveDetectSettings();

            RebuildVisibleList(true, false);

            if (!_detecting && _items.Count > 0)
            {
                if (_hideAnnotated)
                {
                    if (_visibleIndices.Count == 0)
                        SetStatus(string.Format("已开启「隐藏已标注图片」：共 {0} 张都已有标注（已全部隐藏，关闭过滤可查看）", _items.Count));
                    else
                        SetStatus(string.Format("已开启「隐藏已标注图片」：显示 {0} / 共 {1} 张（已隐藏 {2} 张）",
                            _visibleIndices.Count, _items.Count, _items.Count - _visibleIndices.Count));
                }
                else
                {
                    SetStatus(string.Format("已关闭「隐藏已标注图片」：恢复显示全部 {0} 张图片", _items.Count));
                }
            }
        }

        private void RebuildVisibleList(bool autoJumpIfCurrentHidden, bool keepCurrentEditing)
        {
            int prevItemIdx = (_currentIndex >= 0 && _currentIndex < _items.Count) ? _currentIndex : _lastActiveItemIndex;

            List<int> nextVisible = new List<int>(_items.Count);
            for (int i = 0; i < _items.Count; i++)
            {
                if (!_hideAnnotated || !IsAnnotatedForFilter(_items[i]))
                    nextVisible.Add(i);
            }

            _visibleIndices.Clear();
            _visibleIndices.AddRange(nextVisible);

            _suppressImageListSelect = true;
            lstImages.BeginUpdate();
            try
            {
                lstImages.Items.Clear();
                for (int i = 0; i < _visibleIndices.Count; i++)
                    lstImages.Items.Add(_items[_visibleIndices[i]]);
            }
            finally
            {
                lstImages.EndUpdate();
                _suppressImageListSelect = false;
            }

            if (_items.Count == 0)
            {
                UpdateEmptyStateHints();
                UpdateSummaryBar();
                UpdateActionButtons();
                return;
            }

            if (_visibleIndices.Count == 0)
            {
                ShowFilteredEmptyState();
                UpdateSummaryBar();
                UpdateActionButtons();
                return;
            }

            lblImagesEmpty.Visible = false;
            int curVis = (_currentIndex >= 0 && _currentIndex < _items.Count)
                ? ItemIndexToVisibleIndex(_currentIndex)
                : -1;

            if (curVis >= 0)
            {
                SyncVisibleSelectionAndNav(curVis);
                UpdateSummaryBar();
                UpdateActionButtons();
            }
            else if (autoJumpIfCurrentHidden && !keepCurrentEditing)
            {
                int targetItemIdx = FindNearestVisibleItemIndex(prevItemIdx);
                if (targetItemIdx >= 0)
                    ShowImageAt(targetItemIdx, true);
                UpdateSummaryBar();
                UpdateActionButtons();
            }
            else
            {
                UpdateSummaryBar();
            }
        }

        private void SyncVisibleSelectionAndNav(int visIdx)
        {
            if (visIdx < 0 || visIdx >= _visibleIndices.Count) return;
            int itemIdx = _visibleIndices[visIdx];
            DetectImageItem item = _items[itemIdx];

            if (lstImages.SelectedIndex != visIdx)
            {
                _suppressImageListSelect = true;
                try { lstImages.SelectedIndex = visIdx; }
                finally { _suppressImageListSelect = false; }
            }

            if (_hideAnnotated && _visibleIndices.Count < _items.Count)
            {
                txtImagePath.Text = string.Format("[第 {0}/{1} 张 · 总第 {2}/{3}] {4}",
                    visIdx + 1, _visibleIndices.Count, itemIdx + 1, _items.Count, item.FilePath);
            }
            else
            {
                txtImagePath.Text = _items.Count == 1
                    ? item.FilePath
                    : string.Format("[第 {0}/{1} 张] {2}", visIdx + 1, _visibleIndices.Count, item.FilePath);
            }

            lblPageIndex.Text = string.Format("第 {0} / {1} 张", visIdx + 1, _visibleIndices.Count);
            btnPrev.Enabled = visIdx > 0;
            btnNext.Enabled = visIdx < _visibleIndices.Count - 1;
        }

        private void ShowFilteredEmptyState()
        {
            if (_currentIndex >= 0 && _currentIndex < _items.Count)
                _lastActiveItemIndex = _currentIndex;

            _currentIndex = -1;
            _loadedViewerPath = null;

            viewer.CancelActiveEdit();
            viewer.ClearImage();
            viewer.RoiRect = null;
            viewer.Markers.Clear();
            viewer.AnnotBoxes.Clear();
            viewer.SelectedBoxIndex = -1;
            viewer.Invalidate();

            lblImagesEmpty.Text = "全部图片都已标注，关闭过滤可查看\r\n\r\n· 取消勾选上方「隐藏已标注图片」可恢复显示全部图片\r\n· 也可直接点顶部「合并到训练集」将已核对图片并入训练集";
            lblImagesEmpty.Visible = true;

            txtImagePath.Text = string.Format("共 {0} 张图片均已标注（当前已过滤隐藏）", _items.Count);
            lblPageIndex.Text = "0 / 0 张";
            btnPrev.Enabled = false;
            btnNext.Enabled = false;
            lblCurrentFile.Text = "全部图片都已标注，关闭过滤可查看";
            lblCurrentFile.ForeColor = Ui.AccentText;

            _suppressDetListSelect = true;
            try { lstDetections.Items.Clear(); }
            finally { _suppressDetListSelect = false; }

            lblListTitle.Text = "当前图缺陷明细（点击定位）";
            lblListEmpty.Text = "全部图片都已标注，关闭「隐藏已标注图片」即可查看或修改。";
            lblListEmpty.Visible = true;

            UpdateAnnotControls();
            UpdateAnnotHint();
        }

        /// <summary>供合并到训练集等外部动作完成后实时刷新过滤清单与计数</summary>
        internal void RefreshFilterAfterExternalChange()
        {
            if (_items.Count == 0) return;
            if (_hideAnnotated)
            {
                RebuildVisibleList(true, false);
            }
            else
            {
                lstImages.Invalidate();
                UpdateSummaryBar();
                UpdateActionButtons();
            }
        }

        /// <summary>合并到训练集执行完毕后重新解析标注路径（含刚改名入库的冲突图）并刷新过滤与顶栏计数。</summary>
        internal void RescanLabelsAndRefreshAfterMerge()
        {
            RescanLabelDirForItems();
            RefreshFilterAfterExternalChange();
            if (_currentIndex >= 0 && _currentIndex < _items.Count)
                ShowImageAt(_currentIndex, false);
            DatasetManager.NotifyCountsInvalidated();
        }

        private void ImportImages(IEnumerable<string> rawPaths, bool fromFolder)
        {
            if (rawPaths == null) return;

            List<string> rawList = new List<string>();
            foreach (string p in rawPaths)
            {
                if (!string.IsNullOrWhiteSpace(p)) rawList.Add(p);
            }
            if (rawList.Count == 0)
            {
                SetStatus("未选择任何图片", true);
                return;
            }

            bool filterExt = fromFolder || rawList.Count > 1;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> clean = new List<string>();
            for (int i = 0; i < rawList.Count; i++)
            {
                string full;
                try { full = Path.GetFullPath(rawList[i]); }
                catch { full = rawList[i].Trim(); }
                if (!File.Exists(full)) continue;
                if (filterExt && !IsSupportedImageFile(full)) continue;
                if (seen.Add(full)) clean.Add(full);
            }

            if (clean.Count == 0)
            {
                SetStatus("未找到可用的图片文件（支持 png / jpg / jpeg / bmp）", true);
                return;
            }

            clean.Sort(NaturalFileNameComparer.Instance);

            // 切批清空前先保存当前正在编辑的图，防止丢失改动
            viewer.CancelActiveEdit();
            AutoSaveIfModified(CurrentItem, _currentIndex);

            if (viewer.RoiMode)
            {
                viewer.RoiMode = false;
                btnSetRoi.Text = "框选检测区域";
            }

            _batchGeneration++;
            _items.Clear();
            _visibleIndices.Clear();
            _currentIndex = -1;
            _lastActiveItemIndex = 0;
            _loadedViewerPath = null;

            EnsureLabelSaveDirReady(false);

            for (int i = 0; i < clean.Count; i++)
            {
                DetectImageItem item = new DetectImageItem
                {
                    FilePath = clean[i],
                    FileName = Path.GetFileName(clean[i]),
                    Status = DetectItemStatus.Pending,
                };
                _items.Add(item);
            }

            ReloadClassNames();
            int preloaded = RescanLabelDirForItems();
            ReloadClassNames();

            RebuildVisibleList(true, false);

            if (_hideAnnotated && _visibleIndices.Count == 0)
            {
                SetStatus(string.Format("✓ 已导入 {0} 张图片（标注目录均有已有标注 .txt，当前已隐藏；关闭「隐藏已标注图片」可查看）", _items.Count));
                return;
            }

            string preloadNote = preloaded > 0
                ? string.Format("（其中 {0} 张已有标注 .txt，已载入且不会被检测覆盖{1}）",
                    preloaded,
                    _hideAnnotated ? string.Format("；已隐藏已标注，当前显示 {0}/{1} 张", _visibleIndices.Count, _items.Count) : "")
                : "";

            if (_items.Count == 1)
                SetStatus("✓ 已载入 1 张图片：滚轮缩放 / 右键平移 / 左键画框改标注。点「开始检测缺陷」或直接标注保存" + preloadNote);
            else if (fromFolder)
                SetStatus(string.Format("✓ 已导入 {0} 张图片（自然排序）。点「开始检测缺陷」将逐张出结果{1}", _items.Count, preloadNote));
            else
                SetStatus(string.Format("✓ 已导入 {0} 张图片。点「开始检测缺陷」将逐张出结果，检测中可随时切图看与改框{1}", _items.Count, preloadNote));

            // 后台提前预读前 2 张待检图，把首图 PNG 解码隐藏在用户点击前的思考间隙中
            TriggerPrefetchPending();
        }

        private void btnPrev_Click(object sender, EventArgs e)
        {
            NavigateRelative(-1);
        }

        private void btnNext_Click(object sender, EventArgs e)
        {
            NavigateRelative(1);
        }

        private void lstImages_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressImageListSelect) return;
            int itemIdx = VisibleIndexToItemIndex(lstImages.SelectedIndex);
            if (itemIdx < 0 || itemIdx >= _items.Count || itemIdx == _currentIndex) return;
            ShowImageAt(itemIdx, true);
        }

        private void NavigateRelative(int delta)
        {
            if (_visibleIndices.Count == 0) return;
            int curVis = ItemIndexToVisibleIndex(_currentIndex);
            if (curVis < 0)
            {
                int fallback = FindNearestVisibleItemIndex(_lastActiveItemIndex);
                if (fallback >= 0) ShowImageAt(fallback, true);
                return;
            }
            int nextVis = curVis + delta;
            if (nextVis < 0)
            {
                if (!_detecting) SetStatus(_hideAnnotated ? "已经是第一张未标注图片了" : "已经是第一张图片了");
                return;
            }
            if (nextVis >= _visibleIndices.Count)
            {
                if (!_detecting) SetStatus(_hideAnnotated ? "已经是最后一张未标注图片了" : "已经是最后一张图片了");
                return;
            }
            ShowImageAt(_visibleIndices[nextVis], true);
        }

        private bool IsTextInputFocused()
        {
            Control c = ActiveControl;
            while (c is ContainerControl)
            {
                ContainerControl cc = (ContainerControl)c;
                if (cc.ActiveControl == null || cc.ActiveControl == c) break;
                c = cc.ActiveControl;
            }
            if (c is TextBoxBase || c is UiTextBox) return true;
            ComboBox cb = c as ComboBox;
            if (cb != null && cb.DroppedDown) return true;
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Visible && Enabled && !IsTextInputFocused())
            {
                if (_visibleIndices.Count > 1 && (keyData == Keys.Left || keyData == Keys.Right))
                {
                    NavigateRelative(keyData == Keys.Left ? -1 : 1);
                    return true;
                }
                if (keyData == (Keys.Control | Keys.S) && CurrentItem != null)
                {
                    btnSaveAnnot_Click(this, EventArgs.Empty);
                    return true;
                }
                if ((keyData == Keys.Delete || keyData == Keys.Back) &&
                    CurrentItem != null && viewer.EditMode && viewer.SelectedBoxIndex >= 0)
                {
                    DeleteSelectedBox();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ShowImageAt(int idx, bool reloadImage)
        {
            if (idx < 0 || idx >= _items.Count) return;

            bool switchingImage = _currentIndex >= 0 && _currentIndex < _items.Count && _currentIndex != idx;
            if (switchingImage)
            {
                viewer.CancelActiveEdit();
                AutoSaveIfModified(_items[_currentIndex], _currentIndex);
            }

            _currentIndex = idx;
            _lastActiveItemIndex = idx;
            DetectImageItem item = _items[idx];

            // 若刚切走时自动保存了上一张，开启过滤模式下立即将上一张从可见清单移除并对齐当前行号
            if (switchingImage && _hideAnnotated)
                RebuildVisibleList(false, false);

            int visIdx = ItemIndexToVisibleIndex(idx);
            if (visIdx >= 0)
            {
                SyncVisibleSelectionAndNav(visIdx);
            }
            else
            {
                txtImagePath.Text = _items.Count == 1
                    ? item.FilePath
                    : string.Format("[第 {0}/{1} 张] {2}", idx + 1, _items.Count, item.FilePath);
                lblPageIndex.Text = string.Format("第 {0} / {1} 张", idx + 1, _items.Count);
                btnPrev.Enabled = idx > 0;
                btnNext.Enabled = idx < _items.Count - 1;
            }

            if (reloadImage && !string.Equals(_loadedViewerPath, item.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    viewer.LoadFile(item.FilePath);
                    _loadedViewerPath = item.FilePath;
                    if (viewer.ImageSize.Width > 0 && viewer.ImageSize.Height > 0)
                    {
                        item.ImageWidth = viewer.ImageSize.Width;
                        item.ImageHeight = viewer.ImageSize.Height;
                    }
                    // 切到新图时顺手后台预读到常驻检测缓存，随后若点「重检当前图」即可 0ms 命中
                    TriggerPrefetchSingle(item.FilePath);
                }
                catch (Exception ex)
                {
                    _loadedViewerPath = null;
                    viewer.ClearImage();
                    viewer.RoiRect = null;
                    if (!_detecting)
                        SetStatus("图片加载失败（" + item.FileName + "）：" + ex.Message, true);
                }
            }

            // 若载入时保存目录已有 .txt（暂存归一化坐标），等首次拿到真实宽高后再物化为像素框
            if (item.PendingNormBoxes != null && item.ImageWidth > 0 && item.ImageHeight > 0)
            {
                item.Boxes = YoloLabelIO.ToDetBoxes(item.PendingNormBoxes, item.ImageWidth, item.ImageHeight, _classNames);
                item.PendingNormBoxes = null;
                DetConfStore.Attach(string.IsNullOrEmpty(item.SavedLabelPath) ? ResolveLabelPathForItem(item.FilePath) : item.SavedLabelPath,
                                    item.Boxes, item.ImageWidth, item.ImageHeight);
                RefreshImageListItem(idx);
                UpdateSummaryBar();
            }

            if (switchingImage)
                viewer.SelectedBoxIndex = -1;

            viewer.Markers.Clear();
            viewer.AnnotBoxes.Clear();
            if (item.Status == DetectItemStatus.Done || item.IsAnnotationProtected || (item.Boxes != null && item.Boxes.Count > 0))
            {
                if (item.Boxes != null)
                {
                    for (int i = 0; i < item.Boxes.Count; i++)
                    {
                        DetBox b = item.Boxes[i];
                        viewer.AnnotBoxes.Add(new AnnotBox
                        {
                            X1 = (float)b.x1,
                            Y1 = (float)b.y1,
                            X2 = (float)b.x2,
                            Y2 = (float)b.y2,
                            Cls = Math.Max(0, b.cls),
                            Conf = b.conf,
                            FallbackName = b.name,
                        });
                    }
                }
            }
            if (viewer.SelectedBoxIndex >= viewer.AnnotBoxes.Count)
                viewer.SelectedBoxIndex = -1;

            ApplyRoiToViewer();
            viewer.Invalidate();

            UpdateCurrentFileBanner(item);
            RefreshCurrentDefectList(item, viewer.SelectedBoxIndex);
            UpdateAnnotControls();
            UpdateAnnotHint();
            UpdateActionButtons();

            if (item.Status == DetectItemStatus.Failed && !item.IsAnnotationProtected && !_detecting && !string.IsNullOrEmpty(item.ErrorMessage))
                SetStatus("当前图检测失败（" + item.FileName + "）：" + item.ErrorMessage, true);
        }

        // ---- 画布标注联动、保存与自动保存 ----

        private void SyncViewerToCurrentItem(DetectImageItem item)
        {
            if (item == null) return;
            List<DetBox> list = new List<DetBox>(viewer.AnnotBoxes.Count);
            for (int i = 0; i < viewer.AnnotBoxes.Count; i++)
            {
                AnnotBox b = viewer.AnnotBoxes[i];
                b.Normalize();
                list.Add(new DetBox
                {
                    x1 = b.X,
                    y1 = b.Y,
                    x2 = b.X + b.W,
                    y2 = b.Y + b.H,
                    cls = Math.Max(0, b.Cls),
                    conf = b.Conf,
                    name = AnnotGeometry.ResolveClassName(_classNames, b.Cls, b.FallbackName),
                    crop = null,
                });
            }
            item.Boxes = list;
        }

        private void Viewer_BoxSelected(int boxIdx)
        {
            if (boxIdx >= 0 && boxIdx < viewer.AnnotBoxes.Count)
            {
                int cls = viewer.AnnotBoxes[boxIdx].Cls;
                if (cls >= 0 && cls < cboEditClass.Items.Count && cboEditClass.SelectedIndex != cls)
                {
                    _suppressClassSelect = true;
                    try { cboEditClass.SelectedIndex = cls; }
                    finally { _suppressClassSelect = false; }
                    viewer.CurrentClass = cls;
                }
            }

            if (boxIdx >= -1 && boxIdx < lstDetections.Items.Count && lstDetections.SelectedIndex != boxIdx)
            {
                _suppressDetListSelect = true;
                try { lstDetections.SelectedIndex = boxIdx; }
                finally { _suppressDetListSelect = false; }
            }

            UpdateAnnotControls();
            UpdateAnnotHint();
        }

        private void Viewer_BoxesModified()
        {
            DetectImageItem item = CurrentItem;
            if (item == null) return;

            SyncViewerToCurrentItem(item);
            item.PendingNormBoxes = null;
            item.AnnotationsModified = true;
            item.MarkedAsNormal = (item.Boxes.Count == 0);
            item.ErrorMessage = null;

            RefreshImageListItem(_currentIndex);
            UpdateSummaryBar();
            UpdateActionButtons();
            UpdateCurrentFileBanner(item);
            RefreshCurrentDefectList(item, viewer.SelectedBoxIndex);
            UpdateAnnotControls();
            UpdateAnnotHint();
        }

        private void cboEditClass_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressClassSelect) return;
            int cls = Math.Max(0, cboEditClass.SelectedIndex);
            viewer.CurrentClass = cls;

            if (CurrentItem != null && viewer.SelectedBoxIndex >= 0 && viewer.SelectedBoxIndex < viewer.AnnotBoxes.Count)
            {
                AnnotBox sel = viewer.AnnotBoxes[viewer.SelectedBoxIndex];
                if (sel.Cls != cls)
                {
                    sel.Cls = cls;
                    sel.Conf = -1.0;
                    sel.FallbackName = ClassNames.Short(_classNames, cls);
                    viewer.Invalidate();
                    Viewer_BoxesModified();
                }
            }
        }

        private void btnDeleteBox_Click(object sender, EventArgs e)
        {
            DeleteSelectedBox();
        }

        private void DeleteSelectedBox()
        {
            if (CurrentItem == null) return;
            int selIdx = viewer.SelectedBoxIndex;
            if (selIdx < 0 || selIdx >= viewer.AnnotBoxes.Count) return;

            viewer.AnnotBoxes.RemoveAt(selIdx);
            viewer.SelectedBoxIndex = -1;
            viewer.Invalidate();
            Viewer_BoxesModified();
        }

        private void btnMarkNormal_Click(object sender, EventArgs e)
        {
            DetectImageItem item = CurrentItem;
            if (item == null) return;

            if (item.Boxes.Count > 0 || viewer.AnnotBoxes.Count > 0)
            {
                DialogResult ans = MessageBox.Show(
                    this,
                    "要把这张图的全部框清空，标为「正常（无缺陷）」吗？\n\n确认后会立即写入空 .txt 文件，之后的批量检测也不会再覆盖它。",
                    "标为正常（无缺陷）",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question);
                if (ans != DialogResult.OK) return;
            }

            viewer.CancelActiveEdit();
            viewer.AnnotBoxes.Clear();
            viewer.SelectedBoxIndex = -1;
            viewer.Invalidate();

            item.Boxes.Clear();
            item.PendingNormBoxes = null;
            item.MarkedAsNormal = true;
            item.AnnotationsModified = true;
            item.ErrorMessage = null;

            bool saved = SaveItemAnnotations(item, _currentIndex, true);
            if (saved && _hideAnnotated)
                RebuildVisibleList(true, false);
        }

        private void btnSaveAnnot_Click(object sender, EventArgs e)
        {
            DetectImageItem item = CurrentItem;
            if (item == null) return;
            viewer.CancelActiveEdit();
            bool saved = SaveItemAnnotations(item, _currentIndex, true);
            if (saved && _hideAnnotated)
                RebuildVisibleList(true, false);
        }

        private void btnToggleMode_Click(object sender, EventArgs e)
        {
            viewer.EditMode = !viewer.EditMode;
            UpdateAnnotControls();
            UpdateAnnotHint();
            SetStatus(viewer.EditMode
                ? "已开启「编辑框」模式：空白处左键拖新框，框内移动，四角缩放，右键拖平移"
                : "已切回「仅拖看图」模式：左键可直接拖动平移大图");
        }

        private bool EnsureImageDimensions(DetectImageItem item)
        {
            if (item == null) return false;
            if (item.ImageWidth > 0 && item.ImageHeight > 0) return true;
            if (string.Equals(_loadedViewerPath, item.FilePath, StringComparison.OrdinalIgnoreCase) &&
                viewer.ImageSize.Width > 0 && viewer.ImageSize.Height > 0)
            {
                item.ImageWidth = viewer.ImageSize.Width;
                item.ImageHeight = viewer.ImageSize.Height;
                return true;
            }
            try
            {
                if (!File.Exists(item.FilePath)) return false;
                using (FileStream fs = new FileStream(item.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image img = Image.FromStream(fs, false, false))
                {
                    if (img.Width > 0 && img.Height > 0)
                    {
                        item.ImageWidth = img.Width;
                        item.ImageHeight = img.Height;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void AutoSaveIfModified(DetectImageItem item, int itemIdx)
        {
            if (item == null || !item.AnnotationsModified) return;
            SaveItemAnnotations(item, itemIdx, false);
        }

        /// <summary>检测完成后立即把置信度写入旁路存储（.txt 不含置信度），重新打开该图时角标仍能显示置信度</summary>
        private void SaveConfForItem(DetectImageItem item, int imgW, int imgH)
        {
            if (item == null || item.Boxes == null || imgW <= 0 || imgH <= 0) return;
            try
            {
                string txtPath = ResolveLabelPathForItem(item.FilePath);
                if (string.IsNullOrEmpty(txtPath))
                {
                    DetectLabelResolution resolved = DatasetManager.ResolveDetectLabelPath(item.FilePath, _labelSaveDir);
                    txtPath = resolved == null ? null : resolved.LabelPath;
                }
                if (!string.IsNullOrEmpty(txtPath))
                    DetConfStore.Save(txtPath, item.Boxes, imgW, imgH);
            }
            catch { }
        }

        private bool SaveItemAnnotations(DetectImageItem item, int itemIdx, bool showFeedback)
        {
            if (item == null) return false;
            if (!EnsureLabelSaveDirReady(showFeedback))
            {
                if (showFeedback)
                    SetStatus("尚未设置数据集或标注保存目录，标注未保存（请先在顶部「选择数据集」）", true);
                return false;
            }

            if (!EnsureImageDimensions(item))
            {
                if (showFeedback)
                    SetStatus("保存标注失败：无法读取图片尺寸（" + item.FileName + "）", true);
                return false;
            }

            if (item.PendingNormBoxes != null)
            {
                item.Boxes = YoloLabelIO.ToDetBoxes(item.PendingNormBoxes, item.ImageWidth, item.ImageHeight, _classNames);
                item.PendingNormBoxes = null;
            }

            DetectLabelResolution resolved = DatasetManager.ResolveDetectLabelPath(item.FilePath, _labelSaveDir);
            string txtPath = resolved == null ? null : resolved.LabelPath;
            if (string.IsNullOrEmpty(txtPath))
            {
                if (showFeedback)
                    SetStatus("保存标注失败：无法解析目标 .txt 路径", true);
                return false;
            }
            DetConfStore.Attach(txtPath, item.Boxes, item.ImageWidth, item.ImageHeight);

            try
            {
                if (resolved.IsCollisionStaging && DatasetManager.IsRootReady)
                {
                    DatasetManager.EnsureWorkspaceSubdir(DatasetManager.DetectStagingDir);
                }
                YoloLabelIO.SaveNormalized(txtPath, item.Boxes, item.ImageWidth, item.ImageHeight);
                DetConfStore.Save(txtPath, item.Boxes, item.ImageWidth, item.ImageHeight);
                if (!resolved.IsCollisionStaging)
                    YoloLabelIO.EnsureClassesFile(_labelSaveDir, _classNames);

                item.AnnotationsModified = false;
                item.HasSavedLabel = true;
                item.SavedLabelPath = txtPath;
                item.MarkedAsNormal = (item.Boxes == null || item.Boxes.Count == 0);
                item.ErrorMessage = null;
                if (item.Status != DetectItemStatus.Detecting)
                    item.Status = DetectItemStatus.Done;

                if (itemIdx >= 0 && itemIdx < _items.Count)
                    RefreshImageListItem(itemIdx);
                UpdateSummaryBar();
                UpdateActionButtons();
                DatasetManager.NotifyCountsInvalidated();

                if (itemIdx == _currentIndex)
                {
                    UpdateCurrentFileBanner(item);
                    RefreshCurrentDefectList(item, viewer.SelectedBoxIndex);
                    UpdateAnnotControls();
                    UpdateAnnotHint();
                }

                if (showFeedback)
                {
                    string desc;
                    if (resolved.IsCollisionStaging)
                    {
                        desc = item.MarkedAsNormal
                            ? "已标为正常并安全暂存（训练集已有同名不同图，点「合并到训练集」时将自动改名入库，绝不覆盖原标注）"
                            : string.Format("✓ 已暂存 {0} 个标注框（训练集已有同名不同图，点「合并到训练集」时将自动改名入库，绝不覆盖原标注）", item.Boxes.Count);
                    }
                    else
                    {
                        desc = item.MarkedAsNormal
                            ? "已标为正常并保存空标签：" + txtPath
                            : string.Format("✓ 已保存 {0} 个标注框：{1}", item.Boxes.Count, txtPath);
                    }
                    SetStatus(desc);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (showFeedback)
                    SetStatus("保存标注失败（" + item.FileName + "）：" + ex.Message, true);
                return false;
            }
        }

        private void UpdateAnnotControls()
        {
            if (btnToggleMode == null) return;
            DetectImageItem item = CurrentItem;
            bool hasItem = item != null && viewer.HasImage;
            bool hasSel = hasItem && viewer.EditMode &&
                          viewer.SelectedBoxIndex >= 0 && viewer.SelectedBoxIndex < viewer.AnnotBoxes.Count;

            btnToggleMode.Text = viewer.EditMode ? "编辑框:开" : "仅拖看图";
            btnDeleteBox.Enabled = hasSel;
            btnMarkNormal.Enabled = hasItem;
            btnSaveAnnot.Enabled = hasItem;
            cboEditClass.Enabled = true;
        }

        private void UpdateAnnotHint()
        {
            if (lblAnnotHint == null) return;
            DetectImageItem item = CurrentItem;
            if (item == null)
            {
                if (_items.Count > 0 && _hideAnnotated && _visibleIndices.Count == 0)
                {
                    lblAnnotHint.Text = "全部图片都已标注，关闭右侧「隐藏已标注图片」可查看；或点顶栏「合并到训练集」";
                    lblAnnotHint.ForeColor = Ui.AccentText;
                    return;
                }
                lblAnnotHint.Text = "空白处左键拖=画框 · 框内拖=移动 · 四角=缩放 · Delete=删框 · 右键拖=平移 · 滚轮=缩放 · 切图自动保存";
                lblAnnotHint.ForeColor = Ui.Muted;
                return;
            }
            if (viewer.SelectedBoxIndex >= 0 && viewer.SelectedBoxIndex < viewer.AnnotBoxes.Count)
            {
                AnnotBox b = viewer.AnnotBoxes[viewer.SelectedBoxIndex];
                string clsName = AnnotGeometry.ResolveClassName(_classNames, b.Cls, b.FallbackName);
                lblAnnotHint.Text = string.Format(CultureInfo.InvariantCulture,
                    "选中框 #{0}：{1}（{2:0}×{3:0} px）· 拖四角缩放 · 切换左侧类别可改类 · Delete 删框 · Ctrl+S 保存",
                    viewer.SelectedBoxIndex + 1, clsName, b.W, b.H);
                lblAnnotHint.ForeColor = item.AnnotationsModified ? Ui.Warning : Ui.TextSecondary;
                return;
            }
            if (!viewer.EditMode)
            {
                lblAnnotHint.Text = "当前为「仅拖看图」模式：左键拖动平移 · 滚轮缩放 · 双击复原全图 · 点「仅拖看图」切回画框编辑";
                lblAnnotHint.ForeColor = Ui.Muted;
                return;
            }
            if (item.AnnotationsModified)
            {
                lblAnnotHint.Text = "已修改未保存：点「保存标注」或直接切到上一张/下一张时会自动保存 YOLO .txt";
                lblAnnotHint.ForeColor = Ui.Warning;
                return;
            }
            lblAnnotHint.Text = "空白处左键拖=画新框 · 框内拖=移动 · 四角=缩放 · 右键拖=平移 · 滚轮=缩放 · 切图自动保存";
            lblAnnotHint.ForeColor = Ui.Muted;
        }

        private void UpdateCurrentFileBanner(DetectImageItem item)
        {
            if (item == null)
            {
                lblCurrentFile.Text = "";
                lblCurrentFile.ForeColor = Ui.Muted;
                return;
            }

            string statusText;
            Color color;
            int cnt = item.EffectiveBoxCount;

            if (item.AnnotationsModified)
            {
                statusText = cnt > 0
                    ? string.Format("已改未保存（{0} 处框）", cnt)
                    : "已改未保存（标为正常）";
                color = Ui.Warning;
            }
            else if (item.HasSavedLabel)
            {
                statusText = cnt > 0
                    ? string.Format("✓ 已标注（{0} 处缺陷）", cnt)
                    : "✓ 已标注（正常·无缺陷）";
                color = Ui.AccentText;
            }
            else
            {
                switch (item.Status)
                {
                    case DetectItemStatus.Detecting:
                        statusText = "检测中…";
                        color = Ui.Warning;
                        break;
                    case DetectItemStatus.Done:
                        if (cnt > 0)
                        {
                            statusText = string.Format("检出 {0} 处缺陷", cnt);
                            color = Ui.Danger;
                        }
                        else
                        {
                            statusText = "正常·无缺陷";
                            color = Ui.AccentText;
                        }
                        break;
                    case DetectItemStatus.Failed:
                        statusText = "失败";
                        color = Ui.Danger;
                        break;
                    case DetectItemStatus.Stopped:
                        statusText = "已停止";
                        color = Ui.Warning;
                        break;
                    default:
                        statusText = "待检测";
                        color = Ui.Muted;
                        break;
                }
            }
            lblCurrentFile.Text = item.FileName + " · " + statusText;
            lblCurrentFile.ForeColor = color;
        }

        private void RefreshCurrentDefectList(DetectImageItem item, int preserveSelection = -1)
        {
            _suppressDetListSelect = true;
            lstDetections.BeginUpdate();
            try
            {
                lstDetections.Items.Clear();
                if (item != null &&
                    (item.Status == DetectItemStatus.Done || item.IsAnnotationProtected || (item.Boxes != null && item.Boxes.Count > 0)) &&
                    item.Boxes != null && item.Boxes.Count > 0)
                {
                    for (int i = 0; i < item.Boxes.Count; i++)
                    {
                        DetBox b = item.Boxes[i];
                        RectangleF rect = new RectangleF((float)b.x1, (float)b.y1,
                                                         (float)(b.x2 - b.x1), (float)(b.y2 - b.y1));
                        string cname = AnnotGeometry.ResolveClassName(_classNames, b.cls, b.name);
                        string labelText = b.conf > 0.0
                            ? string.Format(CultureInfo.InvariantCulture, "#{0}  {1}  置信度 {2:F2}", i + 1, cname, b.conf)
                            : string.Format(CultureInfo.InvariantCulture, "#{0}  {1}  已标注", i + 1, cname);
                        lstDetections.Items.Add(new DetListItem(labelText, b.crop, rect));
                    }
                    if (preserveSelection >= 0 && preserveSelection < lstDetections.Items.Count)
                        lstDetections.SelectedIndex = preserveSelection;
                }
            }
            finally
            {
                lstDetections.EndUpdate();
                _suppressDetListSelect = false;
            }

            if (item == null)
            {
                lblListTitle.Text = "当前图缺陷明细（点击定位）";
                lblListEmpty.Text = "导入并检测后，此处显示当前图片的缺陷列表。\r\n点击任意一条，左侧大图会自动放大定位到该缺陷处。";
                lblListEmpty.Visible = true;
                return;
            }

            if ((item.Status == DetectItemStatus.Done || item.IsAnnotationProtected || (item.Boxes != null && item.Boxes.Count > 0)) &&
                item.Boxes != null && item.Boxes.Count > 0)
            {
                lblListTitle.Text = string.Format("当前图缺陷明细（{0} 处 · 点击定位）", item.Boxes.Count);
                lblListEmpty.Visible = false;
                return;
            }

            lblListTitle.Text = "当前图缺陷明细（点击定位）";
            lblListEmpty.Visible = true;

            if (item.IsAnnotationProtected && item.EffectiveBoxCount == 0)
            {
                lblListEmpty.Text = item.AnnotationsModified
                    ? "已清空全部框（标为正常，待保存）\r\n\r\n点下方「保存标注」或直接切图会自动生成空 .txt。"
                    : "已标为正常（无缺陷，已存空 .txt）\r\n\r\n后续检测不会覆盖这张图；如发现漏标，可在左图空白处拖出新框。";
                return;
            }

            switch (item.Status)
            {
                case DetectItemStatus.Pending:
                    lblListEmpty.Text = _items.Count == 1
                        ? "图片已载入\r\n\r\n你可以点击「开始检测缺陷」让模型自动检框，或直接在左图空白处左键拖框手动标注。"
                        : "当前图片待检测\r\n\r\n点「开始检测缺陷」后会逐张出结果；也可以直接先在左图手动标注（已编辑的图不会被检测覆盖）。";
                    break;
                case DetectItemStatus.Detecting:
                    lblListEmpty.Text = "正在检测当前图片，请稍候…\r\n\r\n你也可以点「上一张 / 下一张」或上方清单先查看或修改其他已完成图片。";
                    break;
                case DetectItemStatus.Stopped:
                    lblListEmpty.Text = "该图片尚未完成检测（已停止）\r\n\r\n点击右上角「补检未完成」可继续检测剩余图片，已检完与已标注的不会重复运行。";
                    break;
                case DetectItemStatus.Failed:
                    lblListEmpty.Text = "当前图片检测失败\r\n\r\n原因：" + (item.ErrorMessage ?? "未知错误") +
                                        "\r\n\r\n可点击「补检未完成」重试，或直接在左图手动画框标注。";
                    break;
                case DetectItemStatus.Done:
                    lblListEmpty.Text = "本次未检出缺陷（图片正常）\r\n\r\n· 确认正常可点下方「标为正常」写入空 .txt\r\n· 若肉眼看到漏检缺陷，直接在左图空白处左键拖出新框即可保存";
                    break;
            }
        }

        private void RefreshImageListItem(int idx)
        {
            int visIdx = ItemIndexToVisibleIndex(idx);
            if (visIdx < 0 || visIdx >= lstImages.Items.Count) return;
            try
            {
                if (lstImages.IsHandleCreated)
                    lstImages.Invalidate(lstImages.GetItemRectangle(visIdx));
                else
                    lstImages.Invalidate();
            }
            catch
            {
                lstImages.Invalidate();
            }
        }

        private void UpdateSummaryBar()
        {
            int total = _items.Count;
            if (total == 0)
            {
                lblImagesTitle.Text = "图片结果清单（0 张）";
                lblBatchSummary.Text = DatasetManager.IsRootReady
                    ? "默认读取「数据集/待检」，也可手动选择图片"
                    : "请先在顶部「选择数据集」，或点「选择待检图片」";
                pbBatch.Maximum = 100;
                pbBatch.Value = 0;
                return;
            }

            int completed = 0, normal = 0, defects = 0, failed = 0, stopped = 0, detecting = 0;
            int labeled = 0, dirty = 0;
            for (int i = 0; i < total; i++)
            {
                DetectImageItem it = _items[i];
                if (it.AnnotationsModified) dirty++;
                else if (it.HasSavedLabel) labeled++;

                if (it.Status == DetectItemStatus.Done || it.IsAnnotationProtected)
                {
                    completed++;
                    int cnt = it.EffectiveBoxCount;
                    if (cnt == 0) normal++;
                    else defects += cnt;
                }
                else if (it.Status == DetectItemStatus.Failed)
                {
                    failed++;
                }
                else if (it.Status == DetectItemStatus.Stopped)
                {
                    stopped++;
                }
                else if (it.Status == DetectItemStatus.Detecting)
                {
                    detecting++;
                }
            }

            string summary;
            if (_hideAnnotated)
            {
                int shown = _visibleIndices.Count;
                int hidden = Math.Max(0, total - shown);
                lblImagesTitle.Text = string.Format("图片清单（显示 {0} / 共 {1} 张）", shown, total);
                summary = string.Format("已隐藏已标注 {0} 张 · 完成 {1}/{2} · 框 {3} · 正常 {4}",
                    hidden, completed, total, defects, normal);
            }
            else
            {
                lblImagesTitle.Text = string.Format("图片结果清单（共 {0} 张）", total);
                summary = string.Format("完成 {0}/{1} · 框 {2} · 正常 {3} · 已标 {4}",
                    completed, total, defects, normal, labeled);
            }
            if (dirty > 0) summary += string.Format(" · 待存 {0}", dirty);
            if (failed > 0) summary += string.Format(" · 失败 {0}", failed);
            if (!_detecting && stopped > 0) summary += string.Format(" · 已停 {0}", stopped);
            else if (_detecting && detecting > 0) summary += " · 检测中";
            lblBatchSummary.Text = summary;

            pbBatch.Maximum = Math.Max(1, total);
            pbBatch.Value = Math.Min(total, completed + failed);
        }

        private void UpdateActionButtons()
        {
            if (_detecting)
            {
                if (btnLoadPending != null) btnLoadPending.Enabled = false;
                btnPickImage.Enabled = false;
                btnPickFolder.Enabled = false;
                btnPickLabelDir.Enabled = false;
                btnPickModel.Enabled = false;
                cboModel.Enabled = false;
                if (numConf != null) numConf.Enabled = false;
                if (cboPreset != null) cboPreset.Enabled = false;
                btnSetRoi.Enabled = false;
                btnClearRoi.Enabled = false;
                btnDetect.Enabled = false;
                btnRedetectCurrent.Enabled = false;
                btnRedetectAll.Enabled = false;
                bool cancelling = _batchCts != null && _batchCts.IsCancellationRequested;
                btnStop.Enabled = !cancelling;
                return;
            }

            if (btnLoadPending != null) btnLoadPending.Enabled = true;
            btnPickImage.Enabled = true;
            btnPickFolder.Enabled = true;
            btnPickLabelDir.Enabled = true;
            btnPickModel.Enabled = true;
            cboModel.Enabled = true;
            if (numConf != null) numConf.Enabled = true;
            if (cboPreset != null) cboPreset.Enabled = true;
            btnSetRoi.Enabled = true;
            btnClearRoi.Enabled = _roiNorm != null;
            btnStop.Enabled = false;
            btnStop.Text = "停止检测";
            btnRedetectCurrent.Enabled = CurrentItem != null;
            // 空闲态始终允许点击「重新检测全部」：有图且可重检直接跑，无图或全受保护时点击必给明确状态提示/确认，绝不静默失效
            btnRedetectAll.Enabled = true;

            int total = _items.Count;
            if (total == 0)
            {
                btnDetect.Text = "开始检测缺陷";
                btnDetect.Enabled = true;
                return;
            }

            int needsDetect = 0, doneOrProtected = 0;
            for (int i = 0; i < total; i++)
            {
                if (_items[i].NeedsDetect) needsDetect++;
                else doneOrProtected++;
            }

            if (doneOrProtected == 0)
            {
                btnDetect.Text = "开始检测缺陷";
                btnDetect.Enabled = true;
            }
            else if (needsDetect > 0)
            {
                btnDetect.Text = string.Format("补检未完成 ({0})", needsDetect);
                btnDetect.Enabled = true;
            }
            else
            {
                bool anyUnprotected = _items.Any(x => !x.IsAnnotationProtected);
                btnDetect.Text = anyUnprotected ? "重新检测" : "开始检测缺陷";
                btnDetect.Enabled = true;
            }
        }

        // ---- 批量流式检测（含完整标注竞态保护与单图重检）----

        private void btnDetect_Click(object sender, EventArgs e)
        {
            if (_detecting)
            {
                SetStatus("正在检测中，请等待当前批次完成或先点「停止检测」");
                return;
            }
            if (_items.Count == 0)
            {
                SetStatus("请先点「载入待检」或选择待检图片/文件夹", true);
                return;
            }
            bool anyNeedsDetect = _items.Any(x => x.NeedsDetect);
            if (!anyNeedsDetect)
            {
                // 「开始检测」只检待检图，绝不擅自覆盖全部已标注图；仅当存在非保护已完成图时才允许重测
                bool anyUnprotected = _items.Any(x => !x.IsAnnotationProtected);
                if (!anyUnprotected)
                {
                    SetStatus(string.Format("全部 {0} 张图片均已有人工标注，无需待检；如需强制重检全部请点「重新检测全部」", _items.Count));
                    return;
                }
                TriggerRedetectAll();
                return;
            }
            viewer.CancelActiveEdit();
            StartBatchDetect(false);
        }

        private void btnRedetectAll_Click(object sender, EventArgs e)
        {
            TriggerRedetectAll();
        }

        private void TriggerRedetectAll()
        {
            if (_detecting)
            {
                SetStatus("正在检测中，请等待当前批次完成或先点「停止检测」");
                return;
            }
            if (_items.Count == 0)
            {
                SetStatus("请先点「载入待检」或选择待检图片/文件夹，再点「重新检测全部」", true);
                return;
            }

            int total = _items.Count;
            int protectedCount = 0;
            for (int i = 0; i < total; i++)
            {
                if (_items[i].IsAnnotationProtected) protectedCount++;
            }

            // 存在已有标注/受保护图时弹一次明确确认（默认按钮为「确定」，不拦截正常重检），混合与全已标注批次统一全部强制重检
            if (protectedCount > 0)
            {
                string scopeDesc = protectedCount == total
                    ? string.Format("当前列表全部 {0} 张图片均已有标注", total)
                    : string.Format("当前列表共 {0} 张图片（其中 {1} 张已有标注）", total, protectedCount);
                SetStatus(string.Format("{0}，等待确认强制重新检测全部 {1} 张…", scopeDesc, total));
                DialogResult ans = MessageBox.Show(
                    this,
                    string.Format(
                        "{0}，点「确定」将对列表全部 {1} 张图片强制重新检测（不跳过已标注图）。\n\n" +
                        "安全说明：\n" +
                        "· 界面上的检测框会被新检测结果替换；\n" +
                        "· 磁盘上已有的标注 .txt 在你主动保存前不会删除、也不会覆写；\n" +
                        "· 若中途点「停止检测」或单图失败，未完成/失败的已标注图会自动还原为原标注快照。",
                        scopeDesc, total),
                    "确认重新检测全部",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button1);
                if (ans != DialogResult.OK)
                {
                    SetStatus(string.Format("已取消重新检测全部（保留列表全部 {0} 张当前状态）", total));
                    return;
                }
            }

            viewer.CancelActiveEdit();
            StartBatchDetect(true);
        }

        private void btnRedetectCurrent_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            DetectImageItem item = CurrentItem;
            if (item == null || _currentIndex < 0)
            {
                SetStatus("请先选择待检图片", true);
                return;
            }
            if (item.IsAnnotationProtected)
            {
                DialogResult ans = MessageBox.Show(
                    this,
                    "这张图已有人工标注，重新检测会覆盖当前框，确定？\n\n" +
                    "说明：确认后会用新检测结果替换当前框，并清除该图的「已编辑/标正常」状态；" +
                    "不会删除磁盘上已有的标注 .txt 文件（除非你之后再次保存）。",
                    "重检当前图",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning);
                if (ans != DialogResult.OK) return;
            }
            viewer.CancelActiveEdit();
            StartBatchDetect(false, _currentIndex);
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            if (!_detecting || _batchCts == null || _batchCts.IsCancellationRequested) return;
            _batchCts.Cancel();
            btnStop.Text = "正在停止…";
            btnStop.Enabled = false;
            SetStatus("正在停止检测，等待当前这一张完成…（已完成的结果和已编辑标注会保留）");
        }

        private static bool TryRestoreProtectedSnapshot(
            Dictionary<int, DetectItemSnapshot> snaps, int idx, DetectImageItem item)
        {
            if (snaps == null || item == null) return false;
            DetectItemSnapshot snap;
            if (!snaps.TryGetValue(idx, out snap) || snap == null) return false;
            RestoreItemSnapshot(item, snap);
            return true;
        }

        private async void StartBatchDetect(bool redetectAll, int singleTargetIndex = -1)
        {
            if (_detecting)
            {
                SetStatus("正在检测中，请等待当前批次完成或先点「停止检测」");
                return;
            }
            if (_items.Count == 0)
            {
                SetStatus("请先点「载入待检」或选择待检图片/文件夹", true);
                return;
            }

            bool singleMode = singleTargetIndex >= 0;
            if (singleMode && singleTargetIndex >= _items.Count)
            {
                SetStatus("当前选中图片无效，请重新选择后再试", true);
                return;
            }

            string py = AppEnv.PythonExe;
            string script = AppEnv.DetectScript;
            if (string.IsNullOrEmpty(py) || !File.Exists(py) ||
                string.IsNullOrEmpty(script) || !File.Exists(script))
            {
                SetStatus("运行环境未就绪：找不到 " + AppEnv.PythonHint + " 或 detect.py，请先切到左侧「0. 运行环境」一键安装", true);
                return;
            }

            List<int> targets = new List<int>();
            int protectedSkipped = 0;
            DetectItemSnapshot singleSnapshot = null;
            Dictionary<int, DetectItemSnapshot> protectedSnapshots = null;

            if (singleMode)
            {
                DetectImageItem targetItem = _items[singleTargetIndex];
                singleSnapshot = CaptureItemSnapshot(targetItem);
                targetItem.AnnotationsModified = false;
                targetItem.MarkedAsNormal = false;
                targetItem.HasSavedLabel = false;
                targetItem.SavedLabelPath = null;
                targetItem.ErrorMessage = null;
                targets.Add(singleTargetIndex);
            }
            else if (redetectAll)
            {
                // 「重新检测全部」强制重检列表全部图片（包含已标注/受保护图，绝不跳过），仅记录原快照用于中途停止/失败还原
                protectedSnapshots = new Dictionary<int, DetectItemSnapshot>();
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].IsAnnotationProtected)
                    {
                        protectedSnapshots[i] = CaptureItemSnapshot(_items[i]);
                        _items[i].HasSavedLabel = false;
                        _items[i].SavedLabelPath = null;
                    }
                    _items[i].Status = DetectItemStatus.Pending;
                    _items[i].Boxes.Clear();
                    _items[i].PendingNormBoxes = null;
                    _items[i].DetectedByModel = false;
                    _items[i].ErrorMessage = null;
                    _items[i].Seconds = 0;
                    _items[i].Device = null;
                    _items[i].OverviewPath = null;
                    _items[i].AnnotationsModified = false;
                    _items[i].MarkedAsNormal = false;
                    targets.Add(i);
                }
                if (protectedSnapshots.Count == 0)
                    protectedSnapshots = null;
                if (_hideAnnotated)
                {
                    RebuildVisibleList(true, false);
                }
                else
                {
                    lstImages.Invalidate();
                    if (_currentIndex >= 0 && !viewer.IsEditingBox && CurrentItem != null)
                        ShowImageAt(_currentIndex, false);
                }
            }
            else
            {
                // 「开始检测 / 补检未完成」仅检尚未完成的非保护图，保持原有人工标注保护跳过规则
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].NeedsDetect) targets.Add(i);
                    else if (_items[i].IsAnnotationProtected) protectedSkipped++;
                }
            }

            if (targets.Count == 0)
            {
                SetStatus(protectedSkipped > 0
                    ? string.Format("全部 {0} 张均已有人工标注或已修改，已受保护跳过；如需强制全部重检请点「重新检测全部」", protectedSkipped)
                    : "所有图片都已检测完成，如需重测请点「重新检测全部」");
                UpdateActionButtons();
                return;
            }

            if (_batchCts != null)
            {
                try { _batchCts.Dispose(); } catch { }
            }
            _batchCts = new CancellationTokenSource();
            CancellationToken token = _batchCts.Token;
            int batchGen = ++_batchGeneration;

            bool runPendingDatasetRefresh = false;
            _detecting = true;
            UpdateActionButtons();
            UpdateSummaryBar();

            if (!singleMode)
            {
                if (redetectAll)
                {
                    SetStatus(string.Format("已开始重新检测全部：第 0/共 {0} 张…", targets.Count));
                }
                else
                {
                    string skipPreview = protectedSkipped > 0 ? string.Format("，自动跳过已标注保护 {0} 张", protectedSkipped) : "";
                    SetStatus(string.Format("已开始检测：共 {0} 张{1}…", targets.Count, skipPreview));
                }
            }

            try
            {
                runPendingDatasetRefresh = await RunBatchDetectCoreAsync(
                    py, script, redetectAll, singleMode, singleTargetIndex,
                    targets, protectedSkipped, singleSnapshot, protectedSnapshots,
                    token, batchGen);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && batchGen == _batchGeneration)
                {
                    if (singleMode && singleSnapshot != null &&
                        singleTargetIndex >= 0 && singleTargetIndex < _items.Count &&
                        !_items[singleTargetIndex].IsAnnotationProtected)
                    {
                        RestoreItemSnapshot(_items[singleTargetIndex], singleSnapshot);
                        RefreshImageListItem(singleTargetIndex);
                    }
                    else if (protectedSnapshots != null)
                    {
                        foreach (KeyValuePair<int, DetectItemSnapshot> kv in protectedSnapshots)
                        {
                            if (kv.Key >= 0 && kv.Key < _items.Count && !_items[kv.Key].IsAnnotationProtected &&
                                (_items[kv.Key].Status == DetectItemStatus.Pending ||
                                 _items[kv.Key].Status == DetectItemStatus.Detecting))
                            {
                                RestoreItemSnapshot(_items[kv.Key], kv.Value);
                            }
                        }
                        lstImages.Invalidate();
                    }
                    AppendTimingLogLine(string.Format(CultureInfo.InvariantCulture,
                        "{0} | 检测异常 | {1}{2}",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        ex.ToString().Replace("\r", " ").Replace("\n", " "), Environment.NewLine));
                    SetStatus("检测过程出现异常（已恢复按钮，可重试）：" + ex.Message, true);
                }
            }
            finally
            {
                if (!IsDisposed && batchGen == _batchGeneration)
                {
                    _detecting = false;
                    UpdateSummaryBar();
                    UpdateActionButtons();
                }
            }

            if (runPendingDatasetRefresh && !IsDisposed)
                OnGlobalDatasetChanged(this, EventArgs.Empty);
        }

        private async Task<bool> RunBatchDetectCoreAsync(
            string py, string script, bool redetectAll, bool singleMode, int singleTargetIndex,
            List<int> targets, int protectedSkipped, DetectItemSnapshot singleSnapshot,
            Dictionary<int, DetectItemSnapshot> protectedSnapshots,
            CancellationToken token, int batchGen)
        {
            string singleError = null;
            bool singleCancelled = false;
            bool singleSucceeded = false;
            bool singleUserTookOver = false;

            ModelItem modelItem = cboModel.SelectedItem as ModelItem;
            string model = modelItem == null ? null : modelItem.Path;
            string scriptDir = AppEnv.Root;
            string outDir;
            if (DatasetManager.IsRootReady)
            {
                string detectBase = DatasetManager.EnsureWorkspaceSubdir(DatasetManager.DetectWorkDir);
                outDir = Path.Combine(detectBase, "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            }
            else
            {
                outDir = Path.Combine(scriptDir, "检测结果", "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            }
            float[] roi = _roiNorm == null ? null : (float[])_roiNorm.Clone();
            // 批次开始前快照置信度与推理预设，避免同批次中途改动导致前后图参数不一致
            double batchConf = _conf;
            string batchPreset = _preset;
            Stopwatch uiThrottleSw = Stopwatch.StartNew();
            long lastSummaryUiMs = -1000;

            int total = _items.Count;
            double lastSeconds = 0;
            string lastDevice = "";
            string lastTimingSummary = "";
            int fallbackCount = 0;
            string lastFallbackReason = null;
            int executedCount = 0;
            int restoredOnStopCount = 0;

            for (int tIdx = 0; tIdx < targets.Count; tIdx++)
            {
                if (token.IsCancellationRequested || IsDisposed || batchGen != _batchGeneration)
                    break;

                int idx = targets[tIdx];
                DetectImageItem item = _items[idx];

                // 竞态保护 1：排队期间用户已提前编辑、标为正常或保存过，绝不覆盖
                if (item.IsAnnotationProtected)
                {
                    RefreshImageListItem(idx);
                    UpdateSummaryBar();
                    continue;
                }

                item.Status = DetectItemStatus.Detecting;
                item.ErrorMessage = null;
                RefreshImageListItem(idx);
                long nowUiMs = uiThrottleSw.ElapsedMilliseconds;
                if (idx == _currentIndex || tIdx == targets.Count - 1 || nowUiMs - lastSummaryUiMs >= 80)
                {
                    UpdateSummaryBar();
                    lastSummaryUiMs = nowUiMs;
                }

                if (idx == _currentIndex && !viewer.IsEditingBox)
                {
                    UpdateCurrentFileBanner(item);
                    RefreshCurrentDefectList(item, viewer.SelectedBoxIndex);
                }

                if (!token.IsCancellationRequested)
                {
                    string bootTip = !_workerReady ? "（正在首次启动检测服务并预热显卡，仅首次需要几秒）" : "";
                    if (singleMode)
                    {
                        SetStatus(string.Format("正在重检当前图（{0}），其余图片保持不变…{1}", item.FileName, bootTip));
                    }
                    else if (redetectAll)
                    {
                        SetStatus(string.Format("正在重新检测全部 第 {0}/共 {1} 张：{2}（检测中可随时切图，运行期间手动改框仍受保护）{3}",
                            tIdx + 1, targets.Count, item.FileName, bootTip));
                    }
                    else
                    {
                        SetStatus(targets.Count == 1 && total == 1
                            ? "正在检测缺陷，请稍候…" + bootTip
                            : string.Format("正在检测 第 {0}/共 {1} 张：{2}（检测中可随时切图查看或标注已完成图，已改图受保护）{3}",
                                tIdx + 1, targets.Count, item.FileName, bootTip));
                    }
                }

                if (!File.Exists(item.FilePath))
                {
                    string missMsg = "图片文件不存在：" + item.FilePath;
                    if (singleMode)
                    {
                        singleError = missMsg;
                        if (!item.IsAnnotationProtected)
                            RestoreItemSnapshot(item, singleSnapshot);
                        else
                            singleUserTookOver = true;
                    }
                    else if (!item.IsAnnotationProtected)
                    {
                        if (!TryRestoreProtectedSnapshot(protectedSnapshots, idx, item))
                        {
                            item.Status = DetectItemStatus.Failed;
                            item.ErrorMessage = missMsg;
                        }
                    }
                    RefreshImageListItem(idx);
                    UpdateSummaryBar();
                    if (idx == _currentIndex && !item.IsAnnotationProtected && !viewer.IsEditingBox)
                        ShowImageAt(idx, false);
                    continue;
                }

                Tuple<List<DetImage>, string> result = null;
                string error = null;
                double imgSeconds = 0;
                string imgDevice = "";
                bool cancelledDuringFallback = false;
                bool viaFallback = false;
                string fallbackReason = null;
                double waitMs = 0, ipcMs = 0;
                DetTimings detTimings = null;
                Stopwatch swItemWall = Stopwatch.StartNew();

                // 随路预推接下来的 2 张未受保护待检图：后台线程解码与当前 GPU 推理并行重叠
                List<string> nextPrefetch = null;
                if (!singleMode && tIdx + 1 < targets.Count)
                {
                    nextPrefetch = new List<string>(2);
                    for (int k = tIdx + 1; k < targets.Count && nextPrefetch.Count < 2; k++)
                    {
                        DetectImageItem nxt = _items[targets[k]];
                        if (!nxt.IsAnnotationProtected && File.Exists(nxt.FilePath))
                            nextPrefetch.Add(nxt.FilePath);
                    }
                }

                string imagePath = item.FilePath;
                Exception workerErr = null;
                for (int workerTry = 0; workerTry < 2; workerTry++)
                {
                    try
                    {
                        double wMs = 0, iMs = 0;
                        string line = await Task.Run(() => RequestDetect(py, scriptDir, imagePath, batchConf, outDir, roi, model, batchPreset, nextPrefetch, out wMs, out iMs));
                        waitMs += wMs;
                        ipcMs = iMs;
                        DetResponse resp = new JavaScriptSerializer().Deserialize<DetResponse>(line);
                        if (resp == null) throw new Exception("检测服务返回空响应");
                        if (!resp.ok) throw new Exception(resp.error);
                        result = Tuple.Create(resp.results ?? new List<DetImage>(), resp.@out);
                        imgSeconds = resp.seconds;
                        imgDevice = resp.device;
                        if (resp.results != null && resp.results.Count > 0 && resp.results[0].timings != null)
                            detTimings = resp.results[0].timings;
                        else if (resp.timings != null)
                            detTimings = resp.timings;
                        workerErr = null;
                        break;
                    }
                    catch (Exception ex)
                    {
                        workerErr = ex;
                        if (token.IsCancellationRequested)
                        {
                            cancelledDuringFallback = true;
                            break;
                        }
                        // 首次异常先自动重建常驻服务重试一次，避免偶发管道抖动直接掉进 4 秒单次冷启动
                        KillWorker();
                    }
                }

                if (workerErr != null && !cancelledDuringFallback)
                {
                    viaFallback = true;
                    fallbackReason = workerErr.Message;
                    fallbackCount++;
                    lastFallbackReason = fallbackReason;
                    try
                    {
                        SetStatus(string.Format("⚠ 常驻检测服务异常（{0}），正在回退单次模式检测 {1}（含冷启动会较慢）…",
                            fallbackReason, item.FileName), true);
                        Stopwatch swFb = Stopwatch.StartNew();
                        result = await Task.Run(() => RunDetectOnce(py, script, imagePath, model, batchConf, roi, batchPreset, outDir, token));
                        swFb.Stop();
                        ipcMs = swFb.Elapsed.TotalMilliseconds;
                        if (result != null && result.Item1 != null && result.Item1.Count > 0)
                        {
                            detTimings = result.Item1[0].timings;
                            imgSeconds = swFb.Elapsed.TotalSeconds;
                            imgDevice = result.Item1[0].device;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        cancelledDuringFallback = true;
                    }
                    catch (Exception ex2)
                    {
                        error = workerErr.Message + "（回退亦失败：" + ex2.Message + "）";
                    }
                }

                if (IsDisposed || batchGen != _batchGeneration)
                    return false;

                // 竞态保护 2：推理在途期间，若用户已编辑/已保存/标为正常，或正在当前画布拖框，绝不覆盖用户框
                bool userTookOver = item.IsAnnotationProtected || (idx == _currentIndex && viewer.IsEditingBox);

                if (cancelledDuringFallback)
                {
                    if (singleMode)
                    {
                        singleCancelled = true;
                        if (!userTookOver)
                            RestoreItemSnapshot(item, singleSnapshot);
                        else
                        {
                            singleUserTookOver = true;
                            if (item.Status == DetectItemStatus.Detecting)
                                item.Status = DetectItemStatus.Done;
                        }
                    }
                    else if (!userTookOver)
                    {
                        if (TryRestoreProtectedSnapshot(protectedSnapshots, idx, item))
                        {
                            restoredOnStopCount++;
                        }
                        else
                        {
                            item.Status = DetectItemStatus.Stopped;
                            item.ErrorMessage = null;
                        }
                    }
                    else if (item.Status == DetectItemStatus.Detecting)
                    {
                        item.Status = DetectItemStatus.Done;
                    }
                }
                else if (error != null)
                {
                    if (singleMode)
                    {
                        singleError = error;
                        if (!userTookOver)
                            RestoreItemSnapshot(item, singleSnapshot);
                        else
                        {
                            singleUserTookOver = true;
                            if (item.Status == DetectItemStatus.Detecting)
                                item.Status = DetectItemStatus.Done;
                        }
                    }
                    else if (!userTookOver)
                    {
                        if (!TryRestoreProtectedSnapshot(protectedSnapshots, idx, item))
                        {
                            item.Status = DetectItemStatus.Failed;
                            item.ErrorMessage = error;
                        }
                    }
                    else if (item.Status == DetectItemStatus.Detecting)
                    {
                        item.Status = DetectItemStatus.Done;
                    }
                }
                else
                {
                    List<DetImage> list = result == null ? null : result.Item1;
                    if (list == null || list.Count == 0)
                    {
                        if (singleMode)
                        {
                            singleError = "本次检测未返回该图结果";
                            if (!userTookOver)
                                RestoreItemSnapshot(item, singleSnapshot);
                            else
                            {
                                singleUserTookOver = true;
                                if (item.Status == DetectItemStatus.Detecting)
                                    item.Status = DetectItemStatus.Done;
                            }
                        }
                        else if (!userTookOver)
                        {
                            if (!TryRestoreProtectedSnapshot(protectedSnapshots, idx, item))
                            {
                                item.Status = DetectItemStatus.Failed;
                                item.ErrorMessage = "本次检测未返回该图结果";
                            }
                        }
                        else if (item.Status == DetectItemStatus.Detecting)
                        {
                            item.Status = DetectItemStatus.Done;
                        }
                    }
                    else
                    {
                        DetImage det = list[0];
                        LearnModelClasses(det.boxes);

                        if (userTookOver)
                        {
                            if (singleMode) singleUserTookOver = true;
                            if (item.ImageWidth <= 0) item.ImageWidth = det.width;
                            if (item.ImageHeight <= 0) item.ImageHeight = det.height;
                            item.OverviewPath = det.overview;
                            item.Seconds = imgSeconds > 0 ? imgSeconds : det.seconds;
                            item.Device = !string.IsNullOrEmpty(imgDevice) ? imgDevice : det.device;
                            item.ErrorMessage = null;
                            item.Status = DetectItemStatus.Done;
                            lastSeconds = item.Seconds;
                            lastDevice = item.Device;
                        }
                        else
                        {
                            item.Boxes = det.boxes ?? new List<DetBox>();
                            item.PendingNormBoxes = null;
                            // 若本次覆盖原本已保存的人工标注，磁盘 .txt 尚未改写，先不覆写其旧旁路置信度（待用户保存时同步写）
                            bool hadSavedLabel = (singleMode && singleSnapshot != null && singleSnapshot.HasSavedLabel);
                            if (!hadSavedLabel && protectedSnapshots != null)
                            {
                                DetectItemSnapshot pSnap;
                                if (protectedSnapshots.TryGetValue(idx, out pSnap) && pSnap != null && pSnap.HasSavedLabel)
                                    hadSavedLabel = true;
                            }
                            if (!hadSavedLabel)
                                SaveConfForItem(item, det.width, det.height);
                            item.DetectedByModel = true;
                            item.AnnotationsModified = false;
                            item.MarkedAsNormal = false;
                            item.HasSavedLabel = false;
                            item.SavedLabelPath = null;
                            item.ImageWidth = det.width;
                            item.ImageHeight = det.height;
                            item.OverviewPath = det.overview;
                            item.Seconds = imgSeconds > 0 ? imgSeconds : det.seconds;
                            item.Device = !string.IsNullOrEmpty(imgDevice) ? imgDevice : det.device;
                            item.ErrorMessage = null;
                            item.Status = DetectItemStatus.Done;
                            lastSeconds = item.Seconds;
                            lastDevice = item.Device;
                            if (singleMode) singleSucceeded = true;
                        }
                    }
                }

                Stopwatch swUi = Stopwatch.StartNew();
                RefreshImageListItem(idx);
                nowUiMs = uiThrottleSw.ElapsedMilliseconds;
                if (idx == _currentIndex || tIdx == targets.Count - 1 || nowUiMs - lastSummaryUiMs >= 80)
                {
                    UpdateSummaryBar();
                    lastSummaryUiMs = nowUiMs;
                }

                if (idx == _currentIndex)
                {
                    if (userTookOver)
                    {
                        UpdateCurrentFileBanner(item);
                        UpdateAnnotControls();
                    }
                    else
                    {
                        ShowImageAt(_currentIndex, false);
                    }
                }
                swUi.Stop();
                swItemWall.Stop();

                if (!cancelledDuringFallback && error == null)
                {
                    executedCount++;
                    double wallMs = swItemWall.Elapsed.TotalMilliseconds;
                    double uiMs = swUi.Elapsed.TotalMilliseconds;
                    lastTimingSummary = FormatTimingBreakdown(detTimings, waitMs, ipcMs, uiMs, viaFallback, fallbackReason, item.Device);
                    WriteTimingLog(item.FileName, singleMode ? "重检当前图" : (redetectAll ? "重新检测全部" : "开始检测"),
                        batchPreset, detTimings, wallMs, waitMs, ipcMs, uiMs, viaFallback, fallbackReason);
                }
            }

            if (IsDisposed || batchGen != _batchGeneration)
                return false;

            bool stoppedByUser = token.IsCancellationRequested;
            if (stoppedByUser && !singleMode)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (!_items[i].IsAnnotationProtected &&
                        (_items[i].Status == DetectItemStatus.Pending ||
                         _items[i].Status == DetectItemStatus.Detecting))
                    {
                        if (TryRestoreProtectedSnapshot(protectedSnapshots, i, _items[i]))
                            restoredOnStopCount++;
                        else
                            _items[i].Status = DetectItemStatus.Stopped;
                    }
                }
                if (_hideAnnotated && restoredOnStopCount > 0)
                {
                    RebuildVisibleList(true, false);
                }
                else
                {
                    lstImages.Invalidate();
                    if (_currentIndex >= 0 && CurrentItem != null)
                    {
                        if (viewer.IsEditingBox || CurrentItem.IsAnnotationProtected)
                        {
                            UpdateCurrentFileBanner(CurrentItem);
                            UpdateAnnotControls();
                        }
                        else
                        {
                            ShowImageAt(_currentIndex, false);
                        }
                    }
                }
            }
            else if (stoppedByUser && singleMode && !singleSucceeded && !singleUserTookOver && singleSnapshot != null)
            {
                singleCancelled = true;
                RestoreItemSnapshot(_items[singleTargetIndex], singleSnapshot);
                RefreshImageListItem(singleTargetIndex);
                if (singleTargetIndex == _currentIndex && !viewer.IsEditingBox)
                    ShowImageAt(_currentIndex, false);
            }

            if (_pendingDatasetRefreshAfterDetect)
            {
                _pendingDatasetRefreshAfterDetect = false;
                return true;
            }

            if (singleMode)
            {
                DetectImageItem sItem = _items[singleTargetIndex];
                if (singleError != null)
                {
                    SetStatus(string.Format("重检当前图失败（已保留原框与原状态）：{0}", singleError), true);
                    return false;
                }
                if (singleCancelled)
                {
                    SetStatus("已停止重检当前图（已保留原框与原状态）");
                    return false;
                }
                if (singleUserTookOver)
                {
                    SetStatus(string.Format("重检当前图结束：检测期间你已手动编辑 {0}，已保留你的标注", sItem.FileName));
                    return false;
                }
                string sTook = !string.IsNullOrEmpty(lastTimingSummary) ? lastTimingSummary : FormatCost(sItem.Seconds, sItem.Device);
                string costPart = string.IsNullOrEmpty(sTook) ? "" : " · " + sTook;
                int sCnt = sItem.EffectiveBoxCount;
                SetStatus(sCnt == 0
                    ? string.Format("✓ 当前图重检完成（{0}）：未发现缺陷{1}", sItem.FileName, costPart)
                    : string.Format("✓ 当前图重检完成（{0}）：共 {1} 处缺陷{2}", sItem.FileName, sCnt, costPart),
                    fallbackCount > 0);
                return false;
            }

            int doneCount = 0, normalCount = 0, totalDefects = 0, failedCount = 0, stoppedCount = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem it = _items[i];
                if (it.Status == DetectItemStatus.Done || it.IsAnnotationProtected)
                {
                    doneCount++;
                    int cnt = it.EffectiveBoxCount;
                    if (cnt == 0) normalCount++;
                    else totalDefects += cnt;
                }
                else if (it.Status == DetectItemStatus.Failed) failedCount++;
                else if (it.Status == DetectItemStatus.Stopped) stoppedCount++;
            }

            string skipNote = protectedSkipped > 0 ? string.Format(" · 已跳过保护图 {0} 张", protectedSkipped) : "";
            string filterNote = (_hideAnnotated && _visibleIndices.Count < total)
                ? string.Format("（当前过滤显示 {0}/{1} 张，已隐藏已标注 {2} 张）",
                    _visibleIndices.Count, total, total - _visibleIndices.Count)
                : "";
            string fbNote = fallbackCount > 0
                ? string.Format(" · ⚠ {0}张回退单次冷启动({1})", fallbackCount, lastFallbackReason ?? "服务异常")
                : "";

            if (stoppedByUser)
            {
                if (redetectAll)
                {
                    string restoreNote = restoredOnStopCount > 0
                        ? string.Format("，已还原原标注 {0} 张", restoredOnStopCount)
                        : "";
                    SetStatus(string.Format(
                        "重新检测全部已停止：已重检 {0}/共 {1} 张{2}（剩余 {3} 张可随时再点「重新检测全部」）{4}",
                        executedCount, targets.Count, restoreNote, Math.Max(0, targets.Count - executedCount), filterNote));
                }
                else
                {
                    SetStatus(string.Format(
                        "检测已停止：完成 {0}/{1}（共 {2} 处框，{3} 张正常，失败 {4} 张，剩余 {5} 张可点「补检未完成」或「重新检测全部」{6}）{7}",
                        doneCount, total, totalDefects, normalCount, failedCount, stoppedCount + failedCount, skipNote, filterNote));
                }
                return false;
            }

            if (total == 1)
            {
                DetectImageItem single = _items[0];
                if (single.Status == DetectItemStatus.Failed && !single.IsAnnotationProtected)
                {
                    SetStatus("检测失败：" + single.ErrorMessage, true);
                    return false;
                }
                string tookTag = !string.IsNullOrEmpty(lastTimingSummary) ? lastTimingSummary : FormatCost(single.Seconds, single.Device);
                int cnt = single.EffectiveBoxCount;
                string head = redetectAll ? "重新检测全部完成（第 1/共 1 张）" : "检测完成";
                SetStatus(cnt == 0
                    ? string.Format("{0}：未发现缺陷 · {1}", head, tookTag)
                    : string.Format("{0}：共 {1} 处缺陷 · {2}", head, cnt, tookTag),
                    fallbackCount > 0);
            }
            else
            {
                string lastTag = !string.IsNullOrEmpty(lastTimingSummary) ? lastTimingSummary : FormatCost(lastSeconds, lastDevice);
                string costNote = string.IsNullOrEmpty(lastTag) ? "" : " · 末张 " + lastTag;
                string donePrefix = redetectAll ? "重新检测全部完成" : "批量检测全部完成";
                if (failedCount > 0)
                {
                    SetStatus(string.Format(
                        "{0}：完成 {1}/{2} 张 · 共 {3} 处框 · {4} 张正常 · 失败 {5} 张{6}{7}{8}{9}",
                        redetectAll ? "重新检测全部结束" : "批量检测完成",
                        doneCount, total, totalDefects, normalCount, failedCount, skipNote, costNote, fbNote, filterNote), true);
                }
                else
                {
                    SetStatus(string.Format(
                        "{0}：共 {1} 张 · 共 {2} 处框 · {3} 张正常{4}{5}{6}{7}",
                        donePrefix, total, totalDefects, normalCount, skipNote, costNote, fbNote, filterNote), fallbackCount > 0);
                }
            }
            return false;
        }

        private static DetectItemSnapshot CaptureItemSnapshot(DetectImageItem item)
        {
            if (item == null) return null;
            return new DetectItemSnapshot
            {
                Status = item.Status,
                Boxes = item.Boxes != null ? new List<DetBox>(item.Boxes) : new List<DetBox>(),
                PendingNormBoxes = item.PendingNormBoxes != null ? new List<YoloNormBox>(item.PendingNormBoxes) : null,
                DetectedByModel = item.DetectedByModel,
                ErrorMessage = item.ErrorMessage,
                Seconds = item.Seconds,
                Device = item.Device,
                OverviewPath = item.OverviewPath,
                ImageWidth = item.ImageWidth,
                ImageHeight = item.ImageHeight,
                AnnotationsModified = item.AnnotationsModified,
                MarkedAsNormal = item.MarkedAsNormal,
                HasSavedLabel = item.HasSavedLabel,
                SavedLabelPath = item.SavedLabelPath,
            };
        }

        private static void RestoreItemSnapshot(DetectImageItem item, DetectItemSnapshot snap)
        {
            if (item == null || snap == null) return;
            item.Status = snap.Status;
            item.Boxes = snap.Boxes != null ? new List<DetBox>(snap.Boxes) : new List<DetBox>();
            item.PendingNormBoxes = snap.PendingNormBoxes != null ? new List<YoloNormBox>(snap.PendingNormBoxes) : null;
            item.DetectedByModel = snap.DetectedByModel;
            item.ErrorMessage = snap.ErrorMessage;
            item.Seconds = snap.Seconds;
            item.Device = snap.Device;
            item.OverviewPath = snap.OverviewPath;
            item.ImageWidth = snap.ImageWidth;
            item.ImageHeight = snap.ImageHeight;
            item.AnnotationsModified = snap.AnnotationsModified;
            item.MarkedAsNormal = snap.MarkedAsNormal;
            item.HasSavedLabel = snap.HasSavedLabel;
            item.SavedLabelPath = snap.SavedLabelPath;
        }

        private static string FormatCost(double seconds, string device)
        {
            if (seconds <= 0 && string.IsNullOrEmpty(device)) return "";
            string dev = string.IsNullOrEmpty(device) ? "" : "（" + device + "）";
            return (seconds > 0 ? seconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒" : "") + dev;
        }

        private static string FormatDecodeTag(DetTimings t)
        {
            if (t == null) return "";
            string b = (t.decode_backend ?? "").Trim().ToLowerInvariant();
            if (b == "cache") return "[缓存]";
            if (b == "prefetch") return "[预读]";
            if (b == "bmp_fast") return "[BMP直读]";
            if (b == "pil") return "[PIL慢路径]";
            if (b == "cv2") return "[cv2]";
            return t.cache_hit ? "[缓存]" : "";
        }

        private static void AppendTimingLogLine(string line)
        {
            try
            {
                string path = TimingLogPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                lock (_timingLogLock)
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string bak = path + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(path, bak);
                    }
                    File.AppendAllText(path, line, Encoding.UTF8);
                }
            }
            catch { }
        }

        private static string FormatTimingBreakdown(
            DetTimings t, double waitMs, double ipcMs, double uiMs,
            bool viaFallback, string fallbackReason, string device)
        {
            if (viaFallback)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "{0:F2}s [⚠回退单次进程(含冷启动): {1}]",
                    ipcMs / 1000.0, fallbackReason ?? "常驻服务异常");
            }
            if (t == null)
                return FormatCost(ipcMs / 1000.0, device);

            string dev = !string.IsNullOrEmpty(t.device) ? t.device : (device ?? "");
            string decTag = FormatDecodeTag(t);
            List<string> segs = new List<string>
            {
                string.Format(CultureInfo.InvariantCulture, "解码{0:F0}ms{1}", t.decode_ms, decTag)
            };

            if (t.filter_ms >= 1.0)
            {
                segs.Add(string.Format(CultureInfo.InvariantCulture, "预筛{0:F0}ms", t.filter_ms));
                segs.Add(string.Format(CultureInfo.InvariantCulture, "切块{0:F0}ms", t.tile_ms));
            }
            else
            {
                segs.Add(string.Format(CultureInfo.InvariantCulture, "切块{0:F0}ms", t.tile_ms + t.filter_ms));
            }

            bool hasSubInfer = (t.fwd_ms > 0.0 || t.prep_ms > 0.0 || t.post_ms > 0.0);
            if (hasSubInfer)
            {
                segs.Add(string.Format(CultureInfo.InvariantCulture, "预处理{0:F0}ms", t.prep_ms));
                segs.Add(string.Format(CultureInfo.InvariantCulture, "前向{0:F0}ms", t.fwd_ms));
                segs.Add(string.Format(CultureInfo.InvariantCulture, "后处理{0:F0}ms", t.post_ms));
                if (t.d2h_ms >= 5.0)
                    segs.Add(string.Format(CultureInfo.InvariantCulture, "搬运{0:F0}ms", t.d2h_ms));
                double overheadMs = t.infer_ms - (t.prep_ms + t.fwd_ms + t.post_ms + t.d2h_ms);
                if (overheadMs >= 50.0)
                    segs.Add(string.Format(CultureInfo.InvariantCulture, "调度{0:F0}ms", overheadMs));
                if (t.nms_ms >= 5.0)
                    segs.Add(string.Format(CultureInfo.InvariantCulture, "合并{0:F0}ms", t.nms_ms));
                string tileTag = !string.IsNullOrEmpty(t.batches)
                    ? string.Format(CultureInfo.InvariantCulture, "{0}块({1})", t.tiles_run, t.batches)
                    : string.Format(CultureInfo.InvariantCulture, "{0}块", t.tiles_run);
                segs.Add(tileTag);
            }
            else
            {
                segs.Add(string.Format(CultureInfo.InvariantCulture, "推理{0:F0}ms({1}块)", t.infer_ms, t.tiles_run));
            }

            if (t.vis_ms >= 5.0)
                segs.Add(string.Format(CultureInfo.InvariantCulture, "写图{0:F0}ms", t.vis_ms));
            if (t.reloaded || t.reload_ms >= 10.0)
                segs.Add(string.Format(CultureInfo.InvariantCulture, "重载{0:F0}ms", t.reload_ms));
            if (waitMs >= 100.0)
                segs.Add(string.Format(CultureInfo.InvariantCulture, "等预热{0:F0}ms", waitMs));
            if (uiMs >= 50.0)
                segs.Add(string.Format(CultureInfo.InvariantCulture, "UI{0:F0}ms", uiMs));

            bool hasRuntime = !string.IsNullOrEmpty(t.actual_device);
            bool isCpuReq = string.Equals(dev, "CPU", StringComparison.OrdinalIgnoreCase);
            bool isActualCpu = hasRuntime && t.actual_device.IndexOf("cpu", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isFp16 = hasRuntime ? t.actual_fp16 : t.fp16;

            string devBadge;
            if (!isCpuReq && isActualCpu)
                devBadge = "⚠实际CPU";
            else if (isCpuReq || isActualCpu)
                devBadge = "CPU";
            else if (!isFp16)
                devBadge = "GPU/⚠FP32";
            else
                devBadge = "GPU/FP16";

            if (t.vram_free_mb > 0 && t.vram_free_mb < 1024)
                devBadge += string.Format(CultureInfo.InvariantCulture, " · ⚠显存余{0}MB", t.vram_free_mb);
            if (string.Equals(t.infer_path, "ultralytics_fallback", StringComparison.OrdinalIgnoreCase))
                devBadge += " · ⚠已回退标准路径";

            double totalSec = (waitMs + ipcMs + uiMs) / 1000.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:F2}s（{1} · {2}）",
                totalSec, string.Join(" · ", segs.ToArray()), devBadge);
        }

        private static void WriteTimingLog(
            string fileName, string action, string preset, DetTimings t,
            double wallMs, double waitMs, double ipcMs, double uiMs,
            bool viaFallback, string fallbackReason)
        {
            string channel = viaFallback ? "单次兜底" : "常驻服务";
            string detail;
            if (t != null)
            {
                bool hasRuntime = !string.IsNullOrEmpty(t.actual_device);
                bool isFp16 = hasRuntime ? t.actual_fp16 : t.fp16;
                string actualDev = hasRuntime ? t.actual_device : (t.device ?? "?");
                string pathTag = !string.IsNullOrEmpty(t.infer_path) ? t.infer_path : "legacy";
                string batchTag = !string.IsNullOrEmpty(t.batches) ? t.batches : t.batch.ToString(CultureInfo.InvariantCulture);
                double overheadMs = Math.Max(0.0, t.infer_ms - (t.prep_ms + t.fwd_ms + t.post_ms + t.d2h_ms));
                string vramPart = t.vram_total_mb > 0
                    ? string.Format(CultureInfo.InvariantCulture, " 显存={0}/{1}(余{2})MB", t.vram_used_mb, t.vram_total_mb, t.vram_free_mb)
                    : "";
                detail = string.Format(CultureInfo.InvariantCulture,
                    "设备={0}({1})/{2} 路径={3} 批={4}(b={5}){6} 重载={7:F0}ms 解码={8:F1}ms({9}) 预筛={10:F1}ms 切块={11:F1}ms " +
                    "推理={12:F1}ms[预处理={13:F1}ms 前向={14:F1}ms 批后处理={15:F1}ms 搬运={16:F1}ms 调度={17:F1}ms]({18}/{19}块) " +
                    "全局NMS={20:F1}ms 可视化={21:F1}ms Py总={22:F1}ms",
                    t.device ?? "?", actualDev, isFp16 ? "FP16" : "FP32",
                    pathTag, batchTag, t.batch, vramPart, t.reload_ms,
                    t.decode_ms, t.decode_backend ?? (t.cache_hit ? "cache" : "cold"),
                    t.filter_ms, t.tile_ms,
                    t.infer_ms, t.prep_ms, t.fwd_ms, t.post_ms, t.d2h_ms, overheadMs,
                    t.tiles_run, t.tiles_total, t.nms_ms, t.vis_ms, t.total_ms);
            }
            else
            {
                detail = "无Python明细";
            }
            string fb = viaFallback ? " 兜底原因=" + (fallbackReason ?? "未知") : "";
            string line = string.Format(CultureInfo.InvariantCulture,
                "{0} | {1} | {2} | [{3}/{4}] 总={5:F0}ms (等服务={6:F0}ms 往返={7:F0}ms UI={8:F0}ms) | {9}{10}{11}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                action, fileName, channel, preset ?? "balanced",
                wallMs, waitMs, ipcMs, uiMs, detail, fb, Environment.NewLine);
            AppendTimingLogLine(line);
        }

        private static Tuple<List<DetImage>, string> RunDetectOnce(
            string py, string script, string image, string model, double conf, float[] roi, string preset, string outDir, CancellationToken token)
        {
            string scriptDir = Path.GetDirectoryName(script);
            if (string.IsNullOrEmpty(outDir))
                outDir = Path.Combine(scriptDir, "检测结果", "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string json = Path.Combine(Path.GetTempPath(), "yolo_detect_" + Guid.NewGuid().ToString("N") + ".json");

            string weightsArg = string.IsNullOrEmpty(model) ? "" : string.Format(" --weights \"{0}\"", model);
            string confArg = string.Format(CultureInfo.InvariantCulture, " --conf {0:0.###}", conf);
            string presetArg = string.IsNullOrEmpty(preset) ? "" : string.Format(" --preset {0}", preset);
            string roiArg = (roi != null && roi.Length >= 4)
                ? string.Format(CultureInfo.InvariantCulture, " --roi {0:0.####},{1:0.####},{2:0.####},{3:0.####}",
                    roi[0], roi[1], roi[2], roi[3])
                : "";
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = py,
                // 工作台直接矢量叠框，兜底单次模式必须加 --no-vis 省去 0.5~1.5s 的总览/裁块 PNG 写盘阻塞
                Arguments = string.Format("-B \"{0}\" \"{1}\" --no-vis --out \"{2}\" --json \"{3}\"{4}{5}{6}{7}",
                    script, image, outDir, json, weightsArg, confArg, presetArg, roiArg),
                WorkingDirectory = scriptDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            AppEnv.ApplyPythonLaunch(psi, py);

            string stdout, stderr;
            int exitCode;
            using (Process proc = new Process { StartInfo = psi })
            {
                proc.Start();
                using (token.Register(() =>
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }))
                {
                    Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = proc.StandardError.ReadToEndAsync();
                    proc.WaitForExit();
                    stdout = outTask.Result;
                    stderr = errTask.Result;
                    exitCode = proc.ExitCode;
                }
            }

            if (token.IsCancellationRequested)
            {
                try { if (File.Exists(json)) File.Delete(json); } catch { }
                throw new OperationCanceledException(token);
            }

            if (exitCode != 0)
            {
                string tail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                int cut = Math.Max(0, tail.Length - 500);
                throw new Exception("python 退出码 " + exitCode + "：" + tail.Substring(cut).Trim());
            }
            if (!File.Exists(json))
            {
                throw new Exception("未生成结果 JSON：" + json);
            }

            string text = File.ReadAllText(json, Encoding.UTF8);
            File.Delete(json);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            List<DetImage> list = ser.Deserialize<List<DetImage>>(text);
            return Tuple.Create(list ?? new List<DetImage>(), outDir);
        }

        // ---- 右侧列表绘制与联动 ----

        private void lstImages_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstImages.Items.Count) return;
            int itemIdx = VisibleIndexToItemIndex(e.Index);
            if (itemIdx < 0 || itemIdx >= _items.Count) return;
            DetectImageItem item = _items[itemIdx];
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color back = sel ? Ui.AccentSoft : ((e.Index % 2 == 1) ? Ui.RowAlt : Ui.Card);
            using (var b = new SolidBrush(back))
                e.Graphics.FillRectangle(b, e.Bounds);

            if (sel)
            {
                using (var ab = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(ab, e.Bounds.X, e.Bounds.Y + 4, 3, Math.Max(1, e.Bounds.Height - 8));
            }

            string badge;
            Color badgeColor;
            bool boldBadge = false;
            int cnt = item.EffectiveBoxCount;

            if (item.AnnotationsModified)
            {
                badge = cnt > 0 ? string.Format("已改未保存·{0}框", cnt) : "已改未保存·正常";
                badgeColor = Ui.Warning;
                boldBadge = true;
            }
            else if (item.HasSavedLabel)
            {
                badge = cnt > 0 ? string.Format("✓ 已标注·{0}框", cnt) : "✓ 已标注·正常";
                badgeColor = Ui.AccentText;
                boldBadge = true;
            }
            else
            {
                switch (item.Status)
                {
                    case DetectItemStatus.Detecting:
                        badge = "检测中…";
                        badgeColor = Ui.Warning;
                        boldBadge = true;
                        break;
                    case DetectItemStatus.Done:
                        if (cnt > 0)
                        {
                            badge = string.Format("已完成·{0} 处缺陷", cnt);
                            badgeColor = Ui.Danger;
                            boldBadge = true;
                        }
                        else
                        {
                            badge = "正常·无缺陷";
                            badgeColor = Ui.AccentText;
                        }
                        break;
                    case DetectItemStatus.Failed:
                        badge = "失败";
                        badgeColor = Ui.Danger;
                        boldBadge = true;
                        break;
                    case DetectItemStatus.Stopped:
                        badge = "已停止";
                        badgeColor = Ui.Warning;
                        break;
                    default:
                        badge = "待检测";
                        badgeColor = Ui.Muted;
                        break;
                }
            }

            int badgeW = Math.Min(132, Math.Max(84, e.Bounds.Width / 2));
            Rectangle nameRect = new Rectangle(
                e.Bounds.X + 10, e.Bounds.Y,
                Math.Max(20, e.Bounds.Width - badgeW - 18), e.Bounds.Height);
            Rectangle badgeRect = new Rectangle(
                e.Bounds.Right - badgeW - 8, e.Bounds.Y,
                badgeW, e.Bounds.Height);

            string nameText = string.Format("{0}. {1}", e.Index + 1, item.FileName);
            TextRenderer.DrawText(e.Graphics, nameText, lstImages.Font, nameRect,
                sel ? Ui.Text : Ui.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            Font badgeFont = (boldBadge && _listBoldFont != null) ? _listBoldFont : lstImages.Font;
            TextRenderer.DrawText(e.Graphics, badge, badgeFont, badgeRect, badgeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            using (var pen = new Pen(Ui.Divider))
                e.Graphics.DrawLine(pen, e.Bounds.X + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
        }

        private void lstDetections_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressDetListSelect) return;
            DetListItem item = lstDetections.SelectedItem as DetListItem;
            if (item == null) return;

            int idx = lstDetections.SelectedIndex;
            if (idx >= 0 && idx < viewer.AnnotBoxes.Count)
            {
                viewer.SelectedBoxIndex = idx;
                int cls = viewer.AnnotBoxes[idx].Cls;
                if (cls >= 0 && cls < cboEditClass.Items.Count && cboEditClass.SelectedIndex != cls)
                {
                    _suppressClassSelect = true;
                    try { cboEditClass.SelectedIndex = cls; }
                    finally { _suppressClassSelect = false; }
                    viewer.CurrentClass = cls;
                }
                UpdateAnnotControls();
                UpdateAnnotHint();
            }
            viewer.ZoomToRect(item.Rect);
        }

        private void lstDetections_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var b = new SolidBrush(sel ? Ui.AccentSoft : Ui.Card))
                e.Graphics.FillRectangle(b, e.Bounds);
            if (sel)
            {
                using (var ab = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(ab, e.Bounds.X, e.Bounds.Y + 4, 3, Math.Max(1, e.Bounds.Height - 8));
            }
            object o = lstDetections.Items[e.Index];
            string text = o == null ? "" : o.ToString();
            Rectangle tr = new Rectangle(e.Bounds.X + 14, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 20), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, lstDetections.Font, tr, sel ? Ui.Text : Ui.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(Ui.Divider))
                e.Graphics.DrawLine(pen, e.Bounds.X + 12, e.Bounds.Bottom - 1, e.Bounds.Right - 12, e.Bounds.Bottom - 1);
        }
    }

    internal sealed class DetectItemSnapshot
    {
        public DetectItemStatus Status { get; set; }
        public List<DetBox> Boxes { get; set; }
        public List<YoloNormBox> PendingNormBoxes { get; set; }
        public bool DetectedByModel { get; set; }
        public string ErrorMessage { get; set; }
        public double Seconds { get; set; }
        public string Device { get; set; }
        public string OverviewPath { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public bool AnnotationsModified { get; set; }
        public bool MarkedAsNormal { get; set; }
        public bool HasSavedLabel { get; set; }
        public string SavedLabelPath { get; set; }
    }

    internal enum DetectItemStatus
    {
        Pending,
        Detecting,
        Done,
        Failed,
        Stopped
    }

    /// <summary>单张待检图片状态、检测结果与标注编辑状态</summary>
    internal class DetectImageItem
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public DetectItemStatus Status { get; set; }
        public List<DetBox> Boxes { get; set; }
        public string ErrorMessage { get; set; }
        public double Seconds { get; set; }
        public string Device { get; set; }
        public string OverviewPath { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }

        public bool AnnotationsModified { get; set; }
        public bool MarkedAsNormal { get; set; }
        public bool HasSavedLabel { get; set; }
        public string SavedLabelPath { get; set; }
        public bool DetectedByModel { get; set; }
        public List<YoloNormBox> PendingNormBoxes { get; set; }

        public bool IsAnnotationProtected
        {
            get { return AnnotationsModified || HasSavedLabel || MarkedAsNormal; }
        }

        public int EffectiveBoxCount
        {
            get
            {
                if (PendingNormBoxes != null) return PendingNormBoxes.Count;
                return Boxes != null ? Boxes.Count : 0;
            }
        }

        public bool NeedsDetect
        {
            get { return Status != DetectItemStatus.Done && !IsAnnotationProtected; }
        }

        public DetectImageItem()
        {
            Boxes = new List<DetBox>();
            Status = DetectItemStatus.Pending;
        }
    }

    /// <summary>按文件名自然排序（如 1.png, 2.png, ..., 10.png），同文件名时按完整路径排序</summary>
    internal sealed class NaturalFileNameComparer : IComparer<string>
    {
        public static readonly NaturalFileNameComparer Instance = new NaturalFileNameComparer();

        public int Compare(string x, string y)
        {
            string nx = Path.GetFileName(x ?? "");
            string ny = Path.GetFileName(y ?? "");
            int c = CompareNatural(nx, ny);
            if (c != 0) return c;
            return StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }

        private static int CompareNatural(string a, string b)
        {
            int ia = 0, ib = 0;
            int la = a.Length, lb = b.Length;
            while (ia < la && ib < lb)
            {
                char ca = a[ia];
                char cb = b[ib];
                bool da = ca >= '0' && ca <= '9';
                bool db = cb >= '0' && cb <= '9';
                if (da && db)
                {
                    int sa = ia, sb = ib;
                    while (ia < la && a[ia] >= '0' && a[ia] <= '9') ia++;
                    while (ib < lb && b[ib] >= '0' && b[ib] <= '9') ib++;

                    int za = sa;
                    while (za < ia && a[za] == '0') za++;
                    int zb = sb;
                    while (zb < ib && b[zb] == '0') zb++;

                    int lenA = ia - za;
                    int lenB = ib - zb;
                    if (lenA != lenB) return lenA < lenB ? -1 : 1;

                    for (int k = 0; k < lenA; k++)
                    {
                        if (a[za + k] != b[zb + k])
                            return a[za + k] < b[zb + k] ? -1 : 1;
                    }

                    int rawLenA = ia - sa;
                    int rawLenB = ib - sb;
                    if (rawLenA != rawLenB) return rawLenA < rawLenB ? -1 : 1;
                }
                else
                {
                    char ua = char.ToUpperInvariant(ca);
                    char ub = char.ToUpperInvariant(cb);
                    if (ua != ub) return ua < ub ? -1 : 1;
                    ia++;
                    ib++;
                }
            }
            if (ia < la) return 1;
            if (ib < lb) return -1;
            return 0;
        }
    }

    /// <summary>模型下拉框条目：显示名 + 模型路径（null = 默认模型）</summary>
    internal class ModelItem
    {
        public string Display { get; set; }
        public string Path { get; set; }
        public override string ToString() { return Display; }
    }

    /// <summary>ListBox 条目：显示文本 + 裁块路径 + 原图坐标框（用于跳转放大）</summary>
    internal class DetListItem
    {
        public string Text { get; private set; }
        public string CropPath { get; private set; }
        public RectangleF Rect { get; private set; }
        public DetListItem(string text, string cropPath, RectangleF rect)
        { Text = text; CropPath = cropPath; Rect = rect; }
        public override string ToString() { return Text; }
    }

    /// <summary>detect.py 输出的 JSON 结构（键名必须与 Python 端一致）</summary>
    public class DetBox
    {
        public double x1 { get; set; }
        public double y1 { get; set; }
        public double x2 { get; set; }
        public double y2 { get; set; }
        public double conf { get; set; }
        public int cls { get; set; }
        public string name { get; set; }
        public string crop { get; set; }
    }

    /// <summary>Python 端返回的全链路分段耗时（毫秒），供状态栏与 detect_timing.log 直接定位瓶颈</summary>
    public class DetTimings
    {
        public double decode_ms { get; set; }
        public string decode_backend { get; set; }
        public double tile_ms { get; set; }
        public double filter_ms { get; set; }
        public double infer_ms { get; set; }
        public double prep_ms { get; set; }
        public double fwd_ms { get; set; }
        public double post_ms { get; set; }
        public double d2h_ms { get; set; }
        public double nms_ms { get; set; }
        public double vis_ms { get; set; }
        public double reload_ms { get; set; }
        public bool reloaded { get; set; }
        public double total_ms { get; set; }
        public int tiles_run { get; set; }
        public int tiles_total { get; set; }
        public bool cache_hit { get; set; }
        public int batch { get; set; }
        public string batches { get; set; }
        public string infer_path { get; set; }
        public bool fp16 { get; set; }
        public string device { get; set; }
        public string actual_device { get; set; }
        public bool actual_fp16 { get; set; }
        public int vram_used_mb { get; set; }
        public int vram_free_mb { get; set; }
        public int vram_total_mb { get; set; }
    }

    public class DetImage
    {
        public string file { get; set; }
        public string overview { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public List<DetBox> boxes { get; set; }
        public double seconds { get; set; }
        public string device { get; set; }
        public DetTimings timings { get; set; }
        public DetImage() { boxes = new List<DetBox>(); }
    }

    /// <summary>detect_server.py 的响应结构</summary>
    public class DetResponse
    {
        public bool ok { get; set; }
        public string error { get; set; }
        public double seconds { get; set; }
        public string device { get; set; }
        public string @out { get; set; }
        public bool reloaded { get; set; }
        public double reload_ms { get; set; }
        public DetTimings timings { get; set; }
        public List<DetImage> results { get; set; }
        public DetResponse() { results = new List<DetImage>(); }
    }
}
