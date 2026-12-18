using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// YOLO POC 工作台主窗口：左侧导航（检测 / 训练 / 数据集·伪标签 / 环境），
    /// 右侧顶部为全局「数据集文件夹」状态栏（选一次四页共用），下方承载各页面。
    /// </summary>
    public class MainForm : Form
    {
        private const int SidebarW = 204;
        private const int DatasetBarH = 46;

        private readonly Panel _sidebar = new Panel();
        private readonly Panel _rightHost = new Panel();
        private readonly Panel _datasetBar = new Panel();
        private readonly Panel _content = new Panel();

        private readonly Label _lblMark = new Label();
        private readonly Label _lblBrand = new Label();
        private readonly Label _lblBrandSub = new Label();
        private readonly Label _lblGuideTitle = new Label();
        private readonly Label _lblGuide = new Label();
        private readonly Label _lblFoot = new Label();

        private readonly Label _lblDsTag = new Label();
        private readonly Label _lblDsPath = new Label();
        private readonly Label _lblDsCounts = new Label();
        private readonly UiButton _btnDsPick = new UiButton();
        private readonly UiButton _btnDsMigrate = new UiButton();
        private readonly UiButton _btnDsOpen = new UiButton();
        private readonly UiButton _btnDsRefresh = new UiButton();
        private ToolTip _tip;

        private NavItem[] _nav;
        private readonly Form[] _pages = new Form[4];
        private int _current = -1;
        private bool _startupChecked;

        // _pages 索引保持不变：0=缺陷检测, 1=模型训练, 2=数据集/伪标签, 3=运行环境
        // 左侧导航按新手操作顺序从上到下编号展示：0 运行环境 → 1-2 准备与标注 → 3 训练模型 → 4 缺陷检测
        private static readonly string[] NavTitles = { "4. 缺陷检测", "3. 训练模型", "1-2. 准备与标注", "0. 运行环境" };
        private static readonly int[] NavOrder = { 3, 2, 1, 0 };

        public MainForm()
        {
            DatasetManager.InitializeOnStartup();

            Text = "YOLO POC 工作台";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            ClientSize = new Size(1260, 840);
            MinimumSize = new Size(1120, 780);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };

            BuildSidebar();
            BuildDatasetBar();
            BuildContent();

            _rightHost.Dock = DockStyle.Fill;
            _rightHost.BackColor = Ui.Bg;
            _rightHost.Controls.Add(_content);
            _rightHost.Controls.Add(_datasetBar);
            _content.BringToFront();

            Controls.Add(_rightHost);
            Controls.Add(_sidebar);
            _rightHost.BringToFront();

            DatasetManager.DatasetChanged += OnDatasetChanged;
            DatasetManager.CountsInvalidated += OnCountsInvalidated;

            RefreshDatasetBar();

            Shown += OnMainShown;
            FormClosing += OnMainClosing;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DatasetManager.DatasetChanged -= OnDatasetChanged;
                DatasetManager.CountsInvalidated -= OnCountsInvalidated;
                if (_tip != null) { _tip.Dispose(); _tip = null; }
            }
            base.Dispose(disposing);
        }

        private void OnMainShown(object sender, EventArgs e)
        {
            if (_current < 0) ShowPage(0);
            RefreshDatasetBar();

            if (_startupChecked) return;
            _startupChecked = true;
            BeginInvoke((Action)CheckStartupDatasetNotice);
        }

        private void CheckStartupDatasetNotice()
        {
            if (IsDisposed) return;

            string missing = DatasetManager.MissingConfiguredRoot;
            if (!string.IsNullOrEmpty(missing))
            {
                DatasetManager.ClearMissingRootNotice();
                MessageBox.Show(
                    this,
                    "上次保存的数据集文件夹已不存在（可能已被移动、重命名或拔出磁盘）：\n" + missing +
                    "\n\n为避免指错目录，工作台未自动切换到其他路径。\n请点击顶部「选择数据集」重新指定，或点击「迁移旧目录」导入历史数据。",
                    "数据集文件夹已失效",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (!DatasetManager.HasRoot && !DatasetManager.LegacyPromptDismissed)
            {
                LegacyDetectionResult leg = DatasetMigrationEngine.DetectLegacy();
                if (leg.HasAnyLegacy)
                {
                    string list = string.Join("\n  · ", leg.DetectedSources.ToArray());
                    DialogResult ans = MessageBox.Show(
                        this,
                        "工作台已升级为「单数据集文件夹」（统一管理 图片 / 标注 / 待检，选一次四页共用）。\n\n" +
                        "检测到本机存在旧版分散目录：\n  · " + list +
                        "\n\n是否现在打开「迁移旧目录」向导？\n（只复制不删除旧目录，同名不同内容自动改名绝不覆盖；选「否」以后可随时点顶部「迁移旧目录」）",
                        "检测到旧版多目录结构",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (ans == DialogResult.Yes)
                    {
                        OpenMigrationWizard();
                    }
                    else
                    {
                        DatasetManager.SetLegacyPromptDismissed(true);
                        RefreshDatasetBar();
                    }
                }
            }
        }

        private void BuildSidebar()
        {
            _sidebar.Dock = DockStyle.Left;
            _sidebar.Width = SidebarW;
            _sidebar.BackColor = Ui.Sidebar;
            _sidebar.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                // 右侧 1px 发丝分隔线
                using (var pen = new Pen(Ui.Border))
                    g.DrawLine(pen, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height);
                // 品牌区与导航区、流程提示区、底部状态区的水平发丝分隔线
                using (var div = new Pen(Ui.Divider))
                {
                    g.DrawLine(div, 18, 86, _sidebar.Width - 19, 86);
                    g.DrawLine(div, 18, 286, _sidebar.Width - 19, 286);
                    int footLineY = Math.Max(512, _sidebar.Height - 86);
                    g.DrawLine(div, 18, footLineY, _sidebar.Width - 19, footLineY);
                }
                // 底部运行状态 6px 几何状态点
                int dotY = Math.Max(526, _sidebar.Height - 67);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var dot = new SolidBrush(AppEnv.HasPython ? Ui.Accent : Ui.Danger))
                    g.FillEllipse(dot, 20, dotY, 6, 6);
            };
            _sidebar.Resize += (s, e) =>
            {
                LayoutSidebar();
                _sidebar.Invalidate();
            };

            // 品牌区：左侧 3px NVIDIA 绿竖条 + 清晰双层标题
            _lblMark.BackColor = Ui.Accent;
            _sidebar.Controls.Add(_lblMark);

            _lblBrand.Text = "YOLO POC";
            _lblBrand.Font = Ui.Font(13.5F, FontStyle.Bold);
            _lblBrand.ForeColor = Ui.Text;
            _lblBrand.BackColor = Color.Transparent;
            _lblBrand.AutoSize = true;
            _sidebar.Controls.Add(_lblBrand);

            _lblBrandSub.Text = "光纤缺陷检测工作台";
            _lblBrandSub.Font = Ui.Font(8F);
            _lblBrandSub.ForeColor = Ui.Muted;
            _lblBrandSub.BackColor = Color.Transparent;
            _lblBrandSub.AutoSize = true;
            _sidebar.Controls.Add(_lblBrandSub);

            _nav = new NavItem[NavTitles.Length];
            for (int row = 0; row < NavOrder.Length; row++)
            {
                int idx = NavOrder[row];
                var item = new NavItem
                {
                    Title = NavTitles[idx],
                    Location = new Point(8, 102 + row * 44),
                    Size = new Size(SidebarW - 17, 38),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                };
                item.Click += (s, e) => ShowPage(idx);
                _nav[idx] = item;
                _sidebar.Controls.Add(item);
            }

            _lblGuideTitle.Text = "新手使用顺序";
            _lblGuideTitle.Font = Ui.Font(8F, FontStyle.Bold);
            _lblGuideTitle.ForeColor = Ui.TextSecondary;
            _lblGuideTitle.BackColor = Color.Transparent;
            _lblGuideTitle.AutoSize = true;
            _lblGuideTitle.Location = new Point(20, 300);
            _sidebar.Controls.Add(_lblGuideTitle);

            _lblGuide.Text =
                "0. 装好运行环境\r\n" +
                "顶部选 1 个数据集文件夹\r\n" +
                "1-2. 准备图片与标注\r\n" +
                "3. 训练产出 best.pt\r\n" +
                "4. 检测「待检/」并合并\r\n\r\n" +
                "详细图文见根目录\r\n《使用说明.md》";
            _lblGuide.Font = Ui.Font(7.8F);
            _lblGuide.ForeColor = Ui.Muted;
            _lblGuide.BackColor = Color.Transparent;
            _lblGuide.Location = new Point(20, 324);
            _lblGuide.Size = new Size(SidebarW - 34, 176);
            _sidebar.Controls.Add(_lblGuide);

            _lblFoot.Font = Ui.Font(7.5F);
            _lblFoot.BackColor = Color.Transparent;
            _lblFoot.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _lblFoot.Size = new Size(SidebarW - 46, 52);
            _lblFoot.Location = new Point(32, 0); // 在 LayoutSidebar 里按高度定位
            _lblFoot.AutoEllipsis = true;
            _sidebar.Controls.Add(_lblFoot);
            RefreshEnvFooter();
        }

        private void BuildDatasetBar()
        {
            _datasetBar.Dock = DockStyle.Top;
            _datasetBar.Height = DatasetBarH;
            _datasetBar.BackColor = Ui.Sidebar;
            _datasetBar.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                using (Pen pen = new Pen(Ui.Border))
                    g.DrawLine(pen, 0, _datasetBar.Height - 1, _datasetBar.Width, _datasetBar.Height - 1);
                Color strip = DatasetManager.IsRootReady ? Ui.Accent : Ui.Warning;
                using (SolidBrush sb = new SolidBrush(strip))
                    g.FillRectangle(sb, 0, 8, 3, Math.Max(8, _datasetBar.Height - 16));
            };
            _datasetBar.Resize += (s, e) => LayoutDatasetBar();

            _lblDsTag.Text = "数据集";
            _lblDsTag.Font = Ui.Font(8.5F, FontStyle.Bold);
            _lblDsTag.ForeColor = Ui.TextSecondary;
            _lblDsTag.BackColor = Color.Transparent;
            _lblDsTag.AutoSize = true;

            _lblDsPath.Font = Ui.Font(9F, FontStyle.Bold);
            _lblDsPath.ForeColor = Ui.Text;
            _lblDsPath.BackColor = Color.Transparent;
            _lblDsPath.AutoSize = false;
            _lblDsPath.AutoEllipsis = true;

            _lblDsCounts.Font = Ui.Font(8F);
            _lblDsCounts.ForeColor = Ui.Muted;
            _lblDsCounts.BackColor = Color.Transparent;
            _lblDsCounts.AutoSize = false;
            _lblDsCounts.AutoEllipsis = true;

            _btnDsPick.Text = "选择数据集";
            _btnDsPick.Size = new Size(92, 28);
            _btnDsPick.Font = Ui.Font(8.5F, FontStyle.Bold);
            _btnDsPick.Click += (s, e) => PromptSelectDataset();

            _btnDsMigrate.Kind = UiButtonKind.Secondary;
            _btnDsMigrate.Text = "迁移旧目录";
            _btnDsMigrate.Size = new Size(92, 28);
            _btnDsMigrate.Font = Ui.Font(8.5F);
            _btnDsMigrate.Click += (s, e) => OpenMigrationWizard();

            _btnDsOpen.Kind = UiButtonKind.Secondary;
            _btnDsOpen.Text = "打开目录";
            _btnDsOpen.Size = new Size(74, 28);
            _btnDsOpen.Font = Ui.Font(8.5F);
            _btnDsOpen.Click += (s, e) => OpenDatasetRootInExplorer();

            _btnDsRefresh.Kind = UiButtonKind.Secondary;
            _btnDsRefresh.Text = "刷新";
            _btnDsRefresh.Size = new Size(52, 28);
            _btnDsRefresh.Font = Ui.Font(8.5F);
            _btnDsRefresh.Click += (s, e) => RefreshDatasetBar();

            _datasetBar.Controls.Add(_lblDsTag);
            _datasetBar.Controls.Add(_lblDsPath);
            _datasetBar.Controls.Add(_lblDsCounts);
            _datasetBar.Controls.Add(_btnDsPick);
            _datasetBar.Controls.Add(_btnDsMigrate);
            _datasetBar.Controls.Add(_btnDsOpen);
            _datasetBar.Controls.Add(_btnDsRefresh);

            _tip.SetToolTip(_btnDsPick, "选择一个「数据集文件夹」（内含 图片 / 标注 / 待检 三个子目录），选一次四个页面全部自动同步。");
            _tip.SetToolTip(_btnDsMigrate, "将旧版分散的目录（标注-训练 / 标注-样品 / 标注-伪标签 / 标注-检测修正 等）一键复制到新数据集结构，只复制不删旧目录。");
            _tip.SetToolTip(_btnDsOpen, "在资源管理器中打开当前数据集文件夹，方便放入「图片」或「待检」新图。");
            _tip.SetToolTip(_btnDsRefresh, "重新统计当前数据集的 图片 / 标注 / 待检 数量。");

            LayoutDatasetBar();
        }

        private void LayoutDatasetBar()
        {
            if (_datasetBar == null || _datasetBar.ClientSize.Width <= 100) return;
            int w = _datasetBar.ClientSize.Width;
            int padR = 16;
            int gap = 8;
            int btnY = 9;

            int x = w - padR;
            x -= _btnDsRefresh.Width; _btnDsRefresh.Location = new Point(x, btnY);
            x -= gap + _btnDsOpen.Width; _btnDsOpen.Location = new Point(x, btnY);
            x -= gap + _btnDsMigrate.Width; _btnDsMigrate.Location = new Point(x, btnY);
            x -= gap + _btnDsPick.Width; _btnDsPick.Location = new Point(x, btnY);

            _lblDsTag.Location = new Point(14, 15);
            int textLeft = 64;
            int textW = Math.Max(80, x - 12 - textLeft);
            _lblDsPath.SetBounds(textLeft, 5, textW, 19);
            _lblDsCounts.SetBounds(textLeft, 25, textW, 16);
        }

        private void OnDatasetChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)RefreshDatasetBar); } catch { }
                return;
            }
            RefreshDatasetBar();
        }

        private void OnCountsInvalidated(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)RefreshDatasetBar); } catch { }
                return;
            }
            RefreshDatasetBar();
        }

        /// <summary>刷新顶部全局数据集路径、图片/标注/待检计数与按钮状态。</summary>
        public void RefreshDatasetBar()
        {
            if (IsDisposed) return;
            if (DatasetManager.IsRootReady)
            {
                DatasetCounts c = DatasetManager.GetCounts();
                _lblDsPath.Text = DatasetManager.Root;
                _lblDsPath.ForeColor = Ui.Text;
                _lblDsCounts.Text = string.Format(
                    "图片 {0} 张  ·  标注 {1} 个（人工 {2}）  ·  待检 {3} 张{4}",
                    c.ImageCount, c.LabelCount, c.ManualCount, c.PendingCount,
                    c.HasClassesFile ? "  ·  classes.txt ✓" : "");
                _lblDsCounts.ForeColor = Ui.AccentText;

                _btnDsPick.Text = "切换数据集";
                _btnDsPick.Kind = UiButtonKind.Secondary;
                _btnDsPick.Font = Ui.Font(8.5F);
                _btnDsOpen.Enabled = true;

                string tipText = string.Format(
                    "当前数据集：{0}\n· 图片：{1}\n· 标注：{2}\n· 待检：{3}",
                    DatasetManager.Root, DatasetManager.ImagesDir, DatasetManager.LabelsDir, DatasetManager.PendingDir);
                _tip.SetToolTip(_lblDsPath, tipText);
                _tip.SetToolTip(_lblDsCounts, tipText);
            }
            else
            {
                _lblDsPath.Text = "尚未设置数据集文件夹（选一次，四个页面全部共用）";
                _lblDsPath.ForeColor = Ui.Warning;
                _lblDsCounts.Text = "点右侧「选择数据集」新建/选定目录；若已有旧版分散目录可点「迁移旧目录」一键安全复制";
                _lblDsCounts.ForeColor = Ui.Muted;

                _btnDsPick.Text = "选择数据集";
                _btnDsPick.Kind = UiButtonKind.Primary;
                _btnDsPick.Font = Ui.Font(8.5F, FontStyle.Bold);
                _btnDsOpen.Enabled = false;

                _tip.SetToolTip(_lblDsPath, "尚未设置数据集文件夹：点击右侧「选择数据集」或「迁移旧目录」。");
                _tip.SetToolTip(_lblDsCounts, "统一数据集包含三个子目录：图片 / 标注 / 待检，软件内部工作区自动隐藏。");
            }
            _datasetBar.Invalidate();
        }

        /// <summary>打开全局数据集文件夹选择框（带误选子目录与旧多目录智能防呆）。</summary>
        public void PromptSelectDataset()
        {
            TrainerForm trainer = _pages[1] as TrainerForm;
            if (trainer != null && !trainer.IsDisposed && trainer.IsTraining)
            {
                DialogResult ans = MessageBox.Show(
                    this,
                    "当前正在训练模型，现在切换全局数据集不会中断本次训练，训练页将在本轮结束后生效。仍要切换吗？",
                    "正在训练中",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Information);
                if (ans != DialogResult.OK) return;
            }

            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择或新建「数据集文件夹」（将统一管理 图片 / 标注 / 待检 三个子目录）";
                dlg.ShowNewFolderButton = true;
                if (DatasetManager.IsRootReady)
                    dlg.SelectedPath = DatasetManager.Root;
                else
                {
                    try
                    {
                        DirectoryInfo parent = Directory.GetParent(AppEnv.Root);
                        if (parent != null && Directory.Exists(parent.FullName))
                            dlg.SelectedPath = parent.FullName;
                    }
                    catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string chosen = DatasetManager.NormalizeDir(dlg.SelectedPath);
                if (string.IsNullOrEmpty(chosen)) return;

                // 防呆 1：误选了「图片 / 标注 / 待检」子目录
                string parentRoot;
                if (DatasetManager.LooksLikeStandardSubfolder(chosen, out parentRoot))
                {
                    DialogResult useParent = MessageBox.Show(
                        this,
                        "你选中的是子目录「" + Path.GetFileName(chosen) + "」，它的上级目录已经是标准数据集文件夹：\n" +
                        parentRoot + "\n\n是否改用上级目录作为数据集文件夹？（推荐点「是」）",
                        "建议使用上级数据集文件夹",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);
                    if (useParent == DialogResult.Cancel) return;
                    if (useParent == DialogResult.Yes) chosen = parentRoot;
                }

                // 防呆 2：选中了旧版分散目录的父目录
                if (!DatasetManager.LooksLikeStandardDatasetRoot(chosen) &&
                    DatasetMigrationEngine.LooksLikeLegacyParentDir(chosen))
                {
                    DialogResult mig = MessageBox.Show(
                        this,
                        "检测到该目录内包含旧版分散目录（如 标注-训练 / 标注-样品 / 标注-检测修正 等）。\n\n" +
                        "· 点「是」：打开「迁移旧目录」向导，安全复制到干净的新数据集文件夹（推荐）\n" +
                        "· 点「否」：仍在此目录内建立 图片 / 标注 / 待检 子目录\n" +
                        "· 点「取消」：不做任何改动",
                        "检测到旧版多目录结构",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);
                    if (mig == DialogResult.Cancel) return;
                    if (mig == DialogResult.Yes)
                    {
                        OpenMigrationWizard(chosen);
                        return;
                    }
                }
                else if (!DatasetManager.LooksLikeStandardDatasetRoot(chosen) &&
                         DatasetManager.DirectoryHasAnyEntries(chosen))
                {
                    // 防呆 3：非空普通目录确认后再创建三个子目录
                    DialogResult confirm = MessageBox.Show(
                        this,
                        "所选目录内已有其他文件，且尚未包含「图片 / 标注 / 待检」三个子目录：\n" + chosen +
                        "\n\n要在其中自动建立「图片」「标注」「待检」三个子目录并设为当前数据集吗？（不会删除任何现有文件）",
                        "确认创建数据集子目录",
                        MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Question);
                    if (confirm != DialogResult.OK) return;
                }

                try
                {
                    DatasetManager.SetRoot(chosen, true);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "设置数据集文件夹失败：" + ex.Message, "错误",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        /// <summary>打开旧版多目录一键迁移向导（只复制不删旧目录）。</summary>
        public void OpenMigrationWizard(string hintParentDir = null)
        {
            LegacyDetectionResult detected = DatasetMigrationEngine.DetectLegacy(hintParentDir);
            using (DatasetMigrationDialog dlg = new DatasetMigrationDialog(detected))
            {
                dlg.ShowDialog(this);
            }
            RefreshDatasetBar();
        }

        private void OpenDatasetRootInExplorer()
        {
            if (!DatasetManager.IsRootReady) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + DatasetManager.Root + "\"")
                {
                    UseShellExecute = true,
                });
            }
            catch { }
        }

        private void RefreshEnvFooter()
        {
            bool ok = AppEnv.HasPython;
            _lblFoot.Text = ok ? "运行环境就绪\r\n" + AppEnv.Root : "未配置运行环境\r\n先点「0. 运行环境」安装";
            _lblFoot.ForeColor = ok ? Ui.Muted : Ui.Danger;
            _sidebar.Invalidate();
        }

        private void LayoutSidebar()
        {
            _lblMark.SetBounds(20, 24, 3, 36);
            _lblBrand.Location = new Point(33, 21);
            _lblBrandSub.Location = new Point(34, 47);
            _lblFoot.Location = new Point(32, Math.Max(522, _sidebar.Height - 72));
            _lblFoot.Size = new Size(SidebarW - 46, 52);
        }

        private void BuildContent()
        {
            _content.Dock = DockStyle.Fill;
            _content.BackColor = Ui.Bg;
        }

        private Form CreatePage(int index)
        {
            switch (index)
            {
                case 0: return new DetectForm();
                case 1: return new TrainerForm();
                case 2: return new DatasetPage();
                default:
                    var env = new EnvForm();
                    env.ApplyHostedMode();
                    return env;
            }
        }

        private void ShowPage(int index)
        {
            if (index == _current) return;
            Form page = _pages[index];
            if (page == null)
            {
                page = CreatePage(index);
                page.TopLevel = false;
                page.FormBorderStyle = FormBorderStyle.None;
                page.StartPosition = FormStartPosition.Manual;
                page.Location = new Point(0, 0);
                page.MinimumSize = Size.Empty;
                page.MaximumSize = Size.Empty;
                page.Dock = DockStyle.Fill;
                _content.Controls.Add(page);
                _pages[index] = page;
            }

            _content.SuspendLayout();
            for (int i = 0; i < _pages.Length; i++)
            {
                Form p = _pages[i];
                if (p == null || p.IsDisposed) continue;
                if (i == index) { p.Show(); p.BringToFront(); }
                else p.Hide();
            }
            _content.ResumeLayout();

            _current = index;
            for (int i = 0; i < _nav.Length; i++) _nav[i].Active = i == index;
            RefreshEnvFooter();
            RefreshDatasetBar();
        }

        /// <summary>切换到「3. 训练模型」页并自动填入训练图片与标注目录。</summary>
        public void NavigateToTrainer(string imagesDir, string labelsDir)
        {
            TrainerForm.SaveDatasetDirsToSettings(imagesDir, labelsDir);
            bool existed = _pages[1] != null && !_pages[1].IsDisposed;
            ShowPage(1);
            TrainerForm trainer = _pages[1] as TrainerForm;
            if (trainer != null && !trainer.IsDisposed)
            {
                trainer.ApplyDatasetDirs(imagesDir, labelsDir, existed);
            }
        }

        private void OnMainClosing(object sender, FormClosingEventArgs e)
        {
            // 先关训练页：若正在训练会弹确认，用户取消则整个窗口都不关
            Form trainer = _pages[1];
            if (trainer != null && !trainer.IsDisposed)
            {
                trainer.Close();
                if (!trainer.IsDisposed)
                {
                    e.Cancel = true;
                    return;
                }
            }
            for (int i = 0; i < _pages.Length; i++)
            {
                Form p = _pages[i];
                if (p == null || i == 1 || p.IsDisposed) continue;
                try { p.Close(); } catch { }
            }
        }
    }

    /// <summary>左侧 Fluent 几何导航项：内缩胶囊态 + 激活时左侧 3px NVIDIA 绿竖条 + 高对比加粗文字。</summary>
    internal class NavItem : Control
    {
        public string Title { get; set; }
        private bool _active;
        private bool _hover;
        private readonly Font _fontNormal = Ui.Font(9.5F);
        private readonly Font _fontActive = Ui.Font(9.5F, FontStyle.Bold);

        public bool Active
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        public NavItem()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Sidebar;
            Cursor = Cursors.Hand;
            Height = 38;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _fontNormal.Dispose();
                _fontActive.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Sidebar);
            if (Width <= 2 || Height <= 2) return;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (_active)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Ui.RoundRect(r, Ui.RadiusControl))
                using (SolidBrush b = new SolidBrush(Ui.Surface))
                using (Pen border = new Pen(Ui.Border, 1f))
                {
                    g.FillPath(b, path);
                    g.DrawPath(border, path);
                }
                g.SmoothingMode = SmoothingMode.None;
                using (SolidBrush accent = new SolidBrush(Ui.Accent))
                    g.FillRectangle(accent, 3, 9, 3, Math.Max(4, Height - 18));
            }
            else if (_hover)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Ui.RoundRect(r, Ui.RadiusControl))
                using (SolidBrush b = new SolidBrush(Ui.Card))
                {
                    g.FillPath(b, path);
                }
            }

            Rectangle tr = new Rectangle(18, 0, Math.Max(1, Width - 26), Height);
            Color fore = _active ? Ui.Text : (_hover ? Ui.TextSecondary : Ui.Muted);
            TextRenderer.DrawText(g, Title ?? "", _active ? _fontActive : _fontNormal,
                tr, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
