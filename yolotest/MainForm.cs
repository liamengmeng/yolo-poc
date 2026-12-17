using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// YOLO POC 工作台主窗口：左侧导航（检测 / 训练 / 数据集·伪标签 / 环境），
    /// 右侧承载各页面（页面本身仍是独立的 Form，以非顶级子窗口方式嵌入）。
    /// </summary>
    public class MainForm : Form
    {
        private const int SidebarW = 204;

        private readonly Panel _sidebar = new Panel();
        private readonly Panel _content = new Panel();
        private readonly Label _lblMark = new Label();
        private readonly Label _lblBrand = new Label();
        private readonly Label _lblBrandSub = new Label();
        private readonly Label _lblGuideTitle = new Label();
        private readonly Label _lblGuide = new Label();
        private readonly Label _lblFoot = new Label();
        private NavItem[] _nav;
        private readonly Form[] _pages = new Form[4];
        private int _current = -1;

        // _pages 索引保持不变：0=缺陷检测, 1=模型训练, 2=数据集/伪标签, 3=运行环境
        // 左侧导航按新手操作顺序从上到下编号展示：0 运行环境 → 1-2 准备与标注 → 3 训练模型 → 4 缺陷检测
        private static readonly string[] NavTitles = { "4. 缺陷检测", "3. 训练模型", "1-2. 准备与标注", "0. 运行环境" };
        private static readonly int[] NavOrder = { 3, 2, 1, 0 };

        public MainForm()
        {
            Text = "YOLO POC 工作台";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            ClientSize = new Size(1260, 840);
            MinimumSize = new Size(1120, 780);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            BuildSidebar();
            BuildContent();

            Controls.Add(_content);
            Controls.Add(_sidebar);
            _content.BringToFront();

            Shown += (s, e) => { if (_current < 0) ShowPage(0); };
            FormClosing += OnMainClosing;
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
                "1. 准备原始图片\r\n" +
                "2. 标注缺陷（画框定类）\r\n" +
                "3. 训练产出 best.pt\r\n" +
                "4. 用模型检测新图\r\n\r\n" +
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
