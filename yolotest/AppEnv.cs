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

        /// <summary>
        /// 绕过 venv 重定向器。.venv\Scripts\python.exe 本质是个启动器（venvlauncher），
        /// 它会再创建一个子进程去跑 pyvenv.cfg 里 home 指向的 base python；多这一层进程
        /// 在个别机器/杀软环境下偶发失败（子进程启动约 0.1 秒即以退出码 5 结束、没有任何输出）。
        /// 这里改为直接启动 base python，并按启动器的做法注入 __PYVENV_LAUNCHER__ 环境变量，
        /// sys.prefix / sys.executable / 已装包与正常 venv python 完全一致。
        /// </summary>
        public static void ApplyPythonLaunch(System.Diagnostics.ProcessStartInfo psi, string pyExe)
        {
            try
            {
                if (psi == null || string.IsNullOrEmpty(pyExe)) return;
                if (pyExe.IndexOf('\\') < 0 && pyExe.IndexOf('/') < 0) return; // "py" / "python" 之类的命令名，不动
                string full = Path.GetFullPath(pyExe);
                if (!string.Equals(full, Path.GetFullPath(PythonExe), StringComparison.OrdinalIgnoreCase)) return;
                string basePy = ReadBasePython(full);
                if (string.IsNullOrEmpty(basePy)) return;
                psi.FileName = basePy;
                psi.EnvironmentVariables["__PYVENV_LAUNCHER__"] = full;
            }
            catch { }
        }

        private static string ReadBasePython(string venvPy)
        {
            string dir = Path.GetDirectoryName(venvPy);
            if (string.IsNullOrEmpty(dir)) return null;
            string[] dirs = new string[2];
            dirs[0] = dir;
            DirectoryInfo parent = Directory.GetParent(dir);
            dirs[1] = parent == null ? null : parent.FullName;
            foreach (string cfgDir in dirs)
            {
                if (string.IsNullOrEmpty(cfgDir)) continue;
                string cfg = Path.Combine(cfgDir, "pyvenv.cfg");
                if (!File.Exists(cfg)) continue;
                foreach (string raw in File.ReadAllLines(cfg))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    if (!raw.Substring(0, i).Trim().Equals("home", StringComparison.OrdinalIgnoreCase)) continue;
                    string home = raw.Substring(i + 1).Trim();
                    string exe = Path.Combine(home, Path.GetFileName(venvPy));
                    if (File.Exists(exe)) return exe;
                }
            }
            return null;
        }
    }
}
