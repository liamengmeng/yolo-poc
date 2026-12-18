using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace yolotest
{
    /// <summary>YOLO 归一化标注框（[0,1] 相对坐标）</summary>
    public class YoloNormBox
    {
        public int Cls { get; set; }
        public double Cx { get; set; }
        public double Cy { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    /// <summary>
    /// 图像像素坐标标注框，供交互画布编辑使用（与 PseudoReviewForm.Box 保持一致的坐标语义）。
    /// </summary>
    public class AnnotBox
    {
        public float X1;
        public float Y1;
        public float X2;
        public float Y2;
        public int Cls;
        public double Conf;        // <= 0 表示人工编辑/新建/载入的框，不显示置信度
        public string FallbackName;

        public float X { get { return Math.Min(X1, X2); } }
        public float Y { get { return Math.Min(Y1, Y2); } }
        public float W { get { return Math.Abs(X2 - X1); } }
        public float H { get { return Math.Abs(Y2 - Y1); } }
        public RectangleF Rect { get { return new RectangleF(X, Y, W, H); } }

        public void Normalize()
        {
            float nx1 = Math.Min(X1, X2);
            float ny1 = Math.Min(Y1, Y2);
            float nx2 = Math.Max(X1, X2);
            float ny2 = Math.Max(Y1, Y2);
            X1 = nx1;
            Y1 = ny1;
            X2 = nx2;
            Y2 = ny2;
        }
    }

    /// <summary>
    /// 标注框几何命中、角手柄、配色与绘制公共逻辑（与 PseudoReviewForm.AnnotCanvas 保持统一）。
    /// </summary>
    public static class AnnotGeometry
    {
        public const float CornerHitRadiusPx = 8f;
        public const float BoxHitInflatePx = 3f;
        public const float MinBoxImagePx = 3f;
        public const float MinDrawScreenPx = 4f;

        private static readonly Color[] ExtraPalette = new[]
        {
            Color.FromArgb(235, 168, 52),   // 琥珀
            Color.FromArgb(64, 188, 255),   // 天蓝
            Color.FromArgb(196, 120, 255),  // 淡紫
            Color.FromArgb(255, 138, 61),   // 橙
        };

        public static float Clamp(float v, float min, float max)
        {
            if (max < min) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public static double ClampDouble(double v, double min, double max)
        {
            if (max < min) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        /// <summary>返回屏幕矩形四角手柄中心点：[0]=左上, [1]=右上, [2]=左下, [3]=右下</summary>
        public static PointF[] HandlePoints(RectangleF screenRect)
        {
            return new[]
            {
                new PointF(screenRect.Left, screenRect.Top),
                new PointF(screenRect.Right, screenRect.Top),
                new PointF(screenRect.Left, screenRect.Bottom),
                new PointF(screenRect.Right, screenRect.Bottom),
            };
        }

        /// <summary>命中角手柄，返回 0..3，未命中返回 -1</summary>
        public static int HitCorner(RectangleF screenRect, PointF screenPt)
        {
            PointF[] hs = HandlePoints(screenRect);
            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(screenPt.X - hs[i].X) <= CornerHitRadiusPx &&
                    Math.Abs(screenPt.Y - hs[i].Y) <= CornerHitRadiusPx)
                    return i;
            }
            return -1;
        }

        /// <summary>逆序命中测试（后画的顶层框优先），命中返回索引，否则返回 -1</summary>
        public static int HitBox(IList<AnnotBox> boxes, Func<AnnotBox, RectangleF> toScreenRect, PointF screenPt)
        {
            if (boxes == null || toScreenRect == null) return -1;
            for (int i = boxes.Count - 1; i >= 0; i--)
            {
                RectangleF r = toScreenRect(boxes[i]);
                r.Inflate(BoxHitInflatePx, BoxHitInflatePx);
                if (r.Contains(screenPt)) return i;
            }
            return -1;
        }

        /// <summary>类别配色：class0 红、class1 NVIDIA 绿，保持与伪标签核对器一致</summary>
        public static Color ClassColor(int cls)
        {
            if (cls == 1) return Color.FromArgb(118, 185, 0);
            if (cls <= 0) return Color.FromArgb(255, 64, 64);
            return ExtraPalette[(cls - 2) % ExtraPalette.Length];
        }

        public static string ResolveClassName(IList<string> classNames, int cls, string fallbackName)
        {
            if (classNames != null && cls >= 0 && cls < classNames.Count && !string.IsNullOrEmpty(classNames[cls]))
                return classNames[cls];
            if (!string.IsNullOrEmpty(fallbackName))
                return fallbackName;
            return "class" + cls;
        }

        /// <summary>绘制单个可编辑标注框、选中角手柄与类别角标</summary>
        public static void DrawBox(
            Graphics g,
            AnnotBox box,
            int index,
            RectangleF screenRect,
            bool selected,
            IList<string> classNames,
            Font tagFont)
        {
            if (g == null || box == null) return;
            RectangleF r = new RectangleF(
                screenRect.X,
                screenRect.Y,
                Math.Max(1f, screenRect.Width),
                Math.Max(1f, screenRect.Height));

            Color c = ClassColor(box.Cls);
            using (Pen pen = new Pen(selected ? Color.White : c, selected ? 3f : 2f))
                g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);

            if (selected)
            {
                using (Pen outer = new Pen(c, 1.2f))
                    g.DrawRectangle(outer, r.X - 1f, r.Y - 1f, r.Width + 2f, r.Height + 2f);

                using (SolidBrush br = new SolidBrush(c))
                using (Pen hp = new Pen(Color.White, 1f))
                {
                    PointF[] handles = HandlePoints(r);
                    for (int i = 0; i < handles.Length; i++)
                    {
                        PointF h = handles[i];
                        g.FillRectangle(br, h.X - 4f, h.Y - 4f, 8f, 8f);
                        g.DrawRectangle(hp, h.X - 4f, h.Y - 4f, 8f, 8f);
                    }
                }
            }

            string clsName = ResolveClassName(classNames, box.Cls, box.FallbackName);
            string tag = box.Conf > 0.0
                ? string.Format(CultureInfo.InvariantCulture, "#{0} {1} {2:F2}", index + 1, clsName, box.Conf)
                : string.Format(CultureInfo.InvariantCulture, "#{0} {1}", index + 1, clsName);

            SizeF sz = g.MeasureString(tag, tagFont);
            float tw = (float)Math.Ceiling(sz.Width) + 6f;
            float ty = Math.Max(0f, r.Y - 17f);
            double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            Color fg = luma >= 165.0 ? Color.FromArgb(11, 13, 15) : Color.White;

            using (SolidBrush bg = new SolidBrush(c))
            using (SolidBrush tb = new SolidBrush(fg))
            {
                g.FillRectangle(bg, r.X, ty, tw, 17f);
                g.DrawString(tag, tagFont, tb, r.X + 3f, ty + 1f);
            }
        }
    }

    /// <summary>
    /// YOLO 归一化标注 .txt 与 classes.txt 的公共读写工具（UTF-8 无 BOM）。
    /// </summary>
    public static class YoloLabelIO
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string GetLabelPath(string saveDir, string imageFilePath)
        {
            if (string.IsNullOrEmpty(saveDir) || string.IsNullOrEmpty(imageFilePath)) return null;
            string baseName = Path.GetFileNameWithoutExtension(imageFilePath);
            if (string.IsNullOrEmpty(baseName)) return null;
            return Path.Combine(saveDir, baseName + ".txt");
        }

        /// <summary>读取 YOLO 归一化 txt；空文件返回空列表</summary>
        public static List<YoloNormBox> ReadNormalized(string txtPath)
        {
            List<YoloNormBox> result = new List<YoloNormBox>();
            if (string.IsNullOrEmpty(txtPath) || !File.Exists(txtPath)) return result;

            foreach (string raw in File.ReadAllLines(txtPath, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0) continue;
                string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 5) continue;

                int c;
                double cx, cy, w, h;
                if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out c)) continue;
                if (!double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out cx)) continue;
                if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out cy)) continue;
                if (!double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out w)) continue;
                if (!double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) continue;

                result.Add(new YoloNormBox
                {
                    Cls = Math.Max(0, c),
                    Cx = AnnotGeometry.ClampDouble(cx, 0.0, 1.0),
                    Cy = AnnotGeometry.ClampDouble(cy, 0.0, 1.0),
                    W = AnnotGeometry.ClampDouble(w, 0.0, 1.0),
                    H = AnnotGeometry.ClampDouble(h, 0.0, 1.0),
                });
            }
            return result;
        }

        /// <summary>将归一化框按图像真实宽高转为像素坐标 DetBox 列表</summary>
        public static List<DetBox> ToDetBoxes(IList<YoloNormBox> normBoxes, int imgW, int imgH, IList<string> classNames)
        {
            List<DetBox> list = new List<DetBox>();
            if (normBoxes == null || imgW <= 0 || imgH <= 0) return list;

            for (int i = 0; i < normBoxes.Count; i++)
            {
                YoloNormBox nb = normBoxes[i];
                double x1 = AnnotGeometry.ClampDouble((nb.Cx - nb.W / 2.0) * imgW, 0.0, imgW);
                double y1 = AnnotGeometry.ClampDouble((nb.Cy - nb.H / 2.0) * imgH, 0.0, imgH);
                double x2 = AnnotGeometry.ClampDouble((nb.Cx + nb.W / 2.0) * imgW, 0.0, imgW);
                double y2 = AnnotGeometry.ClampDouble((nb.Cy + nb.H / 2.0) * imgH, 0.0, imgH);
                if (x2 - x1 < 1.0 || y2 - y1 < 1.0) continue;

                list.Add(new DetBox
                {
                    x1 = x1,
                    y1 = y1,
                    x2 = x2,
                    y2 = y2,
                    cls = nb.Cls,
                    conf = -1.0,
                    name = ClassNames.Short(classNames, nb.Cls),
                    crop = null,
                });
            }
            return list;
        }

        /// <summary>保存像素框为 YOLO 归一化 txt；无框时写出 0 字节空文件</summary>
        public static void SaveNormalized(string txtPath, IList<DetBox> boxes, int imgW, int imgH)
        {
            if (string.IsNullOrEmpty(txtPath))
                throw new ArgumentException("标注文件路径为空");

            string dir = Path.GetDirectoryName(txtPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            int W = Math.Max(1, imgW);
            int H = Math.Max(1, imgH);
            StringBuilder sb = new StringBuilder();

            if (boxes != null)
            {
                for (int i = 0; i < boxes.Count; i++)
                {
                    DetBox b = boxes[i];
                    double x1 = AnnotGeometry.ClampDouble(Math.Min(b.x1, b.x2), 0.0, W);
                    double y1 = AnnotGeometry.ClampDouble(Math.Min(b.y1, b.y2), 0.0, H);
                    double x2 = AnnotGeometry.ClampDouble(Math.Max(b.x1, b.x2), 0.0, W);
                    double y2 = AnnotGeometry.ClampDouble(Math.Max(b.y1, b.y2), 0.0, H);
                    if (x2 - x1 < 1.0 || y2 - y1 < 1.0) continue;

                    double cx = AnnotGeometry.ClampDouble((x1 + x2) / 2.0 / W, 0.0, 1.0);
                    double cy = AnnotGeometry.ClampDouble((y1 + y2) / 2.0 / H, 0.0, 1.0);
                    double bw = AnnotGeometry.ClampDouble((x2 - x1) / W, 0.0, 1.0);
                    double bh = AnnotGeometry.ClampDouble((y2 - y1) / H, 0.0, 1.0);

                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        "{0} {1:F6} {2:F6} {3:F6} {4:F6}\n",
                        Math.Max(0, b.cls), cx, cy, bw, bh));
                }
            }

            File.WriteAllText(txtPath, sb.ToString(), Utf8NoBom);
        }

        /// <summary>
        /// 确保保存目录内有 classes.txt：若目录内已存在 classes.txt，绝不覆盖；
        /// 若不存在且有有效类别名列表，则按索引顺序写一份 UTF-8 无 BOM 的 classes.txt。
        /// </summary>
        public static void EnsureClassesFile(string saveDir, IList<string> classNames)
        {
            if (string.IsNullOrEmpty(saveDir) || classNames == null || classNames.Count == 0) return;
            if (ClassNames.Exists(saveDir)) return;

            bool hasRealName = false;
            List<string> lines = new List<string>(classNames.Count);
            for (int i = 0; i < classNames.Count; i++)
            {
                string s = (classNames[i] ?? "").Trim();
                if (!string.IsNullOrEmpty(s))
                {
                    hasRealName = true;
                    lines.Add(s);
                }
                else
                {
                    lines.Add("class" + i);
                }
            }
            if (!hasRealName) return;

            if (!Directory.Exists(saveDir))
                Directory.CreateDirectory(saveDir);

            string p = ClassNames.FilePath(saveDir);
            if (!string.IsNullOrEmpty(p) && !File.Exists(p))
            {
                File.WriteAllText(p, string.Join("\n", lines) + "\n", Utf8NoBom);
            }
        }
    }

    /// <summary>
    /// 检测置信度旁路存储：YOLO 标注 .txt 只有 5 列（类别 + 归一化框），不含置信度。
    /// 为了重新打开图片/重启软件后识别框角标仍显示置信度，把「框 + 置信度」写入
    /// 数据集 .工作区/检测置信度/ 下的 json，读取 .txt 时按几何位置回填到 DetBox.conf。
    /// </summary>
    public static class DetConfStore
    {
        public class Entry
        {
            public int c { get; set; }      // 类别
            public double x { get; set; }   // 归一化中心 x
            public double y { get; set; }   // 归一化中心 y
            public double w { get; set; }   // 归一化宽
            public double h { get; set; }   // 归一化高
            public double s { get; set; }   // 置信度
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>旁路文件路径：.工作区/检测置信度/&lt;标注文件名&gt;_&lt;全路径哈希&gt;.json</summary>
        public static string PathFor(string labelTxtPath)
        {
            if (string.IsNullOrEmpty(labelTxtPath)) return null;
            string dir = DatasetManager.DetectConfDir;
            if (string.IsNullOrEmpty(dir)) return null;
            string full;
            try { full = Path.GetFullPath(labelTxtPath); } catch { full = labelTxtPath; }
            string stem = Path.GetFileNameWithoutExtension(full);
            if (string.IsNullOrEmpty(stem)) return null;
            return Path.Combine(dir, stem + "_" + ShortHash(full.ToLowerInvariant()) + ".json");
        }

        private static string ShortHash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    h ^= s[i];
                    h *= 16777619u;
                }
                return h.ToString("x8", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>保存置信度（只存 conf &gt; 0 的框；一个都没有则删除旧旁路文件）</summary>
        public static void Save(string labelTxtPath, IList<DetBox> boxes, int imgW, int imgH)
        {
            string p = PathFor(labelTxtPath);
            if (string.IsNullOrEmpty(p)) return;
            try
            {
                List<Entry> list = new List<Entry>();
                if (boxes != null && imgW > 0 && imgH > 0)
                {
                    for (int i = 0; i < boxes.Count; i++)
                    {
                        DetBox b = boxes[i];
                        if (b == null || b.conf <= 0.0) continue;
                        double x1 = Math.Min(b.x1, b.x2), x2 = Math.Max(b.x1, b.x2);
                        double y1 = Math.Min(b.y1, b.y2), y2 = Math.Max(b.y1, b.y2);
                        list.Add(new Entry
                        {
                            c = Math.Max(0, b.cls),
                            x = (x1 + x2) / 2.0 / imgW,
                            y = (y1 + y2) / 2.0 / imgH,
                            w = (x2 - x1) / imgW,
                            h = (y2 - y1) / imgH,
                            s = b.conf,
                        });
                    }
                }
                if (list.Count == 0)
                {
                    if (File.Exists(p)) File.Delete(p);
                    return;
                }
                string dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir)) DatasetManager.EnsureWorkspaceSubdir(dir);
                File.WriteAllText(p, new JavaScriptSerializer().Serialize(list), Utf8NoBom);
            }
            catch { }
        }

        /// <summary>按几何位置把旁路里的置信度回填到从 .txt 读出的框（同类且 IoU ≥ 0.6，按全局最优 IoU 优先一对一匹配）</summary>
        public static void Attach(string labelTxtPath, IList<DetBox> boxes, int imgW, int imgH)
        {
            if (boxes == null || boxes.Count == 0 || imgW <= 0 || imgH <= 0) return;
            string p = PathFor(labelTxtPath);
            if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
            try
            {
                List<Entry> list = new JavaScriptSerializer().Deserialize<List<Entry>>(File.ReadAllText(p, Encoding.UTF8));
                if (list == null || list.Count == 0) return;
                List<Tuple<double, int, int>> pairs = new List<Tuple<double, int, int>>();
                for (int i = 0; i < boxes.Count; i++)
                {
                    DetBox b = boxes[i];
                    if (b == null || b.conf > 0.0) continue;
                    double x1 = Math.Min(b.x1, b.x2) / imgW, x2 = Math.Max(b.x1, b.x2) / imgW;
                    double y1 = Math.Min(b.y1, b.y2) / imgH, y2 = Math.Max(b.y1, b.y2) / imgH;
                    for (int k = 0; k < list.Count; k++)
                    {
                        Entry e = list[k];
                        if (e == null || e.c != Math.Max(0, b.cls)) continue;
                        double ex1 = e.x - e.w / 2.0, ex2 = e.x + e.w / 2.0;
                        double ey1 = e.y - e.h / 2.0, ey2 = e.y + e.h / 2.0;
                        double ix = Math.Max(0.0, Math.Min(x2, ex2) - Math.Max(x1, ex1));
                        double iy = Math.Max(0.0, Math.Min(y2, ey2) - Math.Max(y1, ey1));
                        double inter = ix * iy;
                        double ua = (x2 - x1) * (y2 - y1) + e.w * e.h - inter;
                        double iou = ua > 0 ? inter / ua : 0;
                        if (iou >= 0.6)
                            pairs.Add(Tuple.Create(iou, i, k));
                    }
                }
                pairs.Sort((a, b) => b.Item1.CompareTo(a.Item1));
                bool[] usedBox = new bool[boxes.Count];
                bool[] usedEntry = new bool[list.Count];
                for (int idx = 0; idx < pairs.Count; idx++)
                {
                    int bi = pairs[idx].Item2;
                    int ei = pairs[idx].Item3;
                    if (usedBox[bi] || usedEntry[ei]) continue;
                    boxes[bi].conf = list[ei].s;
                    usedBox[bi] = true;
                    usedEntry[ei] = true;
                }
            }
            catch { }
        }
    }
}
