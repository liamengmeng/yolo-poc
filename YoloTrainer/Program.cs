using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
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
            // 加入 Job：无论是正常关窗、崩溃还是被任务管理器强杀，
            // 所有子进程（python / pip / 训练 worker）都会随之结束
            JobKeeper.Attach();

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

    /// <summary>
    /// 把当前进程放进一个"关闭即杀"的 Windows Job 对象。
    /// 父进程以任何方式结束后，系统会自动结束 Job 内的所有子进程，
    /// 避免 python / pip / DataLoader worker 变成孤儿进程。
    /// </summary>
    internal static class JobKeeper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(
            IntPtr hJob, int infoType, IntPtr lpInfo, uint cbInfoLength);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        /// <summary>创建并加入 Job。句柄故意不关闭，进程退出时由系统关闭并连带清理子进程。</summary>
        public static void Attach()
        {
            try
            {
                IntPtr job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero)
                {
                    Log("CreateJobObject 失败，错误码 " + Marshal.GetLastWin32Error());
                    return;
                }

                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

                int len = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr p = Marshal.AllocHGlobal(len);
                bool setOk;
                try
                {
                    Marshal.StructureToPtr(info, p, false);
                    setOk = SetInformationJobObject(job, JobObjectExtendedLimitInformation, p, (uint)len);
                }
                finally
                {
                    Marshal.FreeHGlobal(p);
                }
                if (!setOk)
                    Log("SetInformationJobObject 失败，错误码 " + Marshal.GetLastWin32Error());

                bool assignOk = AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle);
                if (!assignOk)
                    Log("AssignProcessToJobObject 失败，错误码 " + Marshal.GetLastWin32Error());
            }
            catch (Exception ex)
            {
                Log("Attach 异常：" + ex.Message);
            }
        }

        private static void Log(string msg)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoloTrainer");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "job.log"),
                    "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
            }
            catch { }
        }
    }
}
