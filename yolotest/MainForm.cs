using System;
using System.Drawing;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// YOLO POC 工作台主窗口：左侧导航（检测 / 训练 / 数据集·伪标签 / 环境），
    /// 右侧承载各页面（页面本身仍是独立的 Form，以非顶级子窗口方式嵌入）。
    /// </summary>
    public class MainForm : Form
    {
        private const int SidebarW = 188;

        private readonly Panel _sidebar = new Panel();
        private readonly Panel _content = new Panel();
        private readonly Label _lblMark = new Label();
        private readonly Label _lblBrand = new Label();
        private readonly Label _lblBrandSub = new Label();
        private readonly Label _lblFoot = new Label();
        private NavItem[] _nav;
        private readonly Form[] _pages = new Form[4];
        private int _current = -1;

        private static readonly string[] NavTitles = { "缺陷检测", "模型训练", "数据集 / 伪标签", "运行环境" };

        public MainForm()
        {
            Text = "YOLO POC 工作台";
            BackColor = Ui.Bg;
            Font = Ui.Font(9F);
            ClientSize = new Size(1240, 840);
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
            _sidebar.BackColor = Ui.Card;
            _sidebar.Paint += (s, e) =>
            {
                // 右侧 1px 发丝分隔线
                using (var pen = new Pen(Ui.Border))
                    e.Graphics.DrawLine(pen, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height);
            };
            _sidebar.Resize += (s, e) => LayoutSidebar();

            // 品牌区：左侧一小段 2px 竖线 + 两行文字
            _lblMark.BackColor = Ui.Text;
            _sidebar.Controls.Add(_lblMark);

            _lblBrand.Text = "YOLO POC";
            _lblBrand.Font = Ui.Font(13F, FontStyle.Bold);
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
            for (int i = 0; i < NavTitles.Length; i++)
            {
                int idx = i;
                var item = new NavItem
                {
                    Title = NavTitles[i],
                    Location = new Point(0, 108 + i * 44),
                    Size = new Size(SidebarW - 1, 42),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                };
                item.Click += (s, e) => ShowPage(idx);
                _nav[i] = item;
                _sidebar.Controls.Add(item);
            }

            _lblFoot.Text = AppEnv.HasPython ? "Python 就绪\r\n" + AppEnv.Root : "未找到 Python\r\n点「运行环境」检查安装";
            _lblFoot.Font = Ui.Font(7.5F);
            _lblFoot.ForeColor = AppEnv.HasPython ? Ui.Muted : Ui.Danger;
            _lblFoot.BackColor = Color.Transparent;
            _lblFoot.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _lblFoot.Size = new Size(SidebarW - 32, 44);
            _lblFoot.Location = new Point(20, 0); // 在 LayoutSidebar 里按高度定位
            _lblFoot.AutoEllipsis = true;
            _sidebar.Controls.Add(_lblFoot);
        }

        private void LayoutSidebar()
        {
            _lblMark.SetBounds(20, 26, 2, 34);
            _lblBrand.Location = new Point(32, 22);
            _lblBrandSub.Location = new Point(33, 48);
            _lblFoot.Location = new Point(20, Math.Max(0, _sidebar.Height - 74));
            _lblFoot.Size = new Size(SidebarW - 32, 52);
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

    /// <summary>左侧导航项：激活时白底 + 左侧 2px 黑竖线 + 加粗，悬停浅灰。</summary>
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
            BackColor = Ui.Card;
            Cursor = Cursors.Hand;
            Height = 42;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Card);
            if (_active)
            {
                using (var b = new SolidBrush(Ui.Surface))
                    g.FillRectangle(b, 0, 0, Width, Height);
                using (var b = new SolidBrush(Ui.Text))
                    g.FillRectangle(b, 0, 10, 2, Height - 20);
            }
            else if (_hover)
            {
                using (var b = new SolidBrush(Ui.Surface))
                    g.FillRectangle(b, 0, 0, Width, Height);
            }

            Rectangle tr = new Rectangle(26, 0, Width - 34, Height);
            TextRenderer.DrawText(g, Title ?? "", _active ? _fontActive : _fontNormal,
                tr, _active ? Ui.Text : Ui.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
