using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoloTrainer
{
    /// <summary>
    /// 界面配色与绘制工具：极简几何风（Microsoft Fluent / Apple / NVIDIA 气质）
    /// 浅灰画布 + 纯白直角面板 + 1px 发丝边框 + 黑白文字，仅用 NVIDIA 绿做少量点缀。
    /// </summary>
    internal static class Ui
    {
        // 画布与表面
        public static readonly Color Bg = Color.FromArgb(245, 245, 247);         // #F5F5F7
        public static readonly Color Card = Color.White;                        // #FFFFFF
        public static readonly Color Surface = Color.FromArgb(250, 250, 251);   // #FAFAFB 次级表面
        public static readonly Color Border = Color.FromArgb(226, 228, 232);    // #E2E4E8 发丝线
        public static readonly Color BorderStrong = Color.FromArgb(204, 207, 212); // #CCCFD4

        // 文字
        public static readonly Color Text = Color.FromArgb(17, 18, 20);         // #111214
        public static readonly Color Muted = Color.FromArgb(110, 114, 120);     // #6E7278

        // 点缀：NVIDIA 绿，只在进度、选中、焦点、硬件提示上出现
        public static readonly Color Accent = Color.FromArgb(118, 185, 0);      // #76B900
        public static readonly Color AccentHover = Color.FromArgb(94, 148, 0);  // #5E9400
        public static readonly Color AccentSoft = Color.FromArgb(238, 246, 221); // #EEF6DD
        public static readonly Color Danger = Color.FromArgb(196, 58, 51);      // #C43A33
        public static readonly Color RowAlt = Color.FromArgb(250, 250, 251);    // #FAFAFB

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        /// <summary>圆角矩形路径（极简风里 radius 通常传 0~2）</summary>
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            int x = r.X, y = r.Y, w = r.Width - 1, h = r.Height - 1;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>直角白色面板：1px 发丝边框 + 左上角一段 2px 黑线做几何锚点</summary>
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
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Ui.Card))
                e.Graphics.FillRectangle(b, r);
            using (Pen pen = new Pen(Ui.Border))
                e.Graphics.DrawRectangle(pen, r);
            // 左上角的短黑线：极简几何的秩序感，也替代原来的圆角/阴影
            using (Pen accent = new Pen(Ui.Text, 2f))
                e.Graphics.DrawLine(accent, 0, 0, Math.Min(28, Width - 1), 0);
            base.OnPaint(e);
        }
    }

    internal enum UiButtonKind { Primary, Secondary, Danger }

    /// <summary>几何按钮：主按钮纯黑实心，次按钮白底发丝描边，全部直角（2px 微圆）</summary>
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
            BackColor = Ui.Card;
            ForeColor = Ui.Text;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { _down = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _down = false; Invalidate(); base.OnMouseUp(mevent); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Card);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            Color back, fore, border;
            if (!Enabled)
            {
                back = Kind == UiButtonKind.Primary ? Color.FromArgb(233, 234, 237) : Ui.Surface;
                fore = Color.FromArgb(163, 166, 171);
                border = Ui.Border;
            }
            else if (Kind == UiButtonKind.Primary)
            {
                back = _down ? Color.Black : (_hover ? Color.FromArgb(38, 40, 43) : Ui.Text);
                fore = Color.White;
                border = back;
            }
            else if (Kind == UiButtonKind.Danger)
            {
                back = _hover ? Color.FromArgb(251, 242, 241) : Ui.Card;
                fore = Ui.Danger;
                border = _hover ? Color.FromArgb(214, 150, 144) : Color.FromArgb(229, 200, 197);
            }
            else
            {
                back = _hover ? Ui.Bg : Ui.Card;
                fore = Ui.Text;
                border = _hover ? Ui.BorderStrong : Ui.Border;
            }

            using (GraphicsPath p = Ui.RoundRect(r, 2))
            using (SolidBrush b = new SolidBrush(back))
            using (Pen pen = new Pen(border))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
                TextRenderer.DrawText(e.Graphics, Text, Font, r, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>直角输入框：内部嵌一个无边框 TextBox，聚焦时边框变黑</summary>
    internal class UiTextBox : UserControl
    {
        private readonly TextBox _tb;
        private bool _focused;

        public override string Text { get { return _tb.Text; } set { _tb.Text = value; } }

        public bool ReadOnly
        {
            get { return _tb.ReadOnly; }
            set { _tb.ReadOnly = value; _tb.BackColor = value ? Ui.Surface : Ui.Card; }
        }

        public UiTextBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Card;
            Height = 28;
            _tb = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Ui.Surface,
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
                _tb.Location = new Point(10, (Height - _tb.Height) / 2);
                _tb.Width = Math.Max(20, Width - 20);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Card);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(_tb.BackColor))
                e.Graphics.FillRectangle(b, r);
            using (Pen pen = new Pen(_focused ? Ui.Text : Ui.Border))
            {
                e.Graphics.DrawRectangle(pen, r);
                if (_focused) e.Graphics.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            }
        }
    }

    /// <summary>几何进度条：直角细条，NVIDIA 绿填充</summary>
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
            Height = 6;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(232, 233, 236)))
                e.Graphics.FillRectangle(b, r);

            float ratio = _max <= _min ? 0 : (float)(_val - _min) / (_max - _min);
            if (ratio <= 0) return;
            int w = Math.Max(2, (int)((Width - 1) * ratio));
            using (SolidBrush fb = new SolidBrush(Ui.Accent))
                e.Graphics.FillRectangle(fb, new Rectangle(0, 0, Math.Min(w, Width - 1), Height - 1));
        }
    }

    /// <summary>极简表格：白底、细线表头、无隔行、绿灰选中</summary>
    internal class UiListView : ListView
    {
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

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Ui.Surface))
                e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Ui.Font(8f, FontStyle.Bold), tr,
                Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (Pen p = new Pen(Ui.Border))
            {
                e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.X, e.Bounds.Top);
            }
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            Color back = e.Item.Selected ? Ui.AccentSoft : Ui.Card;
            using (SolidBrush b = new SolidBrush(back))
                e.Graphics.FillRectangle(b, e.Bounds);
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            Color fore = e.Item.Selected ? Ui.Text : Ui.Text;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, tr, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
