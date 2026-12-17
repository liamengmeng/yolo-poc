using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 可缩放/平移的大图查看器：滚轮以光标为中心缩放，左键拖动平移，双击适应窗口。
    /// 检测框以"图像坐标"存入 Markers，绘制时随缩放平移一起变换，放大后依然对准缺陷。
    /// </summary>
    public class ImageViewer : Control
    {
        public class Marker
        {
            public RectangleF Rect;      // 图像坐标
            public string Label;
            public Color Color;
        }

        private Image _image;
        private Stream _stream;          // Image.FromStream 要求流存活，由本控件持有并释放
        private float _zoom = 1f;        // 屏幕像素 / 图像像素
        private PointF _origin;          // 图像 (0,0) 在控件上的屏幕坐标
        private bool _fitted = true;
        private Point _dragStart;
        private PointF _originStart;
        private bool _dragging;

        // 框选检测区域（ROI）：RoiMode 下左键拖出矩形，松开即生效并退出框选模式
        private bool _roiMode;
        private PointF _rbStart;         // 橡皮筋起点（图像坐标）
        private PointF _rbCurrent;       // 橡皮筋当前点（图像坐标）
        private bool _rubbering;

        private const float MaxZoom = 16f;

        public List<Marker> Markers { get; } = new List<Marker>();

        /// <summary>检测区域（图像坐标），null 表示全图</summary>
        public RectangleF? RoiRect { get; set; }

        /// <summary>框选模式：左键拖矩形而不是平移</summary>
        public bool RoiMode
        {
            get { return _roiMode; }
            set { _roiMode = value; Cursor = value ? Cursors.Cross : Cursors.Default; Invalidate(); }
        }

        /// <summary>框选完成回调，参数为图像坐标矩形</summary>
        public event Action<RectangleF> RoiSelected;

        public Size ImageSize => _image == null ? Size.Empty : _image.Size;

        private PointF ScreenToImage(Point p)
        {
            return new PointF((p.X - _origin.X) / _zoom, (p.Y - _origin.Y) / _zoom);
        }

        public ImageViewer()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(30, 30, 30);
        }

        /// <summary>从文件载入图像（共享读，不锁死原文件），并适应窗口</summary>
        public void LoadFile(string path)
        {
            ClearImage();
            FileStream fs = null;
            try
            {
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                _image = Image.FromStream(fs);
                _stream = fs;
                fs = null;
                Fit();
            }
            finally
            {
                if (fs != null) fs.Dispose();
            }
        }

        public void ClearImage()
        {
            Markers.Clear();
            if (_image != null) { _image.Dispose(); _image = null; }
            if (_stream != null) { _stream.Dispose(); _stream = null; }
            Invalidate();
        }

        public bool HasImage => _image != null;

        /// <summary>适应窗口（缩放并居中）</summary>
        public void Fit()
        {
            if (_image == null || Width <= 0 || Height <= 0) return;
            _zoom = Math.Min((float)Width / _image.Width, (float)Height / _image.Height);
            _origin = new PointF((Width - _image.Width * _zoom) / 2f,
                                 (Height - _image.Height * _zoom) / 2f);
            _fitted = true;
            Invalidate();
        }

        /// <summary>放大并居中到指定图像区域，外扩 marginFactor 倍边长便于看上下文</summary>
        public void ZoomToRect(RectangleF r, float marginFactor = 2.5f)
        {
            if (_image == null || Width <= 0 || Height <= 0) return;
            float margin = Math.Max(r.Width, r.Height) * marginFactor;
            margin = Math.Max(margin, 64f);                 // 极小框也保证至少 64px 视野半径
            float vw = r.Width + 2 * margin;
            float vh = r.Height + 2 * margin;
            _zoom = Math.Min(Math.Min(Width / vw, Height / vh), MaxZoom);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            _origin = new PointF(Width / 2f - cx * _zoom, Height / 2f - cy * _zoom);
            _fitted = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BackColor);
            if (_image == null)
            {
                using (Font f = new Font(Font.FontFamily, 9.5f))
                using (Brush b = new SolidBrush(Ui.Muted))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    e.Graphics.DrawString(
                        "暂无待检图片\n\n请点击上方「选择待检图片」（可多选）或「选择文件夹」导入图片\n加载后支持：滚轮缩放 · 左键拖动平移 · 双击恢复全图 · 左右方向键切图",
                        f, b, ClientRectangle, sf);
                return;
            }

            // 只绘制视野内的源区域，避免每帧整幅 5120 图参与缩放
            RectangleF visibleImg = new RectangleF(-_origin.X / _zoom, -_origin.Y / _zoom,
                                                   Width / _zoom, Height / _zoom);
            visibleImg.Intersect(new RectangleF(0, 0, _image.Width, _image.Height));
            if (visibleImg.Width > 1 && visibleImg.Height > 1)
            {
                RectangleF dest = new RectangleF(_origin.X + visibleImg.X * _zoom,
                                                 _origin.Y + visibleImg.Y * _zoom,
                                                 visibleImg.Width * _zoom, visibleImg.Height * _zoom);
                e.Graphics.InterpolationMode = _zoom >= 1f
                    ? InterpolationMode.NearestNeighbor     // 放大看缺陷像素，不做模糊插值
                    : InterpolationMode.Bilinear;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                e.Graphics.DrawImage(_image, dest, visibleImg, GraphicsUnit.Pixel);
            }

            // 检测框：屏幕线宽恒定 2px，放大后仍对准原位置
            using (Pen pen = new Pen(Color.Red, 2f))
            using (Font f = new Font(Font.FontFamily, 9f, FontStyle.Bold))
            {
                foreach (Marker m in Markers)
                {
                    RectangleF s = new RectangleF(_origin.X + m.Rect.X * _zoom, _origin.Y + m.Rect.Y * _zoom,
                                                  m.Rect.Width * _zoom, m.Rect.Height * _zoom);
                    pen.Color = m.Color;
                    e.Graphics.DrawRectangle(pen, s.X, s.Y, s.Width, s.Height);
                    if (!string.IsNullOrEmpty(m.Label))
                        using (SolidBrush tb = new SolidBrush(m.Color))
                            e.Graphics.DrawString(m.Label, f, tb, s.X, Math.Max(2, s.Y - 16));
                }
            }

            // 检测区域：绿色虚线常显；框选中的橡皮筋用实线
            RectangleF? roi = _rubbering ? (RectangleF?)NormalizeRect(_rbStart, _rbCurrent) : RoiRect;
            if (roi != null && _image != null)
            {
                RectangleF s = new RectangleF(_origin.X + roi.Value.X * _zoom, _origin.Y + roi.Value.Y * _zoom,
                                              roi.Value.Width * _zoom, roi.Value.Height * _zoom);
                using (Pen rp = new Pen(_rubbering ? Color.White : Color.LimeGreen, 2f))
                {
                    if (!_rubbering) rp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    e.Graphics.DrawRectangle(rp, s.X, s.Y, s.Width, s.Height);
                }
                if (!_rubbering)
                    using (Font rf = new Font(Font.FontFamily, 9f, FontStyle.Bold))
                    using (SolidBrush rb2 = new SolidBrush(Color.LimeGreen))
                        e.Graphics.DrawString("检测区域", rf, rb2, s.X + 4, s.Y + 4);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_image == null) return;
            float factor = e.Delta > 0 ? 1.25f : 0.8f;
            float nz = Math.Min(Math.Max(_zoom * factor, 0.02f), MaxZoom);
            // 保持光标下的图像点不动
            PointF cursor = e.Location;
            _origin = new PointF(cursor.X - (cursor.X - _origin.X) * (nz / _zoom),
                                 cursor.Y - (cursor.Y - _origin.Y) * (nz / _zoom));
            _zoom = nz;
            _fitted = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _image == null) return;
            if (_roiMode)
            {
                _rubbering = true;
                _rbStart = ScreenToImage(e.Location);
                _rbCurrent = _rbStart;
            }
            else
            {
                _dragging = true;
                _dragStart = e.Location;
                _originStart = _origin;
                Cursor = Cursors.SizeAll;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_rubbering)
            {
                _rbCurrent = ScreenToImage(e.Location);
                Invalidate();
            }
            else if (_dragging)
            {
                _origin = new PointF(_originStart.X + (e.X - _dragStart.X),
                                     _originStart.Y + (e.Y - _dragStart.Y));
                _fitted = false;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_rubbering)
            {
                _rubbering = false;
                PointF a = _rbStart, b = ScreenToImage(e.Location);
                RectangleF r = NormalizeRect(a, b);
                // 太小的拖拽视为误触，不生效
                if (r.Width >= 32 && r.Height >= 32 && _image != null)
                {
                    r.Intersect(new RectangleF(0, 0, _image.Width, _image.Height));
                    RoiRect = r;
                    RoiMode = false;
                    if (RoiSelected != null) RoiSelected(r);
                }
                else
                {
                    RoiMode = false;
                }
                Invalidate();
                return;
            }
            _dragging = false;
            Cursor = Cursors.Default;
        }

        private static RectangleF NormalizeRect(PointF a, PointF b)
        {
            return new RectangleF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                                  Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            Fit();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_fitted) Fit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearImage();
            base.Dispose(disposing);
        }
    }
}
