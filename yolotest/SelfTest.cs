using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace yolotest
{
    /// <summary>命令行自检：yolotest.exe --selftest，用于定位子进程启动问题，正常使用不会进入。</summary>
    internal static class SelfTest
    {
        public static void Run()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoloPOC");
            try { Directory.CreateDirectory(dir); } catch { }
            string log = Path.Combine(dir, "selftest.log");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("HH:mm:ss.fff"));
            sb.AppendLine("is64=" + Environment.Is64BitProcess + " root=" + AppEnv.Root);
            sb.AppendLine("cwd=" + Environment.CurrentDirectory);
            try { File.WriteAllText(log, sb.ToString()); } catch { }

            string venv = AppEnv.PythonExe;
            string basePy = @"C:\ProgramData\Anaconda3\envs\yolov8\python.exe";
            string script = Path.Combine(AppEnv.Root, "env_check.py");

            Run(log, "venv-print", venv, "-c \"print('ok')\"", 30000);
            Run(log, "venv-print", venv, "-c \"print('ok')\"", 30000);
            Run(log, "venv-print", venv, "-c \"print('ok')\"", 30000);
            Run(log, "venv-envcheck", venv, "-B -X utf8 \"" + script + "\"", 120000);
            Run(log, "base-print", basePy, "-c \"print('ok')\"", 30000);
            Run(log, "venv-pipver", venv, "-m pip --version", 60000);

            // 模拟训练页：重定向 stdin 并立刻写入一行 JSON，读 stdout 第一行
            string train = Path.Combine(AppEnv.Root, "train_server.py");
            TrainLike(log, "train-stdin", venv, train, true);
            TrainLike(log, "train-stdin", venv, train, true);
            TrainLike(log, "train-nostdin", venv, train, false);
        }

        private static void TrainLike(string log, string tag, string exe, string script, bool redirectStdin)
        {
            var sw = Stopwatch.StartNew();
            string res;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "-B -X utf8 \"" + script + "\"",
                    WorkingDirectory = AppEnv.Root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = redirectStdin,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                using (var p = Process.Start(psi))
                {
                    if (redirectStdin)
                    {
                        var w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
                        w.WriteLine("{\"cmd\":\"probe\"}");
                    }
                    string first = null;
                    var t = new System.Threading.Thread(() =>
                    {
                        try
                        {
                            string l;
                            while ((l = p.StandardOutput.ReadLine()) != null)
                            {
                                if (first == null) first = l;
                                if (l.StartsWith("{")) { first = l; break; }
                            }
                        }
                        catch { }
                    }) { IsBackground = true };
                    t.Start();
                    p.ErrorDataReceived += (s, ev) => { };
                    p.BeginErrorReadLine();
                    bool done = t.Join(15000);
                    res = "joined=" + done + " first=" + (first == null ? "(null)" : first.Substring(0, Math.Min(90, first.Length)));
                    if (!p.HasExited) { try { p.Kill(); } catch { } }
                    else res = "exit=" + p.ExitCode + " " + res;
                }
            }
            catch (Exception ex) { res = "EX " + ex.Message; }
            sw.Stop();
            try { File.AppendAllText(log, tag + " [" + sw.ElapsedMilliseconds + "ms] " + res + Environment.NewLine); } catch { }
        }

        private static void Run(string log, string tag, string exe, string args, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            string res;
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = AppEnv.Root,
                };
                using (var p = Process.Start(psi))
                {
                    var o = new StringBuilder();
                    var e = new StringBuilder();
                    p.OutputDataReceived += (s, ev) => { if (ev.Data != null) o.AppendLine(ev.Data); };
                    p.ErrorDataReceived += (s, ev) => { if (ev.Data != null) e.AppendLine(ev.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } res = "TIMEOUT"; }
                    else
                    {
                        p.WaitForExit();
                        string so = o.ToString().Trim();
                        string se = e.ToString().Trim();
                        res = "rc=" + p.ExitCode + " outlen=" + so.Length + " errlen=" + se.Length
                            + " out=" + (so.Length > 60 ? so.Substring(0, 60) : so).Replace("\r", "").Replace("\n", " ")
                            + (se.Length > 0 ? " err=" + (se.Length > 120 ? se.Substring(0, 120) : se).Replace("\r", "").Replace("\n", " ") : "");
                    }
                }
            }
            catch (Exception ex) { res = "EX " + ex.Message; }
            sw.Stop();
            try { File.AppendAllText(log, tag + " [" + sw.ElapsedMilliseconds + "ms] " + res + Environment.NewLine); } catch { }
        }
    }
}
