using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace yolotest
{
    // =========================================================================
    // 1. 旧版多目录探测与单数据集迁移引擎（只复制不删旧目录、冲突改名不覆盖）
    // =========================================================================

    internal sealed class LegacyDetectionResult
    {
        public string SourceImagesDir { get; set; }
        public string SourceTrainLabelsDir { get; set; }
        public string SourceManualLabelsDir { get; set; }
        public string SourceDetectFixLabelsDir { get; set; }
        public string SourcePseudoLabelsDir { get; set; }
        public string SourcePendingImagesDir { get; set; }
        public string SuggestedTargetRoot { get; set; }
        public List<string> DetectedSources { get; set; }

        public bool HasAnyLegacy
        {
            get
            {
                return !string.IsNullOrEmpty(SourceTrainLabelsDir) ||
                       !string.IsNullOrEmpty(SourceManualLabelsDir) ||
                       !string.IsNullOrEmpty(SourceDetectFixLabelsDir) ||
                       !string.IsNullOrEmpty(SourcePseudoLabelsDir) ||
                       !string.IsNullOrEmpty(SourceImagesDir);
            }
        }

        public LegacyDetectionResult()
        {
            DetectedSources = new List<string>();
        }
    }

    internal sealed class MigrationMappingRequest
    {
        public string TargetDatasetRoot { get; set; }
        public string SourceImagesDir { get; set; }
        public string SourceTrainLabelsDir { get; set; }
        public string SourceManualLabelsDir { get; set; }
        public string SourceDetectFixLabelsDir { get; set; }
        public string SourcePseudoLabelsDir { get; set; }
        public string SourcePendingImagesDir { get; set; }
    }

    internal enum MigrationFileOpKind
    {
        CopyNew,
        SkipDuplicate,
        CopyRenamedConflict,
        SkipSamePath,
    }

    internal sealed class MigrationFileOp
    {
        public string Category { get; set; }
        public string SourceTag { get; set; }
        public string SourcePath { get; set; }
        public string TargetPath { get; set; }
        public MigrationFileOpKind Kind { get; set; }
        public string Reason { get; set; }
    }

    internal sealed class MigrationPlan
    {
        public MigrationMappingRequest Request { get; set; }
        public string TargetRoot { get; set; }
        public string TargetImagesDir { get; set; }
        public string TargetLabelsDir { get; set; }
        public string TargetPendingDir { get; set; }
        public string TargetPseudoDir { get; set; }

        public List<MigrationFileOp> Ops { get; set; }
        public List<string> ManualStemsToRegister { get; set; }
        public List<string> SourceSummaries { get; set; }
        public List<string> Warnings { get; set; }

        public int CopyImages { get; set; }
        public int CopyLabels { get; set; }
        public int CopyPending { get; set; }
        public int CopyPseudo { get; set; }
        public int SkipDuplicates { get; set; }
        public int ConflictRenames { get; set; }

        public int TotalCopyCount
        {
            get { return CopyImages + CopyLabels + CopyPending + CopyPseudo; }
        }

        public bool HasAnySource { get; set; }

        public MigrationPlan()
        {
            Ops = new List<MigrationFileOp>();
            ManualStemsToRegister = new List<string>();
            SourceSummaries = new List<string>();
            Warnings = new List<string>();
        }
    }

    internal sealed class MigrationResult
    {
        public MigrationPlan Plan { get; set; }
        public int CopiedCount { get; set; }
        public int SkippedDuplicateCount { get; set; }
        public int RenamedConflictCount { get; set; }
        public int RegisteredManualCount { get; set; }
        public string ReportPath { get; set; }
        public List<string> Warnings { get; set; }
        public List<string> Errors { get; set; }

        public MigrationResult()
        {
            Warnings = new List<string>();
            Errors = new List<string>();
        }
    }

    internal static class DatasetMigrationEngine
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static readonly string[] LegacyDirKeywords =
        {
            "标注-训练", "标注-样品", "标注-人工", "标注-伪标签", "标注-检测修正",
        };

        /// <summary>判断某个目录是否是包含旧版多个分散目录的父目录。</summary>
        public static bool LooksLikeLegacyParentDir(string dir)
        {
            string norm = DatasetManager.NormalizeDir(dir);
            if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm)) return false;
            for (int i = 0; i < LegacyDirKeywords.Length; i++)
            {
                if (Directory.Exists(Path.Combine(norm, LegacyDirKeywords[i])))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 探测旧版设置与同级目录中的多文件夹结构（纯只读，不改动任何文件或目录）。
        /// </summary>
        public static LegacyDetectionResult DetectLegacy(string hintParentDir = null)
        {
            LegacyDetectionResult r = new LegacyDetectionResult();

            string mergeJson = Path.Combine(AppEnv.SettingsDir, "merge_settings.json");
            string trainJson = Path.Combine(AppEnv.SettingsDir, "settings.json");
            string dsJson = Path.Combine(AppEnv.SettingsDir, "dataset.json");
            string detectJson = Path.Combine(AppEnv.SettingsDir, "detect_settings.json");

            string remMergeImg = ExistingDir(DatasetManager.ReadJsonString(mergeJson, "trainImagesDir"));
            string remMergeLbl = ExistingDir(DatasetManager.ReadJsonString(mergeJson, "trainLabelsDir"));
            string remTrainImg = ExistingDir(DatasetManager.ReadJsonString(trainJson, "images"));
            string remTrainLbl = ExistingDir(DatasetManager.ReadJsonString(trainJson, "labels"));
            string remDsImg = ExistingDir(DatasetManager.ReadJsonString(dsJson, "images"));
            string remDsLbl = ExistingDir(DatasetManager.ReadJsonString(dsJson, "labels"));
            string remDsOut = ExistingDir(DatasetManager.ReadJsonString(dsJson, "out"));
            string remDetectLbl = ExistingDir(DatasetManager.ReadJsonString(detectJson, "labelDir"));

            // 收集可能的父目录用来扫描同级旧目录
            List<string> searchParents = new List<string>();
            AddParentDir(searchParents, hintParentDir, true);
            AddParentDir(searchParents, remMergeImg, false);
            AddParentDir(searchParents, remMergeLbl, false);
            AddParentDir(searchParents, remTrainImg, false);
            AddParentDir(searchParents, remTrainLbl, false);
            AddParentDir(searchParents, remDsImg, false);
            AddParentDir(searchParents, remDsLbl, false);
            AddParentDir(searchParents, remDetectLbl, false);
            try
            {
                DirectoryInfo appParent = Directory.GetParent(AppEnv.Root);
                if (appParent != null) AddParentDir(searchParents, appParent.FullName, true);
            }
            catch { }

            // 1) 训练图片源
            r.SourceImagesDir = FirstNonEmptyNotStandard(remMergeImg, remTrainImg, remDsImg);
            if (string.IsNullOrEmpty(r.SourceImagesDir))
            {
                r.SourceImagesDir = FindSiblingLegacyImageDir(searchParents);
            }

            // 2) 训练标注源（标注-训练 / 带 _人工标注.txt）
            r.SourceTrainLabelsDir = FindNamedSibling(searchParents, "标注-训练");
            if (string.IsNullOrEmpty(r.SourceTrainLabelsDir) && IsLegacyTrainLabelDir(remMergeLbl))
                r.SourceTrainLabelsDir = remMergeLbl;
            if (string.IsNullOrEmpty(r.SourceTrainLabelsDir) && IsLegacyTrainLabelDir(remTrainLbl))
                r.SourceTrainLabelsDir = remTrainLbl;

            // 3) 人工标注源（标注-样品 / 标注-人工 / dataset.labels / settings.labels）
            r.SourceManualLabelsDir = FindNamedSibling(searchParents, "标注-样品", "标注-人工");
            if (string.IsNullOrEmpty(r.SourceManualLabelsDir) && IsUsableDistinctLegacyLabel(remDsLbl, r.SourceTrainLabelsDir))
                r.SourceManualLabelsDir = remDsLbl;
            if (string.IsNullOrEmpty(r.SourceManualLabelsDir) && IsUsableDistinctLegacyLabel(remTrainLbl, r.SourceTrainLabelsDir))
                r.SourceManualLabelsDir = remTrainLbl;
            if (string.IsNullOrEmpty(r.SourceManualLabelsDir) && IsUsableDistinctLegacyLabel(remMergeLbl, r.SourceTrainLabelsDir))
                r.SourceManualLabelsDir = remMergeLbl;

            // 4) 检测修正标注源（标注-检测修正）
            if (!string.IsNullOrEmpty(remDetectLbl) &&
                !IsAlreadyCurrentDatasetSubdir(remDetectLbl) &&
                !DatasetManager.IsSamePath(remDetectLbl, r.SourceTrainLabelsDir) &&
                !DatasetManager.IsSamePath(remDetectLbl, r.SourceManualLabelsDir))
            {
                r.SourceDetectFixLabelsDir = remDetectLbl;
            }
            if (string.IsNullOrEmpty(r.SourceDetectFixLabelsDir))
            {
                string cand = FindNamedSibling(searchParents, "标注-检测修正");
                if (!string.IsNullOrEmpty(cand) &&
                    !DatasetManager.IsSamePath(cand, r.SourceTrainLabelsDir) &&
                    !DatasetManager.IsSamePath(cand, r.SourceManualLabelsDir))
                {
                    r.SourceDetectFixLabelsDir = cand;
                }
            }

            // 5) 伪标签中间目录（标注-伪标签 / dataset.out）
            if (!string.IsNullOrEmpty(remDsOut) &&
                !IsAlreadyCurrentDatasetSubdir(remDsOut) &&
                !DatasetManager.IsSamePath(remDsOut, r.SourceTrainLabelsDir) &&
                !DatasetManager.IsSamePath(remDsOut, r.SourceManualLabelsDir))
            {
                r.SourcePseudoLabelsDir = remDsOut;
            }
            if (string.IsNullOrEmpty(r.SourcePseudoLabelsDir))
            {
                r.SourcePseudoLabelsDir = FindNamedSibling(searchParents, "标注-伪标签", "伪标签");
            }

            // 6) 待检图片（可选，仅在明确发现同级「待检」旧目录时预填）
            string siblingPending = FindNamedSibling(searchParents, "待检图片", "待检测");
            if (!string.IsNullOrEmpty(siblingPending) &&
                !DatasetManager.IsSamePath(siblingPending, r.SourceImagesDir))
            {
                r.SourcePendingImagesDir = siblingPending;
            }

            // 过滤掉全部已属于当前标准数据集子目录的情况，避免重复弹窗
            if (IsAlreadyCurrentDatasetSubdir(r.SourceImagesDir)) r.SourceImagesDir = null;
            if (IsAlreadyCurrentDatasetSubdir(r.SourceTrainLabelsDir)) r.SourceTrainLabelsDir = null;
            if (IsAlreadyCurrentDatasetSubdir(r.SourceManualLabelsDir)) r.SourceManualLabelsDir = null;
            if (IsAlreadyCurrentDatasetSubdir(r.SourceDetectFixLabelsDir)) r.SourceDetectFixLabelsDir = null;
            if (IsAlreadyCurrentDatasetSubdir(r.SourcePseudoLabelsDir)) r.SourcePseudoLabelsDir = null;
            if (IsAlreadyCurrentDatasetSubdir(r.SourcePendingImagesDir)) r.SourcePendingImagesDir = null;

            // 记录人类可读的发现明细
            if (!string.IsNullOrEmpty(r.SourceImagesDir)) r.DetectedSources.Add("图片：" + r.SourceImagesDir);
            if (!string.IsNullOrEmpty(r.SourceTrainLabelsDir)) r.DetectedSources.Add("训练标注：" + r.SourceTrainLabelsDir);
            if (!string.IsNullOrEmpty(r.SourceManualLabelsDir)) r.DetectedSources.Add("人工标注：" + r.SourceManualLabelsDir);
            if (!string.IsNullOrEmpty(r.SourceDetectFixLabelsDir)) r.DetectedSources.Add("检测修正：" + r.SourceDetectFixLabelsDir);
            if (!string.IsNullOrEmpty(r.SourcePseudoLabelsDir)) r.DetectedSources.Add("伪标签：" + r.SourcePseudoLabelsDir);
            if (!string.IsNullOrEmpty(r.SourcePendingImagesDir)) r.DetectedSources.Add("待检图片：" + r.SourcePendingImagesDir);

            // 推断建议目标数据集根目录
            if (DatasetManager.IsRootReady)
            {
                r.SuggestedTargetRoot = DatasetManager.Root;
            }
            else
            {
                string baseParent = searchParents.Count > 0 ? searchParents[0] : AppEnv.Root;
                string cand = Path.Combine(baseParent, "数据集");
                if (Directory.Exists(cand) &&
                    !DatasetManager.LooksLikeStandardDatasetRoot(cand) &&
                    DatasetManager.DirectoryHasAnyEntries(cand))
                {
                    cand = Path.Combine(baseParent, "数据集_" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                }
                r.SuggestedTargetRoot = DatasetManager.NormalizeDir(cand);
            }

            return r;
        }

        private static string ExistingDir(string path)
        {
            string norm = DatasetManager.NormalizeDir(path);
            if (string.IsNullOrEmpty(norm)) return null;
            return Directory.Exists(norm) ? norm : null;
        }

        private static void AddParentDir(List<string> list, string dir, bool useSelf)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                string target = useSelf ? dir : (Directory.GetParent(dir) != null ? Directory.GetParent(dir).FullName : null);
                target = DatasetManager.NormalizeDir(target);
                if (string.IsNullOrEmpty(target) || !Directory.Exists(target)) return;
                for (int i = 0; i < list.Count; i++)
                    if (DatasetManager.IsSamePath(list[i], target)) return;
                list.Add(target);
            }
            catch { }
        }

        private static bool IsAlreadyCurrentDatasetSubdir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !DatasetManager.IsRootReady) return false;
            return DatasetManager.IsSamePath(dir, DatasetManager.ImagesDir) ||
                   DatasetManager.IsSamePath(dir, DatasetManager.LabelsDir) ||
                   DatasetManager.IsSamePath(dir, DatasetManager.PendingDir) ||
                   DatasetManager.IsSamePath(dir, DatasetManager.PseudoWorkDir);
        }

        private static string FirstNonEmptyNotStandard(params string[] dirs)
        {
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!string.IsNullOrEmpty(dirs[i]) && !IsAlreadyCurrentDatasetSubdir(dirs[i]))
                    return dirs[i];
            }
            return null;
        }

        private static bool IsLegacyTrainLabelDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || IsAlreadyCurrentDatasetSubdir(dir))
                return false;
            string name = Path.GetFileName(dir);
            if (string.Equals(name, "标注-训练", StringComparison.OrdinalIgnoreCase)) return true;
            if (File.Exists(Path.Combine(dir, DatasetManager.ManualListFileName)) &&
                !string.Equals(name, DatasetManager.SubLabels, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private static bool IsUsableDistinctLegacyLabel(string dir, string excludeDir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || IsAlreadyCurrentDatasetSubdir(dir))
                return false;
            if (!string.IsNullOrEmpty(excludeDir) && DatasetManager.IsSamePath(dir, excludeDir))
                return false;
            string name = Path.GetFileName(dir);
            if (string.Equals(name, DatasetManager.SubLabels, StringComparison.OrdinalIgnoreCase))
            {
                DirectoryInfo p = Directory.GetParent(dir);
                if (p != null && Directory.Exists(Path.Combine(p.FullName, DatasetManager.SubImages)))
                    return false;
            }
            return true;
        }

        private static string FindNamedSibling(List<string> parents, params string[] names)
        {
            for (int p = 0; p < parents.Count; p++)
            {
                for (int n = 0; n < names.Length; n++)
                {
                    string cand = Path.Combine(parents[p], names[n]);
                    if (Directory.Exists(cand) && !IsAlreadyCurrentDatasetSubdir(cand))
                        return DatasetManager.NormalizeDir(cand);
                }
            }
            return null;
        }

        private static string FindSiblingLegacyImageDir(List<string> parents)
        {
            for (int p = 0; p < parents.Count; p++)
            {
                try
                {
                    foreach (DirectoryInfo di in new DirectoryInfo(parents[p]).GetDirectories())
                    {
                        string name = di.Name;
                        if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                        if (name.Contains("标注") || name.Contains("伪标签") || name.Contains("结果")) continue;
                        if (string.Equals(name, "yolo-poc", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "runs", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "train_runs", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, DatasetManager.SubImages, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, DatasetManager.SubLabels, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, DatasetManager.SubPending, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (DatasetManager.ListImageFiles(di.FullName).Count > 0)
                            return DatasetManager.NormalizeDir(di.FullName);
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// 只读预演迁移计划：精确统计复制数、重复跳过数、冲突改名数，不创建目录也不写入磁盘。
        /// </summary>
        public static MigrationPlan BuildPlan(MigrationMappingRequest req)
        {
            MigrationPlan plan = new MigrationPlan { Request = req ?? new MigrationMappingRequest() };
            string targetRoot = DatasetManager.NormalizeDir(plan.Request.TargetDatasetRoot);
            if (string.IsNullOrEmpty(targetRoot))
            {
                plan.Warnings.Add("尚未指定目标「数据集文件夹」。");
                return plan;
            }

            plan.TargetRoot = targetRoot;
            plan.TargetImagesDir = Path.Combine(targetRoot, DatasetManager.SubImages);
            plan.TargetLabelsDir = Path.Combine(targetRoot, DatasetManager.SubLabels);
            plan.TargetPendingDir = Path.Combine(targetRoot, DatasetManager.SubPending);
            plan.TargetPseudoDir = Path.Combine(targetRoot, DatasetManager.SubWorkspace, DatasetManager.SubPseudo);

            // 1. 规划图片迁移（训练图片 → 图片/）
            if (!string.IsNullOrEmpty(plan.Request.SourceImagesDir) && Directory.Exists(plan.Request.SourceImagesDir))
            {
                plan.HasAnySource = true;
                int cNew, cSkip, cConf;
                PlanBinaryCopyDir(plan, plan.Request.SourceImagesDir, plan.TargetImagesDir,
                    "训练图片", "图片/", true, out cNew, out cSkip, out cConf);
                plan.CopyImages += cNew + cConf;
                plan.SkipDuplicates += cSkip;
                plan.ConflictRenames += cConf;
                plan.SourceSummaries.Add(string.Format("训练图片 → 图片/：{0}\r\n    复制 {1} 张 · 重复跳过 {2} 张 · 冲突改名 {3} 张",
                    plan.Request.SourceImagesDir, cNew, cSkip, cConf));
            }

            // 2. 规划待检图片迁移（待检图片 → 待检/）
            if (!string.IsNullOrEmpty(plan.Request.SourcePendingImagesDir) && Directory.Exists(plan.Request.SourcePendingImagesDir))
            {
                plan.HasAnySource = true;
                int cNew, cSkip, cConf;
                PlanBinaryCopyDir(plan, plan.Request.SourcePendingImagesDir, plan.TargetPendingDir,
                    "待检图片", "待检/", true, out cNew, out cSkip, out cConf);
                plan.CopyPending += cNew + cConf;
                plan.SkipDuplicates += cSkip;
                plan.ConflictRenames += cConf;
                plan.SourceSummaries.Add(string.Format("待检图片 → 待检/：{0}\r\n    复制 {1} 张 · 重复跳过 {2} 张 · 冲突改名 {3} 张",
                    plan.Request.SourcePendingImagesDir, cNew, cSkip, cConf));
            }

            // 3. 规划标注迁移（优先级：训练标注 > 人工标注 > 检测修正 → 统一写入 标注/，冲突改名 _冲突_<stem>_k.txt 不覆盖）
            PlanLabelsIntoUnifiedDir(plan);

            // 4. 规划伪标签中间目录迁移（→ .工作区/伪标签/）
            if (!string.IsNullOrEmpty(plan.Request.SourcePseudoLabelsDir) && Directory.Exists(plan.Request.SourcePseudoLabelsDir))
            {
                plan.HasAnySource = true;
                int cNew, cSkip, cConf;
                PlanPseudoWorkDir(plan, plan.Request.SourcePseudoLabelsDir, plan.TargetPseudoDir,
                    out cNew, out cSkip, out cConf);
                plan.CopyPseudo += cNew + cConf;
                plan.SkipDuplicates += cSkip;
                plan.ConflictRenames += cConf;
                plan.SourceSummaries.Add(string.Format("伪标签中间 → .工作区/伪标签/：{0}\r\n    复制 {1} 个 · 重复跳过 {2} 个 · 冲突改名 {3} 个",
                    plan.Request.SourcePseudoLabelsDir, cNew, cSkip, cConf));
            }

            if (!plan.HasAnySource)
            {
                plan.Warnings.Add("未指定任何有效的旧源目录：请至少选择一个旧目录，或取消向导直接到顶部「选择数据集」。");
            }

            return plan;
        }

        private static void PlanBinaryCopyDir(
            MigrationPlan plan,
            string srcDir,
            string dstDir,
            string sourceTag,
            string category,
            bool imagesOnly,
            out int copiedNew,
            out int skippedDup,
            out int conflictRenamed)
        {
            copiedNew = 0;
            skippedDup = 0;
            conflictRenamed = 0;

            if (DatasetManager.IsSamePath(srcDir, dstDir))
            {
                return;
            }

            // 预扫描目标目录已有文件
            Dictionary<string, string> targetHashByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(dstDir))
            {
                foreach (string ef in Directory.EnumerateFiles(dstDir))
                {
                    if (imagesOnly && !DatasetManager.IsSupportedImage(ef)) continue;
                    string name = Path.GetFileName(ef);
                    if (!targetHashByName.ContainsKey(name))
                        targetHashByName[name] = DatasetManager.ComputeFileSha256(ef);
                }
            }

            List<string> files = imagesOnly
                ? DatasetManager.ListImageFiles(srcDir)
                : new List<string>(Directory.EnumerateFiles(srcDir));
            files.Sort(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Count; i++)
            {
                string src = files[i];
                string fileName = Path.GetFileName(src);
                string stem = Path.GetFileNameWithoutExtension(fileName);
                string ext = Path.GetExtension(fileName);
                string srcHash = DatasetManager.ComputeFileSha256(src);

                string existingHash;
                if (!targetHashByName.TryGetValue(fileName, out existingHash))
                {
                    string dst = Path.Combine(dstDir, fileName);
                    targetHashByName[fileName] = srcHash;
                    copiedNew++;
                    plan.Ops.Add(new MigrationFileOp
                    {
                        Category = category,
                        SourceTag = sourceTag,
                        SourcePath = src,
                        TargetPath = dst,
                        Kind = MigrationFileOpKind.CopyNew,
                        Reason = "新增复制",
                    });
                    continue;
                }

                if (string.Equals(existingHash, srcHash, StringComparison.OrdinalIgnoreCase))
                {
                    skippedDup++;
                    plan.Ops.Add(new MigrationFileOp
                    {
                        Category = category,
                        SourceTag = sourceTag,
                        SourcePath = src,
                        TargetPath = Path.Combine(dstDir, fileName),
                        Kind = MigrationFileOpKind.SkipDuplicate,
                        Reason = "目标已有完全相同内容，幂等跳过",
                    });
                    continue;
                }

                // 同名不同内容：先看是否已有内容相同的改名副本，保证重复迁移幂等；否则分配新序号绝不覆盖
                bool matchedRenamed = false;
                string freeName = null;
                for (int k = 1; k < 10000; k++)
                {
                    string candName = stem + "_" + k.ToString(CultureInfo.InvariantCulture) + ext;
                    string candHash;
                    if (targetHashByName.TryGetValue(candName, out candHash))
                    {
                        if (string.Equals(candHash, srcHash, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedRenamed = true;
                            break;
                        }
                    }
                    else
                    {
                        freeName = candName;
                        break;
                    }
                }

                if (matchedRenamed)
                {
                    skippedDup++;
                    plan.Ops.Add(new MigrationFileOp
                    {
                        Category = category,
                        SourceTag = sourceTag,
                        SourcePath = src,
                        TargetPath = dstDir,
                        Kind = MigrationFileOpKind.SkipDuplicate,
                        Reason = "目标已有相同内容的改名副本，幂等跳过",
                    });
                }
                else
                {
                    if (string.IsNullOrEmpty(freeName))
                        freeName = stem + "_" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ext;
                    targetHashByName[freeName] = srcHash;
                    conflictRenamed++;
                    plan.Ops.Add(new MigrationFileOp
                    {
                        Category = category,
                        SourceTag = sourceTag,
                        SourcePath = src,
                        TargetPath = Path.Combine(dstDir, freeName),
                        Kind = MigrationFileOpKind.CopyRenamedConflict,
                        Reason = "同名但内容不同，改名为 " + freeName + " 保留不覆盖",
                    });
                }
            }
        }

        private static void PlanLabelsIntoUnifiedDir(MigrationPlan plan)
        {
            List<Tuple<string, string, int>> labelSources = new List<Tuple<string, string, int>>();
            // role: 1=训练标注, 2=人工标注, 3=检测修正
            AddUniqueSource(labelSources, plan.Request.SourceTrainLabelsDir, "训练标注", 1);
            AddUniqueSource(labelSources, plan.Request.SourceManualLabelsDir, "人工标注", 2);
            AddUniqueSource(labelSources, plan.Request.SourceDetectFixLabelsDir, "检测修正", 3);

            if (labelSources.Count == 0) return;
            plan.HasAnySource = true;

            string dstDir = plan.TargetLabelsDir;
            Dictionary<string, string> labelNormByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(dstDir))
            {
                try
                {
                    foreach (string ef in Directory.EnumerateFiles(dstDir, "*.txt"))
                    {
                        string name = Path.GetFileName(ef);
                        if (string.Equals(name, DatasetManager.ManualListFileName, StringComparison.OrdinalIgnoreCase))
                            continue;
                        labelNormByName[name] = DatasetManager.ReadNormalizedLabelText(ef);
                    }
                }
                catch { }
            }

            HashSet<string> existingManual = DatasetManager.ReadManualStems(dstDir);
            HashSet<string> plannedManualSet = new HashSet<string>(existingManual, StringComparer.OrdinalIgnoreCase);

            bool hasIndependentManualDir = !string.IsNullOrEmpty(plan.Request.SourceManualLabelsDir) &&
                                           Directory.Exists(plan.Request.SourceManualLabelsDir);

            for (int sIdx = 0; sIdx < labelSources.Count; sIdx++)
            {
                string srcDir = labelSources[sIdx].Item1;
                string tag = labelSources[sIdx].Item2;
                int role = labelSources[sIdx].Item3;

                int cNew = 0, cSkip = 0, cConf = 0;
                bool sameAsTarget = DatasetManager.IsSamePath(srcDir, dstDir);

                if (!sameAsTarget)
                {
                    List<string> txts = DatasetManager.ListLabelFiles(srcDir);
                    txts.Sort(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < txts.Count; i++)
                    {
                        string src = txts[i];
                        string fileName = Path.GetFileName(src);
                        string stem = Path.GetFileNameWithoutExtension(fileName);
                        string srcNorm = DatasetManager.ReadNormalizedLabelText(src);

                        string existNorm;
                        if (!labelNormByName.TryGetValue(fileName, out existNorm))
                        {
                            labelNormByName[fileName] = srcNorm;
                            cNew++;
                            plan.Ops.Add(new MigrationFileOp
                            {
                                Category = "标注/",
                                SourceTag = tag,
                                SourcePath = src,
                                TargetPath = Path.Combine(dstDir, fileName),
                                Kind = MigrationFileOpKind.CopyNew,
                                Reason = "新增标注复制",
                            });
                        }
                        else if (string.Equals(existNorm, srcNorm, StringComparison.Ordinal))
                        {
                            cSkip++;
                            plan.Ops.Add(new MigrationFileOp
                            {
                                Category = "标注/",
                                SourceTag = tag,
                                SourcePath = src,
                                TargetPath = Path.Combine(dstDir, fileName),
                                Kind = MigrationFileOpKind.SkipDuplicate,
                                Reason = "已有相同内容标注，跳过重复",
                            });
                        }
                        else
                        {
                            // 同名不同内容标注：绝不覆盖主文件，改名为 _冲突_<stem>_k.txt 保留便于人工比对
                            string conflictName = ResolveConflictTxtName(labelNormByName, "_冲突_" + stem, srcNorm);
                            if (conflictName == null)
                            {
                                cSkip++;
                                plan.Ops.Add(new MigrationFileOp
                                {
                                    Category = "标注/",
                                    SourceTag = tag,
                                    SourcePath = src,
                                    TargetPath = dstDir,
                                    Kind = MigrationFileOpKind.SkipDuplicate,
                                    Reason = "已有相同内容的冲突副本，幂等跳过",
                                });
                            }
                            else
                            {
                                labelNormByName[conflictName] = srcNorm;
                                cConf++;
                                plan.Ops.Add(new MigrationFileOp
                                {
                                    Category = "标注/",
                                    SourceTag = tag,
                                    SourcePath = src,
                                    TargetPath = Path.Combine(dstDir, conflictName),
                                    Kind = MigrationFileOpKind.CopyRenamedConflict,
                                    Reason = "标注内容不同，保留主标注并将差异副本改名为 " + conflictName,
                                });
                            }
                        }
                    }

                    // 处理 classes.txt（已有绝不覆盖，内容不同则改名备份并告警）
                    string srcCls = Path.Combine(srcDir, "classes.txt");
                    if (File.Exists(srcCls))
                    {
                        string srcClsNorm = NormalizePlainLines(srcCls);
                        string existClsNorm;
                        if (!labelNormByName.TryGetValue("classes.txt", out existClsNorm))
                        {
                            labelNormByName["classes.txt"] = srcClsNorm;
                            cNew++;
                            plan.Ops.Add(new MigrationFileOp
                            {
                                Category = "标注/",
                                SourceTag = tag,
                                SourcePath = srcCls,
                                TargetPath = Path.Combine(dstDir, "classes.txt"),
                                Kind = MigrationFileOpKind.CopyNew,
                                Reason = "复制类别表 classes.txt",
                            });
                        }
                        else if (!string.Equals(existClsNorm, srcClsNorm, StringComparison.Ordinal))
                        {
                            string confCls = ResolveConflictTxtName(labelNormByName, "_冲突_classes", srcClsNorm);
                            if (confCls != null)
                            {
                                labelNormByName[confCls] = srcClsNorm;
                                cConf++;
                                plan.Ops.Add(new MigrationFileOp
                                {
                                    Category = "标注/",
                                    SourceTag = tag,
                                    SourcePath = srcCls,
                                    TargetPath = Path.Combine(dstDir, confCls),
                                    Kind = MigrationFileOpKind.CopyRenamedConflict,
                                    Reason = "classes.txt 不一致，已保留优先类别表并备份差异为 " + confCls,
                                });
                                plan.Warnings.Add(string.Format(
                                    "类别表提醒：「{0}」中的 classes.txt 与目标/优先类别表不一致，迁移时将保留优先 classes.txt 并将差异另存为 {1}。",
                                    tag, confCls));
                            }
                            else
                            {
                                cSkip++;
                            }
                        }
                        else
                        {
                            cSkip++;
                        }
                    }
                }

                // 汇总 _人工标注.txt 登记名单
                if (role == 1)
                {
                    string manFile = Path.Combine(srcDir, DatasetManager.ManualListFileName);
                    if (File.Exists(manFile))
                    {
                        foreach (string s in DatasetManager.ReadManualStems(srcDir))
                            if (plannedManualSet.Add(s)) plan.ManualStemsToRegister.Add(s);
                    }
                    else if (!hasIndependentManualDir)
                    {
                        // 没有 _人工标注.txt 且未选独立人工目录，说明整个标注目录都是手工标注
                        foreach (string f in DatasetManager.ListLabelFiles(srcDir))
                        {
                            string stem = Path.GetFileNameWithoutExtension(f);
                            if (!string.IsNullOrEmpty(stem) && plannedManualSet.Add(stem))
                                plan.ManualStemsToRegister.Add(stem);
                        }
                    }
                }
                else if (role == 2 || role == 3)
                {
                    foreach (string f in DatasetManager.ListLabelFiles(srcDir))
                    {
                        string stem = Path.GetFileNameWithoutExtension(f);
                        if (!string.IsNullOrEmpty(stem) && plannedManualSet.Add(stem))
                            plan.ManualStemsToRegister.Add(stem);
                    }
                }

                plan.CopyLabels += cNew + cConf;
                plan.SkipDuplicates += cSkip;
                plan.ConflictRenames += cConf;
                plan.SourceSummaries.Add(string.Format("{0} → 标注/：{1}\r\n    复制 {2} 个 · 重复跳过 {3} 个 · 冲突改名 {4} 个",
                    tag, srcDir, cNew, cSkip, cConf));
            }

            if (plan.ManualStemsToRegister.Count > 0)
            {
                plan.SourceSummaries.Add(string.Format("人工标注登记 → 标注/{0}：新登记 {1} 张（保留原有并去重）",
                    DatasetManager.ManualListFileName, plan.ManualStemsToRegister.Count));
            }
        }

        private static void PlanPseudoWorkDir(
            MigrationPlan plan,
            string srcDir,
            string dstDir,
            out int copiedNew,
            out int skippedDup,
            out int conflictRenamed)
        {
            copiedNew = 0;
            skippedDup = 0;
            conflictRenamed = 0;
            if (DatasetManager.IsSamePath(srcDir, dstDir)) return;

            Dictionary<string, string> targetNormByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(dstDir))
            {
                try
                {
                    foreach (string ef in Directory.EnumerateFiles(dstDir))
                    {
                        string name = Path.GetFileName(ef);
                        targetNormByName[name] = DatasetManager.ComputeFileSha256(ef);
                    }
                }
                catch { }
            }

            try
            {
                List<string> files = new List<string>(Directory.EnumerateFiles(srcDir));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Count; i++)
                {
                    string src = files[i];
                    string name = Path.GetFileName(src);
                    string ext = Path.GetExtension(name);
                    bool keep = string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(ext, ".log", StringComparison.OrdinalIgnoreCase);
                    if (!keep) continue;

                    string srcHash = DatasetManager.ComputeFileSha256(src);
                    string existHash;
                    if (!targetNormByName.TryGetValue(name, out existHash))
                    {
                        targetNormByName[name] = srcHash;
                        copiedNew++;
                        plan.Ops.Add(new MigrationFileOp
                        {
                            Category = ".工作区/伪标签/",
                            SourceTag = "伪标签中间",
                            SourcePath = src,
                            TargetPath = Path.Combine(dstDir, name),
                            Kind = MigrationFileOpKind.CopyNew,
                            Reason = "复制伪标签中间文件",
                        });
                    }
                    else if (string.Equals(existHash, srcHash, StringComparison.OrdinalIgnoreCase))
                    {
                        skippedDup++;
                        plan.Ops.Add(new MigrationFileOp
                        {
                            Category = ".工作区/伪标签/",
                            SourceTag = "伪标签中间",
                            SourcePath = src,
                            TargetPath = Path.Combine(dstDir, name),
                            Kind = MigrationFileOpKind.SkipDuplicate,
                            Reason = "伪标签工作区已有相同文件，跳过",
                        });
                    }
                    else
                    {
                        string stem = Path.GetFileNameWithoutExtension(name);
                        string freeName = null;
                        bool matched = false;
                        for (int k = 1; k < 10000; k++)
                        {
                            string cand = "_冲突_" + stem + "_" + k.ToString(CultureInfo.InvariantCulture) + ext;
                            string h;
                            if (targetNormByName.TryGetValue(cand, out h))
                            {
                                if (string.Equals(h, srcHash, StringComparison.OrdinalIgnoreCase))
                                {
                                    matched = true;
                                    break;
                                }
                            }
                            else
                            {
                                freeName = cand;
                                break;
                            }
                        }
                        if (matched)
                        {
                            skippedDup++;
                        }
                        else
                        {
                            if (string.IsNullOrEmpty(freeName))
                                freeName = "_冲突_" + stem + "_" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ext;
                            targetNormByName[freeName] = srcHash;
                            conflictRenamed++;
                            plan.Ops.Add(new MigrationFileOp
                            {
                                Category = ".工作区/伪标签/",
                                SourceTag = "伪标签中间",
                                SourcePath = src,
                                TargetPath = Path.Combine(dstDir, freeName),
                                Kind = MigrationFileOpKind.CopyRenamedConflict,
                                Reason = "伪标签工作区同名不同内容，改名为 " + freeName,
                            });
                        }
                    }
                }
            }
            catch { }
        }

        private static void AddUniqueSource(List<Tuple<string, string, int>> list, string dir, string tag, int role)
        {
            string norm = DatasetManager.NormalizeDir(dir);
            if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm)) return;
            for (int i = 0; i < list.Count; i++)
                if (DatasetManager.IsSamePath(list[i].Item1, norm)) return;
            list.Add(Tuple.Create(norm, tag, role));
        }

        private static string ResolveConflictTxtName(Dictionary<string, string> map, string prefix, string srcNorm)
        {
            for (int k = 1; k < 10000; k++)
            {
                string cand = prefix + "_" + k.ToString(CultureInfo.InvariantCulture) + ".txt";
                string existing;
                if (map.TryGetValue(cand, out existing))
                {
                    if (string.Equals(existing, srcNorm, StringComparison.Ordinal))
                        return null;
                }
                else
                {
                    return cand;
                }
            }
            return prefix + "_" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".txt";
        }

        private static string NormalizePlainLines(string filePath)
        {
            try
            {
                List<string> lines = new List<string>();
                foreach (string raw in File.ReadAllLines(filePath, Encoding.UTF8))
                {
                    string s = raw.Trim().TrimStart('\uFEFF');
                    if (s.Length > 0) lines.Add(s);
                }
                return lines.Count > 0 ? string.Join("\n", lines.ToArray()) + "\n" : "";
            }
            catch { return ""; }
        }

        /// <summary>执行只复制迁移，绝不删除任何旧目录与原文件，并写出详细迁移报告。</summary>
        public static MigrationResult Execute(MigrationPlan plan)
        {
            MigrationResult res = new MigrationResult { Plan = plan };
            if (plan == null || string.IsNullOrEmpty(plan.TargetRoot))
            {
                res.Errors.Add("迁移计划无效或未指定目标数据集根目录。");
                return res;
            }
            if (plan.Warnings != null) res.Warnings.AddRange(plan.Warnings);

            try
            {
                DatasetManager.EnsureStandardDirs(plan.TargetRoot);
                string wsDir = Path.Combine(plan.TargetRoot, DatasetManager.SubWorkspace);
                DatasetManager.EnsureHiddenWorkspaceRoot(wsDir);
                Directory.CreateDirectory(Path.Combine(wsDir, DatasetManager.SubMigrationLogs));
                if (plan.CopyPseudo > 0)
                    Directory.CreateDirectory(plan.TargetPseudoDir);
            }
            catch (Exception ex)
            {
                res.Errors.Add("创建目标数据集目录失败：" + ex.Message);
                return res;
            }

            List<string> reportLines = new List<string>();
            reportLines.Add("================================================================");
            reportLines.Add("YOLO POC 单数据集文件夹迁移报告");
            reportLines.Add("迁移时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            reportLines.Add("目标数据集：" + plan.TargetRoot);
            reportLines.Add("数据安全策略：仅复制不删除、不覆盖同名不同内容文件、旧目录完整保留");
            reportLines.Add("================================================================");
            reportLines.Add("");

            List<string> conflictDetails = new List<string>();

            for (int i = 0; i < plan.Ops.Count; i++)
            {
                MigrationFileOp op = plan.Ops[i];
                if (op.Kind == MigrationFileOpKind.SkipDuplicate)
                {
                    res.SkippedDuplicateCount++;
                    continue;
                }
                if (op.Kind == MigrationFileOpKind.SkipSamePath)
                {
                    continue;
                }

                try
                {
                    string dstDir = Path.GetDirectoryName(op.TargetPath);
                    if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir))
                        Directory.CreateDirectory(dstDir);
                    if (!File.Exists(op.TargetPath))
                    {
                        File.Copy(op.SourcePath, op.TargetPath, false);
                        res.CopiedCount++;
                        if (op.Kind == MigrationFileOpKind.CopyRenamedConflict)
                        {
                            res.RenamedConflictCount++;
                            conflictDetails.Add(string.Format("  [{0}] {1}  -->  {2}  （{3}）",
                                op.Category, op.SourcePath, op.TargetPath, op.Reason));
                        }
                    }
                    else
                    {
                        res.SkippedDuplicateCount++;
                    }
                }
                catch (Exception ex)
                {
                    res.Errors.Add(string.Format("复制失败（{0} → {1}）：{2}", op.SourcePath, op.TargetPath, ex.Message));
                }
            }

            // 合并登记 _人工标注.txt
            if (plan.ManualStemsToRegister.Count > 0)
            {
                try
                {
                    res.RegisteredManualCount = DatasetManager.AppendManualStems(plan.TargetLabelsDir, plan.ManualStemsToRegister);
                }
                catch (Exception ex)
                {
                    res.Errors.Add("更新 _人工标注.txt 失败：" + ex.Message);
                }
            }

            reportLines.Add("【映射与汇总】");
            for (int i = 0; i < plan.SourceSummaries.Count; i++)
                reportLines.Add("· " + plan.SourceSummaries[i].Replace("\r\n", " | "));
            reportLines.Add("");
            reportLines.Add(string.Format("实际复制：{0} 个文件（其中冲突改名 {1} 个）", res.CopiedCount, res.RenamedConflictCount));
            reportLines.Add(string.Format("重复跳过：{0} 个文件（内容相同，幂等跳过）", res.SkippedDuplicateCount));
            reportLines.Add(string.Format("新登记人工标注：{0} 张（写入 标注/{1}）", res.RegisteredManualCount, DatasetManager.ManualListFileName));

            if (conflictDetails.Count > 0)
            {
                reportLines.Add("");
                reportLines.Add("【冲突改名明细（同名不同内容，已保留原文件并另存副本）】");
                reportLines.AddRange(conflictDetails);
            }
            if (res.Warnings.Count > 0)
            {
                reportLines.Add("");
                reportLines.Add("【注意与告警】");
                for (int i = 0; i < res.Warnings.Count; i++)
                    reportLines.Add("  ! " + res.Warnings[i]);
            }
            if (res.Errors.Count > 0)
            {
                reportLines.Add("");
                reportLines.Add("【错误明细】");
                for (int i = 0; i < res.Errors.Count; i++)
                    reportLines.Add("  × " + res.Errors[i]);
            }

            try
            {
                string logDir = Path.Combine(plan.TargetRoot, DatasetManager.SubWorkspace, DatasetManager.SubMigrationLogs);
                Directory.CreateDirectory(logDir);
                string reportPath = Path.Combine(logDir, "migration_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                File.WriteAllText(reportPath, string.Join(Environment.NewLine, reportLines.ToArray()) + Environment.NewLine, Utf8NoBom);
                res.ReportPath = reportPath;
            }
            catch (Exception ex)
            {
                res.Warnings.Add("写出迁移报告文件失败：" + ex.Message);
            }

            return res;
        }
    }

    // =========================================================================
    // 2. Fluent + NVIDIA 深色风格：一键迁移向导弹窗与迁移报告弹窗
    // =========================================================================

    internal sealed class DatasetMigrationDialog : Form
    {
        private UiTextBox _txtTargetRoot;
        private UiTextBox _txtSrcImages;
        private UiTextBox _txtSrcTrainLbl;
        private UiTextBox _txtSrcManualLbl;
        private UiTextBox _txtSrcDetectFixLbl;
        private UiTextBox _txtSrcPseudo;
        private UiTextBox _txtSrcPending;

        private Label _lblHero;
        private TextBox _txtPreview;
        private UiButton _btnRun;
        private UiButton _btnCancel;

        public MigrationResult ExecutedResult { get; private set; }
        private MigrationPlan _currentPlan;

        public DatasetMigrationDialog(LegacyDetectionResult detected)
        {
            Text = "旧版多目录一键迁移向导";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 684);

            BuildUi(detected ?? DatasetMigrationEngine.DetectLegacy());
            RecomputePreview();
        }

        private void BuildUi(LegacyDetectionResult d)
        {
            Label lblTitle = new Label
            {
                Text = "迁移到单数据集文件夹（图片 / 标注 / 待检）",
                Font = Ui.Font(13F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(22, 14),
            };
            Label lblSub = new Label
            {
                Text = "数据安全承诺：只复制不移动、不删除旧目录，同名不同内容文件自动改名保留绝不覆盖；点「取消」不做任何改动。",
                Font = Ui.Font(8.5F),
                ForeColor = Ui.AccentText,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(22, 42),
                Size = new Size(776, 20),
            };

            // 卡片 1：目标数据集根目录
            UiCard cardTarget = new UiCard
            {
                Location = new Point(22, 68),
                Size = new Size(776, 86),
            };
            cardTarget.Controls.Add(new Label
            {
                Text = "01   目标数据集文件夹（将自动建立 图片 / 标注 / 待检 三个可见目录与隐藏 .工作区）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });
            cardTarget.Controls.Add(new Label
            {
                Text = "数据集目录",
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 46),
            });
            _txtTargetRoot = new UiTextBox
            {
                Location = new Point(100, 40),
                Size = new Size(566, 30),
                ReadOnly = true,
                Text = d.SuggestedTargetRoot ?? "",
            };
            UiButton btnPickTarget = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "更改目录",
                Location = new Point(674, 40),
                Size = new Size(86, 30),
            };
            btnPickTarget.Click += (s, e) => PickDir(_txtTargetRoot, "选择新的统一数据集根目录（可新建文件夹）", true);
            cardTarget.Controls.Add(_txtTargetRoot);
            cardTarget.Controls.Add(btnPickTarget);

            // 卡片 2：旧目录映射（推断不准可逐项修改或清空跳过）
            UiCard cardMap = new UiCard
            {
                Location = new Point(22, 164),
                Size = new Size(776, 250),
            };
            cardMap.Controls.Add(new Label
            {
                Text = "02   确认旧目录映射（自动推断，不准可点「选择」修正或点「清空」跳过该项）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });

            _txtSrcImages = AddMappingRow(cardMap, 40, "训练图片 → 图片/", d.SourceImagesDir, "选择旧训练图片目录");
            _txtSrcTrainLbl = AddMappingRow(cardMap, 74, "训练标注 → 标注/", d.SourceTrainLabelsDir, "选择旧「标注-训练」目录");
            _txtSrcManualLbl = AddMappingRow(cardMap, 108, "人工标注 → 标注/", d.SourceManualLabelsDir, "选择旧「标注-样品 / 标注-人工」目录");
            _txtSrcDetectFixLbl = AddMappingRow(cardMap, 142, "检测修正 → 标注/", d.SourceDetectFixLabelsDir, "选择旧「标注-检测修正」目录");
            _txtSrcPseudo = AddMappingRow(cardMap, 176, "伪标签 → .工作区", d.SourcePseudoLabelsDir, "选择旧「标注-伪标签」中间目录");
            _txtSrcPending = AddMappingRow(cardMap, 210, "待检图片 → 待检/", d.SourcePendingImagesDir, "选择待检图片目录（可选）");

            // 卡片 3：只读迁移预览
            UiCard cardPreview = new UiCard
            {
                Location = new Point(22, 424),
                Size = new Size(776, 198),
            };
            cardPreview.Controls.Add(new Label
            {
                Text = "03   迁移预览（只读估算，点击右下角确认才执行复制）",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });
            _lblHero = new Label
            {
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.AccentText,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(16, 36),
                Size = new Size(744, 22),
            };
            _txtPreview = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(8.5F),
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(16, 62),
                Size = new Size(744, 124),
            };
            cardPreview.Controls.Add(_lblHero);
            cardPreview.Controls.Add(_txtPreview);

            // 底部按钮
            _btnCancel = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "取消（零改动）",
                Location = new Point(468, 634),
                Size = new Size(124, 36),
                DialogResult = DialogResult.Cancel,
            };
            _btnRun = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "确认迁移（只复制不删旧目录）",
                Font = Ui.Font(9F, FontStyle.Bold),
                Location = new Point(602, 634),
                Size = new Size(196, 36),
            };
            _btnRun.Click += BtnRun_Click;

            CancelButton = _btnCancel;
            AcceptButton = _btnRun;

            Controls.Add(lblTitle);
            Controls.Add(lblSub);
            Controls.Add(cardTarget);
            Controls.Add(cardMap);
            Controls.Add(cardPreview);
            Controls.Add(_btnCancel);
            Controls.Add(_btnRun);
        }

        private UiTextBox AddMappingRow(UiCard card, int y, string label, string initialValue, string browseTitle)
        {
            card.Controls.Add(new Label
            {
                Text = label,
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, y + 6),
            });
            UiTextBox tb = new UiTextBox
            {
                Location = new Point(142, y),
                Size = new Size(480, 28),
                ReadOnly = true,
                Text = initialValue ?? "",
            };
            UiButton btnPick = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "选择",
                Location = new Point(630, y),
                Size = new Size(62, 28),
            };
            UiButton btnClear = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "清空",
                Location = new Point(698, y),
                Size = new Size(62, 28),
            };
            btnPick.Click += (s, e) => PickDir(tb, browseTitle, false);
            btnClear.Click += (s, e) => { tb.Text = ""; RecomputePreview(); };

            card.Controls.Add(tb);
            card.Controls.Add(btnPick);
            card.Controls.Add(btnClear);
            return tb;
        }

        private void PickDir(UiTextBox box, string description, bool allowNew)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = description;
                dlg.ShowNewFolderButton = allowNew;
                if (!string.IsNullOrEmpty(box.Text))
                {
                    try
                    {
                        if (Directory.Exists(box.Text)) dlg.SelectedPath = box.Text;
                        else
                        {
                            string p = Path.GetDirectoryName(box.Text);
                            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) dlg.SelectedPath = p;
                        }
                    }
                    catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    box.Text = dlg.SelectedPath.Trim();
                    RecomputePreview();
                }
            }
        }

        private void RecomputePreview()
        {
            MigrationMappingRequest req = new MigrationMappingRequest
            {
                TargetDatasetRoot = _txtTargetRoot.Text.Trim(),
                SourceImagesDir = _txtSrcImages.Text.Trim(),
                SourceTrainLabelsDir = _txtSrcTrainLbl.Text.Trim(),
                SourceManualLabelsDir = _txtSrcManualLbl.Text.Trim(),
                SourceDetectFixLabelsDir = _txtSrcDetectFixLbl.Text.Trim(),
                SourcePseudoLabelsDir = _txtSrcPseudo.Text.Trim(),
                SourcePendingImagesDir = _txtSrcPending.Text.Trim(),
            };
            _currentPlan = DatasetMigrationEngine.BuildPlan(req);

            MigrationPlan p = _currentPlan;
            if (!p.HasAnySource || string.IsNullOrEmpty(p.TargetRoot))
            {
                _lblHero.Text = "请确认目标数据集文件夹，并至少保留一个有效的旧目录用于迁移";
                _lblHero.ForeColor = Ui.Warning;
            }
            else
            {
                _lblHero.Text = string.Format(
                    "预计复制 {0} 个文件（图片 {1} · 标注 {2} · 待检 {3} · 伪标签 {4}）｜重复跳过 {5} · 冲突改名 {6} · 登记人工 {7}",
                    p.TotalCopyCount, p.CopyImages, p.CopyLabels, p.CopyPending, p.CopyPseudo,
                    p.SkipDuplicates, p.ConflictRenames, p.ManualStemsToRegister.Count);
                _lblHero.ForeColor = p.ConflictRenames > 0 ? Ui.Warning : Ui.AccentText;
            }

            StringBuilder sb = new StringBuilder();
            if (p.SourceSummaries.Count > 0)
            {
                for (int i = 0; i < p.SourceSummaries.Count; i++)
                    sb.AppendLine("· " + p.SourceSummaries[i]);
            }
            if (p.ConflictRenames > 0)
            {
                sb.AppendLine();
                sb.AppendLine(string.Format("冲突处理说明：检测到 {0} 个同名但内容不同的文件，将自动改名保留（图片加 _1 后缀、标注存为 _冲突_xxx_1.txt），绝不覆盖既有文件。", p.ConflictRenames));
            }
            if (p.Warnings.Count > 0)
            {
                sb.AppendLine();
                for (int i = 0; i < p.Warnings.Count; i++)
                    sb.AppendLine("! " + p.Warnings[i]);
            }
            _txtPreview.Text = sb.ToString();

            _btnRun.Enabled = !string.IsNullOrEmpty(p.TargetRoot) && p.HasAnySource;
        }

        private void BtnRun_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null || string.IsNullOrEmpty(_currentPlan.TargetRoot) || !_currentPlan.HasAnySource)
                return;

            _btnRun.Enabled = false;
            _btnCancel.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                ExecutedResult = DatasetMigrationEngine.Execute(_currentPlan);
                if (ExecutedResult.Errors.Count == 0 || Directory.Exists(_currentPlan.TargetRoot))
                {
                    DatasetManager.SetRoot(_currentPlan.TargetRoot, true);
                    TrainerForm.SaveDatasetDirsToSettings(_currentPlan.TargetImagesDir, _currentPlan.TargetLabelsDir);
                }
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            using (MigrationReportDialog repDlg = new MigrationReportDialog(ExecutedResult))
                repDlg.ShowDialog(this);

            DialogResult = DialogResult.OK;
            Close();
        }
    }

    internal sealed class MigrationReportDialog : Form
    {
        public MigrationReportDialog(MigrationResult res)
        {
            bool hasErr = res != null && res.Errors.Count > 0;
            Text = hasErr ? "迁移完成（部分项有异常）" : "单数据集迁移完成";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(680, 440);

            Label lblTitle = new Label
            {
                Text = hasErr ? "迁移完成（存在告警或部分复制失败）" : "✓ 已迁移到单数据集文件夹（旧目录完好保留）",
                Font = Ui.Font(12.5F, FontStyle.Bold),
                ForeColor = hasErr ? Ui.Warning : Ui.AccentText,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(22, 16),
            };
            string targetRoot = (res != null && res.Plan != null) ? res.Plan.TargetRoot : "";
            Label lblRoot = new Label
            {
                Text = "当前全局数据集：" + targetRoot + "（已自动应用到全部页面）",
                Font = Ui.Font(8.5F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                AutoSize = false,
                Location = new Point(22, 46),
                Size = new Size(636, 20),
            };

            UiCard card = new UiCard
            {
                Location = new Point(22, 74),
                Size = new Size(636, 298),
            };
            card.Controls.Add(new Label
            {
                Text = "迁移结果摘要",
                Font = Ui.Font(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(16, 12),
            });

            StringBuilder sb = new StringBuilder();
            if (res != null)
            {
                sb.AppendLine(string.Format("· 实际复制：{0} 个文件（其中冲突改名保留 {1} 个，未覆盖任何文件）", res.CopiedCount, res.RenamedConflictCount));
                sb.AppendLine(string.Format("· 重复跳过：{0} 个文件（内容完全相同）", res.SkippedDuplicateCount));
                sb.AppendLine(string.Format("· 登记人工标注：{0} 张（写入 标注/{1}）", res.RegisteredManualCount, DatasetManager.ManualListFileName));
                sb.AppendLine("· 旧目录状态：全部原样保留，未删除、未移动任何旧文件");
                if (!string.IsNullOrEmpty(res.ReportPath))
                    sb.AppendLine("· 详细报告：" + res.ReportPath);
                if (res.Plan != null && res.Plan.SourceSummaries.Count > 0)
                {
                    sb.AppendLine();
                    for (int i = 0; i < res.Plan.SourceSummaries.Count; i++)
                        sb.AppendLine("  " + res.Plan.SourceSummaries[i].Replace("\r\n", " | "));
                }
                if (res.Warnings.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("【注意】");
                    for (int i = 0; i < res.Warnings.Count; i++)
                        sb.AppendLine("  ! " + res.Warnings[i]);
                }
                if (res.Errors.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("【错误】");
                    for (int i = 0; i < res.Errors.Count; i++)
                        sb.AppendLine("  × " + res.Errors[i]);
                }
            }

            TextBox txt = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.InputBg,
                ForeColor = Ui.TextSecondary,
                Font = Ui.Font(8.8F),
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(16, 38),
                Size = new Size(604, 246),
                Text = sb.ToString(),
            };
            card.Controls.Add(txt);

            UiButton btnOpenReport = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "打开迁移报告",
                Location = new Point(22, 386),
                Size = new Size(116, 36),
                Enabled = res != null && !string.IsNullOrEmpty(res.ReportPath) && File.Exists(res.ReportPath),
            };
            btnOpenReport.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(res.ReportPath) { UseShellExecute = true }); }
                catch { }
            };

            UiButton btnOpenRoot = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "打开数据集目录",
                Location = new Point(146, 386),
                Size = new Size(124, 36),
                Enabled = !string.IsNullOrEmpty(targetRoot) && Directory.Exists(targetRoot),
            };
            btnOpenRoot.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + targetRoot + "\"") { UseShellExecute = true }); }
                catch { }
            };

            UiButton btnOk = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "完成并开始使用",
                Font = Ui.Font(9F, FontStyle.Bold),
                Location = new Point(518, 386),
                Size = new Size(140, 36),
                DialogResult = DialogResult.OK,
            };

            AcceptButton = btnOk;
            CancelButton = btnOk;

            Controls.Add(lblTitle);
            Controls.Add(lblRoot);
            Controls.Add(card);
            Controls.Add(btnOpenReport);
            Controls.Add(btnOpenRoot);
            Controls.Add(btnOk);
        }
    }
}
