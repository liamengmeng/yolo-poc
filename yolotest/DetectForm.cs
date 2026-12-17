using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 缺陷检测页：单张/多选/文件夹导入 → 框 ROI / 选模型 → 逐张流式调 detect_server.py（常驻）或 detect.py（回退）→
    /// 边检边看、上一张/下一张切换、右侧图片结果清单与当前图缺陷明细点击放大定位。
    /// </summary>
    public partial class DetectForm : Form
    {
        private static readonly string[] SupportedExts = new[] { ".png", ".jpg", ".jpeg", ".bmp" };

        private readonly List<DetectImageItem> _items = new List<DetectImageItem>();
        private int _currentIndex = -1;
        private string _loadedViewerPath;
        private string _lastImageFolder;
        private bool _detecting;
        private bool _suppressImageListSelect;
        private CancellationTokenSource _batchCts;
        private int _batchGeneration;
        private float[] _roiNorm;          // 归一化检测区域 [x1,y1,x2,y2]，null = 全图
        private Font _listBoldFont;

        private DetectImageItem CurrentItem
        {
            get { return (_currentIndex >= 0 && _currentIndex < _items.Count) ? _items[_currentIndex] : null; }
        }

        // ---- 检测区域（ROI）持久化：存在项目根目录的 roi.json，重启后仍在 ----

        private string RoiFilePath()
        {
            return Path.Combine(AppEnv.Root, "roi.json");
        }

        public DetectForm()
        {
            InitializeComponent();
            _listBoldFont = Ui.Font(8.5F, FontStyle.Bold);

            // 确保顶部分页条先停靠、大图视口填充剩余区域
            viewer.BringToFront();
            pnlViewBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Ui.Divider))
                    e.Graphics.DrawLine(pen, 0, pnlViewBar.Height - 1, pnlViewBar.Width, pnlViewBar.Height - 1);
            };
            pnlViewBar.Resize += (s, e) => LayoutViewBar();
            LayoutViewBar();

            // 检测区域（ROI）：框选完成回调 + 启动时读回上次保存的区域
            viewer.RoiSelected += Viewer_RoiSelected;
            LoadRoi();
            btnClearRoi.Enabled = _roiNorm != null;

            // 模型下拉框：扫描已有权重 + 读回上次导入/选择的模型
            // 每次展开下拉框都重新扫描，训练出新模型后无需重启程序
            cboModel.DropDown += cboModel_DropDown;
            LoadModels();

            // 顶栏与右侧双区排布用代码计算（避免 Anchor 挤压或溢出）
            cardTop.Resize += (s, e) => LayoutTop();
            cardList.Resize += (s, e) => LayoutRightCard();
            LayoutTop();
            LayoutRightCard();
            SetupTooltips();
            lblImagesEmpty.BringToFront();
            lblListEmpty.BringToFront();
            UpdateSummaryBar();
            UpdateActionButtons();

            // 后台预先把常驻检测进程（含模型与 GPU 预热）拉起来，
            // 这样第一次点「开始检测缺陷」不用再等 8~10 秒的冷启动
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (AppEnv.HasPython && File.Exists(Path.Combine(AppEnv.Root, "detect_server.py")))
                        EnsureWorker(AppEnv.PythonExe, AppEnv.Root);
                }
                catch { }
            });
        }

        private void DisposeExtraResources()
        {
            if (_batchCts != null)
            {
                try { _batchCts.Cancel(); } catch { }
                try { _batchCts.Dispose(); } catch { }
                _batchCts = null;
            }
            if (_listBoldFont != null)
            {
                _listBoldFont.Dispose();
                _listBoldFont = null;
            }
        }

        private void SetupTooltips()
        {
            if (components == null) components = new System.ComponentModel.Container();
            var tip = new ToolTip(components) { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            tip.SetToolTip(btnPickImage, "打开待检图片：支持单选，也可按住 Ctrl 或 Shift 多选多张图片（png / jpg / jpeg / bmp）。");
            tip.SetToolTip(btnPickFolder, "选择一个文件夹，自动导入该文件夹顶层全部图片（不扫描子文件夹，按文件名自然排序）。");
            tip.SetToolTip(btnPrev, "切换到上一张图片（也可按键盘 ← 左方向键）。");
            tip.SetToolTip(btnNext, "切换到下一张图片（也可按键盘 → 右方向键）。");
            tip.SetToolTip(cboModel,
                "模型权重（best.pt）= 在「3. 训练模型」页训出的缺陷识别模型。\n" +
                "请选「默认模型」或你自己训练出的 best.pt；\n" +
                "底部标注「预训练起点权重」的仅用于训练起点，不能直接识别你的自定义缺陷。");
            tip.SetToolTip(btnPickModel, "选择一个存放 best.pt 或 best.onnx 的文件夹，自动导入最新最优模型。");
            tip.SetToolTip(btnSetRoi, "可选提速：在左图上拉出一个绿色方框，以后只检测框内区域（自动记住，速度约快 3 倍）。");
            tip.SetToolTip(btnClearRoi, "清除已保存的绿色检测区域，恢复检查整张图片。");
            tip.SetToolTip(btnDetect, "逐张检测待检图片并实时出结果；中途停止后可再次点击只补检未完成的图片。");
            tip.SetToolTip(btnStop, "停止当前批量检测（等待当前这一张完成后停下，已完成的结果会保留）。");
            tip.SetToolTip(btnRedetectAll, "清空当前批已有结果，从第 1 张起重新检测全部图片（换模型或改区域后常用）。");
            tip.SetToolTip(lstImages, "显示每张图片的检测状态；点击任意一行可切换到该图查看原图或检测框。");
            tip.SetToolTip(lstDetections, "点击任意一条缺陷记录，左侧大图会自动放大并定位到该缺陷处。");
        }

        /// <summary>顶栏三行紧凑 8px 网格布局：图片双入口 / 模型+区域按钮 / 状态+停止+开始检测</summary>
        private void LayoutTop()
        {
            if (cardTop == null || btnPickImage == null) return;
            int W = cardTop.ClientSize.Width;
            int padX = Ui.CardPad;
            int right = W - padX;
            int fieldLeft = 84;

            // 第一行：图片路径 + 选择待检图片（可多选） + 选择文件夹
            int row1 = 18;
            btnPickFolder.Top = row1;
            btnPickFolder.Left = right - btnPickFolder.Width;
            btnPickImage.Top = row1;
            btnPickImage.Left = btnPickFolder.Left - Ui.SpaceSm - btnPickImage.Width;
            txtImagePath.Top = row1;
            txtImagePath.Left = fieldLeft;
            txtImagePath.Width = Math.Max(120, btnPickImage.Left - Ui.SpaceSm - txtImagePath.Left);
            lblImage.Left = padX;
            lblImage.Top = row1 + (txtImagePath.Height - lblImage.Height) / 2;

            // 第二行：模型下拉 + 导入模型目录 / 框选检测区域 / 恢复全图检测（右对齐，8px 间距）
            int row2 = 58;
            int x = right;
            btnClearRoi.Top = row2;
            btnClearRoi.Left = x - btnClearRoi.Width; x = btnClearRoi.Left - Ui.SpaceSm;
            btnSetRoi.Top = row2;
            btnSetRoi.Left = x - btnSetRoi.Width; x = btnSetRoi.Left - Ui.SpaceSm;
            btnPickModel.Top = row2;
            btnPickModel.Left = x - btnPickModel.Width; x = btnPickModel.Left - Ui.SpaceSm;
            cboModel.Top = row2 + (btnPickModel.Height - cboModel.Height) / 2;
            cboModel.Left = fieldLeft;
            cboModel.Width = Math.Max(140, x - cboModel.Left);
            lblModel.Left = padX;
            lblModel.Top = row2 + (btnPickModel.Height - lblModel.Height) / 2;

            // 第三行：状态 + 重新检测全部 + 停止检测 + 开始检测缺陷
            int row3 = 100;
            btnDetect.Top = row3;
            btnDetect.Left = right - btnDetect.Width;
            btnStop.Top = row3;
            btnStop.Left = btnDetect.Left - Ui.SpaceSm - btnStop.Width;
            btnRedetectAll.Top = row3;
            btnRedetectAll.Left = btnStop.Left - Ui.SpaceSm - btnRedetectAll.Width;
            lblDetectStatus.Top = row3;
            lblDetectStatus.Height = btnDetect.Height;
            lblDetectStatus.Left = padX;
            lblDetectStatus.Width = Math.Max(100, btnRedetectAll.Left - 12 - lblDetectStatus.Left);
        }

        private void LayoutViewBar()
        {
            if (pnlViewBar == null || lblCurrentFile == null) return;
            int w = pnlViewBar.ClientSize.Width;
            btnPrev.SetBounds(12, 7, 86, 28);
            lblPageIndex.SetBounds(102, 7, 88, 28);
            btnNext.SetBounds(194, 7, 86, 28);
            int fileLeft = 292;
            lblCurrentFile.SetBounds(fileLeft, 7, Math.Max(40, w - fileLeft - 12), 28);
        }

        private void LayoutRightCard()
        {
            if (cardList == null || lstImages == null || lstDetections == null) return;
            int W = cardList.ClientSize.Width;
            int H = cardList.ClientSize.Height;
            if (W <= 40 || H <= 240) return;

            int padX = 14;
            int innerW = Math.Max(80, W - padX * 2);
            int topH = Math.Max(190, Math.Min(H - 170, (int)(H * 0.54)));

            lblImagesTitle.SetBounds(padX, 12, innerW, 20);
            lblBatchSummary.SetBounds(padX, 35, innerW, 18);
            pbBatch.SetBounds(padX, 57, innerW, 6);

            int imgListTop = 69;
            int imgListH = Math.Max(60, topH - imgListTop - 8);
            lstImages.SetBounds(padX - 2, imgListTop, innerW + 4, imgListH);
            lblImagesEmpty.SetBounds(padX, imgListTop + 2, innerW, Math.Max(40, imgListH - 4));

            pnlListDivider.SetBounds(padX, topH, innerW, 1);

            int detTitleTop = topH + 10;
            lblListTitle.SetBounds(padX, detTitleTop, innerW, 20);
            int detListTop = detTitleTop + 24;
            int detListH = Math.Max(60, H - detListTop - 10);
            lstDetections.SetBounds(padX - 2, detListTop, innerW + 4, detListH);
            lblListEmpty.SetBounds(padX, detListTop + 2, innerW, Math.Max(40, detListH - 4));
        }

        private void SetStatus(string text, bool error = false)
        {
            lblDetectStatus.Text = text;
            lblDetectStatus.ForeColor = error ? Ui.Danger : Ui.Muted;
        }

        private void LoadRoi()
        {
            _roiNorm = null;
            try
            {
                string p = RoiFilePath();
                if (!File.Exists(p)) return;
                List<double> arr = new JavaScriptSerializer()
                    .Deserialize<List<double>>(File.ReadAllText(p, Encoding.UTF8));
                if (arr != null && arr.Count == 4)
                    _roiNorm = arr.Select(v => (float)v).ToArray();
            }
            catch { _roiNorm = null; }
        }

        private void SaveRoi()
        {
            try
            {
                string p = RoiFilePath();
                if (_roiNorm == null)
                {
                    if (File.Exists(p)) File.Delete(p);
                }
                else
                {
                    File.WriteAllText(p, new JavaScriptSerializer()
                        .Serialize(_roiNorm.Select(f => (double)f).ToList()), Encoding.UTF8);
                }
            }
            catch { }
        }

        /// <summary>把归一化区域换算成当前图像的像素矩形画到查看器上</summary>
        private void ApplyRoiToViewer()
        {
            if (_roiNorm == null || !viewer.HasImage) { viewer.RoiRect = null; return; }
            Size sz = viewer.ImageSize;
            viewer.RoiRect = new RectangleF(_roiNorm[0] * sz.Width, _roiNorm[1] * sz.Height,
                                            (_roiNorm[2] - _roiNorm[0]) * sz.Width,
                                            (_roiNorm[3] - _roiNorm[1]) * sz.Height);
        }

        private void Viewer_RoiSelected(RectangleF r)
        {
            Size sz = viewer.ImageSize;
            _roiNorm = new[]
            {
                r.X / sz.Width, r.Y / sz.Height,
                (r.X + r.Width) / sz.Width, (r.Y + r.Height) / sz.Height,
            };
            SaveRoi();
            btnClearRoi.Enabled = !_detecting;
            btnSetRoi.Text = "框选检测区域";
            string extra = _items.Any(it => it.Status == DetectItemStatus.Done)
                ? "（如需用新区域重测，点「重新检测全部」）"
                : "";
            SetStatus("✓ 检测区域已保存：之后只检绿框内，速度约快 3 倍（点「恢复全图检测」可取消）" + extra);
        }

        // ---- 模型导入/选择：已选模型持久化在项目根目录的 model.json ----

        private string ModelSettingPath()
        {
            return Path.Combine(AppEnv.Root, "model.json");
        }

        private string LoadSelectedModelPath()
        {
            try
            {
                string p = ModelSettingPath();
                if (!File.Exists(p)) return null;
                return new JavaScriptSerializer().Deserialize<string>(File.ReadAllText(p, Encoding.UTF8));
            }
            catch { return null; }
        }

        private void SaveSelectedModelPath(string path)
        {
            try
            {
                string p = ModelSettingPath();
                if (string.IsNullOrEmpty(path))
                {
                    if (File.Exists(p)) File.Delete(p);
                }
                else
                {
                    File.WriteAllText(p, new JavaScriptSerializer().Serialize(path), Encoding.UTF8);
                }
            }
            catch { }
        }

        private void AddModelItem(string display, string path)
        {
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                ModelItem it = cboModel.Items[i] as ModelItem;
                if (it != null && string.Equals(it.Path, path, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            cboModel.Items.Add(new ModelItem { Display = display, Path = path });
        }

        private void SelectModel(string path)
        {
            if (string.IsNullOrEmpty(path)) { cboModel.SelectedIndex = 0; return; }
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                ModelItem it = cboModel.Items[i] as ModelItem;
                if (it != null && string.Equals(it.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    cboModel.SelectedIndex = i;
                    return;
                }
            }
            cboModel.SelectedIndex = 0;
        }

        // 扫描时跳过的目录：虚拟环境/缓存里没有可用模型，递归进去只会拖慢界面
        private static readonly string[] ModelSkipDirs = new[] { ".venv", "__pycache__", ".git", "检测结果" };

        /// <summary>递归扫描 root 下所有 .pt / .onnx 模型文件</summary>
        private static void CollectModelFiles(string dir, List<string> files)
        {
            string[] subDirs;
            try { subDirs = Directory.GetDirectories(dir); }
            catch { return; }
            for (int i = 0; i < subDirs.Length; i++)
            {
                string name = Path.GetFileName(subDirs[i]);
                bool skip = false;
                for (int k = 0; k < ModelSkipDirs.Length; k++)
                    if (string.Equals(name, ModelSkipDirs[k], StringComparison.OrdinalIgnoreCase)) { skip = true; break; }
                if (!skip) CollectModelFiles(subDirs[i], files);
            }

            string[] fs;
            try { fs = Directory.GetFiles(dir); }
            catch { return; }
            for (int i = 0; i < fs.Length; i++)
            {
                string ext = Path.GetExtension(fs[i]).ToLowerInvariant();
                if (ext == ".pt" || ext == ".onnx") files.Add(fs[i]);
            }
        }

        /// <summary>下拉列表宽度按最长路径撑开，保证能看清 best.pt 前面的目录</summary>
        private void AdjustModelDropDownWidth()
        {
            int w = cboModel.Width;
            for (int i = 0; i < cboModel.Items.Count; i++)
            {
                string t = cboModel.Items[i].ToString();
                int tw = TextRenderer.MeasureText(t, cboModel.Font).Width + 24;
                if (tw > w) w = tw;
            }
            cboModel.DropDownWidth = Math.Min(w, 1400);
        }

        /// <summary>初始化/刷新模型下拉框：默认模型 + 自动扫描 yolo-poc 下所有模型 + 上次选中的模型</summary>
        private void LoadModels()
        {
            ModelItem cur = cboModel.SelectedItem as ModelItem;
            string keepPath = cur == null ? null : cur.Path;

            cboModel.Items.Clear();
            cboModel.Items.Add(new ModelItem { Display = "默认模型（runs\\poc\\weights 自动选择）", Path = null });

            string scriptDir = AppEnv.Root;
            if (Directory.Exists(scriptDir))
            {
                List<string> files = new List<string>();
                CollectModelFiles(scriptDir, files);
                // 排序：默认部署目录里的排最前（best 优先），其次其它训练结果（best 优先），预训练基础权重垫底
                files.Sort((a, b) =>
                {
                    int c = ModelRank(a, scriptDir).CompareTo(ModelRank(b, scriptDir));
                    if (c != 0) return c;
                    c = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                    return c;
                });

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<ModelItem> pretrained = new List<ModelItem>();
                for (int j = 0; j < files.Count; j++)
                {
                    // 同一份权重常被复制成多份（训练输出目录一份 + 部署到 runs\poc\weights 一份），
                    // 内容完全相同的只保留一项，避免下拉里出现一堆同名 best.pt
                    string md5 = FileMd5(files[j]);
                    if (!seen.Add(md5)) continue;

                    // 显示相对 yolo-poc 的路径：模型文件都叫 best.pt，靠前面的目录区分训练批次
                    string rel = files[j].Substring(scriptDir.Length).TrimStart('\\', '/');
                    string note;
                    if (IsPretrainedBase(files[j], scriptDir))
                    {
                        note = "预训练起点权重·未用于缺陷检测";
                    }
                    else if (rel.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
                    {
                        note = "ONNX·仅 CPU，较慢";
                    }
                    else
                    {
                        // 训练产出：补上训练时间与 mAP，方便区分是哪一轮、哪个模型
                        string info = File.GetLastWriteTime(files[j]).ToString("MM-dd HH:mm");
                        string map = ReadRunMap(files[j]);
                        if (map != "") info += " · " + map;
                        if (IsDeployedDir(files[j])) info += " · 默认部署";
                        note = info;
                    }

                    string display = rel + "（" + note + "）";
                    if (IsPretrainedBase(files[j], scriptDir))
                        pretrained.Add(new ModelItem { Display = display, Path = files[j] });
                    else
                        cboModel.Items.Add(new ModelItem { Display = display, Path = files[j] });
                }
                for (int j = 0; j < pretrained.Count; j++) cboModel.Items.Add(pretrained[j]);
            }

            string saved = LoadSelectedModelPath();
            bool savedMissing = false;
            if (!string.IsNullOrEmpty(keepPath))
            {
                // 刷新列表时保持当前选中的模型（外部导入的模型不在扫描目录里，需要补回列表）
                if (File.Exists(keepPath)) AddModelItem(keepPath, keepPath);
                SelectModel(keepPath);
            }
            else if (!string.IsNullOrEmpty(saved))
            {
                if (File.Exists(saved)) AddModelItem(saved, saved);
                else savedMissing = true;
                SelectModel(saved);
            }
            else
            {
                SelectModel(null);
            }
            if (savedMissing)
                SetStatus("上次选择的模型不存在：" + saved + "（已回退默认模型）", true);
            else if (_items.Count == 0 &&
                     !File.Exists(Path.Combine(AppEnv.WeightsDir, "best.pt")) &&
                     cboModel.Items.Count <= 1)
                SetStatus("提示：尚未发现训练好的权重 best.pt；若首次使用，请先按左侧 0 → 1-2 → 3 完成装环境、标注和训练并部署模型。");
            AdjustModelDropDownWidth();
        }

        private static readonly Dictionary<string, string> _md5Cache = new Dictionary<string, string>();

        /// <summary>文件 MD5（缓存结果）：用于识别内容完全相同的重复权重</summary>
        private static string FileMd5(string path)
        {
            FileInfo fi = new FileInfo(path);
            string key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            string val;
            lock (_md5Cache)
            {
                if (_md5Cache.TryGetValue(key, out val)) return val;
            }
            try
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                using (var fs = File.OpenRead(path))
                {
                    byte[] hash = md5.ComputeHash(fs);
                    val = BitConverter.ToString(hash).Replace("-", "");
                }
            }
            catch { val = key; }
            lock (_md5Cache) { _md5Cache[key] = val; }
            return val;
        }

        /// <summary>位于 runs\poc\weights 下的权重 = 检测页默认使用的部署模型</summary>
        private static bool IsDeployedDir(string path)
        {
            string dir = Path.GetDirectoryName(path) ?? "";
            return string.Equals(dir.TrimEnd('\\'), Path.Combine(AppEnv.Root, "runs", "poc", "weights"),
                                 StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>根目录下的 yolov8n.pt / yolo26l.pt 这类 COCO 预训练基础权重（训练起点，不是缺陷模型）</summary>
        private static bool IsPretrainedBase(string path, string root)
        {
            string dir = (Path.GetDirectoryName(path) ?? "").TrimEnd('\\');
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (!string.Equals(dir, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
            return name.StartsWith("yolo") && !name.StartsWith("yolo-poc");
        }

        /// <summary>排序权重：默认部署(0) < 其它训练结果(1) < 预训练基础权重(2)；同类里 best 在 last 前，pt 在 onnx 前</summary>
        private static int ModelRank(string path, string root)
        {
            int grp = IsPretrainedBase(path, root) ? 2 : (IsDeployedDir(path) ? 0 : 1);
            string name = Path.GetFileName(path).ToLowerInvariant();
            int kind = name.StartsWith("best") ? 0 : (name.StartsWith("last") ? 2 : 1);
            int fmt = name.EndsWith(".pt") ? 0 : 1;
            return grp * 100 + kind * 10 + fmt;
        }

        /// <summary>从训练目录的 results.csv 读 mAP50：best.pt 取历史最高，last.pt 取最后一轮</summary>
        private static string ReadRunMap(string weightsPath)
        {
            try
            {
                string wdir = Path.GetDirectoryName(weightsPath);
                string runDir = wdir == null ? null : Path.GetDirectoryName(wdir);
                if (runDir == null) return "";
                string csv = Path.Combine(runDir, "results.csv");
                if (!File.Exists(csv)) return "";
                string[] lines = File.ReadAllLines(csv);
                if (lines.Length < 2) return "";
                string[] head = lines[0].Split(',').Select(h => h.Trim()).ToArray();
                int col = Array.FindIndex(head, h => h == "metrics/mAP50(B)");
                if (col < 0) return "";
                bool isLast = Path.GetFileName(weightsPath).ToLowerInvariant().StartsWith("last");
                double best = double.NaN, lastVal = double.NaN;
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] cells = lines[i].Split(',');
                    if (col >= cells.Length) continue;
                    double v;
                    if (!double.TryParse(cells[col].Trim(), NumberStyles.Float,
                                         CultureInfo.InvariantCulture, out v)) continue;
                    lastVal = v;
                    if (double.IsNaN(best) || v > best) best = v;
                }
                double use = isLast ? lastVal : best;
                if (double.IsNaN(use)) return "";
                return (isLast ? "末轮 mAP50 " : "mAP50 ") + use.ToString("0.00", CultureInfo.InvariantCulture);
            }
            catch { return ""; }
        }

        private void cboModel_DropDown(object sender, EventArgs e)
        {
            LoadModels();
        }

        /// <summary>在所选文件夹里找模型：优先 best.pt，其次 best.onnx，再次任意 .pt/.onnx（多个取最新修改）</summary>
        private string FindModelInFolder(string folder)
        {
            List<string> files = new List<string>();
            CollectModelFiles(folder, files);
            if (files.Count == 0) return null;

            // 同一次训练会同时产出 best.pt 和 last.pt，优先 best
            List<string> best = new List<string>();
            for (int i = 0; i < files.Count; i++)
                if (string.Equals(Path.GetFileName(files[i]), "best.pt", StringComparison.OrdinalIgnoreCase))
                    best.Add(files[i]);
            if (best.Count == 0)
                for (int i = 0; i < files.Count; i++)
                    if (string.Equals(Path.GetFileName(files[i]), "best.onnx", StringComparison.OrdinalIgnoreCase))
                        best.Add(files[i]);
            List<string> pool = best.Count > 0 ? best : files;

            // 选中的父文件夹下可能有多轮训练结果，取最新修改的那个
            string newest = pool[0];
            DateTime newestTime = File.GetLastWriteTime(newest);
            for (int i = 1; i < pool.Count; i++)
            {
                DateTime t = File.GetLastWriteTime(pool[i]);
                if (t > newestTime) { newest = pool[i]; newestTime = t; }
            }
            return newest;
        }

        private void btnPickModel_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择模型所在文件夹（自动查找其中的 best.pt 等模型文件）";
                dlg.ShowNewFolderButton = false;
                ModelItem cur = cboModel.SelectedItem as ModelItem;
                if (cur != null && !string.IsNullOrEmpty(cur.Path) && File.Exists(cur.Path))
                    dlg.SelectedPath = Path.GetDirectoryName(cur.Path);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string path = FindModelInFolder(dlg.SelectedPath);
                if (string.IsNullOrEmpty(path))
                {
                    SetStatus("该文件夹下未找到模型文件（.pt / .onnx）：" + dlg.SelectedPath, true);
                    return;
                }
                AddModelItem(path, path);
                SelectModel(path);
                SaveSelectedModelPath(path);
                SetStatus("已导入模型：" + path);
            }
        }

        private void cboModel_SelectedIndexChanged(object sender, EventArgs e)
        {
            ModelItem it = cboModel.SelectedItem as ModelItem;
            if (it == null) return;
            string extra = _items.Any(x => x.Status == DetectItemStatus.Done)
                ? "（如需用新模型重测，点「重新检测全部」）"
                : "";
            SetStatus((string.IsNullOrEmpty(it.Path)
                ? "当前模型：默认模型（runs\\poc\\weights 自动选择）"
                : "当前模型：" + it.Path) + extra);
        }

        private void btnSetRoi_Click(object sender, EventArgs e)
        {
            if (!viewer.HasImage)
            {
                SetStatus("请先选择图片再框区域", true);
                return;
            }
            viewer.RoiMode = !viewer.RoiMode;
            btnSetRoi.Text = viewer.RoiMode ? "取消框选" : "框选检测区域";
            if (viewer.RoiMode)
                SetStatus("框选模式：在左侧大图上按住左键拖出要检测的区域，松开鼠标即自动保存");
        }

        private void btnClearRoi_Click(object sender, EventArgs e)
        {
            _roiNorm = null;
            viewer.RoiRect = null;
            viewer.Invalidate();
            SaveRoi();
            btnClearRoi.Enabled = false;
            string extra = _items.Any(x => x.Status == DetectItemStatus.Done)
                ? "（如需全图重测，点「重新检测全部」）"
                : "";
            SetStatus("已清除检测区域，恢复全图检测" + extra);
        }

        // 常驻检测进程（懒启动，全窗体共用一个）
        private static Process _worker;
        private static StreamWriter _workerIn;
        private static StreamReader _workerOut;
        private static readonly object _workerLock = new object();

        private static void KillWorker()
        {
            try
            {
                if (_workerIn != null) { _workerIn.Dispose(); _workerIn = null; }
                if (_workerOut != null) { _workerOut.Dispose(); _workerOut = null; }
                if (_worker != null)
                {
                    if (!_worker.HasExited) _worker.Kill();
                    _worker.Dispose();
                }
            }
            catch { }
            _worker = null;
        }

        /// <summary>启动常驻检测进程并等到 ready 行（跳过 ultralytics 的启动日志）</summary>
        private static void EnsureWorker(string py, string scriptDir)
        {
            lock (_workerLock)
            {
                if (_worker != null && !_worker.HasExited) return;
                KillWorker();
                string script = Path.Combine(scriptDir, "detect_server.py");
                if (!File.Exists(script)) throw new Exception("找不到 detect_server.py：" + script);

                Exception last = null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = py,
                            Arguments = "-B -X utf8 \"" + script + "\"",
                            WorkingDirectory = scriptDir,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = true,
                            StandardOutputEncoding = Encoding.UTF8,
                        };
                        AppEnv.ApplyPythonLaunch(psi, py);
                        _worker = new Process { StartInfo = psi };
                        _worker.Start();
                        // .NET Framework 没有 StandardInputEncoding：手动用 UTF-8 包装 stdin，
                        // 否则默认按系统 ANSI(GBK) 写，Python 的 UTF-8 模式会把中文路径读成乱码
                        _workerIn = new StreamWriter(_worker.StandardInput.BaseStream,
                            new UTF8Encoding(false)) { AutoFlush = true };
                        _workerOut = _worker.StandardOutput;

                        while (true)
                        {
                            Task<string> read = _workerOut.ReadLineAsync();
                            if (!read.Wait(180000)) { KillWorker(); throw new TimeoutException("检测服务启动超时"); }
                            if (read.Result == null) { KillWorker(); throw new Exception("检测服务意外退出"); }
                            if (read.Result.StartsWith("{") && read.Result.Contains("\"ready\"")) return;
                        }
                    }
                    catch (TimeoutException) { KillWorker(); throw; }
                    catch (Exception ex)
                    {
                        // 进程刚启动就退出（偶发的创建失败等）：稍等后重试
                        last = ex;
                        KillWorker();
                        if (attempt < 2) Thread.Sleep(400);
                    }
                }
                throw last ?? new Exception("检测服务启动失败");
            }
        }

        /// <summary>向常驻进程发一个检测请求，返回响应 JSON 行（model 为 null 表示使用默认模型）</summary>
        private static string RequestDetect(string py, string scriptDir, string image, double conf, string outDir, float[] roi, string model)
        {
            EnsureWorker(py, scriptDir);
            lock (_workerLock)
            {
                Dictionary<string, object> req = new Dictionary<string, object>
                {
                    { "images", new List<string> { image } },
                    { "conf", conf },
                    { "out", outDir },
                    { "model", string.IsNullOrEmpty(model) ? null : model },
                    { "roi", roi == null ? null : (object)new List<double>
                        { roi[0], roi[1], roi[2], roi[3] } },
                };
                _workerIn.WriteLine(new JavaScriptSerializer().Serialize(req));
                _workerIn.Flush();

                while (true)
                {
                    Task<string> read = _workerOut.ReadLineAsync();
                    if (!read.Wait(300000)) { KillWorker(); throw new TimeoutException("检测超时"); }
                    if (read.Result == null) { KillWorker(); throw new Exception("检测服务意外退出"); }
                    if (!read.Result.StartsWith("{")) continue;   // 跳过可能的杂散日志行
                    return read.Result;
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_batchCts != null)
            {
                try { _batchCts.Cancel(); } catch { }
            }
            KillWorker();
            base.OnFormClosing(e);
        }

        // ---- 批量导入、导航与切图 ----

        private static bool IsSupportedImageFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            for (int i = 0; i < SupportedExts.Length; i++)
                if (string.Equals(ext, SupportedExts[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private void btnPickImage_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*";
                dlg.Title = "选择待检测图片（可按 Ctrl / Shift 多选）";
                dlg.Multiselect = true;
                if (!string.IsNullOrEmpty(_lastImageFolder) && Directory.Exists(_lastImageFolder))
                    dlg.InitialDirectory = _lastImageFolder;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                if (dlg.FileNames != null && dlg.FileNames.Length > 0)
                {
                    try { _lastImageFolder = Path.GetDirectoryName(dlg.FileNames[0]); } catch { }
                }
                ImportImages(dlg.FileNames, false);
            }
        }

        private void btnPickFolder_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择待检图片所在文件夹（仅导入顶层 png / jpg / jpeg / bmp 图片，不扫描子文件夹）";
                dlg.ShowNewFolderButton = false;
                if (!string.IsNullOrEmpty(_lastImageFolder) && Directory.Exists(_lastImageFolder))
                    dlg.SelectedPath = _lastImageFolder;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string folder = dlg.SelectedPath;
                _lastImageFolder = folder;

                string[] allFiles;
                try
                {
                    allFiles = Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex)
                {
                    SetStatus("读取文件夹失败：" + ex.Message, true);
                    return;
                }

                List<string> imgs = new List<string>();
                for (int i = 0; i < allFiles.Length; i++)
                {
                    if (IsSupportedImageFile(allFiles[i]))
                        imgs.Add(allFiles[i]);
                }

                if (imgs.Count == 0)
                {
                    SetStatus("该文件夹顶层没有找到图片（支持 png / jpg / jpeg / bmp，不自动扫描子文件夹）：" + folder, true);
                    return;
                }

                ImportImages(imgs, true);
            }
        }

        private void ImportImages(IEnumerable<string> rawPaths, bool fromFolder)
        {
            if (rawPaths == null) return;

            List<string> rawList = new List<string>();
            foreach (string p in rawPaths)
            {
                if (!string.IsNullOrWhiteSpace(p)) rawList.Add(p);
            }
            if (rawList.Count == 0)
            {
                SetStatus("未选择任何图片", true);
                return;
            }

            // 去重并过滤不存在的路径；多选/文件夹时跳过非图片后缀，单选保留兜底错误提示
            bool filterExt = fromFolder || rawList.Count > 1;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> clean = new List<string>();
            for (int i = 0; i < rawList.Count; i++)
            {
                string full;
                try { full = Path.GetFullPath(rawList[i]); }
                catch { full = rawList[i].Trim(); }
                if (!File.Exists(full)) continue;
                if (filterExt && !IsSupportedImageFile(full)) continue;
                if (seen.Add(full)) clean.Add(full);
            }

            if (clean.Count == 0)
            {
                SetStatus("未找到可用的图片文件（支持 png / jpg / jpeg / bmp）", true);
                return;
            }

            clean.Sort(NaturalFileNameComparer.Instance);

            if (viewer.RoiMode)
            {
                viewer.RoiMode = false;
                btnSetRoi.Text = "框选检测区域";
            }

            _batchGeneration++;
            _items.Clear();
            _currentIndex = -1;
            _loadedViewerPath = null;

            _suppressImageListSelect = true;
            lstImages.BeginUpdate();
            try
            {
                lstImages.Items.Clear();
                for (int i = 0; i < clean.Count; i++)
                {
                    DetectImageItem item = new DetectImageItem
                    {
                        FilePath = clean[i],
                        FileName = Path.GetFileName(clean[i]),
                        Status = DetectItemStatus.Pending,
                    };
                    _items.Add(item);
                    lstImages.Items.Add(item);
                }
            }
            finally
            {
                lstImages.EndUpdate();
                _suppressImageListSelect = false;
            }

            lblImagesEmpty.Visible = false;
            ShowImageAt(0, true);
            UpdateSummaryBar();
            UpdateActionButtons();

            if (_items.Count == 1)
                SetStatus("✓ 已载入 1 张图片：滚轮缩放 / 拖动平移 / 双击复原。下一步：点击「开始检测缺陷」");
            else if (fromFolder)
                SetStatus(string.Format("✓ 已从文件夹导入 {0} 张图片（顶层自然排序），当前第 1/{0} 张。点「开始检测缺陷」将逐张出结果", _items.Count));
            else
                SetStatus(string.Format("✓ 已导入 {0} 张图片，当前第 1/{0} 张。点「开始检测缺陷」将逐张出结果，检测中可随时切图查看", _items.Count));
        }

        private void btnPrev_Click(object sender, EventArgs e)
        {
            NavigateRelative(-1);
        }

        private void btnNext_Click(object sender, EventArgs e)
        {
            NavigateRelative(1);
        }

        private void lstImages_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressImageListSelect) return;
            int idx = lstImages.SelectedIndex;
            if (idx < 0 || idx >= _items.Count || idx == _currentIndex) return;
            ShowImageAt(idx, true);
        }

        private void NavigateRelative(int delta)
        {
            if (_items.Count == 0) return;
            int next = _currentIndex + delta;
            if (next < 0)
            {
                if (!_detecting) SetStatus("已经是第一张图片了");
                return;
            }
            if (next >= _items.Count)
            {
                if (!_detecting) SetStatus("已经是最后一张图片了");
                return;
            }
            ShowImageAt(next, true);
        }

        private bool IsTextInputFocused()
        {
            Control c = ActiveControl;
            while (c is ContainerControl)
            {
                ContainerControl cc = (ContainerControl)c;
                if (cc.ActiveControl == null || cc.ActiveControl == c) break;
                c = cc.ActiveControl;
            }
            if (c is TextBoxBase || c is UiTextBox) return true;
            ComboBox cb = c as ComboBox;
            if (cb != null && cb.DroppedDown) return true;
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Visible && Enabled && _items.Count > 1 && (keyData == Keys.Left || keyData == Keys.Right))
            {
                if (!IsTextInputFocused())
                {
                    NavigateRelative(keyData == Keys.Left ? -1 : 1);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ShowImageAt(int idx, bool reloadImage)
        {
            if (idx < 0 || idx >= _items.Count) return;

            _currentIndex = idx;
            DetectImageItem item = _items[idx];

            if (lstImages.SelectedIndex != idx)
            {
                _suppressImageListSelect = true;
                try { lstImages.SelectedIndex = idx; }
                finally { _suppressImageListSelect = false; }
            }

            txtImagePath.Text = _items.Count == 1
                ? item.FilePath
                : string.Format("[第 {0}/{1} 张] {2}", idx + 1, _items.Count, item.FilePath);

            lblPageIndex.Text = string.Format("第 {0} / {1} 张", idx + 1, _items.Count);
            btnPrev.Enabled = idx > 0;
            btnNext.Enabled = idx < _items.Count - 1;

            if (reloadImage && !string.Equals(_loadedViewerPath, item.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    viewer.LoadFile(item.FilePath);
                    _loadedViewerPath = item.FilePath;
                }
                catch (Exception ex)
                {
                    _loadedViewerPath = null;
                    viewer.ClearImage();
                    viewer.RoiRect = null;
                    if (!_detecting)
                        SetStatus("图片加载失败（" + item.FileName + "）：" + ex.Message, true);
                }
            }

            viewer.Markers.Clear();
            if (item.Status == DetectItemStatus.Done && item.Boxes != null)
            {
                for (int i = 0; i < item.Boxes.Count; i++)
                {
                    DetBox b = item.Boxes[i];
                    viewer.Markers.Add(new ImageViewer.Marker
                    {
                        Rect = new RectangleF((float)b.x1, (float)b.y1,
                                              (float)(b.x2 - b.x1), (float)(b.y2 - b.y1)),
                        Label = string.Format("#{0} {1} {2:F2}", i + 1, b.name, b.conf),
                        Color = Color.FromArgb(255, 64, 64),
                    });
                }
            }
            ApplyRoiToViewer();
            viewer.Invalidate();

            UpdateCurrentFileBanner(item);
            RefreshCurrentDefectList(item);

            if (item.Status == DetectItemStatus.Failed && !_detecting && !string.IsNullOrEmpty(item.ErrorMessage))
                SetStatus("当前图检测失败（" + item.FileName + "）：" + item.ErrorMessage, true);
        }

        private void UpdateCurrentFileBanner(DetectImageItem item)
        {
            if (item == null)
            {
                lblCurrentFile.Text = "";
                lblCurrentFile.ForeColor = Ui.Muted;
                return;
            }
            string statusText;
            Color color;
            switch (item.Status)
            {
                case DetectItemStatus.Detecting:
                    statusText = "检测中…";
                    color = Ui.Warning;
                    break;
                case DetectItemStatus.Done:
                    if (item.Boxes != null && item.Boxes.Count > 0)
                    {
                        statusText = string.Format("检出 {0} 处缺陷", item.Boxes.Count);
                        color = Ui.Danger;
                    }
                    else
                    {
                        statusText = "正常·无缺陷";
                        color = Ui.Accent;
                    }
                    break;
                case DetectItemStatus.Failed:
                    statusText = "失败";
                    color = Ui.Danger;
                    break;
                case DetectItemStatus.Stopped:
                    statusText = "已停止";
                    color = Ui.Warning;
                    break;
                default:
                    statusText = "待检测";
                    color = Ui.Muted;
                    break;
            }
            lblCurrentFile.Text = item.FileName + " · " + statusText;
            lblCurrentFile.ForeColor = color;
        }

        private void RefreshCurrentDefectList(DetectImageItem item)
        {
            lstDetections.BeginUpdate();
            try
            {
                lstDetections.Items.Clear();
                if (item != null && item.Status == DetectItemStatus.Done && item.Boxes != null && item.Boxes.Count > 0)
                {
                    for (int i = 0; i < item.Boxes.Count; i++)
                    {
                        DetBox b = item.Boxes[i];
                        RectangleF rect = new RectangleF((float)b.x1, (float)b.y1,
                                                         (float)(b.x2 - b.x1), (float)(b.y2 - b.y1));
                        lstDetections.Items.Add(new DetListItem(
                            string.Format("#{0}  {1}  置信度 {2:F2}", i + 1, b.name, b.conf), b.crop, rect));
                    }
                }
            }
            finally
            {
                lstDetections.EndUpdate();
            }

            if (item == null)
            {
                lblListTitle.Text = "当前图缺陷明细（点击定位）";
                lblListEmpty.Text = "导入并检测后，此处显示当前图片的缺陷列表。\r\n点击任意一条，左侧大图会自动放大定位到该缺陷处。";
                lblListEmpty.Visible = true;
                return;
            }

            if (item.Status == DetectItemStatus.Done && item.Boxes != null && item.Boxes.Count > 0)
            {
                lblListTitle.Text = string.Format("当前图缺陷明细（{0} 处 · 点击定位）", item.Boxes.Count);
                lblListEmpty.Visible = false;
                return;
            }

            lblListTitle.Text = "当前图缺陷明细（点击定位）";
            lblListEmpty.Visible = true;
            switch (item.Status)
            {
                case DetectItemStatus.Pending:
                    lblListEmpty.Text = _items.Count == 1
                        ? "图片已载入\r\n\r\n下一步：确认上方「模型权重」已选 best.pt，然后点击「开始检测缺陷」。"
                        : "当前图片待检测\r\n\r\n点「开始检测缺陷」后会逐张出结果；检测中可随时切图先看已完成的图片。";
                    break;
                case DetectItemStatus.Detecting:
                    lblListEmpty.Text = "正在检测当前图片，请稍候…\r\n\r\n你也可以点「上一张 / 下一张」或上方清单先查看其他图片。";
                    break;
                case DetectItemStatus.Stopped:
                    lblListEmpty.Text = "该图片尚未完成检测（已停止）\r\n\r\n点击右上角「补检未完成」可继续检测剩余图片，已检完的不会重复运行。";
                    break;
                case DetectItemStatus.Failed:
                    lblListEmpty.Text = "当前图片检测失败\r\n\r\n原因：" + (item.ErrorMessage ?? "未知错误") +
                                        "\r\n\r\n可点击「补检未完成」重试，或切到左侧「0. 运行环境」检查环境与模型权重。";
                    break;
                case DetectItemStatus.Done:
                    lblListEmpty.Text = "本次未检出缺陷（图片正常）\r\n\r\n如果肉眼看到缺陷却未检出：\r\n· 确认上方「模型权重」选了自己训练的 best.pt\r\n· 不要选底部「预训练起点权重」\r\n· 或回「3. 训练模型」增加标注样本后重训";
                    break;
            }
        }

        private void RefreshImageListItem(int idx)
        {
            if (idx < 0 || idx >= _items.Count) return;
            try
            {
                if (lstImages.IsHandleCreated)
                    lstImages.Invalidate(lstImages.GetItemRectangle(idx));
                else
                    lstImages.Invalidate();
            }
            catch
            {
                lstImages.Invalidate();
            }
        }

        private void UpdateSummaryBar()
        {
            int total = _items.Count;
            if (total == 0)
            {
                lblImagesTitle.Text = "图片结果清单（0 张）";
                lblBatchSummary.Text = "支持多选图片或选择文件夹导入";
                pbBatch.Maximum = 100;
                pbBatch.Value = 0;
                return;
            }

            int done = 0, normal = 0, defects = 0, failed = 0, stopped = 0, detecting = 0;
            for (int i = 0; i < total; i++)
            {
                DetectImageItem it = _items[i];
                switch (it.Status)
                {
                    case DetectItemStatus.Done:
                        done++;
                        if (it.Boxes == null || it.Boxes.Count == 0) normal++;
                        else defects += it.Boxes.Count;
                        break;
                    case DetectItemStatus.Failed:
                        failed++;
                        break;
                    case DetectItemStatus.Stopped:
                        stopped++;
                        break;
                    case DetectItemStatus.Detecting:
                        detecting++;
                        break;
                }
            }

            lblImagesTitle.Text = string.Format("图片结果清单（共 {0} 张）", total);
            string summary = string.Format("已完成 {0}/{1} · 缺陷 {2} 处 · 正常 {3} 张 · 失败 {4} 张",
                done, total, defects, normal, failed);
            if (!_detecting && stopped > 0)
                summary += string.Format(" · 已停 {0}", stopped);
            else if (_detecting && detecting > 0)
                summary += " · 检测中";
            lblBatchSummary.Text = summary;

            pbBatch.Maximum = Math.Max(1, total);
            pbBatch.Value = Math.Min(total, done + failed);
        }

        private void UpdateActionButtons()
        {
            if (_detecting)
            {
                btnPickImage.Enabled = false;
                btnPickFolder.Enabled = false;
                btnPickModel.Enabled = false;
                cboModel.Enabled = false;
                btnSetRoi.Enabled = false;
                btnClearRoi.Enabled = false;
                btnDetect.Enabled = false;
                btnRedetectAll.Enabled = false;
                bool cancelling = _batchCts != null && _batchCts.IsCancellationRequested;
                btnStop.Enabled = !cancelling;
                return;
            }

            btnPickImage.Enabled = true;
            btnPickFolder.Enabled = true;
            btnPickModel.Enabled = true;
            cboModel.Enabled = true;
            btnSetRoi.Enabled = true;
            btnClearRoi.Enabled = _roiNorm != null;
            btnStop.Enabled = false;
            btnStop.Text = "停止检测";

            int total = _items.Count;
            if (total == 0)
            {
                btnDetect.Text = "开始检测缺陷";
                btnDetect.Enabled = true;
                btnRedetectAll.Enabled = false;
                return;
            }

            int done = 0, unfinished = 0;
            for (int i = 0; i < total; i++)
            {
                if (_items[i].Status == DetectItemStatus.Done) done++;
                else unfinished++;
            }

            if (done == 0)
            {
                btnDetect.Text = "开始检测缺陷";
                btnDetect.Enabled = true;
                btnRedetectAll.Enabled = unfinished > 0 && _items.Any(x => x.Status != DetectItemStatus.Pending);
            }
            else if (unfinished > 0)
            {
                btnDetect.Text = string.Format("补检未完成 ({0})", unfinished);
                btnDetect.Enabled = true;
                btnRedetectAll.Enabled = true;
            }
            else
            {
                btnDetect.Text = "全部已检完";
                btnDetect.Enabled = false;
                btnRedetectAll.Enabled = true;
            }
        }

        // ---- 批量流式检测 ----

        private void btnDetect_Click(object sender, EventArgs e)
        {
            StartBatchDetect(false);
        }

        private void btnRedetectAll_Click(object sender, EventArgs e)
        {
            StartBatchDetect(true);
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            if (!_detecting || _batchCts == null || _batchCts.IsCancellationRequested) return;
            _batchCts.Cancel();
            btnStop.Text = "正在停止…";
            btnStop.Enabled = false;
            SetStatus("正在停止检测，等待当前这一张完成…（已完成的结果会保留）");
        }

        private async void StartBatchDetect(bool redetectAll)
        {
            if (_detecting) return;
            if (_items.Count == 0)
            {
                SetStatus("请先选择图片或文件夹", true);
                return;
            }

            string py = AppEnv.PythonExe;
            string script = AppEnv.DetectScript;
            if (string.IsNullOrEmpty(py) || !File.Exists(py) ||
                string.IsNullOrEmpty(script) || !File.Exists(script))
            {
                SetStatus("运行环境未就绪：找不到 " + AppEnv.PythonHint + " 或 detect.py，请先切到左侧「0. 运行环境」一键安装", true);
                return;
            }

            List<int> targets = new List<int>();
            if (redetectAll)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    _items[i].Status = DetectItemStatus.Pending;
                    _items[i].Boxes.Clear();
                    _items[i].ErrorMessage = null;
                    _items[i].Seconds = 0;
                    _items[i].Device = null;
                    _items[i].OverviewPath = null;
                    _items[i].AnnotationsModified = false;
                    _items[i].MarkedAsNormal = false;
                    targets.Add(i);
                }
                lstImages.Invalidate();
                if (_currentIndex >= 0) ShowImageAt(_currentIndex, false);
            }
            else
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].NeedsDetect) targets.Add(i);
                }
            }

            if (targets.Count == 0)
            {
                SetStatus("所有图片都已检测完成，如需重测请点「重新检测全部」");
                UpdateActionButtons();
                return;
            }

            if (_batchCts != null)
            {
                try { _batchCts.Dispose(); } catch { }
            }
            _batchCts = new CancellationTokenSource();
            CancellationToken token = _batchCts.Token;
            int batchGen = ++_batchGeneration;

            _detecting = true;
            UpdateActionButtons();
            UpdateSummaryBar();

            ModelItem modelItem = cboModel.SelectedItem as ModelItem;
            string model = modelItem == null ? null : modelItem.Path;
            string scriptDir = AppEnv.Root;
            string outDir = Path.Combine(scriptDir, "检测结果",
                "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            float[] roi = _roiNorm == null ? null : (float[])_roiNorm.Clone();

            int total = _items.Count;
            double lastSeconds = 0;
            string lastDevice = "";

            for (int tIdx = 0; tIdx < targets.Count; tIdx++)
            {
                if (token.IsCancellationRequested || IsDisposed || batchGen != _batchGeneration)
                    break;

                int idx = targets[tIdx];
                DetectImageItem item = _items[idx];
                item.Status = DetectItemStatus.Detecting;
                item.ErrorMessage = null;
                RefreshImageListItem(idx);
                UpdateSummaryBar();

                if (idx == _currentIndex)
                {
                    UpdateCurrentFileBanner(item);
                    RefreshCurrentDefectList(item);
                }

                if (!token.IsCancellationRequested)
                {
                    SetStatus(total == 1
                        ? "正在检测缺陷，请稍候…"
                        : string.Format("正在检测第 {0}/{1} 张：{2}（检测中可随时切图查看已完成结果）",
                            idx + 1, total, item.FileName));
                }

                if (!File.Exists(item.FilePath))
                {
                    item.Status = DetectItemStatus.Failed;
                    item.ErrorMessage = "图片文件不存在：" + item.FilePath;
                    RefreshImageListItem(idx);
                    UpdateSummaryBar();
                    if (idx == _currentIndex) ShowImageAt(idx, false);
                    continue;
                }

                Tuple<List<DetImage>, string> result = null;
                string error = null;
                double imgSeconds = 0;
                string imgDevice = "";
                bool cancelledDuringFallback = false;

                try
                {
                    string imagePath = item.FilePath;
                    string line = await Task.Run(() => RequestDetect(py, scriptDir, imagePath, 0.25, outDir, roi, model));
                    DetResponse resp = new JavaScriptSerializer().Deserialize<DetResponse>(line);
                    if (resp == null) throw new Exception("检测服务返回空响应");
                    if (!resp.ok) throw new Exception(resp.error);
                    result = Tuple.Create(resp.results ?? new List<DetImage>(), resp.@out);
                    imgSeconds = resp.seconds;
                    imgDevice = resp.device;
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested)
                    {
                        cancelledDuringFallback = true;
                    }
                    else
                    {
                        // 常驻服务不可用时单张回退一次性进程：慢几秒但保证能用，且不中断后续图片
                        try
                        {
                            string imagePath = item.FilePath;
                            result = await Task.Run(() => RunDetectOnce(py, script, imagePath, model, outDir, token));
                        }
                        catch (OperationCanceledException)
                        {
                            cancelledDuringFallback = true;
                        }
                        catch (Exception ex2)
                        {
                            error = ex.Message + "（回退亦失败：" + ex2.Message + "）";
                        }
                    }
                }

                if (IsDisposed || batchGen != _batchGeneration)
                    return;

                if (cancelledDuringFallback)
                {
                    item.Status = DetectItemStatus.Stopped;
                    item.ErrorMessage = null;
                }
                else if (error != null)
                {
                    item.Status = DetectItemStatus.Failed;
                    item.ErrorMessage = error;
                }
                else
                {
                    List<DetImage> list = result == null ? null : result.Item1;
                    if (list == null || list.Count == 0)
                    {
                        item.Status = DetectItemStatus.Failed;
                        item.ErrorMessage = "本次检测未返回该图结果";
                    }
                    else
                    {
                        DetImage det = list[0];
                        item.Boxes = det.boxes ?? new List<DetBox>();
                        item.ImageWidth = det.width;
                        item.ImageHeight = det.height;
                        item.OverviewPath = det.overview;
                        item.Seconds = imgSeconds > 0 ? imgSeconds : det.seconds;
                        item.Device = !string.IsNullOrEmpty(imgDevice) ? imgDevice : det.device;
                        item.ErrorMessage = null;
                        item.Status = DetectItemStatus.Done;
                        lastSeconds = item.Seconds;
                        lastDevice = item.Device;
                    }
                }

                RefreshImageListItem(idx);
                UpdateSummaryBar();

                // 只在用户当前正好停留在刚完成的那一张时就地刷新框和明细；绝不自动跳图打断看图
                if (idx == _currentIndex)
                    ShowImageAt(_currentIndex, false);
            }

            if (IsDisposed || batchGen != _batchGeneration)
                return;

            bool stoppedByUser = token.IsCancellationRequested;
            if (stoppedByUser)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].Status == DetectItemStatus.Pending ||
                        _items[i].Status == DetectItemStatus.Detecting)
                    {
                        _items[i].Status = DetectItemStatus.Stopped;
                    }
                }
                lstImages.Invalidate();
                if (_currentIndex >= 0) ShowImageAt(_currentIndex, false);
            }

            _detecting = false;
            UpdateSummaryBar();
            UpdateActionButtons();

            // 汇总最终状态栏反馈
            int doneCount = 0, normalCount = 0, totalDefects = 0, failedCount = 0, stoppedCount = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem it = _items[i];
                if (it.Status == DetectItemStatus.Done)
                {
                    doneCount++;
                    if (it.Boxes == null || it.Boxes.Count == 0) normalCount++;
                    else totalDefects += it.Boxes.Count;
                }
                else if (it.Status == DetectItemStatus.Failed) failedCount++;
                else if (it.Status == DetectItemStatus.Stopped) stoppedCount++;
            }

            if (stoppedByUser)
            {
                SetStatus(string.Format(
                    "检测已停止：已完成 {0}/{1}（检出 {2} 处缺陷，{3} 张正常，失败 {4} 张，剩余 {5} 张可点「补检未完成」）",
                    doneCount, total, totalDefects, normalCount, failedCount, stoppedCount + failedCount));
                return;
            }

            if (total == 1)
            {
                DetectImageItem single = _items[0];
                if (single.Status == DetectItemStatus.Failed)
                {
                    SetStatus("检测失败：" + single.ErrorMessage, true);
                    return;
                }
                string tookTag = FormatCost(single.Seconds, single.Device);
                string dirNote = string.IsNullOrEmpty(single.OverviewPath) ? "" : "    结果目录：" + Path.GetDirectoryName(single.OverviewPath);
                SetStatus(single.Boxes.Count == 0
                    ? string.Format("检测完成：未发现缺陷 · {0}{1}", tookTag, dirNote)
                    : string.Format("检测完成：共发现 {0} 处缺陷 · {1}。点击右侧列表可自动放大定位{2}", single.Boxes.Count, tookTag, dirNote));
            }
            else
            {
                string lastTag = FormatCost(lastSeconds, lastDevice);
                string costNote = string.IsNullOrEmpty(lastTag) ? "" : " · 末张 " + lastTag;
                if (failedCount > 0)
                {
                    SetStatus(string.Format(
                        "批量检测完成：成功 {0}/{1} 张 · 共检出 {2} 处缺陷 · {3} 张正常 · 失败 {4} 张（切到失败图可查原因，点「补检未完成」可重试）{5}",
                        doneCount, total, totalDefects, normalCount, failedCount, costNote), true);
                }
                else
                {
                    SetStatus(string.Format(
                        "批量检测全部完成：共 {0} 张 · 检出 {1} 处缺陷 · {2} 张正常{3}。可点击「上一张 / 下一张」或右侧清单逐张核查",
                        total, totalDefects, normalCount, costNote));
                }
            }
        }

        private static string FormatCost(double seconds, string device)
        {
            if (seconds <= 0 && string.IsNullOrEmpty(device)) return "";
            string dev = string.IsNullOrEmpty(device) ? "" : "（" + device + "）";
            return (seconds > 0 ? seconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒" : "") + dev;
        }

        /// <summary>
        /// 回退路径：起一个一次性 python 子进程跑 detect.py，等它写完 JSON 后反序列化返回。
        /// 在后台线程执行，避免识别把界面卡死；支持中途取消时结束子进程。
        /// </summary>
        private static Tuple<List<DetImage>, string> RunDetectOnce(
            string py, string script, string image, string model, string outDir, CancellationToken token)
        {
            string scriptDir = Path.GetDirectoryName(script);
            if (string.IsNullOrEmpty(outDir))
                outDir = Path.Combine(scriptDir, "检测结果", "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string json = Path.Combine(Path.GetTempPath(), "yolo_detect_" + Guid.NewGuid().ToString("N") + ".json");

            string weightsArg = string.IsNullOrEmpty(model) ? "" : string.Format(" --weights \"{0}\"", model);
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = string.Format("-B \"{0}\" \"{1}\" --out \"{2}\" --json \"{3}\"{4}",
                    script, image, outDir, json, weightsArg),
                WorkingDirectory = scriptDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            AppEnv.ApplyPythonLaunch(psi, py);

            string stdout, stderr;
            int exitCode;
            using (Process proc = new Process { StartInfo = psi })
            {
                proc.Start();
                using (token.Register(() =>
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }))
                {
                    Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = proc.StandardError.ReadToEndAsync();
                    proc.WaitForExit();
                    stdout = outTask.Result;
                    stderr = errTask.Result;
                    exitCode = proc.ExitCode;
                }
            }

            if (token.IsCancellationRequested)
            {
                try { if (File.Exists(json)) File.Delete(json); } catch { }
                throw new OperationCanceledException(token);
            }

            if (exitCode != 0)
            {
                string tail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                int cut = Math.Max(0, tail.Length - 500);
                throw new Exception("python 退出码 " + exitCode + "：" + tail.Substring(cut).Trim());
            }
            if (!File.Exists(json))
            {
                throw new Exception("未生成结果 JSON：" + json);
            }

            string text = File.ReadAllText(json, Encoding.UTF8);
            File.Delete(json);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            List<DetImage> list = ser.Deserialize<List<DetImage>>(text);
            return Tuple.Create(list ?? new List<DetImage>(), outDir);
        }

        // ---- 右侧列表绘制与联动 ----

        private void lstImages_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _items.Count) return;
            DetectImageItem item = _items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color back = sel ? Ui.AccentSoft : ((e.Index % 2 == 1) ? Ui.RowAlt : Ui.Card);
            using (var b = new SolidBrush(back))
                e.Graphics.FillRectangle(b, e.Bounds);

            if (sel)
            {
                using (var ab = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(ab, e.Bounds.X, e.Bounds.Y + 4, 3, Math.Max(1, e.Bounds.Height - 8));
            }

            string badge;
            Color badgeColor;
            bool boldBadge = false;
            switch (item.Status)
            {
                case DetectItemStatus.Detecting:
                    badge = "检测中…";
                    badgeColor = Ui.Warning;
                    boldBadge = true;
                    break;
                case DetectItemStatus.Done:
                    if (item.Boxes != null && item.Boxes.Count > 0)
                    {
                        badge = string.Format("已完成·{0} 处缺陷", item.Boxes.Count);
                        badgeColor = Ui.Danger;
                        boldBadge = true;
                    }
                    else
                    {
                        badge = "正常·无缺陷";
                        badgeColor = Ui.Accent;
                    }
                    break;
                case DetectItemStatus.Failed:
                    badge = "失败";
                    badgeColor = Ui.Danger;
                    boldBadge = true;
                    break;
                case DetectItemStatus.Stopped:
                    badge = "已停止";
                    badgeColor = Ui.Warning;
                    break;
                default:
                    badge = "待检测";
                    badgeColor = Ui.Muted;
                    break;
            }

            int badgeW = Math.Min(122, Math.Max(80, e.Bounds.Width / 2));
            Rectangle nameRect = new Rectangle(
                e.Bounds.X + 10, e.Bounds.Y,
                Math.Max(20, e.Bounds.Width - badgeW - 18), e.Bounds.Height);
            Rectangle badgeRect = new Rectangle(
                e.Bounds.Right - badgeW - 8, e.Bounds.Y,
                badgeW, e.Bounds.Height);

            string nameText = string.Format("{0}. {1}", e.Index + 1, item.FileName);
            TextRenderer.DrawText(e.Graphics, nameText, lstImages.Font, nameRect,
                sel ? Ui.Text : Ui.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            Font badgeFont = (boldBadge && _listBoldFont != null) ? _listBoldFont : lstImages.Font;
            TextRenderer.DrawText(e.Graphics, badge, badgeFont, badgeRect, badgeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            using (var pen = new Pen(Ui.Divider))
                e.Graphics.DrawLine(pen, e.Bounds.X + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
        }

        private void lstDetections_SelectedIndexChanged(object sender, EventArgs e)
        {
            // 点列表项 = 大图放大跳转到该检出位置，比看小裁块直观
            DetListItem item = lstDetections.SelectedItem as DetListItem;
            if (item == null) return;
            viewer.ZoomToRect(item.Rect);
        }

        private void lstDetections_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var b = new SolidBrush(sel ? Ui.AccentSoft : Ui.Card))
                e.Graphics.FillRectangle(b, e.Bounds);
            if (sel)
            {
                using (var ab = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(ab, e.Bounds.X, e.Bounds.Y + 4, 3, Math.Max(1, e.Bounds.Height - 8));
            }
            object o = lstDetections.Items[e.Index];
            string text = o == null ? "" : o.ToString();
            Rectangle tr = new Rectangle(e.Bounds.X + 14, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 20), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, lstDetections.Font, tr, sel ? Ui.Text : Ui.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(Ui.Divider))
                e.Graphics.DrawLine(pen, e.Bounds.X + 12, e.Bounds.Bottom - 1, e.Bounds.Right - 12, e.Bounds.Bottom - 1);
        }
    }

    internal enum DetectItemStatus
    {
        Pending,
        Detecting,
        Done,
        Failed,
        Stopped
    }

    /// <summary>单张待检图片状态与结果（每张独立保存检测框与状态，为后续标注编辑预留位置）</summary>
    internal class DetectImageItem
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public DetectItemStatus Status { get; set; }
        public List<DetBox> Boxes { get; set; }
        public string ErrorMessage { get; set; }
        public double Seconds { get; set; }
        public string Device { get; set; }
        public string OverviewPath { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }

        // 预留给下一阶段（检测页标注编辑），第 1 阶段不做保存逻辑
        public bool AnnotationsModified { get; set; }
        public bool MarkedAsNormal { get; set; }

        public bool NeedsDetect { get { return Status != DetectItemStatus.Done; } }

        public DetectImageItem()
        {
            Boxes = new List<DetBox>();
            Status = DetectItemStatus.Pending;
        }
    }

    /// <summary>按文件名自然排序（如 1.png, 2.png, ..., 10.png），同文件名时按完整路径排序</summary>
    internal sealed class NaturalFileNameComparer : IComparer<string>
    {
        public static readonly NaturalFileNameComparer Instance = new NaturalFileNameComparer();

        public int Compare(string x, string y)
        {
            string nx = Path.GetFileName(x ?? "");
            string ny = Path.GetFileName(y ?? "");
            int c = CompareNatural(nx, ny);
            if (c != 0) return c;
            return StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }

        private static int CompareNatural(string a, string b)
        {
            int ia = 0, ib = 0;
            int la = a.Length, lb = b.Length;
            while (ia < la && ib < lb)
            {
                char ca = a[ia];
                char cb = b[ib];
                bool da = ca >= '0' && ca <= '9';
                bool db = cb >= '0' && cb <= '9';
                if (da && db)
                {
                    int sa = ia, sb = ib;
                    while (ia < la && a[ia] >= '0' && a[ia] <= '9') ia++;
                    while (ib < lb && b[ib] >= '0' && b[ib] <= '9') ib++;

                    int za = sa;
                    while (za < ia && a[za] == '0') za++;
                    int zb = sb;
                    while (zb < ib && b[zb] == '0') zb++;

                    int lenA = ia - za;
                    int lenB = ib - zb;
                    if (lenA != lenB) return lenA < lenB ? -1 : 1;

                    for (int k = 0; k < lenA; k++)
                    {
                        if (a[za + k] != b[zb + k])
                            return a[za + k] < b[zb + k] ? -1 : 1;
                    }

                    int rawLenA = ia - sa;
                    int rawLenB = ib - sb;
                    if (rawLenA != rawLenB) return rawLenA < rawLenB ? -1 : 1;
                }
                else
                {
                    char ua = char.ToUpperInvariant(ca);
                    char ub = char.ToUpperInvariant(cb);
                    if (ua != ub) return ua < ub ? -1 : 1;
                    ia++;
                    ib++;
                }
            }
            if (ia < la) return 1;
            if (ib < lb) return -1;
            return 0;
        }
    }

    /// <summary>模型下拉框条目：显示名 + 模型路径（null = 默认模型）</summary>
    internal class ModelItem
    {
        public string Display { get; set; }
        public string Path { get; set; }
        public override string ToString() { return Display; }
    }

    /// <summary>ListBox 条目：显示文本 + 裁块路径 + 原图坐标框（用于跳转放大）</summary>
    internal class DetListItem
    {
        public string Text { get; private set; }
        public string CropPath { get; private set; }
        public RectangleF Rect { get; private set; }
        public DetListItem(string text, string cropPath, RectangleF rect)
        { Text = text; CropPath = cropPath; Rect = rect; }
        public override string ToString() { return Text; }
    }

    /// <summary>detect.py 输出的 JSON 结构（键名必须与 Python 端一致）</summary>
    public class DetBox
    {
        public double x1 { get; set; }
        public double y1 { get; set; }
        public double x2 { get; set; }
        public double y2 { get; set; }
        public double conf { get; set; }
        public int cls { get; set; }
        public string name { get; set; }
        public string crop { get; set; }
    }

    public class DetImage
    {
        public string file { get; set; }
        public string overview { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public List<DetBox> boxes { get; set; }
        public double seconds { get; set; }
        public string device { get; set; }
        public DetImage() { boxes = new List<DetBox>(); }
    }

    /// <summary>detect_server.py 的响应结构</summary>
    public class DetResponse
    {
        public bool ok { get; set; }
        public string error { get; set; }
        public double seconds { get; set; }
        public string device { get; set; }
        public string @out { get; set; }
        public List<DetImage> results { get; set; }
        public DetResponse() { results = new List<DetImage>(); }
    }
}
