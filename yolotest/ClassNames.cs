using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace yolotest
{
    /// <summary>
    /// 类别名对照表：标注目录里的 classes.txt，每行一个名字，顺序对应标签里的 0、1、…
    /// 例：第一行「划痕」= class0，第二行「断纤」= class1。
    /// 没有这个文件时界面只能显示 class0/class1。
    /// </summary>
    public static class ClassNames
    {
        public const string FileName = "classes.txt";

        public static bool IsClassFile(string pathOrName)
        {
            if (string.IsNullOrEmpty(pathOrName)) return false;
            try { return string.Equals(Path.GetFileName(pathOrName), FileName, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static string FilePath(string labelsDir)
        {
            if (string.IsNullOrEmpty(labelsDir)) return null;
            return Path.Combine(labelsDir, FileName);
        }

        public static bool Exists(string labelsDir)
        {
            try
            {
                string p = FilePath(labelsDir);
                return p != null && File.Exists(p);
            }
            catch { return false; }
        }

        /// <summary>读 classes.txt（每行一个类别名，空行和 # 开头忽略）；文件不存在返回空列表</summary>
        public static List<string> Load(string labelsDir)
        {
            var list = new List<string>();
            try
            {
                string p = FilePath(labelsDir);
                if (p == null || !File.Exists(p)) return list;
                foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string s = raw.Trim().TrimStart('\uFEFF');
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    list.Add(s);
                }
            }
            catch { }
            return list;
        }

        /// <summary>完整显示：有名字显示「划痕（class0）」，没名字显示「class0」</summary>
        public static string Display(IList<string> names, int cls)
        {
            if (names != null && cls >= 0 && cls < names.Count && !string.IsNullOrEmpty(names[cls]))
                return names[cls] + "（class" + cls + "）";
            return "class" + cls;
        }

        /// <summary>只显示名字（用于下拉框、框角标、详情文字）</summary>
        public static string Short(IList<string> names, int cls)
        {
            if (names != null && cls >= 0 && cls < names.Count && !string.IsNullOrEmpty(names[cls]))
                return names[cls];
            return "class" + cls;
        }

        /// <summary>汇总成一行提示，例如「0=划痕，1=断纤」</summary>
        public static string Summary(IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < names.Count; i++) parts.Add(i + "=" + names[i]);
            return string.Join("，", parts);
        }
    }
}
