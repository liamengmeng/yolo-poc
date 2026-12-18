using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 伪标签核对编辑器：逐张打开模型自动标注的图，直接在图上改框（挪/缩放/新增/删除/整张标为正常），
    /// 保存回 YOLO .txt 并同步到训练标注目录（默认 数据集/标注）。已核对的图记在 outDir\_已核对.txt。
    /// </summary>
    public class PseudoReviewForm : Form
    {
        private readonly string _imgDir, _lblDir, _outDir;
        private readonly List<string> _bases = new List<string>();
        private readonly List<Box> _boxes = new List<Box>();
        private readonly HashSet<string> _reviewed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string _reviewFile;
        private readonly string _mergeDir;                       // 同步目标标注目录（默认 数据集/标注）
        private readonly HashSet<string> _manualSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<string> _clsNames;

        private ListBox _list;
        private AnnotCanvas _canvas;
        private Label _lblProgress, _lblEdit, _lblHint;
        private ComboBox _cboCls;
        private UiButton _btnPrev, _btnNext, _btnDelete, _btnNormal, _btnSave, _btnSaveNext, _btnClose;
        private ToolTip _tip;

        private Bitmap _bmp;
        private int _index = -1;
        private bool _dirty;
        private bool _loadingList;

        public class Box
        {
            public float x1, y1, x2, y2;   // 原图像素坐标
            public int cls;
            public float X { get { return Math.Min(x1, x2); } }
            public float Y { get { return Math.Min(y1, y2); } }
            public float W { get { return Math.Abs(x2 - x1); } }
            public float H { get { return Math.Abs(y2 - y1); } }
        }

        public PseudoReviewForm(string imgDir, string lblDir, string outDir, string mergeDir = null)
        {
            _imgDir = imgDir;
            _lblDir = lblDir;
            _outDir = outDir;
            _reviewFile = Path.Combine(outDir, "_已核对.txt");
            // 类别名：优先用标注目录的 classes.txt，没有再看输出目录
            _clsNames = ClassNames.Load(_lblDir);
            if (_clsNames.Count == 0) _clsNames = ClassNames.Load(_outDir);

            // 同步目标目录：优先使用调用方显式指定的合并目录（单数据集下即 数据集/标注），
            // 否则兼容旧结构自动识别「标注 / 标注-训练 / 含 _人工标注.txt 的目录」。
            try
            {
                string outFull = Path.GetFullPath(outDir).TrimEnd('\\', '/');
                if (!string.IsNullOrWhiteSpace(mergeDir) &&
                    !string.Equals(Path.GetFullPath(mergeDir).TrimEnd('\\', '/'), outFull, StringComparison.OrdinalIgnoreCase))
                {
                    _mergeDir = mergeDir;
                }
                if (string.IsNullOrEmpty(_mergeDir) && !string.IsNullOrEmpty(lblDir) && Directory.Exists(lblDir))
                {
                    string lblName = Path.GetFileName(Path.GetFullPath(lblDir).TrimEnd('\\', '/'));
                    if (string.Equals(lblName, DatasetManager.SubLabels, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(lblName, "标注-训练", StringComparison.OrdinalIgnoreCase) ||
                        File.Exists(Path.Combine(lblDir, "_人工标注.txt")))
                        _mergeDir = lblDir;
                }
                if (string.IsNullOrEmpty(_mergeDir))
                {
                    string parent = Path.GetDirectoryName(outFull);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        string md = Path.Combine(parent, "标注-训练");
                        if (Directory.Exists(md) && !string.Equals(Path.GetFullPath(md), outFull, StringComparison.OrdinalIgnoreCase))
                            _mergeDir = md;
                    }
                }
                if (!string.IsNullOrEmpty(_mergeDir))
                {
                    string manFile = Path.Combine(_mergeDir, "_人工标注.txt");
                    if (File.Exists(manFile))
                        foreach (string ln in File.ReadAllLines(manFile, Encoding.UTF8))
                        {
                            string s = ln.Trim().TrimStart('\uFEFF');
                            if (s.Length > 0) _manualSet.Add(s);
                        }
                }
            }
            catch { _mergeDir = null; }

            Text = "步骤 2 · 核对并修改伪标签标注框";
            BackColor = Ui.Bg;
            Font = Ui.Font(9F);
            ClientSize = new Size(1280, 840);
            MinimumSize = new Size(1080, 720);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            LoadReviewState();
            LoadList();

            KeyDown += OnKeyDown;
            FormClosing += (s, e) =>
            {
                if (!ConfirmLeave()) e.Cancel = true;
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tip != null) { _tip.Dispose(); _tip = null; }
            base.Dispose(disposing);
        }

        // ============================================================
        // 界面
        // ============================================================

        private void BuildUi()
        {
            string mergeName = string.IsNullOrEmpty(_mergeDir) ? "标注" : Path.GetFileName(_mergeDir.TrimEnd('\\', '/'));
            var lblTitle = new Label
            {
                Text = "步骤 2 · 核对并修改伪标签", Font = Ui.Font(14F, FontStyle.Bold), ForeColor = Ui.Text,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(16, 10),
            };
            var lblSub = new Label
            {
                Text = "这一步干什么：模型先替未标图片自动画了框（伪标签），请逐张检查——画偏了拖动改框、漏标了在空白处拖新框、误报了删除或标为正常图；保存后自动同步进「" + mergeName + "」目录。",
                Font = Ui.Font(8.5F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                AutoSize = false, AutoEllipsis = true, Location = new Point(16, 40), Size = new Size(1248, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _lblProgress = new Label
            {
                Text = "", Font = Ui.Font(9.5F), ForeColor = Ui.Muted,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(275, 16),
            };
            _lblEdit = new Label
            {
                Text = "", Font = Ui.Font(9.5F), ForeColor = Ui.AccentText,
                BackColor = Color.Transparent, AutoSize = true, Location = new Point(660, 16),
            };

            _list = new ListBox
            {
                Location = new Point(12, 68), Size = new Size(236, 706),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
                BorderStyle = BorderStyle.FixedSingle, Font = Ui.Font(8.5F),
                BackColor = Ui.Card, ForeColor = Ui.Text, IntegralHeight = false,
                ItemHeight = 26,
            };
            _list.SelectedIndexChanged += (s, e) =>
            {
                if (_loadingList) return;
                if (_list.SelectedIndex >= 0 && _list.SelectedIndex != _index)
                {
                    if (!ConfirmLeave()) { SelectItemSilently(_index); return; }
                    LoadIndex(_list.SelectedIndex);
                }
            };

            _canvas = new AnnotCanvas
            {
                Location = new Point(260, 68), Size = new Size(1008, 706),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Ui.ViewerBg,
            };
            _canvas.Boxes = _boxes;
            _canvas.Names = _clsNames;
            _canvas.CurrentClass = 0;
            _canvas.Changed += () => { _dirty = true; UpdateEditLabel(); };

            // 底部工具栏
            var bar = new Panel
            {
                Location = new Point(0, 782), Size = new Size(1280, 58),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Ui.Bg,
            };
            _btnPrev = BarButton("◀ 查看上一张", 12, 10, 96, false);
            _btnNext = BarButton("查看下一张 ▶", 114, 10, 96, false);
            _btnDelete = BarButton("删除选中框", 218, 10, 96, false);
            _btnNormal = BarButton("标为正常(无缺陷)", 320, 10, 124, false);
            _btnSave = BarButton("保存当前", 450, 10, 80, false);
            _btnSaveNext = BarButton("保存并看下一张", 536, 10, 130, true);

            _lblHint = new Label
            {
                Text = "空白处左键拖=画新框 · 框内拖=移动 · 拖四角=调大小\n右键拖=平移 · 滚轮=缩放 · Delete=删框 · Ctrl+S=保存",
                Font = Ui.Font(8F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                AutoSize = false, Location = new Point(676, 8), Size = new Size(308, 34),
            };
            var lblCls = new Label
            {
                Text = "当前缺陷类别", Font = Ui.Font(8F), ForeColor = Ui.Muted, BackColor = Color.Transparent,
                AutoSize = true, Location = new Point(992, 2),
            };
            _cboCls = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Font = Ui.Font(9F),
                BackColor = Ui.InputBg, ForeColor = Ui.Text, Location = new Point(992, 19), Size = new Size(134, 25),
            };
            int nCls = Math.Max(2, _clsNames.Count);
            for (int ci = 0; ci < nCls; ci++)
                _cboCls.Items.Add(ClassNames.Display(_clsNames, ci));
            _cboCls.SelectedIndex = 0;
            _cboCls.SelectedIndexChanged += (s, e) =>
            {
                int c = _cboCls.SelectedIndex;
                _canvas.CurrentClass = c;
                if (_canvas.Selected != null && _canvas.Selected.cls != c)
                {
                    _canvas.Selected.cls = c;
                    _dirty = true;
                    _canvas.Invalidate();
                    UpdateEditLabel();
                }
            };
            _btnClose = BarButton("关闭返回", 1168, 10, 98, false);
            _btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            bar.Controls.AddRange(new Control[] { _btnPrev, _btnNext, _btnDelete, _btnNormal, _btnSave,
                _btnSaveNext, _lblHint, lblCls, _cboCls, _btnClose });

            _btnPrev.Click += (s, e) => GoRelative(-1);
            _btnNext.Click += (s, e) => GoRelative(1);
            _btnDelete.Click += (s, e) => DeleteSelected();
            _btnNormal.Click += (s, e) => MarkNormal();
            _btnSave.Click += (s, e) => SaveCurrent(true);
            _btnSaveNext.Click += (s, e) => { SaveCurrent(false); GoRelative(1); };
            _btnClose.Click += (s, e) => Close();

            _tip = new ToolTip { AutoPopDelay = 18000, InitialDelay = 250 };
            _tip.SetToolTip(_btnNormal, "清空此图全部框并保存为空 .txt，告诉电脑「这张图没有缺陷」，能有效减少误报。");
            _tip.SetToolTip(_btnSaveNext, "保存当前修改（已合并的图自动同步回「" + mergeName + "」目录）并切换到下一张待核对图片。");
            _tip.SetToolTip(_cboCls, "设置新画框或当前选中框的缺陷类别；在标注目录放 classes.txt 可显示中文名称。");

            Controls.Add(_canvas);
            Controls.Add(_list);
            Controls.Add(lblTitle);
            Controls.Add(lblSub);
            Controls.Add(_lblProgress);
            Controls.Add(_lblEdit);
            Controls.Add(bar);
        }

        private static UiButton BarButton(string text, int x, int y, int w, bool primary)
        {
            return new UiButton
            {
                Kind = primary ? UiButtonKind.Primary : UiButtonKind.Secondary,
                Text = text, Location = new Point(x, y), Size = new Size(w, 36), Font = Ui.Font(9F),
            };
        }

        // ============================================================
        // 数据：清单、读取、保存
        // ============================================================

        private void LoadReviewState()
        {
            try
            {
                if (!File.Exists(_reviewFile)) return;
                foreach (string ln in File.ReadAllLines(_reviewFile))
                    if (!string.IsNullOrWhiteSpace(ln)) _reviewed.Add(ln.Trim());
            }
            catch { }
        }

        private void LoadList()
        {
            _loadingList = true;
            try
            {
                _list.Items.Clear();
                _bases.Clear();
                if (!Directory.Exists(_imgDir) || !Directory.Exists(_outDir)) return;
                // 要从核对清单里排除的是「真人工标注」的图：
                // - 统一/增量模式下 _lblDir == _mergeDir，目录里既含人工标注又含已并入的伪标签，
                //   因此只排除 _人工标注.txt 里记录的真人工图，避免清单变空。
                var manual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool lblIsMerge = !string.IsNullOrEmpty(_mergeDir) && !string.IsNullOrEmpty(_lblDir) &&
                    string.Equals(Path.GetFullPath(_lblDir).TrimEnd('\\', '/'),
                                  Path.GetFullPath(_mergeDir).TrimEnd('\\', '/'),
                                  StringComparison.OrdinalIgnoreCase);
                if (lblIsMerge)
                {
                    foreach (string b in _manualSet) manual.Add(b);
                }
                else if (!string.IsNullOrEmpty(_lblDir) && Directory.Exists(_lblDir))
                    foreach (string f in Directory.GetFiles(_lblDir, "*.txt"))
                        if (!Path.GetFileName(f).StartsWith("_") &&
                            !string.Equals(Path.GetFileName(f), "classes.txt", StringComparison.OrdinalIgnoreCase))
                            manual.Add(Path.GetFileNameWithoutExtension(f));

                string[] imgs = Directory.GetFiles(_imgDir)
                    .Where(f => new[] { ".png", ".jpg", ".jpeg", ".bmp" }
                        .Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
                int firstUnreviewed = -1;
                foreach (string img in imgs)
                {
                    string b = Path.GetFileNameWithoutExtension(img);
                    if (manual.Contains(b)) continue;
                    string tf = Path.Combine(_outDir, b + ".txt");
                    if (!File.Exists(tf)) continue;
                    _bases.Add(b);
                    int idx = _list.Items.Count;
                    _list.Items.Add(ItemText(b));
                    if (firstUnreviewed < 0 && !_reviewed.Contains(b)) firstUnreviewed = idx;
                }
                _loadingList = false;
                if (_bases.Count > 0)
                {
                    if (firstUnreviewed < 0) firstUnreviewed = 0;
                    _list.SelectedIndex = firstUnreviewed;   // 触发 SelectedIndexChanged → 载入
                }
            }
            catch { }
            finally { _loadingList = false; }
            UpdateProgress();
        }

        private string ItemText(string baseName)
        {
            int n = 0;
            try
            {
                string tf = Path.Combine(_outDir, baseName + ".txt");
                if (File.Exists(tf))
                    n = File.ReadAllLines(tf).Count(l => !string.IsNullOrWhiteSpace(l));
            }
            catch { }
            string mark = _reviewed.Contains(baseName) ? "[已核] " : "[待核] ";
            return mark + baseName + "  ·  " + n + " 框";
        }

        private void SelectItemSilently(int idx)
        {
            _loadingList = true;
            try { _list.SelectedIndex = idx; } finally { _loadingList = false; }
        }

        private void LoadIndex(int idx)
        {
            if (idx < 0 || idx >= _bases.Count) return;
            _index = idx;
            string b = _bases[idx];
            string imgPath = null;
            try
            {
                imgPath = Directory.GetFiles(_imgDir).FirstOrDefault(f =>
                    string.Equals(Path.GetFileNameWithoutExtension(f), b, StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            _boxes.Clear();
            _canvas.Selected = null;
            _canvas.ResetView();
            _bmp = null;
            if (imgPath != null)
            {
                try
                {
                    using (var fs = new FileStream(imgPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var tmp = Image.FromStream(fs))
                        _bmp = new Bitmap(tmp);
                }
                catch { _bmp = null; }
            }
            _canvas.SetImage(_bmp);
            LoadBoxes(Path.Combine(_outDir, b + ".txt"));
            _dirty = false;
            if (_list.SelectedIndex != idx) SelectItemSilently(idx);
            UpdateProgress();
            UpdateEditLabel();
            _canvas.Invalidate();
        }

        private void LoadBoxes(string txtPath)
        {
            try
            {
                if (!File.Exists(txtPath) || _bmp == null) return;
                int W = _bmp.Width, H = _bmp.Height;
                foreach (string raw in File.ReadAllLines(txtPath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    double cx, cy, w, h;
                    if (p.Length < 5) continue;
                    if (!int.TryParse(p[0], out int c)) continue;
                    if (!double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out cx)) continue;
                    if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out cy)) continue;
                    if (!double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out w)) continue;
                    if (!double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) continue;
                    _boxes.Add(new Box
                    {
                        cls = c,
                        x1 = (float)((cx - w / 2) * W),
                        y1 = (float)((cy - h / 2) * H),
                        x2 = (float)((cx + w / 2) * W),
                        y2 = (float)((cy + h / 2) * H),
                    });
                }
            }
            catch { }
        }

        private void SaveCurrent(bool log)
        {
            if (_index < 0 || _index >= _bases.Count) return;
            string b = _bases[_index];
            try
            {
                int W = _bmp == null ? 1 : _bmp.Width;
                int H = _bmp == null ? 1 : _bmp.Height;
                var sb = new StringBuilder();
                foreach (Box bx in _boxes)
                {
                    float x1 = Math.Max(0, Math.Min(W, bx.X)), y1 = Math.Max(0, Math.Min(H, bx.Y));
                    float x2 = Math.Max(0, Math.Min(W, bx.X + bx.W)), y2 = Math.Max(0, Math.Min(H, bx.Y + bx.H));
                    if (x2 - x1 < 1 || y2 - y1 < 1) continue;
                    double cx = (x1 + x2) / 2.0 / W, cy = (y1 + y2) / 2.0 / H;
                    double bw = (x2 - x1) / (double)W, bh = (y2 - y1) / (double)H;
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "{0} {1:F6} {2:F6} {3:F6} {4:F6}\n",
                        bx.cls, cx, cy, bw, bh));
                }
                File.WriteAllText(Path.Combine(_outDir, b + ".txt"), sb.ToString(), new UTF8Encoding(false));
                // 同步到训练标注目录（人工标注的图以人工目录为准，不覆盖）
                if (!string.IsNullOrEmpty(_mergeDir) && !_manualSet.Contains(b))
                {
                    try
                    {
                        string mf = Path.Combine(_mergeDir, b + ".txt");
                        if (File.Exists(mf))
                            File.WriteAllText(mf, sb.ToString(), new UTF8Encoding(false));
                    }
                    catch { }
                }
                DatasetManager.NotifyCountsInvalidated();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _dirty = false;
            try
            {
                if (_reviewed.Add(b))
                    File.AppendAllText(_reviewFile, b + "\r\n", new UTF8Encoding(false));
            }
            catch { }
            int idx = _index;
            _loadingList = true;
            try
            {
                if (idx < _list.Items.Count) _list.Items[idx] = ItemText(b);
            }
            finally { _loadingList = false; }
            UpdateProgress();
            if (log) _lblEdit.Text = "已保存 ✓";
        }

        /// <summary>离开当前图前：有改动就自动保存（避免丢工作）</summary>
        private bool ConfirmLeave()
        {
            if (_index < 0) return true;
            if (_dirty) SaveCurrent(false);
            return true;
        }

        private void GoRelative(int delta)
        {
            if (_bases.Count == 0) return;
            int next = _index + delta;
            if (next < 0 || next >= _bases.Count)
            {
                if (delta > 0 && _index == _bases.Count - 1)
                {
                    _lblEdit.Text = "已经是最后一张了";
                    UpdateProgress();
                }
                return;
            }
            if (!ConfirmLeave()) return;
            LoadIndex(next);
            if (delta > 0 && _index >= _bases.Count - 1)
                _lblEdit.Text = "已核对到最后一张，记得保存";
        }

        private void UpdateProgress()
        {
            if (_bases.Count == 0)
            {
                _lblProgress.Text = "暂无待核对的伪标签（请先在「1-2. 准备与标注」页点「开始生成伪标签」）";
                _canvas.EmptyText = "暂无待核对的自动标注图片\n\n下一步：关闭本窗口 → 回到「1-2. 准备与标注」页 → 点击「开始生成伪标签」";
                _canvas.Invalidate();
                return;
            }
            _canvas.EmptyText = null;
            int done = _bases.Count(b => _reviewed.Contains(b));
            _lblProgress.Text = string.Format("第 {0} / {1} 张  ·  已核对 {2} 张  ·  {3}",
                _index + 1, _bases.Count, done, _bases[Math.Max(0, _index)]);
        }

        private void UpdateEditLabel()
        {
            Box s = _canvas.Selected;
            if (s == null) _lblEdit.Text = _dirty ? "有改动（未保存）" : "";
            else
            {
                _lblEdit.Text = string.Format(CultureInfo.InvariantCulture,
                    "选中框：{0}  宽 {1:0} × 高 {2:0} 像素{3}", ClassNames.Short(_clsNames, s.cls), s.W, s.H, _dirty ? "（未保存）" : "");
                int c = Math.Max(0, Math.Min(_cboCls.Items.Count - 1, s.cls));
                if (_cboCls.SelectedIndex != c) _cboCls.SelectedIndex = c;
            }
        }

        // ============================================================
        // 编辑操作
        // ============================================================

        private void DeleteSelected()
        {
            if (_canvas.Selected == null) return;
            _boxes.Remove(_canvas.Selected);
            _canvas.Selected = null;
            _dirty = true;
            _canvas.Invalidate();
            UpdateEditLabel();
        }

        private void MarkNormal()
        {
            if (_bases.Count == 0) return;
            if (_boxes.Count > 0)
            {
                if (MessageBox.Show(this, "把这张图的所有框清空，标记为「没有缺陷」吗？\n（保存后这张图的标签就是空文件）",
                        "整张标为正常", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;
                _boxes.Clear();
                _canvas.Selected = null;
                _dirty = true;
                _canvas.Invalidate();
            }
            SaveCurrent(true);
            _lblEdit.Text = "已标为正常（空标签）并保存";
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                DeleteSelected();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.S)
            {
                SaveCurrent(true);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.PageUp) GoRelative(-1);
            else if (e.KeyCode == Keys.PageDown) GoRelative(1);
        }

        // ============================================================
        // 画布控件：显示原图 + 可编辑的框
        // ============================================================

        public class AnnotCanvas : Control
        {
            public List<Box> Boxes;
            public IList<string> Names;
            public Box Selected;
            public int CurrentClass;
            public string EmptyText;
            public event Action Changed;

            private Bitmap _bmp;
            private float _zoom = 1f;          // 相对「适配窗口」的缩放倍数
            private float _ox, _oy;            // 图像左上角在控件内的坐标
            private float _scale;              // 图像像素 → 屏幕像素

            private enum Mode { None, Pan, Move, Resize, Draw }
            private Mode _mode = Mode.None;
            private PointF _lastPt;            // 控件坐标
            private int _resizeCorner;         // 0 左上 1 右上 2 左下 3 右下
            private float _moveDx, _moveDy;
            private PointF _drawStart;         // 图像坐标

            public AnnotCanvas()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                         | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
                TabStop = true;
            }

            public void SetImage(Bitmap bmp)
            {
                _bmp = bmp;
                _zoom = 1f;
                _mode = Mode.None;
                RecalcLayout();
            }

            public void ResetView()
            {
                _zoom = 1f;
                _mode = Mode.None;
                RecalcLayout();
            }

            private void RecalcLayout()
            {
                if (_bmp == null) { _scale = 1; _ox = _oy = 0; return; }
                float fit = Math.Min(Width / (float)_bmp.Width, Height / (float)_bmp.Height);
                fit = Math.Max(fit, 0.0001f);
                _scale = fit * _zoom;
                _ox = (Width - _bmp.Width * _scale) / 2f;
                _oy = (Height - _bmp.Height * _scale) / 2f;
            }

            private PointF ToScreen(float x, float y) { return new PointF(_ox + x * _scale, _oy + y * _scale); }
            private PointF ToImage(float sx, float sy) { return new PointF((sx - _ox) / _scale, (sy - _oy) / _scale); }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                RecalcLayout();
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(BackColor);
                if (_bmp == null)
                {
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    using (var br = new SolidBrush(Color.FromArgb(150, 150, 155)))
                        g.DrawString(string.IsNullOrEmpty(EmptyText) ? "图片不存在或无法打开，请检查图片目录" : EmptyText, Font, br, ClientRectangle, sf);
                    return;
                }
                g.InterpolationMode = _zoom > 2.5f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_bmp, _ox, _oy, _bmp.Width * _scale, _bmp.Height * _scale);

                for (int i = 0; i < Boxes.Count; i++)
                {
                    Box b = Boxes[i];
                    PointF p1 = ToScreen(b.X, b.Y);
                    PointF p2 = ToScreen(b.X + b.W, b.Y + b.H);
                    RectangleF r = new RectangleF(p1.X, p1.Y, Math.Max(1, p2.X - p1.X), Math.Max(1, p2.Y - p1.Y));
                    Color c = b.cls == 1 ? Color.FromArgb(118, 185, 0) : Color.FromArgb(255, 64, 64);
                    bool sel = ReferenceEquals(b, Selected);
                    using (var pen = new Pen(sel ? Color.White : c, sel ? 3f : 2f))
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    using (var pen2 = new Pen(c, 1.2f))
                        g.DrawRectangle(pen2, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
                    if (sel)
                    {
                        using (var br = new SolidBrush(c))
                        {
                            foreach (PointF h in HandlePoints(r))
                                g.FillRectangle(br, h.X - 4, h.Y - 4, 8, 8);
                        }
                    }
                    // 左上角小标签显示类别（有 classes.txt 时就是真实缺陷名）
                    string tag = ClassNames.Short(Names, b.cls);
                    using (var br = new SolidBrush(c))
                    using (var f = Ui.Font(8f, FontStyle.Bold))
                    {
                        SizeF sz = g.MeasureString(tag, f);
                        float tw = (float)Math.Ceiling(sz.Width) + 6;
                        float ty = Math.Max(0, r.Y - 16);
                        g.FillRectangle(br, r.X, ty, tw, 16);
                        using (var br2 = new SolidBrush(Color.White))
                            g.DrawString(tag, f, br2, r.X + 3, ty + 1);
                    }
                }
            }

            private static PointF[] HandlePoints(RectangleF r)
            {
                return new[]
                {
                    new PointF(r.Left, r.Top), new PointF(r.Right, r.Top),
                    new PointF(r.Left, r.Bottom), new PointF(r.Right, r.Bottom),
                };
            }

            private RectangleF ScreenRect(Box b)
            {
                PointF p1 = ToScreen(b.X, b.Y);
                PointF p2 = ToScreen(b.X + b.W, b.Y + b.H);
                return new RectangleF(p1.X, p1.Y, p2.X - p1.X, p2.Y - p1.Y);
            }

            private int HitCorner(Box b, PointF pt)
            {
                RectangleF r = ScreenRect(b);
                PointF[] hs = HandlePoints(r);
                for (int i = 0; i < 4; i++)
                    if (Math.Abs(pt.X - hs[i].X) <= 8 && Math.Abs(pt.Y - hs[i].Y) <= 8) return i;
                return -1;
            }

            private Box HitBox(PointF pt)
            {
                for (int i = Boxes.Count - 1; i >= 0; i--)
                {
                    RectangleF r = ScreenRect(Boxes[i]);
                    r.Inflate(2, 2);
                    if (r.Contains(pt)) return Boxes[i];
                }
                return null;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
                if (_bmp == null) return;
                PointF pt = e.Location;
                if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
                {
                    _mode = Mode.Pan;
                    _lastPt = pt;
                    Cursor = Cursors.SizeAll;
                    return;
                }
                if (e.Button != MouseButtons.Left) return;

                if (Selected != null)
                {
                    int corner = HitCorner(Selected, pt);
                    if (corner >= 0)
                    {
                        _mode = Mode.Resize;
                        _resizeCorner = corner;
                        return;
                    }
                }
                Box hit = HitBox(pt);
                if (hit != null)
                {
                    Selected = hit;
                    _mode = Mode.Move;
                    PointF ip = ToImage(pt.X, pt.Y);
                    _moveDx = ip.X - hit.X;
                    _moveDy = ip.Y - hit.Y;
                    Invalidate();
                    return;
                }
                // 空白处按下：新增一个框
                PointF start = ToImage(pt.X, pt.Y);
                if (start.X < 0 || start.Y < 0 || start.X > _bmp.Width || start.Y > _bmp.Height) return;
                Box nb = new Box { x1 = start.X, y1 = start.Y, x2 = start.X, y2 = start.Y, cls = CurrentClass };
                Boxes.Add(nb);
                Selected = nb;
                _drawStart = start;
                _mode = Mode.Draw;
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_bmp == null || _mode == Mode.None) return;
                PointF pt = e.Location;
                float W = _bmp.Width, H = _bmp.Height;
                if (_mode == Mode.Pan)
                {
                    _ox += pt.X - _lastPt.X;
                    _oy += pt.Y - _lastPt.Y;
                    _lastPt = pt;
                    Invalidate();
                    return;
                }
                PointF ip = ToImage(pt.X, pt.Y);
                float x = Math.Max(0, Math.Min(W, ip.X)), y = Math.Max(0, Math.Min(H, ip.Y));
                if (_mode == Mode.Draw && Selected != null)
                {
                    Selected.x1 = _drawStart.X; Selected.y1 = _drawStart.Y;
                    Selected.x2 = x; Selected.y2 = y;
                    Invalidate();
                    return;
                }
                if (_mode == Mode.Move && Selected != null)
                {
                    float w = Selected.W, h = Selected.H;
                    float nx = Math.Max(0, Math.Min(W - w, x - _moveDx));
                    float ny = Math.Max(0, Math.Min(H - h, y - _moveDy));
                    Selected.x1 = nx; Selected.y1 = ny;
                    Selected.x2 = nx + w; Selected.y2 = ny + h;
                    Invalidate();
                    return;
                }
                if (_mode == Mode.Resize && Selected != null)
                {
                    switch (_resizeCorner)
                    {
                        case 0: Selected.x1 = x; Selected.y1 = y; break;
                        case 1: Selected.x2 = x; Selected.y1 = y; break;
                        case 2: Selected.x1 = x; Selected.y2 = y; break;
                        default: Selected.x2 = x; Selected.y2 = y; break;
                    }
                    Invalidate();
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (_mode == Mode.None) return;
                if (_mode == Mode.Draw && Selected != null)
                {
                    if (Selected.W < 3 || Selected.H < 3)
                    {
                        Boxes.Remove(Selected);
                        Selected = null;
                    }
                }
                if (_mode == Mode.Draw || _mode == Mode.Move || _mode == Mode.Resize)
                    Changed?.Invoke();
                _mode = Mode.None;
                Cursor = Cursors.Default;
                Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (_bmp == null) return;
                PointF before = ToImage(e.X, e.Y);
                float factor = e.Delta > 0 ? 1.2f : 1f / 1.2f;
                float newZoom = Math.Max(1f, Math.Min(24f, _zoom * factor));
                if (Math.Abs(newZoom - _zoom) < 1e-4f) return;
                // 先算旧缩放下的布局基准，再在新缩放下把鼠标指向的图像点拉回原位
                float fit = Math.Min(Width / (float)_bmp.Width, Height / (float)_bmp.Height);
                fit = Math.Max(fit, 0.0001f);
                _zoom = newZoom;
                _scale = fit * _zoom;
                _ox = e.X - before.X * _scale;
                _oy = e.Y - before.Y * _scale;
                Invalidate();
            }
        }
    }
}
