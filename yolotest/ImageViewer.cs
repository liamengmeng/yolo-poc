using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 可缩放/平移的大图查看器：滚轮以光标为中心缩放，右键（或非编辑模式左键）拖动平移，双击空白恢复全图。
    /// 支持在任意缩放平移下直接编辑标注框（AnnotBoxes，图像像素坐标），并与绿色 ROI 检测区域框兼容。
    /// </summary>
    public class ImageViewer : Control
    {
        public class Marker
        {
            public RectangleF Rect;      // 图像坐标
            public string Label;
            public Color Color;
        }

        private enum EditOp
        {
            None,
            Pan,
            Move,
            Resize,
            Draw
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

        // 交互式标注框编辑状态
        private bool _editMode;
        private int _selectedBoxIndex = -1;
        private EditOp _editOp = EditOp.None;
        private PointF _drawStartImg;
        private float _moveDx;
        private float _moveDy;
        private int _resizeCorner;
        private RectangleF _origRect;
        private bool _editMoved;

        private const float MaxZoom = 16f;

        public List<Marker> Markers { get; } = new List<Marker>();
        public List<AnnotBox> AnnotBoxes { get; } = new List<AnnotBox>();
        public IList<string> LabelNames { get; set; }

        /// <summary>检测区域（图像坐标），null 表示全图</summary>
        public RectangleF? RoiRect { get; set; }

        /// <summary>框选模式：左键拖矩形而不是平移/编辑</summary>
        public bool RoiMode
        {
            get { return _roiMode; }
            set
            {
                _roiMode = value;
                if (value) CancelActiveEdit();
                Cursor = value ? Cursors.Cross : Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>标注编辑模式：左键可画新框/拖框/缩角；右键/中键拖动平移</summary>
        public bool EditMode
        {
            get { return _editMode; }
            set
            {
                if (_editMode == value) return;
                _editMode = value;
                if (!value) CancelActiveEdit();
                Cursor = _roiMode ? Cursors.Cross : Cursors.Default;
                Invalidate();
            }
        }

        public int CurrentClass { get; set; }

        public int SelectedBoxIndex
        {
            get { return _selectedBoxIndex; }
            set
            {
                int v = (value >= 0 && value < AnnotBoxes.Count) ? value : -1;
                if (_selectedBoxIndex != v)
                {
                    _selectedBoxIndex = v;
                    Invalidate();
                }
            }
        }

        public bool IsEditingBox
        {
            get { return _editOp == EditOp.Draw || _editOp == EditOp.Move || _editOp == EditOp.Resize; }
        }

        /// <summary>框选完成回调，参数为图像坐标矩形</summary>
        public event Action<RectangleF> RoiSelected;

        /// <summary>选中框变化回调（未选中为 -1）</summary>
        public event Action<int> BoxSelected;

        /// <summary>标注框被新增/移动/缩放完成后的回调</summary>
        public event Action BoxesModified;

        public Size ImageSize => _image == null ? Size.Empty : _image.Size;

        private PointF ScreenToImage(PointF p)
        {
            return new PointF((p.X - _origin.X) / _zoom, (p.Y - _origin.Y) / _zoom);
        }

        private PointF ImageToScreen(PointF ip)
        {
            return new PointF(_origin.X + ip.X * _zoom, _origin.Y + ip.Y * _zoom);
        }

        private RectangleF BoxToScreenRect(AnnotBox b)
        {
            PointF p1 = ImageToScreen(new PointF(b.X, b.Y));
            PointF p2 = ImageToScreen(new PointF(b.X + b.W, b.Y + b.H));
            return new RectangleF(p1.X, p1.Y, p2.X - p1.X, p2.Y - p1.Y);
        }

        public ImageViewer()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Ui.ViewerBg;
        }

        /// <summary>中止当前未完成的画框/拖拽操作，避免切图或切换模式留下半成品</summary>
        public void CancelActiveEdit()
        {
            if (_editOp == EditOp.Draw && _selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                AnnotBoxes.RemoveAt(_selectedBoxIndex);
                _selectedBoxIndex = -1;
            }
            else if ((_editOp == EditOp.Move || _editOp == EditOp.Resize) &&
                     _selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                b.X1 = _origRect.Left;
                b.Y1 = _origRect.Top;
                b.X2 = _origRect.Right;
                b.Y2 = _origRect.Bottom;
            }
            _editOp = EditOp.None;
            _dragging = false;
            _editMoved = false;
            if (!_roiMode) Cursor = Cursors.Default;
        }

        /// <summary>从文件载入图像（共享读，不锁死原文件），并适应窗口</summary>
        public void LoadFile(string path)
        {
            ClearImage();
            FileStream fs = null;
            try
            {
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                // 关闭冗余色彩管理与整图预校验扫描，显著降低 5120×5120 大图切换时的 UI 线程阻塞
                _image = Image.FromStream(fs, false, false);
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
            CancelActiveEdit();
            Markers.Clear();
            AnnotBoxes.Clear();
            _selectedBoxIndex = -1;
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
                        "暂无待检图片\n\n请点击上方「选择待检图片」（可多选）或「选择文件夹」导入图片\n加载后支持：滚轮缩放 · 右键拖动平移 · 空白处左键拖新框改标注 · 双击空白恢复全图 · 左右键切图",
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

            // 标注框绘制（优先使用可编辑 AnnotBoxes；无 AnnotBoxes 时兜底绘制旧 Markers）
            if (AnnotBoxes.Count > 0)
            {
                using (Font tagFont = Ui.Font(8F, FontStyle.Bold))
                {
                    for (int i = 0; i < AnnotBoxes.Count; i++)
                    {
                        if (i == _selectedBoxIndex) continue;
                        AnnotBox b = AnnotBoxes[i];
                        AnnotGeometry.DrawBox(e.Graphics, b, i, BoxToScreenRect(b), false, LabelNames, tagFont);
                    }
                    if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
                    {
                        AnnotBox sel = AnnotBoxes[_selectedBoxIndex];
                        AnnotGeometry.DrawBox(e.Graphics, sel, _selectedBoxIndex, BoxToScreenRect(sel), true, LabelNames, tagFont);
                    }
                }
            }
            else if (Markers.Count > 0)
            {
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
            Focus();
            if (_image == null) return;

            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
            {
                if (_rubbering || _editOp != EditOp.None) return;
                _editOp = EditOp.Pan;
                _dragging = true;
                _dragStart = e.Location;
                _originStart = _origin;
                Cursor = Cursors.SizeAll;
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_roiMode)
            {
                _rubbering = true;
                _rbStart = ScreenToImage(e.Location);
                _rbCurrent = _rbStart;
                return;
            }

            if (!_editMode)
            {
                _editOp = EditOp.Pan;
                _dragging = true;
                _dragStart = e.Location;
                _originStart = _origin;
                Cursor = Cursors.SizeAll;
                return;
            }

            PointF pt = e.Location;

            // 1. 优先命中当前选中框的四角手柄
            if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                AnnotBox sel = AnnotBoxes[_selectedBoxIndex];
                int corner = AnnotGeometry.HitCorner(BoxToScreenRect(sel), pt);
                if (corner >= 0)
                {
                    sel.Normalize();
                    _origRect = sel.Rect;
                    _resizeCorner = corner;
                    _editMoved = false;
                    _editOp = EditOp.Resize;
                    Cursor = (corner == 0 || corner == 3) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                    return;
                }
            }

            // 2. 命中已有框（逆序，顶层优先）
            int hitIdx = AnnotGeometry.HitBox(AnnotBoxes, BoxToScreenRect, pt);
            if (hitIdx >= 0)
            {
                bool changedSelection = _selectedBoxIndex != hitIdx;
                _selectedBoxIndex = hitIdx;
                AnnotBox hit = AnnotBoxes[hitIdx];
                hit.Normalize();
                _origRect = hit.Rect;
                PointF ip = ScreenToImage(pt);
                _moveDx = ip.X - hit.X;
                _moveDy = ip.Y - hit.Y;
                _editMoved = false;
                _editOp = EditOp.Move;
                Cursor = Cursors.SizeAll;
                if (changedSelection && BoxSelected != null) BoxSelected(hitIdx);
                Invalidate();
                return;
            }

            // 3. 空白处：图内左键拖新框；图外左键平移画布
            PointF imgPt = ScreenToImage(pt);
            if (imgPt.X >= 0f && imgPt.Y >= 0f && imgPt.X <= _image.Width && imgPt.Y <= _image.Height)
            {
                AnnotBox nb = new AnnotBox
                {
                    X1 = imgPt.X,
                    Y1 = imgPt.Y,
                    X2 = imgPt.X,
                    Y2 = imgPt.Y,
                    Cls = Math.Max(0, CurrentClass),
                    Conf = -1.0,
                };
                AnnotBoxes.Add(nb);
                _selectedBoxIndex = AnnotBoxes.Count - 1;
                _drawStartImg = imgPt;
                _editMoved = false;
                _editOp = EditOp.Draw;
                Cursor = Cursors.Cross;
                Invalidate();
                return;
            }

            if (_selectedBoxIndex != -1)
            {
                _selectedBoxIndex = -1;
                if (BoxSelected != null) BoxSelected(-1);
                Invalidate();
            }
            _editOp = EditOp.Pan;
            _dragging = true;
            _dragStart = e.Location;
            _originStart = _origin;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_image == null) return;

            if (_rubbering)
            {
                _rbCurrent = ScreenToImage(e.Location);
                Invalidate();
                return;
            }

            if (_editOp == EditOp.Pan && _dragging)
            {
                _origin = new PointF(_originStart.X + (e.X - _dragStart.X),
                                     _originStart.Y + (e.Y - _dragStart.Y));
                _fitted = false;
                Invalidate();
                return;
            }

            float W = _image.Width;
            float H = _image.Height;

            if (_editOp == EditOp.Draw && _selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                PointF ip = ScreenToImage(e.Location);
                float x = AnnotGeometry.Clamp(ip.X, 0f, W);
                float y = AnnotGeometry.Clamp(ip.Y, 0f, H);
                AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                b.X1 = _drawStartImg.X;
                b.Y1 = _drawStartImg.Y;
                b.X2 = x;
                b.Y2 = y;
                _editMoved = true;
                Invalidate();
                return;
            }

            if (_editOp == EditOp.Move && _selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                PointF ip = ScreenToImage(e.Location);
                AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                float bw = _origRect.Width;
                float bh = _origRect.Height;
                float nx = AnnotGeometry.Clamp(ip.X - _moveDx, 0f, Math.Max(0f, W - bw));
                float ny = AnnotGeometry.Clamp(ip.Y - _moveDy, 0f, Math.Max(0f, H - bh));
                if (Math.Abs(nx - _origRect.Left) > 0.01f || Math.Abs(ny - _origRect.Top) > 0.01f)
                    _editMoved = true;
                b.X1 = nx;
                b.Y1 = ny;
                b.X2 = nx + bw;
                b.Y2 = ny + bh;
                Invalidate();
                return;
            }

            if (_editOp == EditOp.Resize && _selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                PointF ip = ScreenToImage(e.Location);
                float x = AnnotGeometry.Clamp(ip.X, 0f, W);
                float y = AnnotGeometry.Clamp(ip.Y, 0f, H);
                AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                switch (_resizeCorner)
                {
                    case 0:
                        b.X1 = x; b.Y1 = y; b.X2 = _origRect.Right; b.Y2 = _origRect.Bottom;
                        break;
                    case 1:
                        b.X1 = _origRect.Left; b.Y1 = y; b.X2 = x; b.Y2 = _origRect.Bottom;
                        break;
                    case 2:
                        b.X1 = x; b.Y1 = _origRect.Top; b.X2 = _origRect.Right; b.Y2 = y;
                        break;
                    default:
                        b.X1 = _origRect.Left; b.Y1 = _origRect.Top; b.X2 = x; b.Y2 = y;
                        break;
                }
                if (Math.Abs(b.X - _origRect.Left) > 0.01f ||
                    Math.Abs(b.Y - _origRect.Top) > 0.01f ||
                    Math.Abs(b.W - _origRect.Width) > 0.01f ||
                    Math.Abs(b.H - _origRect.Height) > 0.01f)
                {
                    _editMoved = true;
                }
                Invalidate();
                return;
            }

            // 非拖拽状态下的悬停光标提示
            if (_editOp == EditOp.None && !_roiMode && _editMode)
            {
                UpdateHoverCursor(e.Location);
            }
        }

        private void UpdateHoverCursor(Point pt)
        {
            if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
            {
                int corner = AnnotGeometry.HitCorner(BoxToScreenRect(AnnotBoxes[_selectedBoxIndex]), pt);
                if (corner >= 0)
                {
                    Cursor = (corner == 0 || corner == 3) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                    return;
                }
            }
            if (AnnotGeometry.HitBox(AnnotBoxes, BoxToScreenRect, pt) >= 0)
            {
                Cursor = Cursors.SizeAll;
                return;
            }
            PointF ip = ScreenToImage(pt);
            if (_image != null && ip.X >= 0f && ip.Y >= 0f && ip.X <= _image.Width && ip.Y <= _image.Height)
                Cursor = Cursors.Cross;
            else
                Cursor = Cursors.Default;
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

            EditOp finishedOp = _editOp;
            _editOp = EditOp.None;
            _dragging = false;

            if (finishedOp == EditOp.Draw)
            {
                if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count)
                {
                    AnnotBox nb = AnnotBoxes[_selectedBoxIndex];
                    nb.Normalize();
                    bool tooSmallImg = nb.W < AnnotGeometry.MinBoxImagePx || nb.H < AnnotGeometry.MinBoxImagePx;
                    bool tooSmallScreen = Math.Max(nb.W * _zoom, nb.H * _zoom) < AnnotGeometry.MinDrawScreenPx;
                    if (tooSmallImg || tooSmallScreen)
                    {
                        AnnotBoxes.RemoveAt(_selectedBoxIndex);
                        _selectedBoxIndex = -1;
                        if (BoxSelected != null) BoxSelected(-1);
                    }
                    else
                    {
                        if (BoxSelected != null) BoxSelected(_selectedBoxIndex);
                        if (BoxesModified != null) BoxesModified();
                    }
                }
            }
            else if (finishedOp == EditOp.Move)
            {
                if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count && _editMoved)
                {
                    AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                    b.Normalize();
                    b.Conf = -1.0;
                    if (BoxesModified != null) BoxesModified();
                }
            }
            else if (finishedOp == EditOp.Resize)
            {
                if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count && _editMoved)
                {
                    AnnotBox b = AnnotBoxes[_selectedBoxIndex];
                    b.Normalize();
                    if (b.W < 2f || b.H < 2f)
                    {
                        b.X1 = _origRect.Left;
                        b.Y1 = _origRect.Top;
                        b.X2 = _origRect.Right;
                        b.Y2 = _origRect.Bottom;
                    }
                    else
                    {
                        b.Conf = -1.0;
                        if (BoxesModified != null) BoxesModified();
                    }
                }
            }

            _editMoved = false;
            if (_roiMode) Cursor = Cursors.Cross;
            else if (_editMode && _image != null) UpdateHoverCursor(e.Location);
            else Cursor = Cursors.Default;
            Invalidate();
        }

        private static RectangleF NormalizeRect(PointF a, PointF b)
        {
            return new RectangleF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                                  Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (_image == null) return;
            if (_editMode)
            {
                Point pt = PointToClient(Cursor.Position);
                if (_selectedBoxIndex >= 0 && _selectedBoxIndex < AnnotBoxes.Count &&
                    AnnotGeometry.HitCorner(BoxToScreenRect(AnnotBoxes[_selectedBoxIndex]), pt) >= 0)
                    return;
                if (AnnotGeometry.HitBox(AnnotBoxes, BoxToScreenRect, pt) >= 0)
                    return;
                CancelActiveEdit();
            }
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
