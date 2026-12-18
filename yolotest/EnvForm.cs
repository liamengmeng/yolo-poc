using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 步骤 0 · 运行环境检查与一键安装。
    /// 支持两条安装路径：
    ///   1) 在线一键安装（自动建 .venv，优先国内镜像：阿里云 → 清华/上交 → 华为云，官方源仅作最后兜底）
    ///   2) 离线/浏览器通道（生成国内镜像直链 HTML 清单 → 浏览器高速下载 → 拖入/选择本地 .whl 离线安装）
    /// </summary>
    internal class EnvForm : Form
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        private ListView _list;
        private TextBox _log;
        private Label _lblTitle, _lblSub, _lblLogTitle, _lblStatus;
        private Panel _dropZone;
        private Label _lblDrop;
        private readonly List<string> _droppedWheels = new List<string>();
        private UiButton _btnInstall, _btnRefresh, _btnClose, _btnSelectMissing, _btnDownload;
        private UiButton _btnInstallDropped, _btnWheelList;
        private ProgressBar _bar;
        private Label _lblElapsed;
        private System.Windows.Forms.Timer _timer;
        private ToolTip _tip;
        private DateTime _busyStart;
        private int _spin;

        private string _pyExe;              // 用于检查/建 venv 的解释器
        private string _pyPre = "";         // py launcher 需要 "-3.11" / "-3"
        private string _sysPyExe;           // 系统基础 Python（当 .venv 损坏时用于重建）
        private string _sysPyPre = "";
        private string _brokenVenvReason;   // 检测到 .venv 损坏时的原因说明
        private Dictionary<string, object> _last;
        private Process _proc;
        private bool _busy;
        private bool _installing;
        private volatile bool _cancelRequested;
        private volatile bool _closing;

        private const string VenvRel = @".venv\Scripts\python.exe";
        private const string TorchVer = "2.8.0";
        private const string TorchVisionVer = "0.23.0";

        // ============================================================
        // 统一国内镜像源（与 env_check.py 保持完全一致；官方源仅作最后兜底并明确标注）
        // ============================================================

        private sealed class MirrorInfo
        {
            public string Name;
            public string Url;
            public string Host;
            public bool IsFindLinks;
            public bool IsOfficialFallback;
        }

        private static readonly MirrorInfo[] PyPiMirrors =
        {
            new MirrorInfo { Name = "阿里云镜像", Url = "https://mirrors.aliyun.com/pypi/simple/", Host = "mirrors.aliyun.com" },
            new MirrorInfo { Name = "清华镜像", Url = "https://pypi.tuna.tsinghua.edu.cn/simple/", Host = "pypi.tuna.tsinghua.edu.cn" },
            new MirrorInfo { Name = "华为云镜像", Url = "https://repo.huaweicloud.com/repository/pypi/simple/", Host = "repo.huaweicloud.com" },
            new MirrorInfo { Name = "官方源（最后兜底·国内较慢）", Url = "https://pypi.org/simple/", Host = "pypi.org", IsOfficialFallback = true },
        };

        private static readonly MirrorInfo[] TorchCu126Mirrors =
        {
            // 阿里云 pytorch-wheels 为扁平目录，需配合 -f (--find-links) + 国内 PyPI 源使用
            new MirrorInfo { Name = "阿里云镜像", Url = "https://mirrors.aliyun.com/pytorch-wheels/cu126/", Host = "mirrors.aliyun.com", IsFindLinks = true },
            // 上海交大 pytorch-wheels 为标准 PEP 503 索引，配合 --extra-index-url + 国内 PyPI 源使用
            new MirrorInfo { Name = "上海交大镜像", Url = "https://mirror.sjtu.edu.cn/pytorch-wheels/cu126/", Host = "mirror.sjtu.edu.cn", IsFindLinks = false },
            new MirrorInfo { Name = "官方源（最后兜底·国内极慢）", Url = "https://download.pytorch.org/whl/cu126/", Host = "download.pytorch.org", IsFindLinks = false, IsOfficialFallback = true },
        };

        private const string MirrorPyPiPrimary = "https://mirrors.aliyun.com/pypi/simple/";

        // Python Windows 64位安装包：优先华为云 / npmmirror 国内镜像，python.org 仅作最后兜底
        private const string PythonMirrorHuawei = "https://repo.huaweicloud.com/python/3.11.9/python-3.11.9-amd64.exe";
        private const string PythonMirrorNpm = "https://registry.npmmirror.com/-/binary/python/3.11.9/python-3.11.9-amd64.exe";
        private const string PythonMirrorOfficial = "https://www.python.org/downloads/windows/";

        private sealed class CmdResult
        {
            public int ExitCode;
            public int LineCount;
            public string Tail;
        }

        public EnvForm()
        {
            InitUi();
            FormClosing += (s, e) => { _closing = true; _cancelRequested = true; KillProc(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
                if (_tip != null) { _tip.Dispose(); _tip = null; }
            }
            base.Dispose(disposing);
        }

        /// <summary>作为主界面里的一个页面嵌入时调用：去掉对话框边框和关闭按钮。</summary>
        public void ApplyHostedMode()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            if (_btnClose != null) _btnClose.Visible = false;
        }

        // ============================================================
        // 界面
        // ============================================================

        private void InitUi()
        {
            Text = "运行环境检查与安装";
            BackColor = Ui.Bg;
            ForeColor = Ui.Text;
            Font = Ui.Font(9F);
            ClientSize = new Size(900, 660);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            _lblTitle = new Label
            {
                Text = "步骤 0 · 运行环境检查与安装",
                Font = Ui.Font(15F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 16),
            };
            _lblSub = new Label
            {
                Text = "这一步干什么：配好 Python 虚拟环境（.venv）和 AI 组件。直接点「一键安装勾选项」（国内镜像）；若公司限速，点「生成下载清单」用浏览器下载后拖入安装。",
                Font = Ui.Font(8.5F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(25, 45),
                Size = new Size(858, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            var card = new UiCard
            {
                Location = new Point(16, 74),
                Size = new Size(868, 244),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            _list = new ListView
            {
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.Card,
                ForeColor = Ui.Text,
                Font = Ui.Font(9F),
                Location = new Point(12, 12),
                Size = new Size(844, 220),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _list.Columns.Add("组件", 124, HorizontalAlignment.Left);
            _list.Columns.Add("状态", 108, HorizontalAlignment.Left);
            _list.Columns.Add("当前版本", 104, HorizontalAlignment.Left);
            _list.Columns.Add("建议版本", 148, HorizontalAlignment.Left);
            _list.Columns.Add("说明", 336, HorizontalAlignment.Left);
            card.Controls.Add(_list);
            _list.ItemCheck += (s, e) =>
            {
                // 禁止勾选「Python / GPU 加速」状态行，避免计数错乱
                if (e.Index >= 0 && e.Index < _list.Items.Count)
                {
                    var p = _list.Items[e.Index].Tag as Dictionary<string, object>;
                    if (p == null || S(p, "module") == "__python__")
                        e.NewValue = CheckState.Unchecked;
                }
            };
            _list.ItemChecked += (s, e) => UpdateInstallButton();
            _list.SelectedIndexChanged += (s, e) => UpdateDownloadButton();
            _list.DoubleClick += (s, e) => OpenDownloadForSelected();

            // 拖放区：支持拖入 .whl 文件或整个文件夹，也支持直接点击浏览选择
            _dropZone = new Panel
            {
                Location = new Point(16, 326),
                Size = new Size(868, 52),
                BackColor = Ui.Surface,
                AllowDrop = true,
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _dropZone.Paint += (s, e) =>
            {
                using (var pen = new Pen(_droppedWheels.Count > 0 ? Ui.AccentBorder : Ui.BorderStrong, 1f))
                {
                    pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    e.Graphics.DrawRectangle(pen, 1, 1,
                        Math.Max(0, _dropZone.Width - 3), Math.Max(0, _dropZone.Height - 3));
                }
            };
            _lblDrop = new Label
            {
                Text = "离线安装区：把浏览器下载好的 .whl 文件（或文件夹）拖到这里，或点击此处手动选择（装完离线不联网）",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Fill,
                AllowDrop = true,
                Cursor = Cursors.Hand,
            };
            _lblDrop.DragEnter += DropDragEnter;
            _lblDrop.DragDrop += DropDragDrop;
            _lblDrop.Click += (s, e) => BrowseLocalWheels();
            _dropZone.Controls.Add(_lblDrop);
            _dropZone.DragEnter += DropDragEnter;
            _dropZone.DragDrop += DropDragDrop;
            _dropZone.Click += (s, e) => BrowseLocalWheels();
            AllowDrop = true;
            DragEnter += DropDragEnter;
            DragDrop += DropDragDrop;

            _lblLogTitle = new Label
            {
                Text = "安装进度与诊断日志（出错时看最后几行的人话提示）",
                Font = Ui.Font(9F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 386),
            };

            _log = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Ui.InputBg,
                ForeColor = Ui.TextSecondary,
                Font = Ui.MonoFont(8.5F),
                Location = new Point(16, 406),
                Size = new Size(868, 142),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            };

            _bar = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 24,
                Location = new Point(16, 554),
                Size = new Size(868, 12),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Visible = false,
            };

            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (s, e) =>
            {
                if (!_busy) return;
                TimeSpan ts = DateTime.Now - _busyStart;
                string[] spin = { "⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏" };
                _lblElapsed.Text = spin[_spin++ % spin.Length] +
                    string.Format(" 已用时 {0:00}:{1:00}", (int)ts.TotalMinutes, ts.Seconds);
            };

            _lblStatus = new Label
            {
                Text = "正在检查 Python 与组件状态…",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                Size = new Size(650, 20),
                Location = new Point(24, 572),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            _lblElapsed = new Label
            {
                Text = "",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(200, 20),
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(680, 572),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            };

            _btnInstall = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Font = Ui.Font(9F, FontStyle.Bold),
                Text = "一键安装勾选项",
                Location = new Point(16, 598),
                Size = new Size(156, 36),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnInstall.Click += (s, e) =>
            {
                if (_installing) CancelInstall();
                else StartInstall();
            };

            _btnInstallDropped = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Font = Ui.Font(9F, FontStyle.Bold),
                Text = "安装拖入文件",
                Location = new Point(180, 598),
                Size = new Size(132, 36),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnInstallDropped.Click += (s, e) => InstallDropped();

            _btnSelectMissing = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "全选缺失项",
                Location = new Point(320, 598),
                Size = new Size(104, 36),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnSelectMissing.Click += (s, e) => SelectMissing();

            _btnRefresh = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "重新检查",
                Location = new Point(432, 598),
                Size = new Size(96, 36),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnRefresh.Click += (s, e) => StartCheck();

            _btnDownload = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "浏览器下载",
                Location = new Point(536, 598),
                Size = new Size(104, 36),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnDownload.Click += (s, e) => OpenDownloadForSelected();

            _btnWheelList = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "生成下载清单",
                Location = new Point(648, 598),
                Size = new Size(116, 36),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnWheelList.Click += (s, e) => GenerateWheelList();

            _btnClose = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "关闭",
                Location = new Point(772, 598),
                Size = new Size(112, 36),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            };
            _btnClose.Click += (s, e) => Close();

            Controls.AddRange(new Control[]
            {
                _lblTitle, _lblSub, card, _dropZone, _lblLogTitle, _log, _bar, _lblStatus, _lblElapsed,
                _btnInstall, _btnInstallDropped, _btnSelectMissing, _btnRefresh,
                _btnDownload, _btnWheelList, _btnClose,
            });

            SetupTooltips();
        }

        private void SetupTooltips()
        {
            _tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 250, ReshowDelay = 120 };
            _tip.SetToolTip(_btnInstall,
                "推荐：自动创建 .venv 虚拟环境，并按「阿里云 → 清华/上交 → 华为云」国内镜像顺序在线安装勾选组件。\n" +
                "如果本机已有下载好的 .whl，会自动复用，无需重复下载。安装中途可再次点击停止。");
            _tip.SetToolTip(_btnInstallDropped,
                "离线安装：把通过「生成下载清单」用浏览器下载好的全部 .whl 拖进虚线框后点此按钮，全程不联网安装。");
            _tip.SetToolTip(_btnSelectMissing, "一键勾选所有缺失、版本过旧或与显卡不匹配的组件。");
            _tip.SetToolTip(_btnRefresh, "重新检测 Python、虚拟环境 .venv、各依赖包及 NVIDIA 显卡加速状态。");
            _tip.SetToolTip(_btnDownload, "用默认浏览器下载当前选中行的单个 .whl 安装包（或缺失时的 Python 国内镜像安装包）。");
            _tip.SetToolTip(_btnWheelList,
                "公司网络对 pip 限速或需离线安装时用：生成一个带国内镜像直链的网页清单，\n" +
                "在浏览器里一键下载全部缺少的 .whl，再拖进虚线框离线安装。");
            _tip.SetToolTip(_lblDrop, "可以把 .whl 文件或整个文件夹拖进来，也可以直接单击打开文件选择框。");
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartCheck();
        }

        // ============================================================
        // 检查环境
        // ============================================================

        private void StartCheck()
        {
            if (_busy) return;
            SetBusy(true);
            SetStatus("正在检测 Python、虚拟环境与依赖组件…");

            Thread t = new Thread(() =>
            {
                try
                {
                    LocatePython();
                    if (_pyExe == null)
                    {
                        ShowNoPython();
                        return;
                    }
                    if (!string.IsNullOrEmpty(_brokenVenvReason))
                    {
                        AppendLog("⚠ 检测到现有 .venv 异常：" + _brokenVenvReason);
                        AppendLog("  当前已临时改用系统 Python（" + _pyExe + "）检查；点击「一键安装勾选项」或「安装拖入文件」时会自动重建 .venv。");
                    }
                    string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
                    if (!File.Exists(script))
                    {
                        ShowError("找不到 env_check.py：" + script + "（请确认程序在 yolo-poc 根目录中运行）");
                        return;
                    }
                    string output = RunCapture(_pyExe, _pyPre + " -X utf8 \"" + script + "\"", 180000);
                    string line = LastJsonLine(output);
                    if (line == null)
                    {
                        AppendLog("env_check.py 异常输出（Python=" + _pyExe + "）：");
                        if (!string.IsNullOrWhiteSpace(output)) AppendLog(output.Trim());
                        ShowError("环境检查脚本未返回有效结果（可能被杀毒软件拦截或 Python 损坏，请查看上方日志后点「重新检查」）。");
                        return;
                    }

                    var result = _json.Deserialize<Dictionary<string, object>>(line);
                    UiInvoke(() => ShowResult(result));
                }
                catch (Exception ex)
                {
                    ShowError(ex.Message);
                }
            }) { IsBackground = true };
            t.Start();
        }

        private void ShowResult(Dictionary<string, object> result)
        {
            _last = result;
            _list.Items.Clear();

            bool fromVenv = _pyExe != null &&
                _pyExe.EndsWith(VenvRel, StringComparison.OrdinalIgnoreCase);

            string py = S(result, "python");
            int pyBits = GetInt(result, "python_bits", 64);
            bool pySupported = GetBool(result, "python_supported", true);
            bool pipOk = GetBool(result, "pip_ok", true);
            bool hasNv = GpuCount(result) > 0;
            bool cuda = GetBool(result, "torch_cuda", false);
            bool archOk = !(result.ContainsKey("arch_supported")
                            && result["arch_supported"] is bool
                            && !(bool)result["arch_supported"]);
            bool gpuBad = hasNv && (!cuda || !archOk);

            var pkgs = result.ContainsKey("packages") ? TrainerForm.AsList(result["packages"]) : null;
            int missingRequired = 0, missingOptional = 0, outdatedCount = 0;

            if (pkgs != null)
            {
                foreach (var o in pkgs)
                {
                    var p = o as Dictionary<string, object>;
                    if (p == null) continue;
                    bool ok = GetBool(p, "ok", false);
                    bool required = GetBool(p, "required", false);
                    string dist = S(p, "dist");
                    string module = S(p, "module");
                    bool outdated = ok && dist == "ultralytics" && VersionLess(S(p, "version"), "8.4");
                    bool torchNeedCuda = ok && gpuBad && (module == "torch" || module == "torchvision");

                    string mark;
                    if (!fromVenv)
                    {
                        // .venv 尚未创建/需重建时，即使系统 Python 里已有某包，新 .venv 里仍是空的，必需项都应默认勾选安装
                        mark = required ? (ok ? "○ 仅系统有" : "✗ 缺失") : (ok ? "○ 仅系统有" : "○ 可选缺失");
                    }
                    else if (!ok) mark = required ? "✗ 缺失" : "○ 可选缺失";
                    else if (outdated) mark = "⚠ 版本过旧";
                    else if (torchNeedCuda) mark = cuda ? "⚠ 架构不匹配" : "⚠ 仅CPU版";
                    else mark = "✓ 已安装";

                    if (!ok || !fromVenv) { if (required) missingRequired++; else missingOptional++; }
                    if (fromVenv && outdated) outdatedCount++;

                    var item = new ListViewItem(new[]
                    {
                        dist,
                        mark,
                        ok ? S(p, "version") : "-",
                        S(p, "recommend"),
                        S(p, "desc"),
                    });
                    item.ForeColor = ((!ok || !fromVenv) && required) || (fromVenv && torchNeedCuda) ? Ui.Danger
                                   : (fromVenv && outdated ? Ui.Warning : (ok && fromVenv ? Ui.Text : Ui.Muted));
                    item.Tag = p;
                    _list.Items.Add(item);
                    // 必须在加入 ListView 之后再设 Checked，否则状态会错位到相邻行
                    item.Checked = ((!ok || !fromVenv) && required) || outdated || torchNeedCuda;
                }
            }

            // 末尾补两条状态行（Python 与 GPU 加速）
            string pyState = pySupported ? "✓ 已找到" : (pyBits != 64 ? "✗ 仅32位" : "⚠ 版本偏旧/过新");
            string pyDesc;
            if (!pySupported)
            {
                pyDesc = pyBits != 64
                    ? "仅状态显示 · 当前为 32 位 Python，PyTorch 不支持！请从华为云/npmmirror 改装 64 位 Python 3.11"
                    : "仅状态显示 · 建议使用 64 位 Python 3.10~3.12（当前版本可能缺少预编译 wheel）";
            }
            else if (fromVenv)
            {
                pyDesc = "仅状态显示 · 使用 .venv 独立虚拟环境" + (pipOk ? "" : "（缺少 pip，安装时自动修复）");
            }
            else
            {
                pyDesc = string.IsNullOrEmpty(_brokenVenvReason)
                    ? "仅状态显示 · 系统 Python（点安装时会自动建 .venv 虚拟环境）"
                    : "仅状态显示 · 原 .venv 已损坏，点安装时会自动用此系统 Python 重建 .venv";
            }

            var pyItem = new ListViewItem(new[]
            {
                "Python",
                pyState,
                py + " (" + pyBits + "位)",
                "64位 3.10 ~ 3.12",
                pyDesc,
            });
            pyItem.ForeColor = !pySupported ? Ui.Danger : (fromVenv ? Ui.Text : Ui.Muted);
            if (!pySupported)
            {
                // 版本不兼容时允许选中此行点「浏览器下载」直接下载国内镜像 Python 3.11.9 64位
                pyItem.Tag = new Dictionary<string, object>
                {
                    { "module", "__python__" },
                    { "dist", "Python 3.11.9 (64位)" },
                    { "download_url", PythonMirrorHuawei },
                };
            }
            _list.Items.Add(pyItem);

            string gpuState, gpuDesc;
            if (!hasNv) { gpuState = "○ 无独显"; gpuDesc = "仅状态显示 · 未检测到 NVIDIA 显卡，将使用 CPU 模式"; }
            else if (!cuda) { gpuState = "✗ 未启用"; gpuDesc = "仅状态显示 · 已自动勾选 torch/torchvision，点「一键安装」换装 CUDA 12.6 版"; }
            else if (!archOk) { gpuState = "⚠ 架构不匹配"; gpuDesc = "仅状态显示 · 当前 torch 不支持此显卡算力，点「一键安装」重装 CUDA 12.6 版"; }
            else { gpuState = "✓ 已启用"; gpuDesc = "仅状态显示 · NVIDIA GPU 加速已就绪（CUDA 矩阵自检通过）"; }

            var gpuItem = new ListViewItem(new[]
            {
                "GPU 加速",
                gpuState,
                S(result, "device_arch"),
                hasNv ? "CUDA 12.6" : "-",
                gpuDesc,
            });
            gpuItem.ForeColor = gpuBad ? Ui.Danger : (hasNv && cuda && archOk ? Ui.AccentText : Ui.Muted);
            _list.Items.Add(gpuItem);

            SetBusy(false);

            if (!pySupported)
            {
                _lblStatus.Text = pyBits != 64
                    ? "当前 Python 是 32 位，无法安装 PyTorch！请选中 Python 行点「浏览器下载」改装 64 位 Python 3.11。"
                    : "当前 Python " + py + " 不在推荐范围（3.10~3.12），建议换装 64 位 Python 3.11 后重试。";
                _lblStatus.ForeColor = Ui.Danger;
                LogPythonMirrorGuide();
            }
            else if (gpuBad)
            {
                _lblStatus.Text = cuda
                    ? "PyTorch 不支持当前显卡架构：已自动勾选 torch / torchvision，点左下角「一键安装勾选项」重装 CUDA 12.6 版。"
                    : "检测到 NVIDIA 显卡，但当前 PyTorch 是 CPU 版：已自动勾选 torch / torchvision，点「一键安装勾选项」换装 CUDA 12.6 版。";
                _lblStatus.ForeColor = Ui.Danger;
            }
            else if (missingRequired == 0 && outdatedCount == 0 && fromVenv)
            {
                _lblStatus.Text = missingOptional == 0
                    ? "✓ 运行环境完整，可以直接开始标注、训练和检测！"
                    : "✓ 必需组件已全部就绪（可选加速组件 " + missingOptional + " 项未装，不影响正常训练与检测）。";
                _lblStatus.ForeColor = Ui.AccentText;
            }
            else
            {
                var parts = new List<string>();
                if (missingRequired > 0) parts.Add("缺少 " + missingRequired + " 项必需组件");
                if (outdatedCount > 0) parts.Add(outdatedCount + " 项版本过旧需升级");
                if (!fromVenv) parts.Add(string.IsNullOrEmpty(_brokenVenvReason) ? "尚未建 .venv" : "旧 .venv 需重建");
                _lblStatus.Text = string.Join("，", parts) + "；直接点左下角「一键安装勾选项」即可。";
                _lblStatus.ForeColor = Ui.Danger;
            }

            if (gpuBad)
                AppendLog("提示：检测到 NVIDIA 显卡，但当前 PyTorch " + (cuda ? "缺少对应显卡算力架构" : "是 CPU 版") +
                          "（训练速度会慢几十倍）。已自动勾选 torch 与 torchvision，点「一键安装勾选项」换装 CUDA 12.6 版（约 2.7GB）。");

            UpdateInstallButton();
        }

        /// <summary>只统计真正可安装的组件行（排除 Python/GPU 状态行），刷新安装按钮文字与状态。</summary>
        private void UpdateInstallButton()
        {
            if (_installing)
            {
                _btnInstall.Kind = UiButtonKind.Danger;
                _btnInstall.Text = "停止安装";
                _btnInstall.Enabled = true;
                return;
            }
            int n = CountCheckedPackages();
            _btnInstall.Kind = UiButtonKind.Primary;
            _btnInstall.Text = n > 0 ? "一键安装勾选项 (" + n + ")" : "一键安装勾选项";
            _btnInstall.Enabled = n > 0 && !_busy && _pyExe != null;
        }

        private int CountCheckedPackages()
        {
            int n = 0;
            foreach (ListViewItem it in _list.CheckedItems)
            {
                var p = it.Tag as Dictionary<string, object>;
                if (p != null && S(p, "module") != "__python__") n++;
            }
            return n;
        }

        private bool SelectedDownloadable()
        {
            if (_list.SelectedItems.Count == 0) return false;
            var p = _list.SelectedItems[0].Tag as Dictionary<string, object>;
            return p != null && S(p, "download_url").Length > 0;
        }

        private void UpdateDownloadButton()
        {
            bool ok = SelectedDownloadable();
            _btnDownload.Enabled = ok && !_busy;
            if (ok)
            {
                var p = _list.SelectedItems[0].Tag as Dictionary<string, object>;
                string url = S(p, "download_url");
                if (S(p, "module") == "__python__")
                    SetStatus("点「浏览器下载」将从华为云国内镜像下载 64 位 Python 3.11.9 安装程序");
                else
                    SetStatus(url.IndexOf("/simple/", StringComparison.OrdinalIgnoreCase) >= 0
                        ? "点「浏览器下载」会自动挑选适配当前 Python 的国内镜像 .whl 直链直接下载"
                        : "国内镜像直链：" + url + "（双击该行可直接下载）");
            }
        }

        private void OpenDownloadForSelected()
        {
            if (_busy || _list.SelectedItems.Count == 0) return;
            var p = _list.SelectedItems[0].Tag as Dictionary<string, object>;
            string url = p == null ? "" : S(p, "download_url");
            if (url.Length == 0)
            {
                AppendLog("这一行仅用于状态显示，没有单独的下载地址。");
                return;
            }
            if (S(p, "module") == "__python__")
            {
                OpenUrl(url, "Python 3.11.9 64位（华为云镜像）");
                AppendLog("备用国内镜像（npmmirror）：" + PythonMirrorNpm);
                AppendLog("最后兜底（官方源，国内较慢）：" + PythonMirrorOfficial);
                AppendLog("安装提醒：安装界面底部务必勾选「Add python.exe to PATH」，装完点本页「重新检查」。");
                return;
            }
            // 所有组件都尽量经由 env_check.py --wheel-url 解析出已探测可达的国内镜像直链
            ResolveAndOpen(S(p, "dist"), url);
        }

        private void ResolveAndOpen(string dist, string fallbackUrl)
        {
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            string py = ActiveScriptPython(out string pre);
            if (string.IsNullOrEmpty(py) || !File.Exists(script))
            {
                OpenUrl(fallbackUrl, dist);
                return;
            }

            SetBusy(true);
            SetStatus("正在从国内镜像查 " + dist + " 适配本机的具体 .whl 文件…");
            AppendLog("正在从国内镜像（阿里云 → 清华/上交 → 华为云）解析 " + dist + " 的 .whl 直链…");

            string d = dist;
            Task.Run(() =>
            {
                string direct = ResolveWheelUrl(d, py, pre);

                UiInvoke(() =>
                {
                    SetBusy(false);
                    if (direct != null) OpenUrl(direct, d);
                    else
                    {
                        AppendLog("单包直链解析失败，改为打开完整下载清单（里面含所有国内镜像直链）。");
                        GenerateWheelList();
                    }
                });
            });
        }

        private void OpenUrl(string url, string label)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                AppendLog("已用浏览器打开" + (label == null ? "" : "（" + label + "）") + "：" + url);
            }
            catch (Exception ex)
            {
                AppendLog("打开浏览器失败：" + ex.Message);
                AppendLog("请手动复制该地址到浏览器打开：" + url);
            }
        }

        /// <summary>勾选所有缺失、版本过旧、.venv 中未装、以及与显卡不匹配的组件。</summary>
        private void SelectMissing()
        {
            bool fromVenv = _pyExe != null &&
                _pyExe.EndsWith(VenvRel, StringComparison.OrdinalIgnoreCase);
            bool hasNv = _last != null && GpuCount(_last) > 0;
            bool cuda = GetBool(_last, "torch_cuda", false);
            bool archOk = !(_last != null && _last.ContainsKey("arch_supported")
                            && _last["arch_supported"] is bool && !(bool)_last["arch_supported"]);
            bool gpuBad = hasNv && (!cuda || !archOk);

            int n = 0;
            foreach (ListViewItem it in _list.Items)
            {
                var p = it.Tag as Dictionary<string, object>;
                if (p == null || S(p, "module") == "__python__") continue;
                bool ok = GetBool(p, "ok", false);
                string dist = S(p, "dist");
                string module = S(p, "module");
                bool outdated = ok && dist == "ultralytics" && VersionLess(S(p, "version"), "8.4");
                bool torchNeedCuda = ok && gpuBad && (module == "torch" || module == "torchvision");
                if (!fromVenv || !ok || outdated || torchNeedCuda) { it.Checked = true; n++; }
            }
            AppendLog(n == 0 ? "所有组件都已正常，没有缺失或待升级项。" : "已勾选 " + n + " 个缺失/需安装组件。");
            UpdateInstallButton();
        }

        private void UiInvoke(Action a)
        {
            if (_closing || IsDisposed || !IsHandleCreated) return;
            try { Invoke(a); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void ShowNoPython()
        {
            UiInvoke(() =>
            {
                _list.Items.Clear();
                var item = new ListViewItem(new[]
                {
                    "Python", "✗ 未安装", "-", "64位 3.10 ~ 3.12",
                    "必需前置环境：选中此行点「浏览器下载」即可从华为云高速下载安装包",
                });
                item.ForeColor = Ui.Danger;
                item.Tag = new Dictionary<string, object>
                {
                    { "module", "__python__" },
                    { "dist", "Python 3.11.9 (64位)" },
                    { "download_url", PythonMirrorHuawei },
                };
                _list.Items.Add(item);
                item.Selected = true;

                _lblStatus.Text = "未检测到 Python：选中上方 Python 行点「浏览器下载」（华为云国内镜像），装完点「重新检查」。";
                _lblStatus.ForeColor = Ui.Danger;
                SetBusy(false);
                LogPythonMirrorGuide();
                UpdateDownloadButton();
                UpdateInstallButton();
            });
        }

        private void LogPythonMirrorGuide()
        {
            AppendLog("────────── 如何安装 Python（推荐 64 位 Python 3.11.9）──────────");
            AppendLog("  【国内高速镜像 · 首选华为云】" + PythonMirrorHuawei);
            AppendLog("  【国内高速镜像 · 备用 npmmirror】" + PythonMirrorNpm);
            AppendLog("  【官方源 · 最后兜底（国内较慢）】" + PythonMirrorOfficial);
            AppendLog("  下一步操作：");
            AppendLog("    1) 双击上方列表中「Python」行（或点右下角「浏览器下载」）下载 64 位安装程序；");
            AppendLog("    2) 双击安装包运行，务必勾选页面最底部的「Add python.exe to PATH」，然后点 Install Now；");
            AppendLog("    3) 安装完成后回到本页，点「重新检查」，再点「一键安装勾选项」。");
        }

        private void ShowError(string msg)
        {
            UiInvoke(() =>
            {
                _lblStatus.Text = "检查失败：" + msg;
                _lblStatus.ForeColor = Ui.Danger;
                SetBusy(false);
                AppendLog("✖ 检查失败：" + msg);
            });
        }

        // ============================================================
        // 公共：创建或修复 .venv（在线安装与离线安装共用）
        // ============================================================

        private string ActiveScriptPython(out string pre)
        {
            string venvPy = Path.Combine(TrainerForm.AppRoot, VenvRel);
            if (File.Exists(venvPy) && AppEnv.DiagnoseVenv(venvPy) == null && CanRun(venvPy, ""))
            {
                pre = "";
                return venvPy;
            }
            pre = _pyPre ?? "";
            return _pyExe;
        }

        private string EnsureVenv()
        {
            string root = TrainerForm.AppRoot;
            string venvDir = Path.Combine(root, ".venv");
            string venvPy = Path.Combine(root, VenvRel);

            bool venvHealthy = File.Exists(venvPy)
                && AppEnv.DiagnoseVenv(venvPy) == null
                && CanRun(venvPy, "");

            if (!venvHealthy)
            {
                // 如果 .venv 目录已存在但损坏（装一半中断 / 从别的电脑拷贝），先清理再重建
                if (Directory.Exists(venvDir))
                {
                    string reason = AppEnv.DiagnoseVenv(venvPy) ?? "已有 .venv 无法正常启动（可能上次创建中断）";
                    AppendLog("⚠ " + reason + "，正在清理并重建 .venv …");
                    SetStatus("正在清理损坏的 .venv 虚拟环境…");
                    try
                    {
                        Directory.Delete(venvDir, true);
                    }
                    catch (Exception ex)
                    {
                        // 删除被锁时尝试改名移走
                        string backup = Path.Combine(root, ".venv_broken_" + DateTime.Now.ToString("HHmmss"));
                        try
                        {
                            Directory.Move(venvDir, backup);
                            AppendLog("  旧 .venv 存在占用，已移至 " + Path.GetFileName(backup) + "（可稍后手动删除）。");
                        }
                        catch
                        {
                            throw new Exception("无法清理损坏的 .venv 目录（" + ex.Message +
                                "）。下一步：请先关闭其他正在运行的工作台或 Python 进程，手动删除项目里的 .venv 文件夹后重试。");
                        }
                    }
                }

                string basePy = !string.IsNullOrEmpty(_sysPyExe) ? _sysPyExe : _pyExe;
                string basePre = !string.IsNullOrEmpty(_sysPyExe) ? _sysPyPre : _pyPre;
                if (string.IsNullOrEmpty(basePy) ||
                    basePy.EndsWith(VenvRel, StringComparison.OrdinalIgnoreCase))
                {
                    LocateSystemPythonOnly(out basePy, out basePre);
                }
                if (string.IsNullOrEmpty(basePy))
                {
                    throw new Exception("未找到可用的系统 Python，无法创建 .venv。" +
                        "下一步：请先从华为云镜像安装 64 位 Python 3.11（勾选 Add python.exe to PATH），装完点「重新检查」。");
                }

                AppendLog("正在使用 " + basePy + " 创建独立虚拟环境 .venv …");
                SetStatus("正在创建虚拟环境 .venv（约 10~30 秒）…");
                RunCmdChecked(basePy, (basePre + " -m venv \"" + venvDir + "\"").Trim(), "创建虚拟环境 .venv");

                if (!File.Exists(venvPy) || !CanRun(venvPy, ""))
                    throw new Exception("虚拟环境 .venv 创建完成但无法启动。下一步：请把程序目录加入杀毒软件信任区，并确认安装的是完整版 64 位 Python（非精简嵌入版）。");

                _pyExe = venvPy;
                _pyPre = "";
                _brokenVenvReason = null;
                AppendLog("✓ 虚拟环境 .venv 创建完成。");
            }

            // 检查 .venv 里是否自带 pip（部分异常中断或精简环境会缺 pip）
            if (!CanRunPip(venvPy))
            {
                AppendLog("检测到虚拟环境缺少 pip，正在自动执行 ensurepip 修复…");
                SetStatus("正在修复虚拟环境中的 pip …");
                try
                {
                    RunCmdChecked(venvPy, "-m ensurepip --upgrade", "修复 pip");
                }
                catch (Exception ex)
                {
                    throw new Exception("虚拟环境缺少 pip 且自动修复失败（" + ex.Message +
                        "）。下一步：请手动删除 .venv 文件夹，重新安装标准 64 位 Python 3.11 后重试。");
                }
            }

            return venvPy;
        }

        private static bool CanRunPip(string pyExe)
        {
            try
            {
                int code;
                string o = RunCaptureOnce(pyExe, "-m pip --version", 15000, out code);
                return code == 0 && (o ?? "").IndexOf("pip ", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        // ============================================================
        // 离线安装：拖入/选择的 .whl 文件（--no-index 完全不联网）
        // ============================================================

        private static bool IsValidWheel(string path)
        {
            string n = Path.GetFileName(path);
            if (string.IsNullOrEmpty(n) || !n.EndsWith(".whl", StringComparison.OrdinalIgnoreCase)) return false;
            if (n.IndexOfAny(new[] { ' ', '(', ')' }) >= 0) return false;
            int dashes = 0;
            foreach (char c in n) if (c == '-') dashes++;
            return dashes >= 4;
        }

        private static bool ParseWheel(string path, out string normDist, out string ver,
            out string pyTags, out string abi, out string plat)
        {
            normDist = ver = pyTags = abi = plat = "";
            if (!IsValidWheel(path)) return false;
            string stem = Path.GetFileNameWithoutExtension(path);
            string[] parts = stem.Split('-');
            if (parts.Length < 5) return false;
            normDist = parts[0].ToLowerInvariant().Replace('_', '-');
            ver = parts[1];
            pyTags = parts[parts.Length - 3];
            abi = parts[parts.Length - 2];
            plat = parts[parts.Length - 1];
            return true;
        }

        private static bool WheelTagMatches(string pyTags, string abi, string plat, string cpTag)
        {
            if (string.IsNullOrEmpty(cpTag) || !cpTag.StartsWith("cp") || cpTag.Length < 4) return true;
            int curMinor;
            if (!int.TryParse(cpTag.Substring(3), out curMinor)) curMinor = 11;
            int curMajor = cpTag[2] - '0';
            string pyVerTag = "py" + curMajor + curMinor;
            string[] tags = pyTags.Split('.');

            if (plat == "any")
                return tags.Contains("py3") || tags.Contains(cpTag) || tags.Contains(pyVerTag);
            if (plat != "win_amd64")
                return false;
            if (abi == "none")
                return tags.Contains("py3") || tags.Contains(cpTag) || tags.Contains(pyVerTag);
            if (abi == "abi3")
            {
                foreach (string t in tags)
                {
                    if (t.StartsWith("cp") && t.Length >= 4)
                    {
                        int mMaj = t[2] - '0';
                        int mMin;
                        if (int.TryParse(t.Substring(3), out mMin))
                        {
                            if (mMaj < curMajor || (mMaj == curMajor && mMin <= curMinor))
                                return true;
                        }
                    }
                }
                return false;
            }
            return tags.Contains(cpTag) && string.Equals(abi, cpTag, StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareVerStrings(string a, string b)
        {
            long[] va = Regex.Matches(a ?? "", @"\d+").Cast<Match>()
                .Select(m => { long v; return long.TryParse(m.Value, out v) ? v : 0L; }).ToArray();
            long[] vb = Regex.Matches(b ?? "", @"\d+").Cast<Match>()
                .Select(m => { long v; return long.TryParse(m.Value, out v) ? v : 0L; }).ToArray();
            int len = Math.Max(va.Length, vb.Length);
            for (int i = 0; i < len; i++)
            {
                long x = i < va.Length ? va[i] : 0L;
                long y = i < vb.Length ? vb[i] : 0L;
                if (x != y) return x.CompareTo(y);
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>只安装拖入的 wheel 文件：自动补建 .venv、去重防冲突、--no-index 完全不联网。</summary>
        private void InstallDropped()
        {
            if (_busy) return;
            var rawFiles = _droppedWheels.Where(File.Exists).ToList();
            if (rawFiles.Count == 0)
            {
                AppendLog("还没有载入任何 .whl 文件。下一步：先点「生成下载清单」用浏览器下载，再把 .whl 拖进上方虚线框（或点击虚线框选择）。");
                SetStatus("请先拖入或选择 .whl 安装包");
                return;
            }

            _cancelRequested = false;
            _installing = true;
            SetBusy(true);
            SetStatus("准备离线安装（全程不联网）…");

            bool hasNv = _last != null && GpuCount(_last) > 0;
            Task.Run(() =>
            {
                bool ok = false;
                try
                {
                    AppendLog("========== 开始离线安装本地安装包 ==========");
                    string venvPy = EnsureVenv();
                    string pyTag = GetPyTag(venvPy);

                    // 1) 过滤非法文件名和不适配当前 Python / 平台的 wheel
                    var valid = new List<string>();
                    foreach (string f in rawFiles)
                    {
                        string dist, ver, pyTags, abi, plat;
                        if (!ParseWheel(f, out dist, out ver, out pyTags, out abi, out plat))
                        {
                            AppendLog("  [跳过非法文件名] " + Path.GetFileName(f) +
                                      "（浏览器重复下载产生的带空格/括号副本，pip 不认）");
                            continue;
                        }
                        if (!WheelTagMatches(pyTags, abi, plat, pyTag))
                        {
                            AppendLog("  [跳过不适配文件] " + Path.GetFileName(f) +
                                      "（不适配当前 Python " + pyTag + " 64位）");
                            continue;
                        }
                        valid.Add(f);
                    }

                    if (valid.Count == 0)
                        throw new Exception("拖入的文件中没有适配当前 Python（" + pyTag + " 64位）的合法 .whl。" +
                            "下一步：点「生成下载清单」核对并重新下载适配版本的安装包。");

                    // 2) 同包多版本去重（避免 pip 报 ERROR: Double requirement given）
                    var bestByPkg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string f in valid)
                    {
                        string dist, ver, pyTags, abi, plat;
                        ParseWheel(f, out dist, out ver, out pyTags, out abi, out plat);
                        string prev;
                        if (!bestByPkg.TryGetValue(dist, out prev))
                        {
                            bestByPkg[dist] = f;
                        }
                        else
                        {
                            string pDist, pVer, pPy, pAbi, pPlat;
                            ParseWheel(prev, out pDist, out pVer, out pPy, out pAbi, out pPlat);
                            bool curCu = ver.IndexOf("+cu", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool prevCu = pVer.IndexOf("+cu", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool preferCur = (hasNv && (dist == "torch" || dist == "torchvision") && curCu != prevCu)
                                ? curCu
                                : CompareVerStrings(ver, pVer) > 0;
                            if (preferCur)
                            {
                                AppendLog("  [自动去重] 忽略旧版/重复包：" + Path.GetFileName(prev) + "（保留 " + Path.GetFileName(f) + "）");
                                bestByPkg[dist] = f;
                            }
                            else
                            {
                                AppendLog("  [自动去重] 忽略旧版/重复包：" + Path.GetFileName(f) + "（保留 " + Path.GetFileName(prev) + "）");
                            }
                        }
                    }

                    var files = bestByPkg.Values.ToList();
                    var linkDirs = CollectAllWheelDirs(files.Select(Path.GetDirectoryName));

                    var sb = new StringBuilder();
                    sb.Append("-m pip install --no-index --upgrade --no-input --disable-pip-version-check");
                    foreach (string dir in linkDirs)
                        sb.Append(" --find-links \"").Append(dir).Append("\"");
                    foreach (string f in files)
                        sb.Append(" \"").Append(f).Append("\"");

                    AppendLog("共筛选出 " + files.Count + " 个有效本地包（同时关联 " + linkDirs.Count + " 个本地目录查找依赖），开始离线安装…");
                    SetStatus("正在离线安装 " + files.Count + " 个本地包（不联网，请勿关闭窗口）…");
                    RunCmdChecked(venvPy, sb.ToString(), "离线安装本地包", true);
                    ok = true;
                    AppendLog("========== ✓ 本地离线安装完成 ==========");
                }
                catch (OperationCanceledException)
                {
                    AppendLog("已手动停止离线安装。");
                }
                catch (Exception ex)
                {
                    AppendLog("✖ 离线安装失败：" + ex.Message);
                }

                UiInvoke(() =>
                {
                    _installing = false;
                    if (ok) ResetDropZone();
                    SetBusy(false);
                    if (ok) StartCheck();
                    else
                    {
                        _lblStatus.Text = "离线安装未完成，请看日志末尾的原因与下一步建议。";
                        _lblStatus.ForeColor = Ui.Danger;
                        UpdateInstallButton();
                    }
                });
            });
        }

        private void ResetDropZone()
        {
            _droppedWheels.Clear();
            _lblDrop.Text = "离线安装区：把浏览器下载好的 .whl 文件（或文件夹）拖到这里，或点击此处手动选择（装完离线不联网）";
            _lblDrop.ForeColor = Ui.Muted;
            _dropZone.Invalidate();
        }

        // ============================================================
        // 生成离线下载清单 HTML
        // ============================================================

        private void GenerateWheelList()
        {
            if (_busy) return;
            string py = ActiveScriptPython(out string pre);
            if (string.IsNullOrEmpty(py))
            {
                AppendLog("未检测到 Python，无法生成下载清单。请先按日志里的国内镜像链接安装 64 位 Python 3.11。");
                SetStatus("请先安装 64 位 Python 3.11");
                return;
            }
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            if (!File.Exists(script))
            {
                AppendLog("未找到 env_check.py：" + script);
                return;
            }

            var sbArgs = new StringBuilder();
            if (!string.IsNullOrEmpty(pre)) sbArgs.Append(pre).Append(" ");
            sbArgs.Append("-X utf8 \"").Append(script).Append("\" --wheel-list");
            foreach (var dir in _droppedWheels.Select(Path.GetDirectoryName)
                                            .Where(d => !string.IsNullOrEmpty(d))
                                            .Distinct(StringComparer.OrdinalIgnoreCase))
                sbArgs.Append(" --extra-dir \"").Append(dir).Append("\"");
            string listArgs = sbArgs.ToString();

            SetBusy(true);
            SetStatus("正在从国内镜像读取版本信息并核对本机已下载文件（约 10~20 秒）…");
            AppendLog("正在连接国内镜像（阿里云 → 清华 → 华为云）生成离线下载清单…");
            Task.Run(() =>
            {
                string html = null;
                try
                {
                    string o = RunCaptureStream(py, listArgs, 300000);
                    foreach (var line in (o ?? "").Split('\n'))
                    {
                        string t = line.Trim();
                        if (t.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) html = t;
                    }
                }
                catch (Exception ex)
                {
                    AppendLog("✖ 清单生成失败：" + ex.Message);
                    AppendLog("  下一步：请检查网络连接是否正常，或重试点「生成下载清单」。");
                }

                if (html != null && File.Exists(html))
                {
                    AppendLog("✓ 离线下载清单已生成，正在用浏览器打开：" + html);
                    AppendLog("  下一步：在网页点绿色大按钮一键下载「未下载」的包 → 下载完拖入本页虚线框 → 点「安装拖入文件」。");
                    try { Process.Start(new ProcessStartInfo(html) { UseShellExecute = true }); }
                    catch (Exception ex) { AppendLog("打开浏览器失败：" + ex.Message + "，请手动双击打开：" + html); }
                }
                else
                {
                    AppendLog("✖ 未生成清单网页，请确认能访问国内镜像网络后重试。");
                }
                UiInvoke(() =>
                {
                    SetBusy(false);
                    SetStatus(html != null ? "清单已在浏览器打开：下完 .whl 后拖进虚线框点「安装拖入文件」" : "清单生成失败，请查看上方日志");
                    UpdateInstallButton();
                });
            });
        }

        // ============================================================
        // 在线一键安装（国内镜像优先，失败自动切备用源 + 本地 wheel 复用）
        // ============================================================

        private void CancelInstall()
        {
            if (!_installing) return;
            _cancelRequested = true;
            SetStatus("正在停止安装…");
            AppendLog("正在终止当前安装进程…");
            KillProc();
        }

        private void StartInstall()
        {
            if (_busy || _pyExe == null) return;

            if (_last != null && GetInt(_last, "python_bits", 64) != 64)
            {
                AppendLog("✖ 当前检测到的是 32 位 Python，无法安装 64 位 PyTorch / YOLO。");
                LogPythonMirrorGuide();
                _lblStatus.Text = "当前是 32 位 Python，请先从华为云镜像安装 64 位 Python 3.11.9，装完点「重新检查」。";
                _lblStatus.ForeColor = Ui.Danger;
                return;
            }

            var tasks = new List<Dictionary<string, object>>();
            foreach (ListViewItem it in _list.CheckedItems)
            {
                var pkg = it.Tag as Dictionary<string, object>;
                if (pkg != null && S(pkg, "module") != "__python__") tasks.Add(pkg);
            }
            if (tasks.Count == 0)
            {
                AppendLog("请先勾选要安装的组件（或点「全选缺失项」）。");
                return;
            }

            _cancelRequested = false;
            _installing = true;
            SetBusy(true);
            _log.Clear();
            SetStatus("正在准备一键安装（优先使用国内镜像）…");

            bool hasNv = _last != null && GpuCount(_last) > 0;
            bool cuda = GetBool(_last, "torch_cuda", false);
            bool archOk = !(_last != null && _last.ContainsKey("arch_supported")
                            && _last["arch_supported"] is bool && !(bool)_last["arch_supported"]);
            bool gpuBad = hasNv && (!cuda || !archOk);
            bool torchInstalledOk = false;
            if (_last != null && _last.ContainsKey("packages"))
            {
                var allPkgs = TrainerForm.AsList(_last["packages"]);
                if (allPkgs != null)
                {
                    foreach (var o in allPkgs)
                    {
                        var pd = o as Dictionary<string, object>;
                        if (pd != null && S(pd, "module") == "torch" && GetBool(pd, "ok", false))
                            torchInstalledOk = true;
                    }
                }
            }

            // 关键防呆：如果用户勾选了 ultralytics 但没勾 torch，且本机有 N 卡但 torch 缺失/是 CPU 版，
            // 必须先装 CUDA 版 torch，否则 pip 装 ultralytics 时会自动拉一份 CPU 版 torch！
            bool wantTorch = tasks.Any(x => S(x, "module") == "torch" || S(x, "module") == "torchvision");
            bool wantUltralytics = tasks.Any(x => S(x, "module") == "ultralytics");
            if (hasNv && wantUltralytics && !wantTorch && (!torchInstalledOk || gpuBad))
            {
                wantTorch = true;
                AppendLog("自动防呆：本机有 NVIDIA 显卡，已安排先安装 CUDA 12.6 版 torch/torchvision，避免 ultralytics 自动装成 CPU 版。");
            }

            // 拆分安装阶段：阶段1=建venv，阶段2=torch+torchvision（若有），阶段3=其他组件
            var otherTasks = tasks.Where(x => S(x, "module") != "torch" && S(x, "module") != "torchvision").ToList();
            int totalSteps = 1 + (wantTorch ? 1 : 0) + (otherTasks.Count > 0 ? 1 : 0);

            Thread t = new Thread(() =>
            {
                var failed = new List<string>();
                try
                {
                    int step = 1;
                    // ---------- 步骤 1：创建或修复 .venv ----------
                    AppendLog(string.Format("========== [步骤 {0}/{1}] 检查 / 创建虚拟环境 .venv ==========", step, totalSteps));
                    string venvPy = EnsureVenv();
                    CheckCancelled();

                    string pyTag = GetPyTag(venvPy);
                    var localDirs = CollectAllWheelDirs(_droppedWheels.Select(Path.GetDirectoryName));
                    string findLinksArg = BuildFindLinksArg(localDirs);

                    // 尝试用国内镜像升级 pip（失败跳过，绝不阻塞主流程）
                    try
                    {
                        AppendLog("检查 pip 版本（国内镜像，失败不影响后续）…");
                        RunCmdChecked(venvPy, "-m pip install -U pip --no-input --disable-pip-version-check --timeout 25 -i " +
                            MirrorPyPiPrimary + " --trusted-host mirrors.aliyun.com", "升级 pip");
                    }
                    catch { AppendLog("  pip 升级跳过（不影响后续安装）。"); }
                    CheckCancelled();

                    // ---------- 步骤 2：安装 torch + torchvision ----------
                    if (wantTorch)
                    {
                        step++;
                        AppendLog(string.Format("========== [步骤 {0}/{1}] 安装 PyTorch + TorchVision（{2}）==========",
                            step, totalSteps, hasNv ? "CUDA 12.6 显卡加速版" : "CPU 版"));
                        try
                        {
                            InstallTorchOnline(venvPy, pyTag, hasNv, gpuBad, localDirs, findLinksArg);
                            AppendLog("✓ PyTorch + TorchVision 安装完成。");
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            failed.Add("torch / torchvision（" + ex.Message + "）");
                            AppendLog("✖ PyTorch / TorchVision 安装失败：" + ex.Message);
                        }
                        CheckCancelled();
                    }

                    // ---------- 步骤 3：安装其余选中组件 ----------
                    if (otherTasks.Count > 0)
                    {
                        step++;
                        AppendLog(string.Format("========== [步骤 {0}/{1}] 安装其余 {2} 项组件（国内镜像优先）==========",
                            step, totalSteps, otherTasks.Count));

                        // 逐项组装需求规格（带版本约束，防止装出冲突版本）
                        foreach (var pkg in otherTasks)
                        {
                            CheckCancelled();
                            string dist = S(pkg, "dist");
                            bool isOutdated = GetBool(pkg, "ok", false) && dist == "ultralytics" &&
                                              VersionLess(S(pkg, "version"), "8.4");
                            string spec = PackageInstallSpec(dist);
                            string localWhl = FindCompatibleLocalWheel(dist, pyTag, false, localDirs);

                            AppendLog("→ 正在安装 " + dist + "（" + S(pkg, "recommend") + "）…");
                            SetStatus("正在安装 " + dist + "（国内镜像）…");
                            try
                            {
                                string targetArg = localWhl != null
                                    ? "\"" + localWhl + "\" \"mpmath<1.4\""
                                    : spec + " \"mpmath<1.4\"";
                                if (localWhl != null)
                                    AppendLog("  发现本地已有适配安装包：" + Path.GetFileName(localWhl) + "（优先复用本地，缺的依赖走国内镜像）");

                                string extraFlags = (isOutdated || dist == "ultralytics") ? "--upgrade " : "";
                                RunPipWithPyPiMirrors(venvPy, extraFlags + findLinksArg + " " + targetArg, dist);
                                AppendLog("  ✓ " + dist + " 安装成功。");
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                failed.Add(dist + "（" + ex.Message + "）");
                                AppendLog("  ✖ " + dist + " 安装失败：" + ex.Message);
                            }
                        }
                    }

                    if (_closing) return;

                    if (failed.Count == 0)
                    {
                        AppendLog("========== ✓ 所有选中组件已安装完成，正在重新检查环境 ==========");
                        UiInvoke(() =>
                        {
                            _installing = false;
                            SetBusy(false);
                            StartCheck();
                        });
                    }
                    else
                    {
                        AppendLog("========== ⚠ 安装结束，但有 " + failed.Count + " 项未成功 ==========");
                        foreach (string f in failed) AppendLog("  · " + f);
                        AppendLog("下一步建议：");
                        AppendLog("  1) 如果是网络超时/被公司代理限速：点右下角「生成下载清单」用浏览器高速下载，再拖入上方虚线框点「安装拖入文件」；");
                        AppendLog("  2) 如果是权限/文件占用报错：关闭其他 Python 或检测/训练窗口，并把程序目录加入杀毒软件信任区后重试。");
                        UiInvoke(() =>
                        {
                            _installing = false;
                            SetBusy(false);
                            _lblStatus.Text = "有 " + failed.Count + " 项安装失败：请看日志末尾原因，或改点「生成下载清单」走浏览器离线安装。";
                            _lblStatus.ForeColor = Ui.Danger;
                            UpdateInstallButton();
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    AppendLog("已手动停止安装。可随时重新点「一键安装勾选项」，或点「生成下载清单」改走浏览器下载。");
                    UiInvoke(() =>
                    {
                        _installing = false;
                        SetBusy(false);
                        _lblStatus.Text = "已停止安装（如需继续可再次点击安装，或改用「生成下载清单」）";
                        _lblStatus.ForeColor = Ui.Warning;
                        UpdateInstallButton();
                    });
                }
                catch (Exception ex)
                {
                    AppendLog("✖ 安装中断：" + ex.Message);
                    if (_closing) return;
                    UiInvoke(() =>
                    {
                        _installing = false;
                        SetBusy(false);
                        _lblStatus.Text = "安装失败：" + ex.Message;
                        _lblStatus.ForeColor = Ui.Danger;
                        UpdateInstallButton();
                    });
                }
            }) { IsBackground = true };
            t.Start();
        }

        private void InstallTorchOnline(string venvPy, string pyTag, bool hasNv, bool forceReinstall,
            List<string> localDirs, string findLinksArg)
        {
            string lTorch = FindCompatibleLocalWheel("torch", pyTag, hasNv, localDirs);
            string lTv = FindCompatibleLocalWheel("torchvision", pyTag, hasNv, localDirs);

            string forceFlag = forceReinstall ? "--force-reinstall " : "";

            // 如果本机已经下好了适配的 torch 和 torchvision，直接用本地文件 + 国内 PyPI 补齐小依赖
            if (lTorch != null && lTv != null)
            {
                AppendLog("  发现本地已有适配的 torch 与 torchvision，优先本地安装（仅补齐小依赖走国内镜像）…");
                AppendLog("    · " + Path.GetFileName(lTorch));
                AppendLog("    · " + Path.GetFileName(lTv));
                SetStatus("正在从本地 wheel 安装 PyTorch + TorchVision…");
                string args = forceFlag + findLinksArg + " \"" + lTorch + "\" \"" + lTv + "\" \"mpmath<1.4\"";
                RunPipWithPyPiMirrors(venvPy, args, "torch + torchvision（本地包）");
                return;
            }

            if (!hasNv)
            {
                SetStatus("正在从国内镜像安装 PyTorch + TorchVision（CPU 版）…");
                string pkgArgs = (lTorch != null ? "\"" + lTorch + "\"" : "torch") + " " +
                                 (lTv != null ? "\"" + lTv + "\"" : "torchvision") + " \"mpmath<1.4\"";
                RunPipWithPyPiMirrors(venvPy, findLinksArg + " " + pkgArgs, "torch + torchvision（CPU 版）");
                return;
            }

            // NVIDIA GPU：按 阿里云(-f) → 上海交大(--extra-index-url) → 官方源(最后兜底) 顺序尝试
            string torchSpec = lTorch != null ? "\"" + lTorch + "\"" : ("torch==" + TorchVer + "+cu126");
            string tvSpec = lTv != null ? "\"" + lTv + "\"" : ("torchvision==" + TorchVisionVer + "+cu126");
            if (lTorch != null) AppendLog("  复用本地已有：" + Path.GetFileName(lTorch));
            if (lTv != null) AppendLog("  复用本地已有：" + Path.GetFileName(lTv));

            Exception lastErr = null;
            for (int i = 0; i < TorchCu126Mirrors.Length; i++)
            {
                CheckCancelled();
                MirrorInfo tm = TorchCu126Mirrors[i];
                MirrorInfo pypi = PyPiMirrors[i % 3];

                if (tm.IsOfficialFallback)
                    AppendLog("  ⚠ 所有国内 PyTorch 镜像均未成功，开始尝试【官方源（最后兜底·国内极慢）】…");
                else
                    AppendLog("  正在尝试【" + tm.Name + "】下载安装 CUDA 12.6 版 PyTorch（约 2.7GB，请耐心等待）…");

                SetStatus("正在通过" + tm.Name + "安装 PyTorch CUDA 12.6（体积约 2.7GB）…");

                var sb = new StringBuilder();
                sb.Append("-m pip install --no-input --disable-pip-version-check --timeout 90 --retries 3 ");
                sb.Append(forceFlag);
                sb.Append("-i ").Append(pypi.Url).Append(" --trusted-host ").Append(pypi.Host).Append(" ");
                if (tm.IsFindLinks)
                    sb.Append("-f ").Append(tm.Url).Append(" --trusted-host ").Append(tm.Host).Append(" ");
                else
                    sb.Append("--extra-index-url ").Append(tm.Url).Append(" --trusted-host ").Append(tm.Host).Append(" ");
                if (!string.IsNullOrEmpty(findLinksArg))
                    sb.Append(findLinksArg).Append(" ");
                sb.Append(torchSpec).Append(" ").Append(tvSpec).Append(" \"mpmath<1.4\"");

                try
                {
                    RunCmdChecked(venvPy, sb.ToString(), "安装 PyTorch CUDA 12.6（" + tm.Name + "）");
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex;
                    if (IsFatalNonNetworkError(ex.Message)) throw;
                    if (i + 1 < TorchCu126Mirrors.Length)
                        AppendLog("  " + tm.Name + "失败（" + ex.Message + "），自动切换到下一个镜像重试…");
                }
            }
            throw lastErr ?? new Exception("PyTorch CUDA 12.6 安装失败");
        }

        private void RunPipWithPyPiMirrors(string venvPy, string extraArgs, string label)
        {
            Exception lastErr = null;
            for (int i = 0; i < PyPiMirrors.Length; i++)
            {
                CheckCancelled();
                MirrorInfo m = PyPiMirrors[i];
                if (m.IsOfficialFallback)
                    AppendLog("  ⚠ 国内 PyPI 镜像（阿里云/清华/华为云）均失败，尝试【" + m.Name + "】…");
                else if (i > 0)
                    AppendLog("  自动切换至【" + m.Name + "】重试安装 " + label + " …");

                string cmd = "-m pip install --no-input --disable-pip-version-check --timeout 60 --retries 3 " +
                             "-i " + m.Url + " --trusted-host " + m.Host + " " + extraArgs;
                try
                {
                    RunCmdChecked(venvPy, cmd, "安装 " + label + "（" + m.Name + "）");
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex;
                    if (IsFatalNonNetworkError(ex.Message)) throw;
                    if (i + 1 < PyPiMirrors.Length)
                        AppendLog("  " + m.Name + "失败：" + ex.Message);
                }
            }
            throw lastErr ?? new Exception(label + " 安装失败");
        }

        private static string PackageInstallSpec(string dist)
        {
            string low = (dist ?? "").ToLowerInvariant();
            if (low == "ultralytics") return "\"ultralytics>=8.4\"";
            if (low == "opencv-python") return "\"opencv-python!=4.13.0.90\"";
            return "\"" + dist + "\"";
        }

        private static bool IsFatalNonNetworkError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return false;
            return msg.Contains("磁盘空间不足") || msg.Contains("文件被占用") || msg.Contains("杀毒");
        }

        private void CheckCancelled()
        {
            if (_cancelRequested || _closing)
                throw new OperationCanceledException();
        }

        // ============================================================
        // 本地 wheel 搜索与拖放/点击选择
        // ============================================================

        private string GetPyTag(string pyExe)
        {
            try
            {
                string o = RunCapture(pyExe,
                    "-c \"import sys;print('cp%d%d' % (sys.version_info[0], sys.version_info[1]))\"",
                    30000);
                string t = (o ?? "").Trim();
                if (t.StartsWith("cp")) return t;
            }
            catch { }
            // 回退：从上次 env_check 的 python 版本号推算，绝不硬猜 cp39
            string py = S(_last, "python");
            var m = Regex.Match(py ?? "", @"^(\d+)\.(\d+)");
            if (m.Success) return "cp" + m.Groups[1].Value + m.Groups[2].Value;
            return "cp311";
        }

        private static List<string> CollectAllWheelDirs(IEnumerable<string> extraDirs)
        {
            var dirs = new List<string>();
            Action<string> add = d =>
            {
                if (string.IsNullOrEmpty(d)) return;
                try
                {
                    string full = Path.GetFullPath(d);
                    if (Directory.Exists(full) && !dirs.Any(x => string.Equals(x, full, StringComparison.OrdinalIgnoreCase)))
                        dirs.Add(full);
                }
                catch { }
            };

            if (extraDirs != null) foreach (var d in extraDirs) add(d);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            add(Path.Combine(profile, "Downloads"));
            add(Path.Combine(profile, "Desktop"));
            add(Path.Combine(TrainerForm.AppRoot, "wheels"));
            add(TrainerForm.AppRoot);

            for (char ch = 'C'; ch <= 'Z'; ch++)
            {
                string root = ch + ":\\";
                if (!Directory.Exists(root)) continue;
                add(Path.Combine(root, "QMDownload"));
                add(Path.Combine(root, "Downloads"));
                add(Path.Combine(root, "下载"));
            }
            return dirs;
        }

        private static string BuildFindLinksArg(List<string> dirs)
        {
            if (dirs == null || dirs.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (string d in dirs)
            {
                try
                {
                    // 只把真正放了 .whl 文件的目录传给 --find-links，避免 pip 扫描无关大目录
                    if (Directory.EnumerateFiles(d, "*.whl").Any())
                        sb.Append("--find-links \"").Append(d).Append("\" ");
                }
                catch { }
            }
            return sb.ToString().TrimEnd();
        }

        private string FindCompatibleLocalWheel(string dist, string pyTag, bool requireCuda, List<string> searchDirs)
        {
            string normTarget = (dist ?? "").ToLowerInvariant().Replace('_', '-');
            var candidates = new List<string>();

            Action<string> consider = f =>
            {
                try
                {
                    if (!File.Exists(f)) return;
                    if (new FileInfo(f).Length <= 0) return;
                    string d, v, pyTags, abi, plat;
                    if (!ParseWheel(f, out d, out v, out pyTags, out abi, out plat)) return;
                    if (!string.Equals(d, normTarget, StringComparison.OrdinalIgnoreCase)) return;
                    if (!WheelTagMatches(pyTags, abi, plat, pyTag)) return;
                    if (requireCuda && v.IndexOf("+cu", StringComparison.OrdinalIgnoreCase) < 0) return;
                    if (normTarget == "opencv-python" && v == "4.13.0.90") return;
                    if (normTarget == "ultralytics" && VersionLess(v, "8.4")) return;
                    candidates.Add(f);
                }
                catch { }
            };

            foreach (var f in _droppedWheels) consider(f);
            if (candidates.Count == 0 && searchDirs != null)
            {
                string[] pats = { dist + "-*.whl", dist.Replace('-', '_') + "-*.whl" };
                foreach (var dir in searchDirs)
                {
                    try
                    {
                        foreach (var pat in pats)
                            foreach (var f in Directory.GetFiles(dir, pat))
                                consider(f);
                    }
                    catch { }
                }
            }
            if (candidates.Count == 0) return null;
            return candidates.OrderByDescending(f =>
            {
                string d, v, p1, p2, p3;
                ParseWheel(f, out d, out v, out p1, out p2, out p3);
                return v;
            }, Comparer<string>.Create(CompareVerStrings)).First();
        }

        private void DropDragEnter(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var items = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (items != null && items.Any(p =>
                    Directory.Exists(p) || p.EndsWith(".whl", StringComparison.OrdinalIgnoreCase)))
                e.Effect = DragDropEffects.Copy;
        }

        private void DropDragDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var items = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (items == null) return;
            AddWheelPaths(items);
        }

        private void BrowseLocalWheels()
        {
            if (_busy) return;
            using (var dlg = new OpenFileDialog
            {
                Title = "选择下载好的 .whl 安装包（可按 Ctrl+A 全选）",
                Filter = "Python 安装包 (*.whl)|*.whl|所有文件|*.*",
                Multiselect = true,
                InitialDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                AddWheelPaths(dlg.FileNames);
            }
        }

        private void AddWheelPaths(IEnumerable<string> paths)
        {
            int added = 0;
            foreach (var p in paths)
            {
                if (Directory.Exists(p))
                {
                    try
                    {
                        foreach (var wf in Directory.GetFiles(p, "*.whl", SearchOption.TopDirectoryOnly))
                        {
                            if (!_droppedWheels.Contains(wf, StringComparer.OrdinalIgnoreCase))
                            {
                                _droppedWheels.Add(wf);
                                added++;
                            }
                        }
                    }
                    catch { }
                }
                else if (File.Exists(p) && p.EndsWith(".whl", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_droppedWheels.Contains(p, StringComparer.OrdinalIgnoreCase))
                    {
                        _droppedWheels.Add(p);
                        added++;
                    }
                }
            }
            if (added == 0) return;

            var names = _droppedWheels.Select(Path.GetFileName).ToList();
            string preview = string.Join("、", names.Take(2));
            if (names.Count > 2) preview += " 等共 " + names.Count + " 个";
            _lblDrop.Text = "已载入：" + preview + "（点下方「安装拖入文件」即可离线安装，不联网）";
            _lblDrop.ForeColor = Ui.AccentText;
            _dropZone.Invalidate();
            _btnInstallDropped.Enabled = !_busy;
            AppendLog("已载入本地安装包 " + added + " 个（合计 " + _droppedWheels.Count + " 个），点「安装拖入文件」即可离线安装。");
        }

        private string ResolveWheelUrl(string dist, string py, string pre)
        {
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            if (string.IsNullOrEmpty(py) || !File.Exists(script)) return null;
            try
            {
                string args = (string.IsNullOrEmpty(pre) ? "" : pre + " ") +
                              "-X utf8 \"" + script + "\" --wheel-url " + dist;
                string o = RunCaptureStream(py, args, 120000);
                string direct = null;
                foreach (var line in (o ?? "").Split('\n'))
                {
                    string t = line.Trim();
                    if (t.StartsWith("http", StringComparison.OrdinalIgnoreCase)) direct = t;
                }
                return direct;
            }
            catch (Exception ex)
            {
                AppendLog("  解析 " + dist + " 直链失败：" + ex.Message);
                return null;
            }
        }

        // ============================================================
        // 命令执行、重试与人话错误诊断
        // ============================================================

        private void RunCmdChecked(string exe, string args, string actionLabel, bool isOffline = false)
        {
            CmdResult res = RunCmd(exe, args);
            if (res.ExitCode == 0) return;
            string human = DiagnoseInstallError(res.ExitCode, res.Tail, isOffline);
            throw new Exception(actionLabel + "失败：" + human);
        }

        private CmdResult RunCmd(string exe, string args)
        {
            CmdResult last = new CmdResult { ExitCode = -1, Tail = "" };
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                CheckCancelled();
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = TrainerForm.AppRoot,
                };
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                psi.EnvironmentVariables["PIP_DISABLE_PIP_VERSION_CHECK"] = "1";
                AppEnv.ApplyPythonLaunch(psi, exe);

                var tailLines = new Queue<string>();
                object tailLock = new object();
                int lines = 0;

                using (var p = new Process { StartInfo = psi })
                {
                    Action<string> onLine = data =>
                    {
                        if (string.IsNullOrEmpty(data)) return;
                        Interlocked.Increment(ref lines);
                        lock (tailLock)
                        {
                            tailLines.Enqueue(data);
                            while (tailLines.Count > 25) tailLines.Dequeue();
                        }
                        AppendLog("  " + data);
                        StageFromPip(data);
                    };

                    p.OutputDataReceived += (s, e) => onLine(e.Data);
                    p.ErrorDataReceived += (s, e) => onLine(e.Data);
                    _proc = p;
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();
                    _proc = null;

                    string tail;
                    lock (tailLock) { tail = string.Join("\n", tailLines); }
                    last = new CmdResult { ExitCode = p.ExitCode, LineCount = lines, Tail = tail };

                    if (_cancelRequested) throw new OperationCanceledException();
                    if (p.ExitCode == 0) return last;

                    // 子进程零输出秒退：多为杀毒/安全软件瞬时拦截，稍等自动重试
                    if (lines == 0 && attempt < 3)
                    {
                        Dbg("RunCmd 第 " + attempt + " 次零输出退出 exit=" + p.ExitCode + " args=" + args);
                        AppendLog("  （子进程零输出退出，退出码 " + p.ExitCode + "，可能被杀毒软件瞬时拦截，自动重试 " + attempt + "/2 …）");
                        Thread.Sleep(700);
                        continue;
                    }
                    return last;
                }
            }
            return last;
        }

        private static string DiagnoseInstallError(int exitCode, string tail, bool isOffline)
        {
            string t = tail ?? "";
            string low = t.ToLowerInvariant();

            if (low.Contains("no space left on device") || low.Contains("errno 28") || low.Contains("磁盘空间不足"))
                return "磁盘空间不足（CUDA 版 PyTorch 安装解压需要至少 6~8 GB 可用空间）。请清理磁盘后重试。";

            if (exitCode == 5 || low.Contains("winerror 5") || low.Contains("winerror 32") ||
                low.Contains("permissionerror") || low.Contains("access is denied") ||
                low.Contains("being used by another process"))
                return "文件被占用或被杀毒软件拦截（拒绝访问）。请关闭正在运行的检测/训练窗口或其他 Python 程序，并把项目目录加入杀毒软件信任区后重试。";

            if (low.Contains("no module named venv") || low.Contains("no module named ensurepip"))
                return "当前 Python 安装不完整（缺少 venv/ensurepip，常见于精简版）。请从华为云镜像重装完整 64 位 Python 3.11。";

            if (low.Contains("no module named pip"))
                return "虚拟环境缺少 pip。请删除项目中的 .venv 文件夹后重试安装。";

            if (low.Contains("not a supported wheel on this platform"))
                return "安装包与当前 Python 版本或 64 位系统不匹配（或文件名含空格括号）。请删除错误 .whl 后点「生成下载清单」重新下载适配版本。";

            if (low.Contains("double requirement given"))
                return "同一组件同时传入了多个版本文件。请清理下载目录中同包的旧版本 .whl 后重试。";

            if (low.Contains("badzipfile") || low.Contains("eof") || low.Contains("hash") || low.Contains("corrupt"))
                return "某个 .whl 安装包未下载完整或已损坏。请删除损坏的 .whl 后重新下载。";

            if (low.Contains("resolutionimpossible") || low.Contains("conflicting dependencies"))
                return "依赖版本冲突（常见为 mpmath >= 1.4 或 opencv-python 4.13.0.90 冲突）。请点「生成下载清单」按清单版本重新下载。";

            if (low.Contains("no matching distribution found"))
            {
                var m = Regex.Match(t, @"No matching distribution found for\s+([^\r\n]+)", RegexOptions.IgnoreCase);
                string miss = m.Success ? m.Groups[1].Value.Trim() : "未知组件";
                if (isOffline)
                    return "离线安装缺少依赖包「" + miss + "」（离线模式不联网，清单里的包缺一个都装不上）。下一步：点「生成下载清单」查看红色未下载项，补齐后一起拖入再装。";
                return "当前镜像未找到适配版本「" + miss + "」（可能是 Python 版本不在 3.10~3.12 范围内，或镜像正在同步）。";
            }

            if (low.Contains("readtimeouterror") || low.Contains("connecttimeouterror") ||
                low.Contains("timed out") || low.Contains("connectionreset") ||
                low.Contains("connectionerror") || low.Contains("newconnectionerror") ||
                low.Contains("proxyerror") || low.Contains("sslerror") ||
                low.Contains("getaddrinfo failed") || low.Contains("nameresolutionerror"))
                return "网络连接超时或被代理/防火墙拦截。建议点「生成下载清单」改用浏览器高速下载后离线安装。";

            // 提炼最后一行非空报错，避免只报冰冷的“退出码 1”
            string lastLine = t.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                               .LastOrDefault(x => x.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase) >= 0)
                           ?? t.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (!string.IsNullOrWhiteSpace(lastLine))
                return "退出码 " + exitCode + "（" + ShortPkg(lastLine) + "）";
            return "退出码 " + exitCode + (exitCode == 5 ? "（拒绝访问：多为杀毒软件拦截）" : "（请查看上方安装日志）");
        }

        private static void Dbg(string s)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoloPOC");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "env_debug.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine);
            }
            catch { }
        }

        // ============================================================
        // Python 探测（优先健康的 .venv，其次 64 位 Python 3.12/3.11/3.10）
        // ============================================================

        private void LocatePython()
        {
            _pyExe = null;
            _pyPre = "";
            _sysPyExe = null;
            _sysPyPre = "";
            _brokenVenvReason = null;

            string venv = Path.Combine(TrainerForm.AppRoot, VenvRel);
            if (File.Exists(venv))
            {
                string diag = AppEnv.DiagnoseVenv(venv);
                if (diag == null && CanRun(venv, ""))
                {
                    _pyExe = venv;
                    _pyPre = "";
                    return;
                }
                _brokenVenvReason = diag ?? "已有 .venv\\Scripts\\python.exe 无法正常启动";
            }

            LocateSystemPythonOnly(out _sysPyExe, out _sysPyPre);
            _pyExe = _sysPyExe;
            _pyPre = _sysPyPre;
        }

        private static void LocateSystemPythonOnly(out string bestExe, out string bestPre)
        {
            bestExe = null;
            bestPre = "";
            string fallbackExe = null, fallbackPre = "";

            var candidates = new List<string[]>
            {
                new[] { "py", "-3.11" },
                new[] { "py", "-3.12" },
                new[] { "py", "-3.10" },
            };

            // 扫描常见 Windows 默认安装目录（兼容用户安装时忘记勾 Add Python to PATH 的情况）
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] vers = { "Python311", "Python312", "Python310" };
            foreach (string v in vers)
            {
                if (!string.IsNullOrEmpty(localApp))
                    candidates.Add(new[] { Path.Combine(localApp, "Programs", "Python", v, "python.exe"), "" });
                candidates.Add(new[] { Path.Combine(@"C:\", v, "python.exe"), "" });
                if (!string.IsNullOrEmpty(progFiles))
                    candidates.Add(new[] { Path.Combine(progFiles, v, "python.exe"), "" });
            }
            if (!string.IsNullOrEmpty(userProf))
            {
                candidates.Add(new[] { Path.Combine(userProf, "miniconda3", "python.exe"), "" });
                candidates.Add(new[] { Path.Combine(userProf, "anaconda3", "python.exe"), "" });
            }
            candidates.Add(new[] { @"C:\ProgramData\miniconda3\python.exe", "" });
            candidates.Add(new[] { @"C:\ProgramData\Anaconda3\python.exe", "" });

            candidates.Add(new[] { "py", "-3" });
            candidates.Add(new[] { "python", "" });
            candidates.Add(new[] { "python3", "" });

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates)
            {
                string exe = c[0], pre = c[1];
                if (exe.IndexOf('\\') >= 0 && !File.Exists(exe)) continue;
                string key = exe + "|" + pre;
                if (!seen.Add(key)) continue;

                int major, minor, bits;
                if (!ProbePython(exe, pre, out major, out minor, out bits)) continue;
                if (major != 3) continue;

                bool ideal = bits == 64 && minor >= 10 && minor <= 12;
                if (ideal)
                {
                    bestExe = exe;
                    bestPre = pre;
                    return;
                }
                if (fallbackExe == null)
                {
                    fallbackExe = exe;
                    fallbackPre = pre;
                }
            }

            bestExe = fallbackExe;
            bestPre = fallbackPre;
        }

        private static bool CanRun(string exe, string pre)
        {
            int maj, min, bits;
            return ProbePython(exe, pre, out maj, out min, out bits) && maj == 3;
        }

        /// <summary>安全探测 Python 版本与位数：异步读取 stdout/stderr + 严格超时，彻底避免死锁或卡在 Windows Store 占位程序。</summary>
        private static bool ProbePython(string exe, string pre, out int major, out int minor, out int bits)
        {
            major = minor = bits = 0;
            try
            {
                int code;
                string args = (string.IsNullOrEmpty(pre) ? "" : pre + " ") +
                              "-c \"import sys,struct;print('%d.%d|%d' % (sys.version_info[0], sys.version_info[1], struct.calcsize('P')*8))\"";
                string o = RunCaptureOnce(exe, args, 6000, out code);
                if (code != 0 || string.IsNullOrWhiteSpace(o)) return false;
                var m = Regex.Match(o.Trim(), @"(\d+)\.(\d+)\|(\d+)");
                if (!m.Success) return false;
                major = int.Parse(m.Groups[1].Value);
                minor = int.Parse(m.Groups[2].Value);
                bits = int.Parse(m.Groups[3].Value);
                return true;
            }
            catch { return false; }
        }

        private static string RunCapture(string exe, string args, int timeoutMs)
        {
            string last = null;
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                int code;
                string output = RunCaptureOnce(exe, args, timeoutMs, out code);
                bool empty = string.IsNullOrEmpty((output ?? "").Trim());
                if (!(code != 0 && empty)) return output;
                last = output;
                Dbg("RunCapture 第 " + attempt + " 次零输出退出 exit=" + code + " exe=" + exe + " args=" + args);
                if (attempt < 5) Thread.Sleep(400 + attempt * 300);
            }
            return last;
        }

        private static string RunCaptureOnce(string exe, string args, int timeoutMs, out int exitCode)
        {
            exitCode = 0;
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = TrainerForm.AppRoot,
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            AppEnv.ApplyPythonLaunch(psi, exe);
            using (var p = Process.Start(psi))
            {
                var sb = new StringBuilder();
                object lck = new object();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (lck) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (lck) sb.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    throw new Exception("执行超时（" + (timeoutMs / 1000) + " 秒）");
                }
                p.WaitForExit();
                try { exitCode = p.ExitCode; } catch { }
                return sb.ToString();
            }
        }

        /// <summary>实时流式输出日志（含零输出拦截自动重试与退出码校验）。</summary>
        private string RunCaptureStream(string exe, string args, int timeoutMs)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = TrainerForm.AppRoot,
                };
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                AppEnv.ApplyPythonLaunch(psi, exe);
                using (var p = Process.Start(psi))
                {
                    var sb = new StringBuilder();
                    int lineCnt = 0;
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data == null) return;
                        Interlocked.Increment(ref lineCnt);
                        sb.AppendLine(e.Data);
                        if (!e.Data.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                            AppendLog("  " + e.Data);
                    };
                    p.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data == null) return;
                        Interlocked.Increment(ref lineCnt);
                        AppendLog("  " + e.Data);
                    };
                    _proc = p;
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        KillProc();
                        _proc = null;
                        throw new Exception("镜像读取超时（" + (timeoutMs / 1000) + " 秒），请检查网络后重试");
                    }
                    p.WaitForExit();
                    _proc = null;
                    if (p.ExitCode == 0) return sb.ToString();
                    if (lineCnt == 0 && attempt < 3)
                    {
                        AppendLog("  （子进程零输出退出，可能被杀毒软件瞬时拦截，自动重试 " + attempt + "/2 …）");
                        Thread.Sleep(600);
                        continue;
                    }
                    throw new Exception("脚本执行失败（退出码 " + p.ExitCode + "），请查看上方日志");
                }
            }
            return "";
        }

        private static string LastJsonLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--)
                if (lines[i].TrimStart().StartsWith("{")) return lines[i];
            return null;
        }

        private static int GpuCount(Dictionary<string, object> r)
        {
            if (r == null || !r.ContainsKey("gpus")) return 0;
            var g = TrainerForm.AsList(r["gpus"]);
            return g == null ? 0 : g.Count;
        }

        private static string S(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return "";
            return d[k].ToString();
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            if (d[k] is bool) return (bool)d[k];
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string k, int fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            int v;
            return int.TryParse(d[k].ToString(), out v) ? v : fallback;
        }

        private static bool VersionLess(string v, string target)
        {
            Version a = ParseVer(v), b = ParseVer(target);
            return a != null && b != null && a < b;
        }

        private static Version ParseVer(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var m = Regex.Match(v, @"\d+(\.\d+){0,3}");
            if (!m.Success) return null;
            string s = m.Value;
            if (s.IndexOf('.') < 0) s += ".0";
            Version ver;
            return Version.TryParse(s, out ver) ? ver : null;
        }

        private void AppendLog(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)(() => AppendLog(s))); } catch { }
                return;
            }
            _log.AppendText(s + Environment.NewLine);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _btnRefresh.Enabled = !busy;
            _btnClose.Enabled = !busy;
            _btnSelectMissing.Enabled = !busy;
            if (busy)
            {
                if (!_installing) _btnInstall.Enabled = false;
                else UpdateInstallButton();
                _btnDownload.Enabled = false;
            }
            else
            {
                _btnDownload.Enabled = SelectedDownloadable();
                UpdateInstallButton();
            }
            if (_btnInstallDropped != null) _btnInstallDropped.Enabled = !busy && _droppedWheels.Count > 0;
            if (_btnWheelList != null) _btnWheelList.Enabled = !busy && _pyExe != null;

            _bar.Visible = busy;
            if (busy)
            {
                _bar.Style = ProgressBarStyle.Marquee;
                _bar.Value = 0;
                _busyStart = DateTime.Now;
                _lblElapsed.Text = "已用时 00:00";
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                _lblElapsed.Text = "";
            }
        }

        private void StageFromPip(string line)
        {
            string t = line.Trim();
            if (t.StartsWith("Collecting "))
                SetStatus("正在解析依赖：" + ShortPkg(t.Substring(11)));
            else if (t.StartsWith("Downloading "))
                SetStatus("正在下载：" + ShortPkg(t.Substring(12)) + "（请勿关闭窗口）");
            else if (t.StartsWith("Using cached "))
                SetStatus("正在复用缓存：" + ShortPkg(t.Substring(13)));
            else if (t.StartsWith("Installing collected"))
                SetStatus("正在解压写入虚拟环境（此步较慢，请勿关闭窗口）…");
            else if (t.StartsWith("Successfully installed"))
                SetStatus("本项安装完成，继续下一步…");
        }

        private static string ShortPkg(string s)
        {
            s = (s ?? "").Trim();
            int i = s.LastIndexOf('/');
            if (i >= 0 && i < s.Length - 1) s = s.Substring(i + 1);
            if (s.Length > 78) s = s.Substring(0, 78) + "…";
            return s;
        }

        private void SetStatus(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)(() => SetStatus(text))); } catch { }
                return;
            }
            _lblStatus.Text = text;
            _lblStatus.ForeColor = Ui.Muted;
        }

        private void KillProc()
        {
            try
            {
                Process p = _proc;
                if (p != null && !p.HasExited)
                {
                    using (var k = Process.Start(new ProcessStartInfo(
                        "taskkill", "/PID " + p.Id + " /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    }))
                    {
                        if (k != null) k.WaitForExit(5000);
                    }
                }
            }
            catch { }
        }

        // ============================================================
        // 启动时自动检测（供 TrainerForm 调用）
        // ============================================================

        /// <summary>静默探测：是否缺少必需组件、版本过旧、或 .venv 未建立/已损坏。</summary>
        public static bool MissingRequired()
        {
            try
            {
                string root = TrainerForm.AppRoot;
                string venv = Path.Combine(root, VenvRel);
                if (!File.Exists(venv) || AppEnv.DiagnoseVenv(venv) != null || !CanRun(venv, ""))
                    return true;

                string script = Path.Combine(root, "env_check.py");
                if (!File.Exists(script)) return true;

                string output = RunCapture(venv, "-X utf8 \"" + script + "\"", 180000);
                string line = LastJsonLine(output);
                if (line == null) return true;

                var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(line);
                if (!GetBool(r, "python_supported", true)) return true;
                var pkgs = r.ContainsKey("packages") ? TrainerForm.AsList(r["packages"]) : null;
                if (pkgs == null) return true;
                foreach (var o in pkgs)
                {
                    var p = o as Dictionary<string, object>;
                    if (p == null) continue;
                    bool ok = GetBool(p, "ok", false);
                    bool req = GetBool(p, "required", false);
                    if (req && !ok) return true;
                    if (ok && S(p, "dist") == "ultralytics" && VersionLess(S(p, "version"), "8.4"))
                        return true;
                }
                return false;
            }
            catch { return true; }
        }
    }
}
