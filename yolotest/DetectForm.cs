using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
    /// 缺陷检测页：选图 / 框 ROI / 选模型 → 调 detect_server.py（常驻）或 detect.py（回退）→
    /// 可缩放的大图上叠检测框，右侧列表点击放大定位。
    /// </summary>
    public partial class DetectForm : Form
    {
        private string _detectImagePath;   // 当前选中的待检图片
        private bool _detecting;           // 识别进行中，禁止重复点击
        private float[] _roiNorm;          // 归一化检测区域 [x1,y1,x2,y2]，null = 全图

        // ---- 检测区域（ROI）持久化：存在项目根目录的 roi.json，重启后仍在 ----

        private string RoiFilePath()
        {
            return Path.Combine(AppEnv.Root, "roi.json");
        }

        public DetectForm()
        {
            InitializeComponent();

            // 检测区域（ROI）：框选完成回调 + 启动时读回上次保存的区域
            viewer.RoiSelected += Viewer_RoiSelected;
            LoadRoi();
            btnClearRoi.Enabled = _roiNorm != null;

            // 模型下拉框：扫描已有权重 + 读回上次导入/选择的模型
            // 每次展开下拉框都重新扫描，训练出新模型后无需重启程序
            cboModel.DropDown += cboModel_DropDown;
            LoadModels();

            // 顶栏排布用代码算（Anchor 在卡片里容易把按钮挤出可视区）
            cardTop.Resize += (s, e) => LayoutTop();
            LayoutTop();
            SetupTooltips();
            lblListEmpty.BringToFront();

            // 后台预先把常驻检测进程（含模型与 GPU 预热）拉起来，
            // 这样第一次点「开始识别」不用再等 8~10 秒的冷启动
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

        private void SetupTooltips()
        {
            if (components == null) components = new System.ComponentModel.Container();
            var tip = new ToolTip(components) { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            tip.SetToolTip(btnPickImage, "打开一张需要检查缺陷的新图片（支持 png / jpg / bmp）。");
            tip.SetToolTip(cboModel,
                "模型权重（best.pt）= 在「3. 训练模型」页训出的缺陷识别模型。\n" +
                "请选「默认模型」或你自己训练出的 best.pt；\n" +
                "底部标注「预训练起点权重」的仅用于训练起点，不能直接识别你的自定义缺陷。");
            tip.SetToolTip(btnPickModel, "选择一个存放 best.pt 或 best.onnx 的文件夹，自动导入最新最优模型。");
            tip.SetToolTip(btnSetRoi, "可选提速：在左图上拉出一个绿色方框，以后只检测框内区域（自动记住，速度约快 3 倍）。");
            tip.SetToolTip(btnClearRoi, "清除已保存的绿色检测区域，恢复检查整张图片。");
            tip.SetToolTip(btnDetect, "用当前选中的模型权重扫描图片并标出所有缺陷位置与置信度。");
            tip.SetToolTip(lstDetections, "点击任意一条缺陷记录，左侧大图会自动放大并定位到该缺陷处。");
        }

        /// <summary>顶栏三行紧凑 8px 网格布局：图片 / 模型+区域按钮 / 状态+开始检测缺陷</summary>
        private void LayoutTop()
        {
            if (cardTop == null || btnPickImage == null) return;
            int W = cardTop.ClientSize.Width;
            int padX = Ui.CardPad;
            int right = W - padX;
            int fieldLeft = 84;

            // 第一行：图片路径 + 选择图片
            int row1 = 18;
            btnPickImage.Top = row1;
            btnPickImage.Left = right - btnPickImage.Width;
            txtImagePath.Top = row1;
            txtImagePath.Left = fieldLeft;
            txtImagePath.Width = Math.Max(120, btnPickImage.Left - Ui.SpaceSm - txtImagePath.Left);
            lblImage.Left = padX;
            lblImage.Top = row1 + (txtImagePath.Height - lblImage.Height) / 2;

            // 第二行：模型下拉 + 选择模型 / 框检测区域 / 清除区域（右对齐，8px 间距）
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

            // 第三行：状态 + 开始识别
            int row3 = 100;
            btnDetect.Top = row3;
            btnDetect.Left = right - btnDetect.Width;
            lblDetectStatus.Top = row3 + (btnDetect.Height - lblDetectStatus.Height) / 2;
            lblDetectStatus.Left = fieldLeft;
            lblDetectStatus.Width = Math.Max(100, btnDetect.Left - 12 - lblDetectStatus.Left);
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
            btnClearRoi.Enabled = true;
            btnSetRoi.Text = "框选检测区域";
            SetStatus("✓ 检测区域已保存：之后只检绿框内，速度约快 3 倍（点「恢复全图检测」可取消）");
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
            else if (string.IsNullOrEmpty(_detectImagePath) &&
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
                    if (!double.TryParse(cells[col].Trim(), System.Globalization.NumberStyles.Float,
                                         System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
                    lastVal = v;
                    if (double.IsNaN(best) || v > best) best = v;
                }
                double use = isLast ? lastVal : best;
                if (double.IsNaN(use)) return "";
                return (isLast ? "末轮 mAP50 " : "mAP50 ") + use.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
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
            SetStatus(string.IsNullOrEmpty(it.Path)
                ? "当前模型：默认模型（runs\\poc\\weights 自动选择）"
                : "当前模型：" + it.Path);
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
            SetStatus("已清除检测区域，恢复全图检测");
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
            KillWorker();
            base.OnFormClosing(e);
        }

        private void btnPickImage_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*";
                dlg.Title = "选择待检测图片";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _detectImagePath = dlg.FileName;
                txtImagePath.Text = _detectImagePath;
                lstDetections.Items.Clear();
                lblListEmpty.Text = "图片已载入\r\n\r\n下一步：确认上方「模型权重」已选 best.pt，然后点击「开始检测缺陷」。";
                lblListEmpty.Visible = true;
                try
                {
                    viewer.LoadFile(_detectImagePath);
                    ApplyRoiToViewer();   // 画上已保存的检测区域（绿虚线）
                    SetStatus("✓ 图片已载入：滚轮缩放 / 拖动平移 / 双击复原。下一步：点击「开始检测缺陷」");
                }
                catch (Exception ex)
                {
                    SetStatus("图片加载失败：" + ex.Message, true);
                }
            }
        }

        private async void btnDetect_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            if (string.IsNullOrEmpty(_detectImagePath) || !File.Exists(_detectImagePath))
            {
                SetStatus("请先选择图片", true);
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

            _detecting = true;
            btnDetect.Enabled = false;
            btnPickImage.Enabled = false;
            btnPickModel.Enabled = false;
            cboModel.Enabled = false;
            lstDetections.Items.Clear();
            lblListEmpty.Text = "正在检测缺陷，请稍候…";
            lblListEmpty.Visible = true;
            viewer.Markers.Clear();      // 清掉上一轮检测框，原图保留可继续查看
            viewer.Invalidate();
            SetStatus("正在检测缺陷…", false);

            string image = _detectImagePath;
            ModelItem modelItem = cboModel.SelectedItem as ModelItem;
            string model = modelItem == null ? null : modelItem.Path;
            Tuple<List<DetImage>, string> result = null;
            string error = null;
            string tookTag = "";
            string scriptDir = AppEnv.Root;
            try
            {
                string outDir = Path.Combine(scriptDir, "检测结果",
                    "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                float[] roi = _roiNorm;
                string line = await Task.Run(() => RequestDetect(py, scriptDir, image, 0.25, outDir, roi, model));
                DetResponse resp = new JavaScriptSerializer().Deserialize<DetResponse>(line);
                if (!resp.ok) throw new Exception(resp.error);
                result = Tuple.Create(resp.results, resp.@out);
                tookTag = FormatCost(resp.seconds, resp.device);
            }
            catch (Exception ex)
            {
                // 常驻服务不可用时回退一次性进程：慢几秒但保证能用
                try
                {
                    result = await Task.Run(() => RunDetectOnce(py, script, image, model));
                }
                catch (Exception ex2)
                {
                    error = ex.Message + "（回退亦失败：" + ex2.Message + "）";
                }
            }

            _detecting = false;
            btnDetect.Enabled = true;
            btnPickImage.Enabled = true;
            btnPickModel.Enabled = true;
            cboModel.Enabled = true;

            if (error != null)
            {
                lblListEmpty.Text = "检测失败\r\n\r\n请查看上方红色状态栏报错，或切到左侧「0. 运行环境」检查环境与模型权重。";
                lblListEmpty.Visible = true;
                SetStatus("检测失败：" + error, true);
                return;
            }

            List<DetImage> list = result.Item1;
            if (list.Count == 0)
            {
                lblListEmpty.Text = "本次检测未返回结果，请重试。";
                lblListEmpty.Visible = true;
                SetStatus("检测完成：无结果");
                return;
            }

            DetImage img = list[0];
            viewer.Markers.Clear();
            lstDetections.BeginUpdate();
            for (int i = 0; i < img.boxes.Count; i++)
            {
                DetBox b = img.boxes[i];
                RectangleF rect = new RectangleF((float)b.x1, (float)b.y1,
                                                 (float)(b.x2 - b.x1), (float)(b.y2 - b.y1));
                // 检测框直接画在可缩放的原图上，放大后依然对准缺陷位置
                viewer.Markers.Add(new ImageViewer.Marker
                {
                    Rect = rect,
                    Label = $"#{i + 1} {b.name} {b.conf:F2}",
                    Color = Color.FromArgb(255, 64, 64),
                });
                lstDetections.Items.Add(new DetListItem($"#{i + 1}  {b.name}  置信度 {b.conf:F2}", b.crop, rect));
            }
            lstDetections.EndUpdate();
            if (img.boxes.Count == 0)
            {
                lblListEmpty.Text = "本次未检出缺陷（图片正常）\r\n\r\n如果肉眼看到缺陷却未检出：\r\n· 确认上方「模型权重」选了自己训练的 best.pt\r\n· 不要选底部「预训练起点权重」\r\n· 或回「3. 训练模型」增加标注样本后重训";
                lblListEmpty.Visible = true;
            }
            else
            {
                lblListEmpty.Visible = false;
            }
            viewer.Invalidate();
            if (string.IsNullOrEmpty(tookTag)) tookTag = FormatCost(img.seconds, img.device);
            string dirNote = string.IsNullOrEmpty(img.overview) ? "" : "    结果目录：" + Path.GetDirectoryName(img.overview);
            SetStatus(img.boxes.Count == 0
                ? $"检测完成：未发现缺陷 · {tookTag}{dirNote}"
                : $"检测完成：共发现 {img.boxes.Count} 处缺陷 · {tookTag}。点击右侧列表可自动放大定位{dirNote}");
        }

        private static string FormatCost(double seconds, string device)
        {
            if (seconds <= 0 && string.IsNullOrEmpty(device)) return "";
            string dev = string.IsNullOrEmpty(device) ? "" : "（" + device + "）";
            return (seconds > 0 ? seconds.ToString("F1") + " 秒" : "") + dev;
        }

        /// <summary>
        /// 回退路径：起一个一次性 python 子进程跑 detect.py，等它写完 JSON 后反序列化返回。
        /// 在后台线程执行，避免识别把界面卡死。
        /// </summary>
        private static Tuple<List<DetImage>, string> RunDetectOnce(string py, string script, string image, string model)
        {
            string scriptDir = Path.GetDirectoryName(script);
            string outDir = Path.Combine(scriptDir, "检测结果", "app_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string json = Path.Combine(Path.GetTempPath(), "yolo_detect_" + Guid.NewGuid().ToString("N") + ".json");

            string weightsArg = string.IsNullOrEmpty(model) ? "" : $" --weights \"{model}\"";
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = $"-B \"{script}\" \"{image}\" --out \"{outDir}\" --json \"{json}\"{weightsArg}",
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
                stdout = proc.StandardOutput.ReadToEnd();
                stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                exitCode = proc.ExitCode;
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
