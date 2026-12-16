using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 统一视觉设计 Token 与基础绘制控件：简约几何 + Microsoft Fluent + Apple HIG + NVIDIA 深色风格。
    /// 四层深灰石墨表面层次 + 1px 发丝边框 + 高对比文字层级，仅用 NVIDIA 绿（#76B900）做克制焦点点缀。
    /// </summary>
    internal static class Ui
    {
        // ---- 四层深灰石墨表面 ----
        public static readonly Color Bg = Color.FromArgb(15, 17, 21);             // #0F1115 画布底色
        public static readonly Color Sidebar = Color.FromArgb(19, 22, 27);        // #13161B 左侧导航栏
        public static readonly Color Card = Color.FromArgb(23, 26, 33);           // #171A21 卡片面板
        public static readonly Color Surface = Color.FromArgb(30, 34, 43);        // #1E222B 次级抬升表面 / 表头 / 次按钮
        public static readonly Color SurfaceHover = Color.FromArgb(38, 43, 54);   // #262B36 悬停态表面
        public static readonly Color InputBg = Color.FromArgb(18, 20, 26);        // #12141A 凹陷输入框 / 下拉框 / 日志区
        public static readonly Color ViewerBg = Color.FromArgb(10, 12, 15);       // #0A0C0F 暗场光学图像视口

        // ---- 发丝边框与分隔线 ----
        public static readonly Color Border = Color.FromArgb(38, 43, 53);         // #262B35 1px 发丝边框
        public static readonly Color BorderStrong = Color.FromArgb(55, 62, 76);   // #373E4C 悬停 / 聚焦边框
        public static readonly Color Divider = Color.FromArgb(32, 36, 45);        // #20242D 内部细分隔线
        public static readonly Color TopHighlight = Color.FromArgb(16, 255, 255, 255); // Fluent 顶部 1px 微光

        // ---- 文字层级（暗底高对比 HIG 规范）----
        public static readonly Color Text = Color.FromArgb(242, 244, 247);        // #F2F4F7 主文字
        public static readonly Color TextSecondary = Color.FromArgb(180, 188, 200); // #B4BCC8 次级正文
        public static readonly Color Muted = Color.FromArgb(133, 142, 158);       // #858E9E 辅助说明 / 标签
        public static readonly Color DisabledText = Color.FromArgb(85, 93, 107);  // #555D6B 禁用态文字
        public static readonly Color OnAccent = Color.FromArgb(11, 13, 15);       // #0B0D0F 绿底深墨字（WCAG AAA 8.4:1）

        // ---- 克制点缀：NVIDIA 绿与语义色 ----
        public static readonly Color Accent = Color.FromArgb(118, 185, 0);        // #76B900 NVIDIA 绿
        public static readonly Color AccentHover = Color.FromArgb(134, 206, 8);   // #86CE08 主按钮悬停
        public static readonly Color AccentDown = Color.FromArgb(98, 156, 0);     // #629C00 主按钮按下
        public static readonly Color AccentSoft = Color.FromArgb(28, 42, 16);     // #1C2A10 暗绿选中底色
        public static readonly Color AccentBorder = Color.FromArgb(62, 98, 14);   // #3E620E 暗绿细边
        public static readonly Color Danger = Color.FromArgb(232, 85, 78);        // #E8554E 暗底告警红
        public static readonly Color DangerSoft = Color.FromArgb(48, 24, 26);     // #30181A 危险按钮悬停底
        public static readonly Color DangerBorder = Color.FromArgb(118, 46, 44);  // #762E2C 危险按钮边框
        public static readonly Color Warning = Color.FromArgb(235, 168, 52);      // #EBA834 琥珀警告色
        public static readonly Color RowAlt = Color.FromArgb(26, 30, 38);         // #1A1E26 极轻表格隔行

        // ---- 几何圆角与 8px 网格间距 Token ----
        public const int RadiusCard = 4;
        public const int RadiusControl = 3;
        public const int PagePad = 24;
        public const int CardGap = 12;
        public const int CardPad = 20;
        public const int SpaceSm = 8;

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        public static Font MonoFont(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Consolas", size, style, GraphicsUnit.Point);
        }

        /// <summary>统一设置原生输入控件（ComboBox / NumericUpDown / TextBox）的深色主题配色。</summary>
        public static void StyleInput(Control control)
        {
            if (control == null) return;
            control.BackColor = InputBg;
            control.ForeColor = Text;
        }

        /// <summary>圆角矩形路径（遵循几何圆角 Token：卡片 4px、控件 3px）。</summary>
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0)
            {
                return p;
            }
            if (radius <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1)
            {
                p.AddRectangle(r);
                return p;
            }
            int x = r.X, y = r.Y, w = r.Width, h = r.Height;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>深色几何面板：4px 轻圆角 + 1px 发丝边框 + Fluent 1px 顶部微光 + 左上角 2px NVIDIA 绿锚点线。</summary>
    internal class UiCard : Panel
    {
        public UiCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            if (Width <= 2 || Height <= 2)
            {
                base.OnPaint(e);
                return;
            }

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Ui.RoundRect(r, Ui.RadiusCard))
            using (SolidBrush bg = new SolidBrush(Ui.Card))
            using (Pen borderPen = new Pen(Ui.Border, 1f))
            {
                g.FillPath(bg, path);
                g.DrawPath(borderPen, path);
            }

            // Fluent 顶部 1px 极淡微光，增强深色面板的层次感
            g.SmoothingMode = SmoothingMode.None;
            int inset = Ui.RadiusCard;
            if (Width - inset * 2 > 2)
            {
                using (Pen sheen = new Pen(Ui.TopHighlight, 1f))
                    g.DrawLine(sheen, inset, 1, Width - 1 - inset, 1);
            }

            // 左上角克制的 2px NVIDIA 绿几何锚点线
            int anchorW = Math.Min(32, Math.Max(0, Width - inset * 2));
            if (anchorW > 0)
            {
                using (SolidBrush ab = new SolidBrush(Ui.Accent))
                    g.FillRectangle(ab, inset, 0, anchorW, 2);
            }

            base.OnPaint(e);
        }
    }

    internal enum UiButtonKind { Primary, Secondary, Danger }

    /// <summary>几何按钮：Primary 为 NVIDIA 绿实心 + 深墨字，Secondary 为深灰次级表面 + 发丝描边，3px 圆角。</summary>
    internal class UiButton : Button
    {
        public UiButtonKind Kind { get; set; }
        private bool _hover, _down;

        public UiButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = Ui.Font(9f);
            BackColor = Ui.Surface;
            ForeColor = Ui.Text;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { _down = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _down = false; Invalidate(); base.OnMouseUp(mevent); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Card);
            if (Width <= 2 || Height <= 2) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            Color back, fore, border;
            if (!Enabled)
            {
                back = Ui.Surface;
                fore = Ui.DisabledText;
                border = Ui.Divider;
            }
            else if (Kind == UiButtonKind.Primary)
            {
                back = _down ? Ui.AccentDown : (_hover ? Ui.AccentHover : Ui.Accent);
                fore = Ui.OnAccent;
                border = back;
            }
            else if (Kind == UiButtonKind.Danger)
            {
                back = _down ? Color.FromArgb(62, 26, 28) : (_hover ? Ui.DangerSoft : Ui.Surface);
                fore = Ui.Danger;
                border = _hover ? Ui.Danger : Ui.DangerBorder;
            }
            else
            {
                back = _down ? Ui.InputBg : (_hover ? Ui.SurfaceHover : Ui.Surface);
                fore = Ui.Text;
                border = _hover ? Ui.BorderStrong : Ui.Border;
            }

            using (GraphicsPath p = Ui.RoundRect(r, Ui.RadiusControl))
            using (SolidBrush b = new SolidBrush(back))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
                TextRenderer.DrawText(g, Text, Font, r, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>凹陷深色输入框：3px 轻圆角 + 发丝边框，聚焦时底部呈现 Fluent 风格 2px NVIDIA 绿提示条。</summary>
    internal class UiTextBox : UserControl
    {
        private readonly TextBox _tb;
        private bool _focused;

        public override string Text { get { return _tb.Text; } set { _tb.Text = value; } }

        public bool ReadOnly
        {
            get { return _tb.ReadOnly; }
            set
            {
                _tb.ReadOnly = value;
                // WinForms 在 ReadOnly=true 后会重置为系统浅灰底，必须在之后重新写回深色底
                _tb.BackColor = Ui.InputBg;
                _tb.ForeColor = value ? Ui.TextSecondary : Ui.Text;
                Invalidate();
            }
        }

        public UiTextBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.InputBg;
            Height = 30;
            _tb = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.Text,
                Font = Ui.Font(9f),
            };
            _tb.GotFocus += (s, e) => { _focused = true; Invalidate(); };
            _tb.LostFocus += (s, e) => { _focused = false; Invalidate(); };
            Controls.Add(_tb);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_tb != null)
            {
                _tb.Location = new Point(10, Math.Max(2, (Height - _tb.Height) / 2));
                _tb.Width = Math.Max(20, Width - 20);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Card);
            if (Width <= 2 || Height <= 2) return;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Ui.RoundRect(r, Ui.RadiusControl))
            using (SolidBrush b = new SolidBrush(_tb.BackColor))
            using (Pen pen = new Pen(_focused ? Ui.BorderStrong : Ui.Border, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            if (_focused && Width > 6)
            {
                g.SmoothingMode = SmoothingMode.None;
                using (SolidBrush ab = new SolidBrush(Ui.Accent))
                    g.FillRectangle(ab, 2, Height - 2, Width - 4, 2);
            }
        }
    }

    /// <summary>几何进度条：深色凹槽 + 3px 圆角 + NVIDIA 绿进度填充。</summary>
    internal class UiProgressBar : Control
    {
        private int _min = 0, _max = 100, _val = 0;

        public int Minimum { get { return _min; } set { _min = value; Invalidate(); } }
        public int Maximum { get { return _max; } set { _max = Math.Max(1, value); Invalidate(); } }
        public int Value
        {
            get { return _val; }
            set { _val = Math.Max(_min, Math.Min(_max, value)); Invalidate(); }
        }

        public UiProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 8;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            if (Width <= 2 || Height <= 2) return;

            int radius = Math.Min(Ui.RadiusControl, Math.Max(1, Height / 2));
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath tp = Ui.RoundRect(r, radius))
            using (SolidBrush tb = new SolidBrush(Ui.InputBg))
            using (Pen borderPen = new Pen(Ui.Border, 1f))
            {
                g.FillPath(tb, tp);
                g.DrawPath(borderPen, tp);
            }

            float ratio = _max <= _min ? 0f : (float)(_val - _min) / (_max - _min);
            if (ratio <= 0f) return;

            int fillW = Math.Max(4, (int)((Width - 1) * ratio));
            Rectangle fr = new Rectangle(0, 0, Math.Min(fillW, Width - 1), Height - 1);
            using (GraphicsPath fp = Ui.RoundRect(fr, radius))
            using (SolidBrush fb = new SolidBrush(Ui.Accent))
            {
                g.FillPath(fb, fp);
            }
        }
    }

    /// <summary>深色指标表格：缓存表头字体防止 GDI 泄漏，选中态采用暗绿底 + 左侧 3px NVIDIA 绿指示条。</summary>
    internal class UiListView : ListView
    {
        private readonly Font _headerFont = Ui.Font(8f, FontStyle.Bold);

        public UiListView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            OwnerDraw = true;
            FullRowSelect = true;
            GridLines = false;
            BorderStyle = BorderStyle.None;
            BackColor = Ui.Card;
            ForeColor = Ui.Text;
            Font = Ui.Font(9f);
            View = View.Details;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            HideSelection = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _headerFont.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Ui.Surface))
                e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle tr = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, _headerFont, tr,
                Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (Pen bottomPen = new Pen(Ui.Border))
                e.Graphics.DrawLine(bottomPen, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            if (e.ColumnIndex > 0)
            {
                using (Pen divPen = new Pen(Ui.Divider))
                    e.Graphics.DrawLine(divPen, e.Bounds.X, e.Bounds.Top + 4, e.Bounds.X, e.Bounds.Bottom - 5);
            }
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            Color back = e.Item.Selected ? Ui.AccentSoft : ((e.ItemIndex % 2 == 1) ? Ui.RowAlt : Ui.Card);
            using (SolidBrush b = new SolidBrush(back))
                e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Item.Selected)
            {
                using (SolidBrush ab = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(ab, e.Bounds.X, e.Bounds.Y + 2, 3, Math.Max(1, e.Bounds.Height - 4));
            }
            using (Pen p = new Pen(Ui.Divider))
                e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            int leftPad = e.ColumnIndex == 0 ? 10 : 8;
            Rectangle tr = new Rectangle(e.Bounds.X + leftPad, e.Bounds.Y, Math.Max(1, e.Bounds.Width - leftPad - 4), e.Bounds.Height);
            Color fore = (e.Item.Selected || e.ColumnIndex == 0) ? Ui.Text : Ui.TextSecondary;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, tr, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
