using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace yolotest
{
    /// <summary>当前数据集根目录下的核心文件统计。</summary>
    internal sealed class DatasetCounts
    {
        public bool RootExists { get; set; }
        public int ImageCount { get; set; }
        public int LabelCount { get; set; }
        public int ManualCount { get; set; }
        public int PendingCount { get; set; }
        public bool HasClassesFile { get; set; }
    }

    /// <summary>检测页标注路径解析结果（处理「待检/」与「图片/」同名不同图防覆盖冲突）。</summary>
    internal sealed class DetectLabelResolution
    {
        public string LabelPath { get; set; }
        public bool IsCollisionStaging { get; set; }
        public string MatchedRenamedStem { get; set; }
    }

    /// <summary>
    /// 统一「单数据集文件夹」核心管理：单一设置持久化（%APPDATA%\YoloPOC\dataset_root.json），
    /// 四个页面共同读写，对外暴露三个清晰用户子目录（图片 / 标注 / 待检）与隐藏内部工作区（.工作区）。
    /// </summary>
    internal static class DatasetManager
    {
        public const string SubImages = "图片";
        public const string SubLabels = "标注";
        public const string SubPending = "待检";
        public const string SubWorkspace = ".工作区";
        public const string SubPseudo = "伪标签";
        public const string SubDetectOut = "检测结果";
        public const string SubDetectStaging = "检测暂存";
        public const string SubDetectConf = "检测置信度";
        public const string SubMigrationLogs = "迁移报告";
        public const string ManualListFileName = "_人工标注.txt";

        private static readonly string[] SupportedImageExts = { ".png", ".jpg", ".jpeg", ".bmp" };
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Dictionary<string, string> Sha256Cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static bool _initialized;
        private static string _root;
        private static string _missingConfiguredRoot;
        private static bool _legacyPromptDismissed;
        private static bool _autoAdoptedFromLegacy;

        public static event EventHandler DatasetChanged;
        public static event EventHandler CountsInvalidated;

        private static string SettingsPath
        {
            get { return Path.Combine(AppEnv.SettingsDir, "dataset_root.json"); }
        }

        public static string Root
        {
            get
            {
                if (!_initialized) InitializeOnStartup();
                return _root;
            }
        }

        public static bool HasRoot
        {
            get { return !string.IsNullOrEmpty(Root); }
        }

        public static bool IsRootReady
        {
            get { return HasRoot && Directory.Exists(_root); }
        }

        /// <summary>若上次保存的数据集根目录已不存在（被移动/删除），记录原路径用于明确提示重新选择。</summary>
        public static string MissingConfiguredRoot
        {
            get
            {
                if (!_initialized) InitializeOnStartup();
                return _missingConfiguredRoot;
            }
        }

        public static bool LegacyPromptDismissed
        {
            get
            {
                if (!_initialized) InitializeOnStartup();
                return _legacyPromptDismissed;
            }
        }

        public static bool AutoAdoptedFromLegacy
        {
            get
            {
                if (!_initialized) InitializeOnStartup();
                return _autoAdoptedFromLegacy;
            }
        }

        public static string ImagesDir { get { return HasRoot ? Path.Combine(_root, SubImages) : null; } }
        public static string LabelsDir { get { return HasRoot ? Path.Combine(_root, SubLabels) : null; } }
        public static string PendingDir { get { return HasRoot ? Path.Combine(_root, SubPending) : null; } }
        public static string WorkspaceDir { get { return HasRoot ? Path.Combine(_root, SubWorkspace) : null; } }
        public static string PseudoWorkDir { get { return HasRoot ? Path.Combine(WorkspaceDir, SubPseudo) : null; } }
        public static string DetectWorkDir { get { return HasRoot ? Path.Combine(WorkspaceDir, SubDetectOut) : null; } }
        public static string DetectStagingDir { get { return HasRoot ? Path.Combine(WorkspaceDir, SubDetectStaging) : null; } }
        public static string DetectConfDir { get { return HasRoot ? Path.Combine(WorkspaceDir, SubDetectConf) : null; } }
        public static string MigrationLogDir { get { return HasRoot ? Path.Combine(WorkspaceDir, SubMigrationLogs) : null; } }

        public static void InitializeOnStartup()
        {
            if (_initialized) return;
            _initialized = true;
            _root = null;
            _missingConfiguredRoot = null;
            _legacyPromptDismissed = false;
            _autoAdoptedFromLegacy = false;

            string p = SettingsPath;
            if (File.Exists(p))
            {
                try
                {
                    Dictionary<string, object> d = new JavaScriptSerializer()
                        .Deserialize<Dictionary<string, object>>(File.ReadAllText(p, Encoding.UTF8));
                    if (d != null)
                    {
                        object v;
                        if (d.TryGetValue("legacyPromptDismissed", out v) && v != null)
                        {
                            bool b;
                            if (bool.TryParse(v.ToString(), out b)) _legacyPromptDismissed = b;
                        }
                        if (d.TryGetValue("datasetRoot", out v) && v != null)
                        {
                            string saved = NormalizeDir(v.ToString());
                            if (!string.IsNullOrEmpty(saved))
                            {
                                if (Directory.Exists(saved))
                                {
                                    _root = saved;
                                }
                                else
                                {
                                    // 绝不静默指错目录：记住失效路径以便界面明确提示用户重新选择
                                    _missingConfiguredRoot = saved;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    _root = null;
                }
            }

            // 兼容：若尚未保存过 dataset_root.json，但旧设置已恰好指向同一父目录下的「图片」+「标注」，自动无感升级
            if (string.IsNullOrEmpty(_root) && string.IsNullOrEmpty(_missingConfiguredRoot))
            {
                string adopted = TryAdoptStandardRootFromLegacySettings();
                if (!string.IsNullOrEmpty(adopted))
                {
                    _root = adopted;
                    _autoAdoptedFromLegacy = true;
                    SaveState();
                }
            }
        }

        private static string TryAdoptStandardRootFromLegacySettings()
        {
            try
            {
                string[] files =
                {
                    Path.Combine(AppEnv.SettingsDir, "merge_settings.json"),
                    Path.Combine(AppEnv.SettingsDir, "settings.json"),
                    Path.Combine(AppEnv.SettingsDir, "dataset.json"),
                };
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    if (!File.Exists(f)) continue;
                    string img = ReadJsonString(f, "trainImagesDir", "images");
                    string lbl = ReadJsonString(f, "trainLabelsDir", "labels");
                    if (string.IsNullOrEmpty(img) || string.IsNullOrEmpty(lbl)) continue;
                    if (!Directory.Exists(img) || !Directory.Exists(lbl)) continue;

                    string imgNorm = NormalizeDir(img);
                    string lblNorm = NormalizeDir(lbl);
                    if (!string.Equals(Path.GetFileName(imgNorm), SubImages, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(Path.GetFileName(lblNorm), SubLabels, StringComparison.OrdinalIgnoreCase)) continue;

                    DirectoryInfo p1 = Directory.GetParent(imgNorm);
                    DirectoryInfo p2 = Directory.GetParent(lblNorm);
                    if (p1 != null && p2 != null && IsSamePath(p1.FullName, p2.FullName) && Directory.Exists(p1.FullName))
                    {
                        return NormalizeDir(p1.FullName);
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>设置全局数据集根目录并持久化，自动通知所有页面同步刷新。</summary>
        public static void SetRoot(string root, bool createStandardDirs = true)
        {
            if (!_initialized) InitializeOnStartup();
            string norm = NormalizeDir(root);
            if (string.IsNullOrEmpty(norm)) return;

            if (createStandardDirs)
                EnsureStandardDirs(norm);

            _root = norm;
            _missingConfiguredRoot = null;
            SaveState();

            RaiseDatasetChanged();
            NotifyCountsInvalidated();
        }

        public static void SetLegacyPromptDismissed(bool dismissed)
        {
            if (!_initialized) InitializeOnStartup();
            _legacyPromptDismissed = dismissed;
            SaveState();
        }

        public static void ClearMissingRootNotice()
        {
            if (!_initialized) InitializeOnStartup();
            _missingConfiguredRoot = null;
        }

        public static void NotifyCountsInvalidated()
        {
            EventHandler h = CountsInvalidated;
            if (h != null)
            {
                try { h(null, EventArgs.Empty); } catch { }
            }
        }

        private static void RaiseDatasetChanged()
        {
            EventHandler h = DatasetChanged;
            if (h != null)
            {
                try { h(null, EventArgs.Empty); } catch { }
            }
        }

        private static void SaveState()
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>
                {
                    { "datasetRoot", _root ?? "" },
                    { "legacyPromptDismissed", _legacyPromptDismissed },
                    { "version", 1 },
                };
                Directory.CreateDirectory(AppEnv.SettingsDir);
                File.WriteAllText(SettingsPath, new JavaScriptSerializer().Serialize(d), Utf8NoBom);
            }
            catch { }
        }

        /// <summary>确保数据集根目录与三个用户可见子目录（图片 / 标注 / 待检）存在。</summary>
        public static void EnsureStandardDirs(string root)
        {
            string norm = NormalizeDir(root);
            if (string.IsNullOrEmpty(norm)) return;
            Directory.CreateDirectory(norm);
            Directory.CreateDirectory(Path.Combine(norm, SubImages));
            Directory.CreateDirectory(Path.Combine(norm, SubLabels));
            Directory.CreateDirectory(Path.Combine(norm, SubPending));
        }

        /// <summary>按需创建 .工作区（在 Windows 下设为 Hidden 属性）及其子目录。</summary>
        public static string EnsureWorkspaceSubdir(string fullSubdirPath)
        {
            if (string.IsNullOrWhiteSpace(fullSubdirPath)) return null;
            string wsDir = WorkspaceDir;
            if (!string.IsNullOrEmpty(wsDir))
            {
                EnsureHiddenWorkspaceRoot(wsDir);
            }
            Directory.CreateDirectory(fullSubdirPath);
            return fullSubdirPath;
        }

        public static void EnsureHiddenWorkspaceRoot(string workspaceDir)
        {
            if (string.IsNullOrWhiteSpace(workspaceDir)) return;
            Directory.CreateDirectory(workspaceDir);
            try
            {
                DirectoryInfo di = new DirectoryInfo(workspaceDir);
                if ((di.Attributes & FileAttributes.Hidden) != FileAttributes.Hidden)
                    di.Attributes = di.Attributes | FileAttributes.Hidden;
            }
            catch { }
        }

        public static bool LooksLikeStandardDatasetRoot(string dir)
        {
            string norm = NormalizeDir(dir);
            if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm)) return false;
            return Directory.Exists(Path.Combine(norm, SubImages)) ||
                   Directory.Exists(Path.Combine(norm, SubLabels)) ||
                   Directory.Exists(Path.Combine(norm, SubPending));
        }

        /// <summary>判断用户是否误选了标准子目录（如直接点了「图片 / 标注 / 待检」），若是则返回上级数据集根目录。</summary>
        public static bool LooksLikeStandardSubfolder(string dir, out string parentRoot)
        {
            parentRoot = null;
            string norm = NormalizeDir(dir);
            if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm)) return false;
            string name = Path.GetFileName(norm);
            bool isStdSub = string.Equals(name, SubImages, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, SubLabels, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, SubPending, StringComparison.OrdinalIgnoreCase);
            if (!isStdSub) return false;
            try
            {
                DirectoryInfo parent = Directory.GetParent(norm);
                if (parent == null || !Directory.Exists(parent.FullName)) return false;
                int hits = 0;
                if (Directory.Exists(Path.Combine(parent.FullName, SubImages))) hits++;
                if (Directory.Exists(Path.Combine(parent.FullName, SubLabels))) hits++;
                if (Directory.Exists(Path.Combine(parent.FullName, SubPending))) hits++;
                if (hits >= 2)
                {
                    parentRoot = NormalizeDir(parent.FullName);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool DirectoryHasAnyEntries(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                foreach (string _ in Directory.EnumerateFileSystemEntries(dir))
                    return true;
            }
            catch { }
            return false;
        }

        public static DatasetCounts GetCounts(string rootOverride = null)
        {
            DatasetCounts c = new DatasetCounts();
            string r = string.IsNullOrEmpty(rootOverride) ? Root : NormalizeDir(rootOverride);
            if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) return c;

            c.RootExists = true;
            string imgDir = Path.Combine(r, SubImages);
            string lblDir = Path.Combine(r, SubLabels);
            string penDir = Path.Combine(r, SubPending);

            c.ImageCount = CountImages(imgDir);
            c.LabelCount = CountLabels(lblDir);
            c.ManualCount = ReadManualStems(lblDir).Count;
            c.PendingCount = CountImages(penDir);
            c.HasClassesFile = Directory.Exists(lblDir) && ClassNames.Exists(lblDir);
            return c;
        }

        /// <summary>
        /// 统一目录模式（labeled_dir == merge_dir == 数据集/标注）下的关键保护：
        /// 在首次启动 auto_pseudo_label.py 之前，若 _人工标注.txt 尚不存在，
        /// 先将当前目录内已有全部有效 .txt 基名写入 _人工标注.txt，
        /// 防止增量合并时把首批真人工标注当成空名单清空。
        /// 返回本次新登记的人工基名数；若 _人工标注.txt 已存在则返回 -1。
        /// </summary>
        public static int EnsureManualListInitialized(string labelsDir)
        {
            if (string.IsNullOrWhiteSpace(labelsDir) || !Directory.Exists(labelsDir))
                return 0;

            string manPath = Path.Combine(labelsDir, ManualListFileName);
            if (File.Exists(manPath))
                return -1;

            List<string> stems = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in ListLabelFiles(labelsDir))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                if (!string.IsNullOrEmpty(stem) && seen.Add(stem))
                    stems.Add(stem);
            }
            stems.Sort(StringComparer.OrdinalIgnoreCase);

            if (stems.Count == 0)
                return 0;

            string body = string.Join("\n", stems.ToArray()) + "\n";
            File.WriteAllText(manPath, body, Utf8NoBom);
            return stems.Count;
        }

        /// <summary>
        /// 解析检测页某张图片对应的标注 .txt 路径：
        /// 当保存目录为当前数据集的「标注/」且图片与「图片/」已有不同内容文件重名时，
        /// 自动检查是否此前已改名入库（图片/stem_k）；未入库则暂存到 .工作区/检测暂存/stem.txt，
        /// 绝不误读也绝不覆盖既有训练标注。
        /// </summary>
        public static DetectLabelResolution ResolveDetectLabelPath(string imagePath, string labelSaveDir)
        {
            DetectLabelResolution res = new DetectLabelResolution();
            if (string.IsNullOrWhiteSpace(imagePath) || string.IsNullOrWhiteSpace(labelSaveDir))
                return res;

            string origStem = Path.GetFileNameWithoutExtension(imagePath);
            if (string.IsNullOrEmpty(origStem))
                return res;

            string directPath = Path.Combine(labelSaveDir, origStem + ".txt");
            if (!IsRootReady || !IsSamePath(labelSaveDir, LabelsDir))
            {
                res.LabelPath = directPath;
                return res;
            }

            string trainImgDir = ImagesDir;
            if (string.IsNullOrEmpty(trainImgDir) || !Directory.Exists(trainImgDir))
            {
                res.LabelPath = directPath;
                return res;
            }

            List<string> sameStemTrainImgs = FindImagesWithStem(trainImgDir, origStem);
            if (sameStemTrainImgs.Count == 0)
            {
                res.LabelPath = directPath;
                return res;
            }

            // 检查是否就是同一张图（同路径或二进制完全一致）
            for (int i = 0; i < sameStemTrainImgs.Count; i++)
            {
                if (IsSamePath(sameStemTrainImgs[i], imagePath) ||
                    FilesHaveSameBinaryContent(sameStemTrainImgs[i], imagePath))
                {
                    res.LabelPath = directPath;
                    return res;
                }
            }

            // 同名但内容不同！先检查是否此前已通过「合并到训练集」改名入库（origStem_1, origStem_2...）
            string renamedStem = FindMatchingRenamedStemInDir(trainImgDir, origStem, imagePath);
            if (!string.IsNullOrEmpty(renamedStem))
            {
                res.LabelPath = Path.Combine(LabelsDir, renamedStem + ".txt");
                res.MatchedRenamedStem = renamedStem;
                res.IsCollisionStaging = false;
                return res;
            }

            // 尚未入库的同名不同图：安全暂存到 .工作区/检测暂存/，绝不覆盖 数据集/标注/origStem.txt
            res.LabelPath = Path.Combine(DetectStagingDir, origStem + ".txt");
            res.IsCollisionStaging = true;
            return res;
        }

        private static List<string> FindImagesWithStem(string dir, string stem)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem) || !Directory.Exists(dir))
                return list;
            for (int i = 0; i < SupportedImageExts.Length; i++)
            {
                string cand = Path.Combine(dir, stem + SupportedImageExts[i]);
                if (File.Exists(cand)) list.Add(cand);
            }
            return list;
        }

        private static string FindMatchingRenamedStemInDir(string dir, string origStem, string srcImagePath)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || !File.Exists(srcImagePath))
                return null;
            try
            {
                string prefix = origStem + "_";
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    if (!IsSupportedImage(f)) continue;
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (stem.Length <= prefix.Length) continue;
                    if (!stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string suffix = stem.Substring(prefix.Length);
                    int n;
                    if (!int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n <= 0)
                        continue;
                    if (FilesHaveSameBinaryContent(f, srcImagePath))
                        return stem;
                }
            }
            catch { }
            return null;
        }

        public static bool IsSupportedImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            for (int i = 0; i < SupportedImageExts.Length; i++)
            {
                if (string.Equals(ext, SupportedImageExts[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsLabelTxtFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(name)) return false;
            if (!string.Equals(Path.GetExtension(name), ".txt", StringComparison.OrdinalIgnoreCase))
                return false;
            if (name.StartsWith("_", StringComparison.Ordinal)) return false;
            if (ClassNames.IsClassFile(name)) return false;
            return true;
        }

        public static List<string> ListImageFiles(string dir)
        {
            List<string> list = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    if (IsSupportedImage(f)) list.Add(f);
                }
            }
            catch { }
            return list;
        }

        public static List<string> ListLabelFiles(string dir)
        {
            List<string> list = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    if (IsLabelTxtFile(f)) list.Add(f);
                }
            }
            catch { }
            return list;
        }

        private static int CountImages(string dir)
        {
            int n = 0;
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (IsSupportedImage(f)) n++;
            }
            catch { }
            return n;
        }

        private static int CountLabels(string dir)
        {
            int n = 0;
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (IsLabelTxtFile(f)) n++;
            }
            catch { }
            return n;
        }

        public static HashSet<string> ReadManualStems(string labelsDir)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(labelsDir)) return set;
                string man = Path.Combine(labelsDir, ManualListFileName);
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

        public static int AppendManualStems(string labelsDir, IEnumerable<string> newStems)
        {
            if (string.IsNullOrWhiteSpace(labelsDir) || newStems == null) return 0;
            Directory.CreateDirectory(labelsDir);
            string manPath = Path.Combine(labelsDir, ManualListFileName);
            List<string> lines = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(manPath))
            {
                foreach (string raw in File.ReadAllLines(manPath, Encoding.UTF8))
                {
                    string s = raw.Trim().TrimStart('\uFEFF');
                    if (s.Length > 0 && seen.Add(s)) lines.Add(s);
                }
            }

            int added = 0;
            foreach (string raw in newStems)
            {
                string s = (raw ?? "").Trim();
                if (s.Length > 0 && seen.Add(s))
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

        public static string NormalizeDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            try
            {
                string full = Path.GetFullPath(dir.Trim());
                string root = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                    return full;
                return full.TrimEnd('\\', '/');
            }
            catch
            {
                return dir.Trim().TrimEnd('\\', '/');
            }
        }

        public static bool IsSamePath(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            try
            {
                return string.Equals(NormalizeDir(a), NormalizeDir(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
            }
        }

        public static string ReadNormalizedLabelText(string txtPath)
        {
            if (string.IsNullOrEmpty(txtPath) || !File.Exists(txtPath)) return "";
            List<string> lines = new List<string>();
            foreach (string raw in File.ReadAllLines(txtPath, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                lines.Add(parts.Length >= 5 ? string.Join(" ", parts) : line);
            }
            return lines.Count > 0 ? string.Join("\n", lines.ToArray()) + "\n" : "";
        }

        public static string ComputeFileSha256(string path)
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

        public static bool FilesHaveSameBinaryContent(string pathA, string pathB)
        {
            if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB)) return false;
            if (IsSamePath(pathA, pathB)) return true;
            try
            {
                if (!File.Exists(pathA) || !File.Exists(pathB)) return false;
                long lenA = new FileInfo(pathA).Length;
                long lenB = new FileInfo(pathB).Length;
                if (lenA != lenB) return false;
                return string.Equals(ComputeFileSha256(pathA), ComputeFileSha256(pathB), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string ReadJsonString(string jsonPath, params string[] keys)
        {
            try
            {
                if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath)) return null;
                Dictionary<string, object> d = new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(File.ReadAllText(jsonPath, Encoding.UTF8));
                if (d == null) return null;
                for (int i = 0; i < keys.Length; i++)
                {
                    object v;
                    if (d.TryGetValue(keys[i], out v) && v != null)
                    {
                        string s = v.ToString().Trim();
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
