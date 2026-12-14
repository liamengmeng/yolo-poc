using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoloTrainer
{
    /// <summary>界面配色与绘制工具：统一的浅色卡片风格</summary>
    internal static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(242, 245, 249);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(226, 232, 240);
        public static readonly Color Text = Color.FromArgb(27, 36, 48);
        public static readonly Color Muted = Color.FromArgb(107, 118, 134);
        public static readonly Color Accent = Color.FromArgb(47, 107, 255);
        public static readonly Color AccentHover = Color.FromArgb(31, 90, 232);
        public static readonly Color AccentSoft = Color.FromArgb(234, 241, 255);
        public static readonly Color Danger = Color.FromArgb(220, 38, 38);
        public static readonly Color RowAlt = Color.FromArgb(249, 251, 253);

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) d = 1;
            int x = r.X, y = r.Y, w = r.Width - 1, h = r.Height - 1;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>白色圆角卡片容器</summary>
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.RoundRect(r, 10))
            using (SolidBrush b = new SolidBrush(Ui.Card))
            using (Pen pen = new Pen(Ui.Border))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
            }
            base.OnPaint(e);
        }
    }

    internal enum UiButtonKind { Primary, Secondary, Danger }

    /// <summary>扁平化按钮：主按钮实心蓝，次按钮白底描边，带悬停反馈</summary>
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
            // 先铺父容器底色，否则圆角之外的区域会残留双缓冲黑底
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Card);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            Color back, fore, border;
            if (!Enabled)
            {
                back = Kind == UiButtonKind.Primary ? Color.FromArgb(203, 216, 245) : Color.FromArgb(241, 243, 246);
                fore = Color.FromArgb(154, 164, 178);
                border = Color.FromArgb(232, 236, 242);
            }
            else if (Kind == UiButtonKind.Primary)
            {
                back = _down ? Color.FromArgb(24, 78, 206) : (_hover ? Ui.AccentHover : Ui.Accent);
                fore = Color.White;
                border = back;
            }
            else if (Kind == UiButtonKind.Danger)
            {
                back = _hover ? Color.FromArgb(254, 242, 242) : Ui.Card;
                fore = Ui.Danger;
                border = Color.FromArgb(240, 202, 202);
            }
            else
            {
                back = _hover ? Color.FromArgb(245, 248, 252) : Ui.Card;
                fore = Color.FromArgb(51, 65, 85);
                border = Color.FromArgb(214, 222, 233);
            }

            using (GraphicsPath p = Ui.RoundRect(r, 8))
            using (SolidBrush b = new SolidBrush(back))
            using (Pen pen = new Pen(border))
            using (SolidBrush tb = new SolidBrush(fore))
            {
                e.Graphics.FillPath(b, p);
                if (Kind != UiButtonKind.Primary) e.Graphics.DrawPath(pen, p);
                TextRenderer.DrawText(e.Graphics, Text, Font, r, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>圆角输入框：内部嵌一个无边框 TextBox，聚焦时边框变蓝</summary>
    internal class UiTextBox : UserControl
    {
        private readonly TextBox _tb;
        private bool _focused;

        public override string Text { get { return _tb.Text; } set { _tb.Text = value; } }

        public bool ReadOnly
        {
            get { return _tb.ReadOnly; }
            set { _tb.ReadOnly = value; _tb.BackColor = value ? Color.FromArgb(250, 251, 253) : Ui.Card; }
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
                BackColor = Color.FromArgb(250, 251, 253),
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.RoundRect(r, 7))
            using (SolidBrush b = new SolidBrush(_tb.BackColor))
            using (Pen pen = new Pen(_focused ? Ui.Accent : Ui.Border))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
            }
        }
    }

    /// <summary>圆角细进度条</summary>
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
            Height = 10;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.RoundRect(r, Height / 2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(220, 227, 236)))
                e.Graphics.FillPath(b, p);

            float ratio = _max <= _min ? 0 : (float)(_val - _min) / (_max - _min);
            if (ratio <= 0) return;
            int w = Math.Max(Height, (int)((Width - 1) * ratio));
            Rectangle fr = new Rectangle(0, 0, Math.Min(w, Width - 1), Height - 1);
            using (GraphicsPath fp = Ui.RoundRect(fr, Height / 2))
            using (SolidBrush fb = new SolidBrush(Ui.Accent))
                e.Graphics.FillPath(fb, fp);
        }
    }

    /// <summary>Details 模式的现代化 ListView：浅色表头、隔行底色、柔和选中色</summary>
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
            using (SolidBrush b = new SolidBrush(Color.FromArgb(248, 250, 253)))
                e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Ui.Font(8.5f, FontStyle.Bold), tr,
                Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (Pen p = new Pen(Ui.Border))
                e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            Color back = e.Item.Selected ? Ui.AccentSoft
                : (e.ItemIndex % 2 == 1 ? Ui.RowAlt : Ui.Card);
            using (SolidBrush b = new SolidBrush(back))
                e.Graphics.FillRectangle(b, e.Bounds);
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            Color fore = e.Item.Selected ? Color.FromArgb(29, 78, 216) : Ui.Text;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, tr, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
