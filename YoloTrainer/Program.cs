using System;
using System.IO;
using System.Net;
using System.Windows.Forms;

namespace YoloTrainer
{
    internal static class Program
    {
        private static readonly string LogDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoloTrainer");
        private static readonly string LogPath = Path.Combine(LogDir, "crash.log");

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // .NET Framework 4.7.2 默认可能只协商 TLS 1.0，https 下载会失败
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Report("界面线程异常", e.Exception);
            AppDomain.CurrentDomain.UnhandledException +=
                (s, e) => Report("未处理异常", e.ExceptionObject as Exception);

            try
            {
                Application.Run(new TrainerForm());
            }
            catch (Exception ex)
            {
                Report("启动失败", ex);
            }
        }

        private static void Report(string title, Exception ex)
        {
            string detail = ex == null ? "未知错误" : ex.ToString();
            try
            {
                // 目录可能不存在，必须先创建，否则写日志本身会再抛异常
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(LogPath,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + title + "\r\n" +
                    detail + "\r\n\r\n");
            }
            catch { }

            MessageBox.Show(title + "：\r\n\r\n" + detail + "\r\n\r\n日志：" + LogPath,
                "YoloTrainer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
