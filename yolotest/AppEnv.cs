using System;
using System.Configuration;
using System.IO;
using System.Reflection;

namespace yolotest
{
    /// <summary>
    /// 全局路径与配置：自动定位 yolo-poc 项目根目录（含 train_server.py 的目录）。
    /// App.config 里只需写相对路径，换电脑/换盘符都不用改。
    /// </summary>
    internal static class AppEnv
    {
        private static string _root;

        public static string Root
        {
            get
            {
                if (_root != null) return _root;
                string start = null;
                try { start = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
                catch { }
                if (string.IsNullOrEmpty(start)) start = AppDomain.CurrentDomain.BaseDirectory;

                DirectoryInfo dir = new DirectoryInfo(start);
                for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "train_server.py")))
                    {
                        _root = dir.FullName;
                        return _root;
                    }
                }
                _root = AppDomain.CurrentDomain.BaseDirectory;
                return _root;
            }
        }

        public static string Cfg(string key, string fallback)
        {
            string v = ConfigurationManager.AppSettings[key];
            if (string.IsNullOrEmpty(v)) v = fallback;
            if (string.IsNullOrEmpty(v)) return v;
            if (Path.IsPathRooted(v)) return Path.GetFullPath(v);
            return Path.GetFullPath(Path.Combine(Root, v));
        }

        public static string PythonExe { get { return Cfg("YoloPython", @".venv\Scripts\python.exe"); } }
        public static string DetectScript { get { return Cfg("YoloScript", "detect.py"); } }
        public static string DetectServer { get { return Cfg("YoloDetectScript", "detect_server.py"); } }
        public static string TrainServer { get { return Cfg("YoloTrainScript", "train_server.py"); } }
        public static string PseudoScript { get { return Path.Combine(Root, "auto_pseudo_label.py"); } }
        public static string WeightsDir { get { return Cfg("YoloWeightsDir", @"runs\poc\weights"); } }

        public static string SettingsDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoloPOC");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static bool HasPython
        {
            get { return !string.IsNullOrEmpty(PythonExe) && File.Exists(PythonExe); }
        }

        /// <summary>给界面显示的 Python 路径（短形式），找不到时返回提示文字。</summary>
        public static string PythonHint
        {
            get { return HasPython ? PythonExe : "未找到 .venv\\Scripts\\python.exe"; }
        }
    }
}
