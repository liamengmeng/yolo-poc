using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    // =========================================================================
    // 1. TrainerForm 最小侵入扩展：供合并闭环读写训练目录并自动触发扫描
    // =========================================================================

    public partial class TrainerForm
    {
        /// <summary>
        /// 将训练图片目录与训练标注目录写入 %APPDATA%\YoloPOC\settings.json，
        /// 完整保留用户既有的模型、轮数、Batch 等训练参数。
        /// </summary>
        internal static void SaveDatasetDirsToSettings(string imagesDir, string labelsDir)
        {
            if (string.IsNullOrWhiteSpace(imagesDir) && string.IsNullOrWhiteSpace(labelsDir))
                return;

            try
            {
                JavaScriptSerializer json = new JavaScriptSerializer();
                Dictionary<string, object> d = null;
                string p = SettingsPath;
                if (File.Exists(p))
                {
                    try
                    {
                        d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(p, Encoding.UTF8));
                    }
                    catch { d = null; }
                }
                if (d == null) d = new Dictionary<string, object>();

                if (!string.IsNullOrWhiteSpace(imagesDir)) d["images"] = imagesDir.Trim();
                if (!string.IsNullOrWhiteSpace(labelsDir)) d["labels"] = labelsDir.Trim();

                string dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(p, json.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>
        /// 自动填入训练页图片目录与标注目录，并在未处于训练中时刷新数据集扫描。
        /// </summary>
        public void ApplyDatasetDirs(string imagesDir, string labelsDir, bool forceScan = true)
        {
            string img = string.IsNullOrWhiteSpace(imagesDir) ? "" : imagesDir.Trim();
            string lbl = string.IsNullOrWhiteSpace(labelsDir) ? "" : labelsDir.Trim();

            if (_running)
            {
                AppendLog("提示：当前正在训练中，已将新目录记入配置，本次训练结束后生效。");
                SaveDatasetDirsToSettings(img, lbl);
                return;
            }

            bool changed = !string.Equals(txtImages.Text ?? "", img, StringComparison.OrdinalIgnoreCase) ||
                           !string.Equals(txtLabels.Text ?? "", lbl, StringComparison.OrdinalIgnoreCase);

            _loading = true;
            try
            {
                if (!string.IsNullOrEmpty(img)) txtImages.Text = img;
                if (!string.IsNullOrEmpty(lbl)) txtLabels.Text = lbl;
            }
            finally
            {
                _loading = false;
            }

            if (changed || forceScan)
                OnPathsChanged();
            else
                SaveSettings();
        }
    }

    // =========================================================================
    // 2. DetectForm 合并到训练集入口、布局联动与本轮核对状态追踪
    // =========================================================================

    public partial class DetectForm
    {
        private bool _mergeLoopInited;
        private int _mergeTrackedGen = -1;
        private readonly HashSet<DetectImageItem> _mergeEditedItems = new HashSet<DetectImageItem>();
        private readonly HashSet<DetectImageItem> _mergeSavedItems = new HashSet<DetectImageItem>();
        private readonly HashSet<DetectImageItem> _mergeViewedItems = new HashSet<DetectImageItem>();

        private void DetectForm_MergeLoad(object sender, EventArgs e)
        {
            if (_mergeLoopInited) return;
            _mergeLoopInited = true;

            cardTop.Resize += (s, ev) => LayoutMergeButton();
            LayoutMergeButton();

            if (components == null) components = new System.ComponentModel.Container();
            ToolTip tip = new ToolTip(components) { AutoPopDelay = 20000, InitialDelay = 220, ReshowDelay = 120 };
            tip.SetToolTip(btnMergeToTrain,
                "将本轮已核对/修改过标注的图片与 .txt 合并到训练集，并更新 _人工标注.txt；\n" +
                "未核对的纯模型检测图会自动跳过，避免污染训练集和验证集。");

            btnPickLabelDir.EnabledChanged += (s, ev) => SyncMergeButtonEnabled();
            lblPageIndex.TextChanged += (s, ev) => { SyncMergeButtonEnabled(); TrackMergeCurrentState(); };
            lblCurrentFile.TextChanged += (s, ev) => TrackMergeCurrentState();
            viewer.BoxesModified += OnMergeBoxesModified;
            cboEditClass.SelectedIndexChanged += (s, ev) => TrackMergeCurrentState();
            btnDeleteBox.Click += (s, ev) => TrackMergeCurrentState();
            btnMarkNormal.Click += OnMergeMarkNormalClick;
            btnSaveAnnot.Click += OnMergeSaveAnnotClick;
            lblDetectStatus.TextChanged += OnMergeStatusChanged;

            SyncMergeButtonEnabled();
            TrackMergeCurrentState();
        }

        /// <summary>
        /// 在 LayoutTop() 之后重新排版第 2 行，使「选择保存目录」与「合并到训练集」并列右对齐，
        /// 保证在 1260×840 与最小 1120×780 窗口尺寸下均不挤压溢出。
        /// </summary>
        private void LayoutMergeButton()
        {
            if (cardTop == null || btnMergeToTrain == null || btnPickLabelDir == null || txtLabelDir == null)
                return;

            int W = cardTop.ClientSize.Width;
            int padX = Ui.CardPad;
            int right = W - padX;
            int fieldLeft = 84;
            int row2 = 50;

            btnMergeToTrain.Top = row2;
            btnMergeToTrain.Left = right - btnMergeToTrain.Width;

            btnPickLabelDir.Top = row2;
            btnPickLabelDir.Left = btnMergeToTrain.Left - Ui.SpaceSm - btnPickLabelDir.Width;

            txtLabelDir.Top = row2;
            txtLabelDir.Left = fieldLeft;
            txtLabelDir.Width = Math.Max(120, btnPickLabelDir.Left - Ui.SpaceSm - txtLabelDir.Left);
        }

        private void SyncMergeButtonEnabled()
        {
            if (btnMergeToTrain == null) return;
            btnMergeToTrain.Enabled = !_detecting && _items.Count > 0;
        }

        private void EnsureMergeGen()
        {
            if (_mergeTrackedGen != _batchGeneration)
            {
                _mergeTrackedGen = _batchGeneration;
                _mergeEditedItems.Clear();
                _mergeSavedItems.Clear();
                _mergeViewedItems.Clear();
            }
        }

        private void TrackMergeCurrentState()
        {
            EnsureMergeGen();
            DetectImageItem item = CurrentItem;
            if (item == null) return;

            if (viewer != null && viewer.HasImage)
                _mergeViewedItems.Add(item);
            if (item.AnnotationsModified)
                _mergeEditedItems.Add(item);
        }

        private void OnMergeBoxesModified()
        {
            EnsureMergeGen();
            DetectImageItem item = CurrentItem;
            if (item == null) return;
            _mergeEditedItems.Add(item);
            _mergeViewedItems.Add(item);
        }

        private void OnMergeMarkNormalClick(object sender, EventArgs e)
        {
            EnsureMergeGen();
            DetectImageItem item = CurrentItem;
            if (item == null) return;
            if (item.MarkedAsNormal && item.HasSavedLabel && item.EffectiveBoxCount == 0)
            {
                _mergeEditedItems.Add(item);
                _mergeSavedItems.Add(item);
                _mergeViewedItems.Add(item);
            }
        }

        private void OnMergeSaveAnnotClick(object sender, EventArgs e)
        {
            EnsureMergeGen();
            DetectImageItem item = CurrentItem;
            if (item == null) return;
            if (item.HasSavedLabel)
            {
                _mergeSavedItems.Add(item);
                _mergeViewedItems.Add(item);
            }
        }

        private void OnMergeStatusChanged(object sender, EventArgs e)
        {
            EnsureMergeGen();
            string txt = lblDetectStatus == null ? "" : (lblDetectStatus.Text ?? "");
            DetectImageItem item = CurrentItem;

            if (item != null && txt.StartsWith("✓ 已保存 ", StringComparison.Ordinal))
            {
                if (item.HasSavedLabel)
                {
                    _mergeSavedItems.Add(item);
                    _mergeViewedItems.Add(item);
                }
            }
            else if (item != null && txt.StartsWith("已标为正常并保存空标签：", StringComparison.Ordinal))
            {
                if (item.HasSavedLabel)
                {
                    _mergeEditedItems.Add(item);
                    _mergeSavedItems.Add(item);
                    _mergeViewedItems.Add(item);
                }
            }
            else if (txt.StartsWith("✓ 已设置标注保存目录：", StringComparison.Ordinal))
            {
                // 切换了标注保存目录后，把新目录下无标签的旧状态清理掉
                _mergeEditedItems.RemoveWhere(x => x == null || (!x.HasSavedLabel && !x.AnnotationsModified));
                _mergeSavedItems.RemoveWhere(x => x == null || (!x.HasSavedLabel && !x.AnnotationsModified));
            }
        }

        private void btnMergeToTrain_Click(object sender, EventArgs e)
        {
            if (_detecting) return;
            if (_items.Count == 0)
            {
                SetStatus("请先导入并检测或核对图片后再合并到训练集", true);
                return;
            }

            // 1. 先自动保存当前图（以及列表中任何未落盘的修改）
            viewer.CancelActiveEdit();
            TrackMergeCurrentState();

            HashSet<DetectImageItem> saveFailedItems = new HashSet<DetectImageItem>();
            bool anyAutoSaved = false;
            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem it = _items[i];
                if (it != null && it.AnnotationsModified)
                {
                    _mergeEditedItems.Add(it);
                    AutoSaveIfModified(it, i);
                    if (it.AnnotationsModified)
                        saveFailedItems.Add(it);
                    else
                        anyAutoSaved = true;
                }
            }
            if (anyAutoSaved)
                RefreshFilterAfterExternalChange();

            if (saveFailedItems.Count > 0)
            {
                SetStatus(string.Format("有 {0} 张图片自动保存标注失败（请先检查图片路径或保存目录权限）", saveFailedItems.Count), true);
            }

            // 2. 推断默认训练图片目录与训练标注目录，推断不到则弹目录选择
            string firstImg = _items.Count > 0 ? _items[0].FilePath : null;
            string inferredImgDir;
            string inferredLblDir;
            TrainMergeEngine.InferDefaultDirs(firstImg, _labelSaveDir, out inferredImgDir, out inferredLblDir);

            string trainImgDir = inferredImgDir;
            if (string.IsNullOrEmpty(trainImgDir))
            {
                trainImgDir = PickFolderForMerge(
                    "请选择训练图片目录（已核对的图片将复制到此处，不移动也不删除原图）",
                    Path.GetDirectoryName(firstImg ?? ""));
                if (string.IsNullOrEmpty(trainImgDir))
                {
                    SetStatus("已取消合并到训练集（未做任何改动）");
                    return;
                }
            }

            string trainLblDir = inferredLblDir;
            if (string.IsNullOrEmpty(trainLblDir))
            {
                string startHint = !string.IsNullOrEmpty(trainImgDir)
                    ? Directory.GetParent(trainImgDir) != null ? Directory.GetParent(trainImgDir).FullName : trainImgDir
                    : _labelSaveDir;
                trainLblDir = PickFolderForMerge(
                    "请选择训练标注目录（推荐选择「标注-训练」目录；若目录不存在可先新建）",
                    startHint);
                if (string.IsNullOrEmpty(trainLblDir))
                {
                    SetStatus("已取消合并到训练集（未做任何改动）");
                    return;
                }
            }

            // 3. 构建本轮候选快照
            List<TrainMergeCandidate> candidates = new List<TrainMergeCandidate>(_items.Count);
            for (int i = 0; i < _items.Count; i++)
            {
                DetectImageItem it = _items[i];
                if (it == null) continue;
                string labelPath = !string.IsNullOrEmpty(it.SavedLabelPath)
                    ? it.SavedLabelPath
                    : YoloLabelIO.GetLabelPath(_labelSaveDir, it.FilePath);

                candidates.Add(new TrainMergeCandidate
                {
                    ImagePath = it.FilePath,
                    FileName = it.FileName,
                    LabelPath = labelPath,
                    HasSavedLabel = it.HasSavedLabel && !string.IsNullOrEmpty(labelPath) && File.Exists(labelPath),
                    EditedInSession = _mergeEditedItems.Contains(it),
                    SavedInSession = _mergeSavedItems.Contains(it),
                    ViewedInSession = _mergeViewedItems.Contains(it),
                    MarkedAsNormal = it.MarkedAsNormal,
                    DetectedByModel = it.DetectedByModel,
                    Status = it.Status,
                    SaveFailed = saveFailedItems.Contains(it),
                });
            }

            // 4. 合并前预览与确认框（取消零改动）
            TrainMergePlan finalPlan;
            using (MergeConfirmDialog dlg = new MergeConfirmDialog(candidates, trainImgDir, trainLblDir, _classNames))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.CurrentPlan == null)
                {
                    SetStatus("已取消合并到训练集（未做任何改动）");
                    return;
                }
                finalPlan = dlg.CurrentPlan;
            }

            // 5. 记住目标目录并执行真实合并
            TrainMergeEngine.SaveRememberedDirs(finalPlan.TrainImagesDir, finalPlan.TrainLabelsDir);
            TrainMergeResult result = TrainMergeEngine.Execute(finalPlan);

            // 6. 写入训练页会读取的 settings.json 并实时刷新过滤列表
            TrainerForm.SaveDatasetDirsToSettings(finalPlan.TrainImagesDir, finalPlan.TrainLabelsDir);
            RefreshFilterAfterExternalChange();

            SetStatus(string.Format(
                "合并完成：新增图 {0} · 新增标 {1} · 更新标 {2} · 登记人工 {3} · 跳过未核对 {4} · 已在训练集跳过 {5} · 改名 {6}",
                result.AddedImageCount, result.AddedLabelCount, result.UpdatedLabelCount,
                result.RegisteredManualCount, result.SkippedUnverifiedCount,
                result.AlreadyInTrainSkippedCount, result.RenamedCount),
                result.Errors.Count > 0);

            // 7. 弹出结果汇总与一键跳训练页
            MainForm hostMain = FindHostMainForm();
            using (MergeResultDialog resDlg = new MergeResultDialog(result, finalPlan, hostMain != null))
            {
                resDlg.ShowDialog(this);
                if (resDlg.JumpToTrainer)
                {
                    if (hostMain != null)
                    {
                        hostMain.NavigateToTrainer(finalPlan.TrainImagesDir, finalPlan.TrainLabelsDir);
                    }
                    else
                    {
                        MessageBox.Show(
                            this,
                            "训练目录已自动写入配置：\n图片：" + finalPlan.TrainImagesDir +
                            "\n标注：" + finalPlan.TrainLabelsDir +
                            "\n\n请切换到「3. 训练模型」页即可看到已填好的目录。",
                            "已写入训练配置",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                }
            }
        }

        private string PickFolderForMerge(string description, string initialPath)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = description;
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(initialPath))
                {
                    try
                    {
                        if (Directory.Exists(initialPath)) dlg.SelectedPath = initialPath;
                        else
                        {
                            string p = Path.GetDirectoryName(initialPath);
                            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) dlg.SelectedPath = p;
                        }
                    }
                    catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return string.IsNullOrWhiteSpace(dlg.SelectedPath) ? null : dlg.SelectedPath.Trim();
            }
        }

        private MainForm FindHostMainForm()
        {
            Control c = this.Parent;
            while (c != null)
            {
                MainForm mf = c as MainForm;
                if (mf != null) return mf;
                c = c.Parent;
            }
            return Application.OpenForms.Count > 0 ? Application.OpenForms[0] as MainForm : null;
        }
    }

    // =========================================================================
    // 3. 合并引擎与数据模型（纯 C# 7 / .NET Framework 4.6.1）
    // =========================================================================

    internal sealed class TrainMergeCandidate
    {
        public string ImagePath { get; set; }
        public string FileName { get; set; }
        public string LabelPath { get; set; }
        public bool HasSavedLabel { get; set; }
        public bool EditedInSession { get; set; }
        public bool SavedInSession { get; set; }
        public bool ViewedInSession { get; set; }
        public bool MarkedAsNormal { get; set; }
        public bool DetectedByModel { get; set; }
        public DetectItemStatus Status { get; set; }
        public bool SaveFailed { get; set; }
    }

    internal enum TrainMergeActionKind
    {
        SkipUnverified,
        SkipMissingSource,
        SkipAlreadyInTrain,
        SkipProtectedExistingLabel,
        MergeNew,
        UpdateExistingLabel,
        RegisterManualOnly,
    }

    internal sealed class TrainMergeItemPlan
    {
        public TrainMergeCandidate Candidate { get; set; }
        public TrainMergeActionKind Action { get; set; }
        public string Reason { get; set; }
        public string SourceImagePath { get; set; }
        public string SourceLabelPath { get; set; }
        public string TargetImagePath { get; set; }
        public string TargetLabelPath { get; set; }
        public string TargetStem { get; set; }
        public string NormalizedLabelText { get; set; }
        public bool IsEmptyNormalLabel { get; set; }
        public bool NeedCopyImage { get; set; }
        public bool NeedWriteLabel { get; set; }
        public bool IsUpdateExistingLabel { get; set; }
        public bool Renamed { get; set; }
        public bool NeedRegisterManual { get; set; }
        public bool OverlapsExistingValidation { get; set; }
    }

    internal sealed class TrainMergePlan
    {
        public string TrainImagesDir { get; set; }
        public string TrainLabelsDir { get; set; }
        public IList<string> SourceClassNames { get; set; }
        public List<TrainMergeItemPlan> Items { get; set; }

        public int VerifiedCount { get; set; }
        public int ActionableMergeCount { get; set; }
        public int NewImageCount { get; set; }
        public int NewLabelCount { get; set; }
        public int UpdateLabelCount { get; set; }
        public int RegisterManualCount { get; set; }
        public int RenameCount { get; set; }
        public int EmptyNormalCount { get; set; }

        public int SkipUnverifiedCount { get; set; }
        public int SkipMissingCount { get; set; }
        public int SkipAlreadyInTrainCount { get; set; }
        public int SkipProtectedLabelCount { get; set; }

        public bool WillCreateClassesFile { get; set; }
        public bool TargetHasClassesFile { get; set; }
        public List<string> ValidationOverlapNames { get; set; }
        public List<string> Warnings { get; set; }
        public List<string> PreviewLines { get; set; }

        public TrainMergePlan()
        {
            Items = new List<TrainMergeItemPlan>();
            ValidationOverlapNames = new List<string>();
            Warnings = new List<string>();
            PreviewLines = new List<string>();
        }
    }

    internal sealed class TrainMergeResult
    {
        public int AddedImageCount { get; set; }
        public int AddedLabelCount { get; set; }
        public int UpdatedLabelCount { get; set; }
        public int RegisteredManualCount { get; set; }
        public int SkippedUnverifiedCount { get; set; }
        public int AlreadyInTrainSkippedCount { get; set; }
        public int ProtectedLabelSkippedCount { get; set; }
        public int MissingSourceSkippedCount { get; set; }
        public int RenamedCount { get; set; }
        public int EmptyNormalCount { get; set; }
        public bool CreatedClassesFile { get; set; }
        public List<string> Warnings { get; set; }
        public List<string> Errors { get; set; }

        public TrainMergeResult()
        {
            Warnings = new List<string>();
            Errors = new List<string>();
        }
    }

    internal static class TrainMergeEngine
    {
        private static readonly string[] ImageExts = new[] { ".png", ".jpg", ".jpeg", ".bmp" };
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Dictionary<string, string> Sha256Cache = new Dictionary<string, string>();

        private static string MergeSettingsPath
        {
            get { return Path.Combine(AppEnv.SettingsDir, "merge_settings.json"); }
        }

        public static void LoadRememberedDirs(out string imagesDir, out string labelsDir)
        {
            imagesDir = null;
            labelsDir = null;
            try
            {
                string p = MergeSettingsPath;
                if (!File.Exists(p)) return;
                Dictionary<string, object> d = new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(File.ReadAllText(p, Encoding.UTF8));
                if (d == null) return;
                object v;
                if (d.TryGetValue("trainImagesDir", out v) && v != null)
                {
                    string s = v.ToString().Trim();
                    if (IsUsableRememberedDir(s)) imagesDir = s;
                }
                if (d.TryGetValue("trainLabelsDir", out v) && v != null)
                {
                    string s = v.ToString().Trim();
                    if (IsUsableRememberedDir(s)) labelsDir = s;
                }
            }
            catch
            {
                imagesDir = null;
                labelsDir = null;
            }
        }

        public static void SaveRememberedDirs(string imagesDir, string labelsDir)
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>
                {
                    { "trainImagesDir", imagesDir ?? "" },
                    { "trainLabelsDir", labelsDir ?? "" },
                };
                File.WriteAllText(MergeSettingsPath, new JavaScriptSerializer().Serialize(d), Utf8NoBom);
            }
            catch { }
        }

        private static bool IsUsableRememberedDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                if (Directory.Exists(dir)) return true;
                string root = Path.GetPathRoot(dir);
                return !string.IsNullOrEmpty(root) && Directory.Exists(root);
            }
            catch { return false; }
        }

        private static string ReadJsonDir(string jsonPath, params string[] keys)
        {
            try
            {
                if (!File.Exists(jsonPath)) return null;
                Dictionary<string, object> d = new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(File.ReadAllText(jsonPath, Encoding.UTF8));
                if (d == null) return null;
                for (int i = 0; i < keys.Length; i++)
                {
                    object v;
                    if (d.TryGetValue(keys[i], out v) && v != null)
                    {
                        string s = v.ToString().Trim();
                        if (!string.IsNullOrEmpty(s) && Directory.Exists(s))
                            return s;
                    }
                }
            }
            catch { }
            return null;
        }

        private static string FindSiblingTrainLabelDir(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                string dir = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : Path.GetFullPath(path);
                if (string.IsNullOrEmpty(dir)) return null;
                if (string.Equals(Path.GetFileName(dir.TrimEnd('\\', '/')), "标注-训练", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(dir))
                    return dir;
                DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\', '/'));
                if (parent != null)
                {
                    string cand = Path.Combine(parent.FullName, "标注-训练");
                    if (Directory.Exists(cand)) return cand;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 默认推断训练图片目录与训练标注目录（纯只读，不创建任何目录）：
        /// 标注目录：上次记住 -> 同级「标注-训练」 -> settings.json / dataset.json 里的标注目录；
        /// 图片目录：上次记住 -> settings.json -> dataset.json。
        /// </summary>
        public static void InferDefaultDirs(
            string firstDetectImagePath,
            string detectLabelSaveDir,
            out string trainImagesDir,
            out string trainLabelsDir)
        {
            string remImg, remLbl;
            LoadRememberedDirs(out remImg, out remLbl);

            string trainJson = Path.Combine(AppEnv.SettingsDir, "settings.json");
            string dsJson = Path.Combine(AppEnv.SettingsDir, "dataset.json");

            // 1. 推断训练标注目录
            trainLabelsDir = null;
            if (!string.IsNullOrEmpty(remLbl) && Directory.Exists(remLbl))
            {
                trainLabelsDir = remLbl;
            }
            if (string.IsNullOrEmpty(trainLabelsDir))
                trainLabelsDir = FindSiblingTrainLabelDir(firstDetectImagePath);
            if (string.IsNullOrEmpty(trainLabelsDir))
                trainLabelsDir = FindSiblingTrainLabelDir(detectLabelSaveDir);

            if (string.IsNullOrEmpty(trainLabelsDir))
            {
                string fromTrain = ReadJsonDir(trainJson, "labels");
                string fromDsOut = ReadJsonDir(dsJson, "out");
                string fromDsLbl = ReadJsonDir(dsJson, "labels");
                string[] cands = new[] { fromTrain, fromDsLbl, fromDsOut };
                // 优先找名字是「标注-训练」或带 _人工标注.txt 的目录
                for (int i = 0; i < cands.Length; i++)
                {
                    string c = cands[i];
                    if (string.IsNullOrEmpty(c)) continue;
                    string sib = FindSiblingTrainLabelDir(c);
                    if (!string.IsNullOrEmpty(sib)) { trainLabelsDir = sib; break; }
                    if (File.Exists(Path.Combine(c, "_人工标注.txt"))) { trainLabelsDir = c; break; }
                }
                if (string.IsNullOrEmpty(trainLabelsDir) && !string.IsNullOrEmpty(fromTrain))
                    trainLabelsDir = fromTrain;
                if (string.IsNullOrEmpty(trainLabelsDir) && !string.IsNullOrEmpty(fromDsLbl))
                    trainLabelsDir = fromDsLbl;
            }

            // 2. 推断训练图片目录
            trainImagesDir = null;
            if (!string.IsNullOrEmpty(remImg) && Directory.Exists(remImg))
                trainImagesDir = remImg;
            if (string.IsNullOrEmpty(trainImagesDir))
                trainImagesDir = ReadJsonDir(trainJson, "images");
            if (string.IsNullOrEmpty(trainImagesDir))
                trainImagesDir = ReadJsonDir(dsJson, "images");
        }

        /// <summary>
        /// 只读预演：计算每张图将执行的操作、冲突改名、验证集重名警告与 classes.txt 冲突警告。
        /// </summary>
        public static TrainMergePlan BuildPlan(
            IList<TrainMergeCandidate> candidates,
            string trainImagesDir,
            string trainLabelsDir,
            IList<string> sourceClassNames)
        {
            TrainMergePlan plan = new TrainMergePlan
            {
                TrainImagesDir = string.IsNullOrWhiteSpace(trainImagesDir) ? "" : Path.GetFullPath(trainImagesDir.Trim()),
                TrainLabelsDir = string.IsNullOrWhiteSpace(trainLabelsDir) ? "" : Path.GetFullPath(trainLabelsDir.Trim()),
                SourceClassNames = sourceClassNames ?? new List<string>(),
            };

            // 扫描目标目录已有图片、已有标注、既有 _人工标注.txt（均为只读）
            Dictionary<string, List<string>> existingImagesByStem = ScanImagesByStem(plan.TrainImagesDir);
            Dictionary<string, string> existingLabelsByStem = ScanLabelsByStem(plan.TrainLabelsDir);
            HashSet<string> existingManualSet = ReadManualStems(plan.TrainLabelsDir);

            // 占用 stem 集合（含同批分配出的新 stem），防止改名后相互撞车
            HashSet<string> occupiedStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in existingImagesByStem.Keys) occupiedStems.Add(s);
            foreach (string s in existingLabelsByStem.Keys) occupiedStems.Add(s);
            foreach (string s in existingManualSet) occupiedStems.Add(s);

            Dictionary<string, string> batchStemImageHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> plannedManualAdditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> validationOverlapSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int maxUsedCls = -1;

            if (candidates != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    TrainMergeCandidate cand = candidates[i];
                    if (cand == null) continue;

                    // 最保守核对口径：必须存在有效保存 .txt，且满足以下三类之一：
                    // 1) 本轮编辑过框或标正常；2) 本轮手动点过保存；3) 保存目录已有 .txt 且本轮打开核对过。
                    bool verified = !cand.SaveFailed &&
                                    cand.HasSavedLabel &&
                                    (cand.EditedInSession || cand.SavedInSession || cand.ViewedInSession);

                    if (!verified)
                    {
                        plan.SkipUnverifiedCount++;
                        string why = cand.SaveFailed
                            ? "自动保存标注失败"
                            : (cand.DetectedByModel
                                ? "仅模型检出，尚未人工核对/编辑/保存"
                                : (cand.HasSavedLabel
                                    ? "目录虽有历史 .txt，但本轮未打开核对"
                                    : "未检出且未手动标注保存"));
                        plan.Items.Add(new TrainMergeItemPlan
                        {
                            Candidate = cand,
                            Action = TrainMergeActionKind.SkipUnverified,
                            Reason = why,
                        });
                        continue;
                    }

                    plan.VerifiedCount++;

                    if (string.IsNullOrEmpty(cand.ImagePath) || !File.Exists(cand.ImagePath) ||
                        string.IsNullOrEmpty(cand.LabelPath) || !File.Exists(cand.LabelPath))
                    {
                        plan.SkipMissingCount++;
                        plan.Items.Add(new TrainMergeItemPlan
                        {
                            Candidate = cand,
                            Action = TrainMergeActionKind.SkipMissingSource,
                            Reason = "原图或标注文件不存在",
                        });
                        continue;
                    }

                    string normalizedLabel;
                    int itemMaxCls;
                    ReadNormalizedLabelText(cand.LabelPath, out normalizedLabel, out itemMaxCls);
                    bool isEmptyNormal = string.IsNullOrEmpty(normalizedLabel);
                    if (itemMaxCls > maxUsedCls) maxUsedCls = itemMaxCls;

                    string origStem = Path.GetFileNameWithoutExtension(cand.ImagePath);
                    string ext = Path.GetExtension(cand.ImagePath);
                    if (string.IsNullOrEmpty(ext)) ext = ".png";

                    string srcHash = GetFileSha256(cand.ImagePath);

                    // 解析目标图片 stem（含同图幂等、先前改名副本幂等、同名不同图避让改名）
                    bool imgMatchedExisting;
                    bool renamed;
                    string targetStem = ResolveTargetStem(
                        cand.ImagePath,
                        srcHash,
                        origStem,
                        existingImagesByStem,
                        existingLabelsByStem,
                        occupiedStems,
                        batchStemImageHash,
                        out imgMatchedExisting,
                        out renamed);

                    string targetImgPath = FindExistingImagePath(existingImagesByStem, targetStem, cand.ImagePath, ext, plan.TrainImagesDir);
                    string targetLblPath = Path.Combine(plan.TrainLabelsDir, targetStem + ".txt");

                    bool needCopyImage = !imgMatchedExisting && !IsSamePath(cand.ImagePath, targetImgPath);
                    bool targetLblExists = File.Exists(targetLblPath);
                    bool sameLabelContent = false;
                    if (targetLblExists)
                    {
                        string existingNorm;
                        int dummyCls;
                        ReadNormalizedLabelText(targetLblPath, out existingNorm, out dummyCls);
                        sameLabelContent = string.Equals(existingNorm, normalizedLabel, StringComparison.Ordinal);
                    }

                    bool needWriteLabel = false;
                    bool isUpdateExistingLabel = false;
                    if (!targetLblExists)
                    {
                        needWriteLabel = true;
                    }
                    else if (!sameLabelContent)
                    {
                        // 人工优先：仅当本轮用户明确编辑过该图才更新目标已有标注；否则保护既有标注不覆盖
                        if (cand.EditedInSession)
                        {
                            needWriteLabel = true;
                            isUpdateExistingLabel = true;
                        }
                        else
                        {
                            plan.SkipProtectedLabelCount++;
                            plan.Items.Add(new TrainMergeItemPlan
                            {
                                Candidate = cand,
                                Action = TrainMergeActionKind.SkipProtectedExistingLabel,
                                Reason = "训练标注目录已有同名 .txt 且内容不同（人工优先，未覆盖）",
                                TargetStem = targetStem,
                            });
                            continue;
                        }
                    }

                    bool alreadyManual = existingManualSet.Contains(targetStem) || plannedManualAdditions.Contains(targetStem);
                    bool needRegisterManual = !alreadyManual;

                    if (!needCopyImage && !needWriteLabel && !needRegisterManual)
                    {
                        plan.SkipAlreadyInTrainCount++;
                        plan.Items.Add(new TrainMergeItemPlan
                        {
                            Candidate = cand,
                            Action = TrainMergeActionKind.SkipAlreadyInTrain,
                            Reason = "图片、标注与人工登记均已存在于训练集（幂等跳过）",
                            TargetStem = targetStem,
                        });
                        continue;
                    }

                    // 只要实际写入/更新/登记发生了才占坑，并计入汇总
                    occupiedStems.Add(targetStem);
                    batchStemImageHash[targetStem] = srcHash;
                    if (needRegisterManual) plannedManualAdditions.Add(targetStem);

                    if (needCopyImage) plan.NewImageCount++;
                    if (needWriteLabel)
                    {
                        if (isUpdateExistingLabel) plan.UpdateLabelCount++;
                        else plan.NewLabelCount++;
                    }
                    if (needRegisterManual) plan.RegisterManualCount++;
                    if (renamed) plan.RenameCount++;
                    if (isEmptyNormal) plan.EmptyNormalCount++;
                    plan.ActionableMergeCount++;

                    // 验证集保护检查：原基名或目标基名在既有 _人工标注.txt 中，且本次将新增或更新标注
                    bool overlapsVal = (needCopyImage || needWriteLabel) &&
                                       (existingManualSet.Contains(origStem) || existingManualSet.Contains(targetStem));
                    if (overlapsVal) validationOverlapSet.Add(targetStem);

                    TrainMergeActionKind kind = isUpdateExistingLabel
                        ? TrainMergeActionKind.UpdateExistingLabel
                        : ((needCopyImage || needWriteLabel) ? TrainMergeActionKind.MergeNew : TrainMergeActionKind.RegisterManualOnly);

                    string actionDesc = BuildItemSummary(needCopyImage, needWriteLabel, isUpdateExistingLabel, renamed, isEmptyNormal, needRegisterManual, targetStem, cand.FileName);
                    plan.Items.Add(new TrainMergeItemPlan
                    {
                        Candidate = cand,
                        Action = kind,
                        Reason = actionDesc,
                        SourceImagePath = cand.ImagePath,
                        SourceLabelPath = cand.LabelPath,
                        TargetImagePath = targetImgPath,
                        TargetLabelPath = targetLblPath,
                        TargetStem = targetStem,
                        NormalizedLabelText = normalizedLabel,
                        IsEmptyNormalLabel = isEmptyNormal,
                        NeedCopyImage = needCopyImage,
                        NeedWriteLabel = needWriteLabel,
                        IsUpdateExistingLabel = isUpdateExistingLabel,
                        Renamed = renamed,
                        NeedRegisterManual = needRegisterManual,
                        OverlapsExistingValidation = overlapsVal,
                    });
                    plan.PreviewLines.Add("· " + actionDesc);
                }
            }

            // 验证集重名警告
            if (validationOverlapSet.Count > 0)
            {
                List<string> overlapList = new List<string>(validationOverlapSet);
                overlapList.Sort(StringComparer.OrdinalIgnoreCase);
                plan.ValidationOverlapNames = overlapList;
                string sample = string.Join("、", overlapList.GetRange(0, Math.Min(5, overlapList.Count)).ToArray());
                if (overlapList.Count > 5) sample += " 等";
                plan.Warnings.Add(string.Format(
                    "验证集保护提醒：有 {0} 张待合并/更新图片已在目标目录「_人工标注.txt」验证名单中（{1}）。" +
                    "若之前勾选「验证集只用人工标注图」，合并/更新后验证集将不再独立于本轮检测反馈，后续验证 mAP 可能偏高。",
                    overlapList.Count, sample));
            }

            // classes.txt 检查与一致性警告
            plan.TargetHasClassesFile = !string.IsNullOrEmpty(plan.TrainLabelsDir) && ClassNames.Exists(plan.TrainLabelsDir);
            if (!plan.TargetHasClassesFile)
            {
                plan.WillCreateClassesFile = HasRealClassName(plan.SourceClassNames) &&
                                             (plan.NewLabelCount > 0 || plan.UpdateLabelCount > 0);
            }
            else
            {
                List<string> targetCls = ClassNames.Load(plan.TrainLabelsDir);
                List<string> mismatchNotes = CheckClassCompatibility(plan.SourceClassNames, targetCls, maxUsedCls);
                for (int i = 0; i < mismatchNotes.Count; i++)
                    plan.Warnings.Add(mismatchNotes[i]);
            }

            return plan;
        }


        private static string BuildItemSummary(
            bool copyImg, bool writeLbl, bool updateLbl, bool renamed, bool isEmpty, bool regManual,
            string targetStem, string origFileName)
        {
            List<string> tags = new List<string>();
            if (copyImg) tags.Add(renamed ? "复制并改名为 " + targetStem : "复制图片");
            if (writeLbl) tags.Add(updateLbl ? "更新已有标注" : (isEmpty ? "写空标签(正常)" : "写新标注"));
            if (regManual) tags.Add("登记人工");
            return string.Format("{0} → {1}", origFileName, string.Join(" + ", tags.ToArray()));
        }

        public static TrainMergeResult Execute(TrainMergePlan plan)
        {
            TrainMergeResult res = new TrainMergeResult();
            if (plan == null) return res;

            res.SkippedUnverifiedCount = plan.SkipUnverifiedCount;
            res.MissingSourceSkippedCount = plan.SkipMissingCount;
            res.AlreadyInTrainSkippedCount = plan.SkipAlreadyInTrainCount;
            res.ProtectedLabelSkippedCount = plan.SkipProtectedLabelCount;
            if (plan.Warnings != null)
                res.Warnings.AddRange(plan.Warnings);

            bool anyDirNeeded = false;
            for (int i = 0; i < plan.Items.Count; i++)
            {
                TrainMergeItemPlan it = plan.Items[i];
                if (it.NeedCopyImage || it.NeedWriteLabel || it.NeedRegisterManual)
                {
                    anyDirNeeded = true;
                    break;
                }
            }

            if (!anyDirNeeded)
                return res;

            try
            {
                if (!Directory.Exists(plan.TrainImagesDir))
                    Directory.CreateDirectory(plan.TrainImagesDir);
                if (!Directory.Exists(plan.TrainLabelsDir))
                    Directory.CreateDirectory(plan.TrainLabelsDir);
            }
            catch (Exception ex)
            {
                res.Errors.Add("创建目标目录失败：" + ex.Message);
                return res;
            }

            List<string> manualToAdd = new List<string>();

            for (int i = 0; i < plan.Items.Count; i++)
            {
                TrainMergeItemPlan it = plan.Items[i];
                if (!it.NeedCopyImage && !it.NeedWriteLabel && !it.NeedRegisterManual)
                    continue;

                bool itemSucceeded = true;

                if (it.NeedCopyImage)
                {
                    try
                    {
                        if (!IsSamePath(it.SourceImagePath, it.TargetImagePath))
                        {
                            if (!File.Exists(it.TargetImagePath))
                            {
                                File.Copy(it.SourceImagePath, it.TargetImagePath, false);
                                res.AddedImageCount++;
                                if (it.Renamed) res.RenamedCount++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        itemSucceeded = false;
                        res.Errors.Add(string.Format("复制图片失败（{0}）：{1}", it.Candidate.FileName, ex.Message));
                    }
                }

                if (itemSucceeded && it.NeedWriteLabel)
                {
                    try
                    {
                        File.WriteAllText(it.TargetLabelPath, it.NormalizedLabelText ?? "", Utf8NoBom);
                        if (it.IsUpdateExistingLabel) res.UpdatedLabelCount++;
                        else res.AddedLabelCount++;
                        if (it.IsEmptyNormalLabel) res.EmptyNormalCount++;
                    }
                    catch (Exception ex)
                    {
                        itemSucceeded = false;
                        res.Errors.Add(string.Format("写入标注失败（{0}）：{1}", it.TargetStem + ".txt", ex.Message));
                    }
                }

                if (itemSucceeded && it.NeedRegisterManual && !string.IsNullOrEmpty(it.TargetStem))
                {
                    manualToAdd.Add(it.TargetStem);
                }
            }

            // 更新 _人工标注.txt：保留原有名单，去重并入，格式与 auto_pseudo_label.py 一致（UTF-8 无 BOM，\n 换行）
            if (manualToAdd.Count > 0)
            {
                try
                {
                    res.RegisteredManualCount = AppendManualFile(plan.TrainLabelsDir, manualToAdd);
                }
                catch (Exception ex)
                {
                    res.Errors.Add("更新 _人工标注.txt 失败：" + ex.Message);
                }
            }

            // 处理 classes.txt：目标已有绝不覆盖；目标没有且有新写入标注时补写
            if (!ClassNames.Exists(plan.TrainLabelsDir) && (res.AddedLabelCount > 0 || res.UpdatedLabelCount > 0))
            {
                try
                {
                    YoloLabelIO.EnsureClassesFile(plan.TrainLabelsDir, plan.SourceClassNames);
                    res.CreatedClassesFile = ClassNames.Exists(plan.TrainLabelsDir);
                }
                catch (Exception ex)
                {
                    res.Errors.Add("写出 classes.txt 失败：" + ex.Message);
                }
            }

            return res;
        }

        private static int AppendManualFile(string trainLabelsDir, List<string> newStems)
        {
            string manPath = Path.Combine(trainLabelsDir, "_人工标注.txt");
            List<string> lines = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(manPath))
            {
                foreach (string raw in File.ReadAllLines(manPath, Encoding.UTF8))
                {
                    string s = raw.Trim().TrimStart('\uFEFF');
                    if (s.Length == 0) continue;
                    if (seen.Add(s)) lines.Add(s);
                }
            }

            int added = 0;
            for (int i = 0; i < newStems.Count; i++)
            {
                string s = (newStems[i] ?? "").Trim();
                if (s.Length == 0) continue;
                if (seen.Add(s))
                {
                    lines.Add(s);
                    added++;
                }
            }

            if (added > 0)
            {
                string body = string.Join("\n", lines.ToArray()) + "\n";
                File.WriteAllText(manPath, body, Utf8NoBom);
            }
            return added;
        }

        private static string ResolveTargetStem(
            string srcImagePath,
            string srcHash,
            string origStem,
            Dictionary<string, List<string>> existingImagesByStem,
            Dictionary<string, string> existingLabelsByStem,
            HashSet<string> occupiedStems,
            Dictionary<string, string> batchStemImageHash,
            out bool matchedExistingImage,
            out bool renamed)
        {
            matchedExistingImage = false;
            renamed = false;

            // 1. 先检查原始 stem 在本批内是否已经处理过
            string batchHash;
            if (batchStemImageHash.TryGetValue(origStem, out batchHash))
            {
                if (string.Equals(batchHash, srcHash, StringComparison.OrdinalIgnoreCase))
                {
                    matchedExistingImage = true;
                    return origStem;
                }
                // 本批已有同名不同图占用了 origStem → 走后续改名分支
            }
            else
            {
                // 检查目标图片目录中 origStem 是否已有图片
                List<string> existingPaths;
                if (existingImagesByStem.TryGetValue(origStem, out existingPaths) && existingPaths.Count > 0)
                {
                    if (AnyFileMatches(existingPaths, srcImagePath, srcHash))
                    {
                        matchedExistingImage = true;
                        return origStem;
                    }
                    // 同名但内容不同 → 不能覆盖，先查是否已有此前改名生成的相同内容副本（保证重复合并幂等）
                }
                else
                {
                    return origStem;
                }
            }

            // 2. 扫描 origStem_1, origStem_2... 看是否已存在内容完全相同的历史改名副本（确保幂等）
            for (int k = 1; k < 10000; k++)
            {
                string candStem = origStem + "_" + k.ToString(CultureInfo.InvariantCulture);

                string bh;
                if (batchStemImageHash.TryGetValue(candStem, out bh) &&
                    string.Equals(bh, srcHash, StringComparison.OrdinalIgnoreCase))
                {
                    matchedExistingImage = true;
                    renamed = true;
                    return candStem;
                }

                List<string> paths;
                if (existingImagesByStem.TryGetValue(candStem, out paths) && paths.Count > 0)
                {
                    if (AnyFileMatches(paths, srcImagePath, srcHash))
                    {
                        matchedExistingImage = true;
                        renamed = true;
                        return candStem;
                    }
                }
                else if (!occupiedStems.Contains(candStem) && !existingLabelsByStem.ContainsKey(candStem))
                {
                    // 找到最小未占用序号
                    renamed = true;
                    return candStem;
                }
            }

            renamed = true;
            return origStem + "_" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        }

        private static bool AnyFileMatches(List<string> candidatePaths, string srcPath, string srcHash)
        {
            if (candidatePaths == null) return false;
            long srcLen = SafeFileLength(srcPath);
            for (int i = 0; i < candidatePaths.Count; i++)
            {
                string p = candidatePaths[i];
                if (IsSamePath(p, srcPath)) return true;
                if (srcLen >= 0 && SafeFileLength(p) != srcLen) continue;
                if (string.Equals(GetFileSha256(p), srcHash, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string FindExistingImagePath(
            Dictionary<string, List<string>> existingImagesByStem,
            string targetStem,
            string srcPath,
            string srcExt,
            string trainImagesDir)
        {
            List<string> paths;
            if (existingImagesByStem.TryGetValue(targetStem, out paths) && paths.Count > 0)
            {
                long srcLen = SafeFileLength(srcPath);
                string srcHash = GetFileSha256(srcPath);
                for (int i = 0; i < paths.Count; i++)
                {
                    if (IsSamePath(paths[i], srcPath)) return paths[i];
                    if (srcLen >= 0 && SafeFileLength(paths[i]) == srcLen &&
                        string.Equals(GetFileSha256(paths[i]), srcHash, StringComparison.OrdinalIgnoreCase))
                        return paths[i];
                }
            }
            return Path.Combine(trainImagesDir, targetStem + srcExt);
        }

        private static Dictionary<string, List<string>> ScanImagesByStem(string dir)
        {
            Dictionary<string, List<string>> map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return map;
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(f);
                    bool supported = false;
                    for (int i = 0; i < ImageExts.Length; i++)
                    {
                        if (string.Equals(ext, ImageExts[i], StringComparison.OrdinalIgnoreCase))
                        {
                            supported = true;
                            break;
                        }
                    }
                    if (!supported) continue;
                    string stem = Path.GetFileNameWithoutExtension(f);
                    List<string> list;
                    if (!map.TryGetValue(stem, out list))
                    {
                        list = new List<string>();
                        map[stem] = list;
                    }
                    list.Add(f);
                }
            }
            catch { }
            return map;
        }

        private static Dictionary<string, string> ScanLabelsByStem(string dir)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return map;
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    if (!string.Equals(Path.GetExtension(name), ".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.StartsWith("_", StringComparison.Ordinal) || ClassNames.IsClassFile(name)) continue;
                    string stem = Path.GetFileNameWithoutExtension(name);
                    if (!map.ContainsKey(stem)) map[stem] = f;
                }
            }
            catch { }
            return map;
        }

        private static HashSet<string> ReadManualStems(string labelsDir)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(labelsDir)) return set;
                string man = Path.Combine(labelsDir, "_人工标注.txt");
                if (!File.Exists(man)) return set;
                foreach (string raw in File.ReadAllLines(man, Encoding.UTF8))
                {
                    string s = raw.Trim().TrimStart('\uFEFF');
                    if (s.Length > 0) set.Add(s);
                }
            }
            catch { }
            return set;
        }

        private static void ReadNormalizedLabelText(string txtPath, out string normalizedText, out int maxCls)
        {
            normalizedText = "";
            maxCls = -1;
            if (string.IsNullOrEmpty(txtPath) || !File.Exists(txtPath)) return;

            List<string> lines = new List<string>();
            foreach (string raw in File.ReadAllLines(txtPath, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 5)
                {
                    int cls;
                    if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out cls) && cls > maxCls)
                        maxCls = cls;
                    lines.Add(string.Join(" ", parts));
                }
                else
                {
                    lines.Add(line);
                }
            }

            if (lines.Count > 0)
                normalizedText = string.Join("\n", lines.ToArray()) + "\n";
        }

        private static bool HasRealClassName(IList<string> classNames)
        {
            if (classNames == null || classNames.Count == 0) return false;
            for (int i = 0; i < classNames.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(classNames[i])) return true;
            }
            return false;
        }

        private static List<string> CheckClassCompatibility(IList<string> srcNames, IList<string> dstNames, int maxUsedCls)
        {
            List<string> warns = new List<string>();
            if (dstNames == null || dstNames.Count == 0) return warns;

            if (maxUsedCls >= dstNames.Count)
            {
                warns.Add(string.Format(
                    "类别数量提醒：待合并标注使用了类别号 class{0}，但目标训练目录 classes.txt 只有 {1} 个类别（已保留目标 classes.txt 未覆盖，请确认类别定义一致）。",
                    maxUsedCls, dstNames.Count));
            }

            if (srcNames != null && HasRealClassName(srcNames))
            {
                int n = Math.Min(srcNames.Count, dstNames.Count);
                List<string> diffs = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    string s = (srcNames[i] ?? "").Trim();
                    string d = (dstNames[i] ?? "").Trim();
                    if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(d)) continue;
                    if (!string.Equals(s, d, StringComparison.OrdinalIgnoreCase))
                        diffs.Add(string.Format("索引 {0}：当前「{1}」 vs 目标「{2}」", i, s, d));
                }
                if (diffs.Count > 0)
                {
                    warns.Add("类别名称不一致警告（已保留目标 classes.txt，未擅自修改类别号）：" +
                              string.Join("；", diffs.ToArray()));
                }
            }
            return warns;
        }

        private static long SafeFileLength(string path)
        {
            try { return new FileInfo(path).Length; }
            catch { return -1; }
        }

        private static string GetFileSha256(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                string key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                string cached;
                lock (Sha256Cache)
                {
                    if (Sha256Cache.TryGetValue(key, out cached)) return cached;
                }
                string hash;
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                }
                lock (Sha256Cache) { Sha256Cache[key] = hash; }
                return hash;
            }
            catch
            {
                return Guid.NewGuid().ToString("N");
            }
        }

        private static bool IsSamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try
            {
                return string.Equals(
                    Path.GetFullPath(a).TrimEnd('\\', '/'),
                    Path.GetFullPath(b).TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    // =========================================================================
    // 4. Fluent + NVIDIA 深色风格预览确认弹窗与结果汇总弹窗
    // =========================================================================

    internal sealed class MergeConfirmDialog : Form
    {
        private readonly IList<TrainMergeCandidate> _candidates;
        private readonly IList<string> _classNames;
        private UiTextBox _txtTrainImages;
        private UiTextBox _txtTrainLabels;
        private Label _lblSummaryHero;
        private Label _lblClassesNote;
        private TextBox _txtDetails;
        private UiCard _cardWarn;
        private TextBox _txtWarnings;
        private UiButton _btnConfirm;
        private UiButton _btnCancel;

        public TrainMergePlan CurrentPlan { get; private set; }

        public MergeConfirmDialog(
            IList<TrainMergeCandidate> candidates,
            string trainImagesDir,
            string trainLabelsDir,
            IList<string> classNames)
        {
            _candidates = candidates ?? new List<TrainMergeCandidate>();
            _classNames = classNames ?? new List<string>();

            Text = "确认合并到训练集";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(760, 620);

            BuildUi(trainImagesDir, trainLabelsDir);
            RecomputePlan();
        }

        private void BuildUi(string trainImagesDir, string trainLabelsDir)
        {
            Label lblTitle = new Label
            {
                Text = "合并已核对标注到训练集",
                Font = Ui.Font(13F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(22, 16),
            };
            Label lblSub = new Label
            {
                Text = "仅合入本轮经你核对/修改/保存的图片并登记到 _人工标注.txt；纯模型检出未核对图会自动跳过，图片只复制不删原图。",
                Font = Ui.Font(8.5F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(22, 44),
                Size = new Size(716, 20),
            };

            // 卡片 1：目标目录
            UiCard cardDirs = new UiCard
            {
                Location = new Point(22, 72),
                Size = new Size(716, 114),
            };
            cardDirs.Controls.Add(new Label
            {
                Text = "01   确认训练目标目录（会自动记住上次选择）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });

            cardDirs.Controls.Add(new Label
            {
                Text = "训练图片目录",
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 46),
            });
            _txtTrainImages = new UiTextBox
            {
                Location = new Point(108, 40),
                Size = new Size(500, 30),
                ReadOnly = true,
                Text = trainImagesDir ?? "",
            };
            UiButton btnPickImg = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "更改目录",
                Location = new Point(616, 40),
                Size = new Size(84, 30),
            };
            btnPickImg.Click += (s, e) => PickTargetDir(_txtTrainImages, "选择训练图片目录");

            cardDirs.Controls.Add(new Label
            {
                Text = "训练标注目录",
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 80),
            });
            _txtTrainLabels = new UiTextBox
            {
                Location = new Point(108, 74),
                Size = new Size(500, 30),
                ReadOnly = true,
                Text = trainLabelsDir ?? "",
            };
            UiButton btnPickLbl = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "更改目录",
                Location = new Point(616, 74),
                Size = new Size(84, 30),
            };
            btnPickLbl.Click += (s, e) => PickTargetDir(_txtTrainLabels, "选择训练标注目录（推荐「标注-训练」）");

            cardDirs.Controls.Add(_txtTrainImages);
            cardDirs.Controls.Add(btnPickImg);
            cardDirs.Controls.Add(_txtTrainLabels);
            cardDirs.Controls.Add(btnPickLbl);

            // 卡片 2：合并与跳过预览
            UiCard cardPreview = new UiCard
            {
                Location = new Point(22, 198),
                Size = new Size(716, 240),
            };
            cardPreview.Controls.Add(new Label
            {
                Text = "02   合并范围预览（确认后才执行写入）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });
            _lblSummaryHero = new Label
            {
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Accent,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(16, 38),
                Size = new Size(684, 22),
            };
            _lblClassesNote = new Label
            {
                Font = Ui.Font(8.5F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(16, 62),
                Size = new Size(684, 18),
            };
            _txtDetails = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(8.5F),
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(16, 86),
                Size = new Size(684, 140),
            };
            cardPreview.Controls.Add(_lblSummaryHero);
            cardPreview.Controls.Add(_lblClassesNote);
            cardPreview.Controls.Add(_txtDetails);

            // 卡片 3：风险与保护提醒
            _cardWarn = new UiCard
            {
                Location = new Point(22, 450),
                Size = new Size(716, 102),
            };
            Label lblWarnTitle = new Label
            {
                Text = "注意与保护提醒",
                Font = Ui.Font(9F, FontStyle.Bold),
                ForeColor = Ui.Warning,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 10),
            };
            _txtWarnings = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.Warning,
                Font = Ui.Font(8.5F),
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(16, 34),
                Size = new Size(684, 56),
            };
            _cardWarn.Controls.Add(lblWarnTitle);
            _cardWarn.Controls.Add(_txtWarnings);

            // 底部按钮
            _btnCancel = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "取消（不做任何改动）",
                Location = new Point(448, 566),
                Size = new Size(146, 36),
                DialogResult = DialogResult.Cancel,
            };
            _btnConfirm = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "确认合并到训练集",
                Font = Ui.Font(9F, FontStyle.Bold),
                Location = new Point(604, 566),
                Size = new Size(134, 36),
                DialogResult = DialogResult.OK,
            };

            CancelButton = _btnCancel;
            AcceptButton = _btnConfirm;

            Controls.Add(lblTitle);
            Controls.Add(lblSub);
            Controls.Add(cardDirs);
            Controls.Add(cardPreview);
            Controls.Add(_cardWarn);
            Controls.Add(_btnCancel);
            Controls.Add(_btnConfirm);
        }

        private void PickTargetDir(UiTextBox targetBox, string title)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(targetBox.Text))
                {
                    try
                    {
                        if (Directory.Exists(targetBox.Text)) dlg.SelectedPath = targetBox.Text;
                        else
                        {
                            string p = Path.GetDirectoryName(targetBox.Text);
                            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) dlg.SelectedPath = p;
                        }
                    }
                    catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    targetBox.Text = dlg.SelectedPath.Trim();
                    RecomputePlan();
                }
            }
        }

        private void RecomputePlan()
        {
            string imgDir = _txtTrainImages.Text.Trim();
            string lblDir = _txtTrainLabels.Text.Trim();
            CurrentPlan = TrainMergeEngine.BuildPlan(_candidates, imgDir, lblDir, _classNames);

            TrainMergePlan p = CurrentPlan;
            bool hasDirs = !string.IsNullOrEmpty(p.TrainImagesDir) && !string.IsNullOrEmpty(p.TrainLabelsDir);

            if (p.VerifiedCount == 0)
            {
                _lblSummaryHero.Text = string.Format("暂无可合并的已核对图片（已跳过未核对 {0} 张）", p.SkipUnverifiedCount);
                _lblSummaryHero.ForeColor = Ui.Warning;
            }
            else if (p.ActionableMergeCount == 0)
            {
                _lblSummaryHero.Text = string.Format(
                    "已核对 {0} 张均无需新写入（已在训练集跳过 {1} 张 · 已有标注保护跳过 {2} 张 · 跳过未核对 {3} 张）",
                    p.VerifiedCount, p.SkipAlreadyInTrainCount, p.SkipProtectedLabelCount, p.SkipUnverifiedCount);
                _lblSummaryHero.ForeColor = Ui.Accent;
            }
            else
            {
                _lblSummaryHero.Text = string.Format(
                    "拟合并 {0} 张（新增图 {1} · 新增标 {2} · 更新已有标注 {3} · 登记人工 {4} · 改名 {5}）｜跳过未核对 {6} 张",
                    p.ActionableMergeCount, p.NewImageCount, p.NewLabelCount, p.UpdateLabelCount,
                    p.RegisterManualCount, p.RenameCount, p.SkipUnverifiedCount);
                _lblSummaryHero.ForeColor = Ui.Accent;
            }

            if (p.TargetHasClassesFile)
                _lblClassesNote.Text = "classes.txt：目标标注目录已存在 classes.txt，合并时将严格保留、绝不覆盖。";
            else if (p.WillCreateClassesFile)
                _lblClassesNote.Text = "classes.txt：目标标注目录暂无 classes.txt，将按当前类别顺序自动补写一份。";
            else
                _lblClassesNote.Text = "classes.txt：当前无自定义类别表，或本次无新写入标注。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("本次清单共 {0} 张：", _candidates.Count));
            sb.AppendLine(string.Format("  · 经用户核对通过：{0} 张（其中正常图空标签 {1} 张）", p.VerifiedCount, p.EmptyNormalCount));
            sb.AppendLine(string.Format("  · 跳过未核对：{0} 张（仅模型检出或未打开核对/保存，不入库、不登记人工）", p.SkipUnverifiedCount));
            if (p.SkipAlreadyInTrainCount > 0)
                sb.AppendLine(string.Format("  · 已在训练集跳过：{0} 张（同图同标注同人工登记，重复点击幂等跳过）", p.SkipAlreadyInTrainCount));
            if (p.SkipProtectedLabelCount > 0)
                sb.AppendLine(string.Format("  · 已有标注保护跳过：{0} 张（目标目录已有不同 .txt 且本轮未编辑，人工优先不覆盖）", p.SkipProtectedLabelCount));
            if (p.SkipMissingCount > 0)
                sb.AppendLine(string.Format("  · 跳过缺失文件：{0} 张", p.SkipMissingCount));

            if (p.PreviewLines.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("将执行以下写入/登记动作：");
                int showMax = Math.Min(80, p.PreviewLines.Count);
                for (int i = 0; i < showMax; i++)
                    sb.AppendLine(p.PreviewLines[i]);
                if (p.PreviewLines.Count > showMax)
                    sb.AppendLine(string.Format("……其余 {0} 项省略", p.PreviewLines.Count - showMax));
            }
            _txtDetails.Text = sb.ToString();

            if (p.Warnings.Count > 0)
            {
                _txtWarnings.Text = string.Join(Environment.NewLine + Environment.NewLine, p.Warnings.ToArray());
                _txtWarnings.ForeColor = Ui.Warning;
            }
            else
            {
                _txtWarnings.Text = "未发现验证集重名或类别冲突风险。";
                _txtWarnings.ForeColor = Ui.Muted;
            }

            _btnConfirm.Enabled = hasDirs && p.VerifiedCount > 0;
        }
    }

    internal sealed class MergeResultDialog : Form
    {
        public bool JumpToTrainer { get; private set; }

        public MergeResultDialog(TrainMergeResult result, TrainMergePlan plan, bool hasMainHost)
        {
            Text = "合并到训练集完成";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(680, 460);

            bool hasErrors = result.Errors != null && result.Errors.Count > 0;
            Label lblTitle = new Label
            {
                Text = hasErrors ? "合并完成（部分项有告警或失败）" : "✓ 已合并到训练集",
                Font = Ui.Font(13F, FontStyle.Bold),
                ForeColor = hasErrors ? Ui.Warning : Ui.Accent,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(22, 16),
            };
            Label lblDirs = new Label
            {
                Text = string.Format("图片目录：{0}\r\n标注目录：{1}", plan.TrainImagesDir, plan.TrainLabelsDir),
                Font = Ui.Font(8.5F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(22, 46),
                Size = new Size(636, 36),
            };

            UiCard cardSummary = new UiCard
            {
                Location = new Point(22, 90),
                Size = new Size(636, 300),
            };
            cardSummary.Controls.Add(new Label
            {
                Text = "结果汇总（已自动写入训练页目录配置）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("· 新增图片：{0} 张（已复制到训练图片目录，原图未移动未删除）", result.AddedImageCount));
            sb.AppendLine(string.Format("· 新增标注：{0} 张（其中空标签正常图 {1} 张）", result.AddedLabelCount, result.EmptyNormalCount));
            sb.AppendLine(string.Format("· 更新已有标注：{0} 张（仅本轮用户明确编辑过的图覆盖更新）", result.UpdatedLabelCount));
            sb.AppendLine(string.Format("· 新登记 _人工标注.txt：{0} 张（保留原有名单并去重）", result.RegisteredManualCount));
            sb.AppendLine(string.Format("· 跳过未核对：{0} 张（纯模型检出或未核对，未入库、未登记人工）", result.SkippedUnverifiedCount));
            sb.AppendLine(string.Format("· 已在训练集跳过：{0} 张（幂等去重）", result.AlreadyInTrainSkippedCount));
            sb.AppendLine(string.Format("· 已有标注保护跳过：{0} 张（人工优先未覆盖）", result.ProtectedLabelSkippedCount));
            sb.AppendLine(string.Format("· 同名不同图改名保存：{0} 张", result.RenamedCount));
            if (result.MissingSourceSkippedCount > 0)
                sb.AppendLine(string.Format("· 源文件缺失跳过：{0} 张", result.MissingSourceSkippedCount));
            if (result.CreatedClassesFile)
                sb.AppendLine("· classes.txt：已按当前类别顺序补写到目标标注目录");

            if (result.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【注意与警告】");
                for (int i = 0; i < result.Warnings.Count; i++)
                    sb.AppendLine("  ! " + result.Warnings[i]);
            }
            if (result.Errors.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【错误明细】");
                for (int i = 0; i < result.Errors.Count; i++)
                    sb.AppendLine("  × " + result.Errors[i]);
            }

            TextBox txtBody = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(9F),
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(16, 40),
                Size = new Size(604, 244),
                Text = sb.ToString(),
            };
            cardSummary.Controls.Add(txtBody);

            UiButton btnStay = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "留在本页",
                Location = new Point(358, 406),
                Size = new Size(106, 36),
                DialogResult = DialogResult.Cancel,
            };
            UiButton btnGoTrain = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = hasMainHost ? "前往训练页（自动填好目录）" : "完成（已写入训练配置）",
                Font = Ui.Font(9F, FontStyle.Bold),
                Location = new Point(474, 406),
                Size = new Size(184, 36),
                DialogResult = DialogResult.OK,
            };
            btnGoTrain.Click += (s, e) => { JumpToTrainer = true; };

            CancelButton = btnStay;
            AcceptButton = btnGoTrain;

            Controls.Add(lblTitle);
            Controls.Add(lblDirs);
            Controls.Add(cardSummary);
            Controls.Add(btnStay);
            Controls.Add(btnGoTrain);
        }
    }
}
