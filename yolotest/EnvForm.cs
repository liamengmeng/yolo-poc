using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace yolotest
{
    /// <summary>
    /// 运行环境检查与一键安装。
    /// 清单列出每个依赖的状态，缺什么装什么，安装过程实时滚动输出。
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
        private DateTime _busyStart;
        private int _spin;

        private string _pyExe;              // 用于检查/安装的解释器
        private string _pyPre = "";         // py launcher 需要 "-3"
        private Dictionary<string, object> _last;
        private Process _proc;
        private bool _busy;
        private volatile bool _closing;

        private const string VenvRel = @".venv\Scripts\python.exe";

        // 国内镜像：官方源实测常只有 0.2 Mbps，2.8GB 的 torch 要下几十小时
        private const string MirrorTorch = "https://mirrors.aliyun.com/pytorch-wheels/cu126/";
        private const string MirrorPyPI = "https://mirrors.aliyun.com/pypi/simple/";
        // 国内网络下官方源（download.pytorch.org / pypi.org）慢且常超时，
        // 所有联网获取一律走上面两个国内镜像，不再保留"回退官方源"的分支。

        public EnvForm()
        {
            InitUi();
            FormClosing += (s, e) => { _closing = true; KillProc(); };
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
            Text = "运行环境检查";
            BackColor = Ui.Bg;
            Font = Ui.Font(9F);
            ClientSize = new Size(900, 660);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            _lblTitle = new Label
            {
                Text = "运行环境检查",
                Font = Ui.Font(16F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 18),
            };
            _lblSub = new Label
            {
                Text = "勾选要安装的组件逐项安装；选中某行点「浏览器下载」可直接下载安装包（浏览器通道通常比 pip 快）。",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(26, 54),
            };

            var card = new UiCard
            {
                Location = new Point(16, 82),
                Size = new Size(868, 236),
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
                BackColor = Color.White,
                ForeColor = Ui.Text,
                Font = Ui.Font(9F),
                Location = new Point(12, 12),
                Size = new Size(844, 212),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _list.Columns.Add("组件", 128, HorizontalAlignment.Left);
            _list.Columns.Add("状态", 86, HorizontalAlignment.Left);
            _list.Columns.Add("当前版本", 108, HorizontalAlignment.Left);
            _list.Columns.Add("建议版本", 152, HorizontalAlignment.Left);
            _list.Columns.Add("说明", 348, HorizontalAlignment.Left);
            card.Controls.Add(_list);
            _list.ItemChecked += (s, e) => UpdateInstallButton();
            _list.SelectedIndexChanged += (s, e) => UpdateDownloadButton();
            _list.DoubleClick += (s, e) => OpenDownloadForSelected();

            // 拖放区：把浏览器下载好的 .whl 拖进来，安装时优先使用
            _dropZone = new Panel
            {
                Location = new Point(16, 326),
                Size = new Size(868, 52),
                BackColor = Ui.Surface,
                AllowDrop = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _dropZone.Paint += (s, e) =>
            {
                using (var pen = new Pen(Ui.BorderStrong, 1f))
                {
                    pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    e.Graphics.DrawRectangle(pen, 1, 1,
                        Math.Max(0, _dropZone.Width - 3), Math.Max(0, _dropZone.Height - 3));
                }
            };
            _lblDrop = new Label
            {
                Text = "把浏览器下载好的 .whl 安装包拖到这里（可多选，拖入后安装时自动使用）",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Fill,
                AllowDrop = true,
            };
            _lblDrop.DragEnter += DropDragEnter;
            _lblDrop.DragDrop += DropDragDrop;
            _dropZone.Controls.Add(_lblDrop);
            _dropZone.DragEnter += DropDragEnter;
            _dropZone.DragDrop += DropDragDrop;
            AllowDrop = true;
            DragEnter += DropDragEnter;
            DragDrop += DropDragDrop;

            _lblLogTitle = new Label
            {
                Text = "安装日志",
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
                BackColor = Ui.Surface,
                ForeColor = Ui.Text,
                Font = new Font("Consolas", 8.5F),
                Location = new Point(16, 406),
                Size = new Size(868, 142),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            };

            // 不确定进度条：只要有动画就说明进程还活着，避免用户以为卡死
            _bar = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 24,
                Location = new Point(16, 554),
                Size = new Size(868, 14),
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
                Text = "正在检查…",
                Font = Ui.Font(9F),
                ForeColor = Ui.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(600, 20),
                Location = new Point(24, 572),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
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
                Text = "安装勾选项",
                Location = new Point(16, 598),
                Size = new Size(150, 36),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnInstall.Click += (s, e) => StartInstall();

            _btnInstallDropped = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "安装拖入文件",
                Location = new Point(172, 599),
                Size = new Size(140, 34),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnInstallDropped.Click += (s, e) => InstallDropped();

            _btnSelectMissing = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "全选缺失项",
                Location = new Point(318, 599),
                Size = new Size(110, 34),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnSelectMissing.Click += (s, e) => SelectMissing();

            _btnDownload = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "浏览器下载",
                Location = new Point(540, 599),
                Size = new Size(110, 34),
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnDownload.Click += (s, e) => OpenDownloadForSelected();

            _btnRefresh = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "重新检查",
                Location = new Point(434, 599),
                Size = new Size(100, 34),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnRefresh.Click += (s, e) => StartCheck();

            _btnWheelList = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "下载清单",
                Location = new Point(656, 599),
                Size = new Size(100, 34),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };
            _btnWheelList.Click += (s, e) => GenerateWheelList();

            _btnClose = new UiButton
            {
                Kind = UiButtonKind.Secondary,
                Text = "关闭",
                Location = new Point(764, 605),
                Size = new Size(120, 34),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            };
            _btnClose.Click += (s, e) => Close();

            Controls.AddRange(new Control[]
            {
                _lblTitle, _lblSub, card, _dropZone, _lblLogTitle, _log, _bar, _lblStatus, _lblElapsed,
                _btnInstall, _btnInstallDropped, _btnSelectMissing, _btnRefresh,
                _btnDownload, _btnWheelList, _btnClose,
            });
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartCheck();
        }

        // ============================================================
        // 检查
        // ============================================================

        private void StartCheck()
        {
            if (_busy) return;
            SetBusy(true);
            _lblStatus.Text = "正在检查环境…";
            _lblStatus.ForeColor = Ui.Muted;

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
                    string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
                    if (!File.Exists(script))
                    {
                        ShowError("找不到 env_check.py：" + script);
                        return;
                    }
                    string output = RunCapture(_pyExe, _pyPre + " -X utf8 \"" + script + "\"", 180000);
                    string line = LastJsonLine(output);
                    if (line == null) { ShowError("检查脚本没有返回结果：\n" + output); AppendLog("env_check 输出长度：" + (output ?? "").Length + "，Python：" + _pyExe); return; }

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

            var pkgs = result.ContainsKey("packages") ? TrainerForm.AsList(result["packages"]) : null;
            int missingRequired = 0, missingOptional = 0;

            if (pkgs != null)
            {
                foreach (var o in pkgs)
                {
                    var p = o as Dictionary<string, object>;
                    if (p == null) continue;
                    bool ok = p.ContainsKey("ok") && p["ok"] is bool && (bool)p["ok"];
                    bool required = p.ContainsKey("required") && p["required"] is bool && (bool)p["required"];
                    string dist = S(p, "dist");
                    // ultralytics 低于 8.4 不认 YOLO11 / YOLO26，视为需升级
                    bool outdated = ok && dist == "ultralytics"
                                    && VersionLess(S(p, "version"), "8.4");

                    string mark = ok
                        ? (outdated ? "⚠ 版本过旧" : "✓ 已安装")
                        : (required ? "✗ 缺失" : "○ 可选缺失");
                    if (!ok) { if (required) missingRequired++; else missingOptional++; }

                    var item = new ListViewItem(new[]
                    {
                        dist,
                        mark,
                        ok ? S(p, "version") : "-",
                        S(p, "recommend"),
                        S(p, "desc"),
                    });
                    item.ForeColor = ok ? (outdated ? Color.FromArgb(200, 120, 0) : Ui.Text)
                                        : (required ? Ui.Danger : Ui.Muted);
                    item.Tag = p;
                    _list.Items.Add(item);
                    // 必须在加入 ListView 之后再设 Checked，否则状态会错位到相邻行
                    item.Checked = (!ok && required) || outdated;
                }
            }

            string py = S(result, "python");
            bool hasNv = GpuCount(result) > 0;
            bool cuda = result.ContainsKey("torch_cuda") && result["torch_cuda"] is bool && (bool)result["torch_cuda"];
            // null 表示没查到（当作未知，不误报）；false 表示这个 torch 不含当前显卡的算力架构
            bool archOk = !(result.ContainsKey("arch_supported")
                            && result["arch_supported"] is bool
                            && !(bool)result["arch_supported"]);

            // 清单末尾补两条"非包"信息，让用户看到 Python 与显卡
            var pyItem = new ListViewItem(new[]
            {
                "Python",
                "✓ 已找到",
                py,
                "3.10 ~ 3.12",
                fromVenv ? "仅状态显示，无需勾选 · 使用 .venv 虚拟环境"
                         : "仅状态显示，无需勾选 · 系统 Python（安装时自动建 .venv）",
            });
            pyItem.ForeColor = fromVenv ? Ui.Text : Ui.Muted;
            _list.Items.Add(pyItem);

            string gpuState, gpuDesc;
            if (!hasNv) { gpuState = "○ 无独显"; gpuDesc = "仅状态显示 · 未检测到 NVIDIA 显卡，使用 CPU 训练"; }
            else if (!cuda) { gpuState = "✗ 未启用"; gpuDesc = "仅状态显示 · torch 是 CPU 版，勾选上面的 torch 重装即可"; }
            else if (!archOk) { gpuState = "⚠ 版本过旧"; gpuDesc = "仅状态显示 · 当前 torch 不含此显卡架构，需重装 CUDA 版"; }
            else { gpuState = "✓ 已启用"; gpuDesc = "仅状态显示 · 已启用 GPU 加速（CUDA 自检通过）"; }

            _list.Items.Add(new ListViewItem(new[]
            {
                "GPU 加速",
                gpuState,
                S(result, "device_arch"),
                hasNv ? "CUDA 12.6" : "-",
                gpuDesc,
            }));

            SetBusy(false);

            bool gpuBad = hasNv && (!cuda || !archOk);
            if (gpuBad)
            {
                _lblStatus.Text = cuda
                    ? "PyTorch 版本与显卡不匹配（缺算力架构），勾选 torch 重装 CUDA 12.6 版。"
                    : "检测到 NVIDIA 显卡，但 PyTorch 是 CPU 版，勾选 torch 重装 CUDA 12.6 版。";
                _lblStatus.ForeColor = Ui.Danger;
            }
            else if (missingRequired == 0 && fromVenv)
            {
                _lblStatus.Text = missingOptional == 0
                    ? "环境完整，可以开始训练。"
                    : "必需组件齐全（可选加速组件 " + missingOptional + " 项未装，不影响训练）。";
                _lblStatus.ForeColor = Ui.Accent;
            }
            else
            {
                _lblStatus.Text = "缺少 " + missingRequired + " 项必需组件" +
                    (fromVenv ? "" : "，且虚拟环境未创建") + "；勾选后点「安装勾选项」。";
                _lblStatus.ForeColor = Ui.Danger;
            }

            if (hasNv && (!cuda || !archOk))
                AppendLog("提示：这台机器有 NVIDIA 显卡，但当前 PyTorch 版本不适配（" +
                          (cuda ? "缺少对应算力架构" : "是 CPU 版") + "）。" +
                          "勾选 torch 后点「安装勾选项」，会自动装 CUDA 12.6 版（约 2.5GB）。");

            UpdateInstallButton();
        }

        /// <summary>按勾选数量刷新安装按钮文字与可用状态。</summary>
        private void UpdateInstallButton()
        {
            int n = _list.CheckedItems.Count;
            _btnInstall.Text = n > 0 ? "安装勾选项 (" + n + ")" : "安装勾选项";
            _btnInstall.Enabled = n > 0 && !_busy;
        }

        /// <summary>选中行若有下载地址，「浏览器下载」才可用。</summary>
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
                SetStatus(url.IndexOf("/simple/", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "点「浏览器下载」会自动挑好适配当前 Python 的具体文件并直接下载"
                    : "下载地址：" + url + "   （双击该行可直接打开浏览器）");
            }
        }

        /// <summary>用默认浏览器打开该组件的安装包地址（浏览器通道通常比 pip 快得多）。</summary>
        private void OpenDownloadForSelected()
        {
            if (_busy || _list.SelectedItems.Count == 0) return;
            var p = _list.SelectedItems[0].Tag as Dictionary<string, object>;
            string url = p == null ? "" : S(p, "download_url");
            if (url.Length == 0)
            {
                AppendLog("这一行是状态显示（Python / GPU 加速），没有下载地址。");
                return;
            }
            // 索引页（…/simple/包名/）会把十年来所有版本连同 .tar.gz 一起列出来，
            // 用户根本不知道该点哪个，所以先解析成"这一个文件"的直链再打开。
            if (url.IndexOf("/simple/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ResolveAndOpen(S(p, "dist"), url);
                return;
            }
            OpenUrl(url, null);
        }

        /// <summary>把索引页解析成具体 wheel 直链后再交给浏览器，浏览器会直接开始下载。</summary>
        private void ResolveAndOpen(string dist, string fallbackUrl)
        {
            string venvPy = Path.Combine(TrainerForm.AppRoot, VenvRel);
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            if (!File.Exists(venvPy) || !File.Exists(script))
            {
                OpenUrl(fallbackUrl, null);
                return;
            }

            SetBusy(true);
            SetStatus("正在查 " + dist + " 该下哪个文件…");
            AppendLog("正在从镜像解析 " + dist + " 适配当前 Python 的 wheel 直链…");

            string d = dist;
            Task.Run(() =>
            {
                string direct = ResolveWheelUrl(d);

                UiInvoke(() =>
                {
                    SetBusy(false);
                    if (direct != null) OpenUrl(direct, d);
                    else
                    {
                        AppendLog("没解析到直链，改为打开完整下载清单（里面每个包都是直链）。");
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
                AppendLog("浏览器会直接下载这一个文件，不会出现一堆版本让你挑。");
            }
            catch (Exception ex)
            {
                AppendLog("打开浏览器失败：" + ex.Message);
                AppendLog("请手动复制该地址到浏览器：" + url);
            }
        }

        /// <summary>把所有缺失项（含可选）一次性勾上，用户仍可取消其中任意项。</summary>
        private void SelectMissing()
        {
            int n = 0;
            foreach (ListViewItem it in _list.Items)
            {
                var p = it.Tag as Dictionary<string, object>;
                if (p == null) continue;
                bool ok = p.ContainsKey("ok") && p["ok"] is bool && (bool)p["ok"];
                if (!ok) { it.Checked = true; n++; }
            }
            AppendLog(n == 0 ? "没有缺失项。" : "已勾选 " + n + " 个待安装组件。");
            UpdateInstallButton();
        }

        /// <summary>安全回到 UI 线程：窗口已关闭/销毁时静默丢弃，避免 ObjectDisposedException。</summary>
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
                _list.Items.Add(new ListViewItem(new[]
                {
                    "Python", "✗ 缺失", "-", "3.10 ~ 3.12", "未找到 Python，无法继续",
                }));
                _lblStatus.Text = "未找到 Python，请先安装 Python 3.10 ~ 3.12。";
                _lblStatus.ForeColor = Ui.Danger;
                _btnInstall.Enabled = false;
                SetBusy(false);
                AppendLog("未检测到 Python。请到 https://www.python.org/downloads/ 安装 3.10~3.12，");
                AppendLog("安装时务必勾选 “Add Python to PATH”，装完点「重新检查」。");
            });
        }

        private void ShowError(string msg)
        {
            UiInvoke(() =>
            {
                _lblStatus.Text = "检查失败：" + msg;
                _lblStatus.ForeColor = Ui.Danger;
                SetBusy(false);
                AppendLog("检查失败：" + msg);
            });
        }

        // ============================================================
        // 一键安装
        // ============================================================

        /// <summary>文件名是否为合法 wheel：至少 "名称-版本-py-abl-plat.whl" 五段，
        /// 且不含空格括号（浏览器重复下载会生成 "xxx (1).whl"）。</summary>
        private static bool IsValidWheel(string path)
        {
            var n = Path.GetFileName(path);
            if (!n.EndsWith(".whl", StringComparison.OrdinalIgnoreCase)) return false;
            if (n.IndexOfAny(new[] { ' ', '(', ')' }) >= 0) return false;
            int dashes = 0;
            foreach (var c in n) if (c == '-') dashes++;
            return dashes >= 4;
        }

        /// <summary>只安装拖入的 wheel 文件：--no-index 完全不联网。</summary>
        private void InstallDropped()
        {
            if (_busy) return;
            var files = _droppedWheels.Where(File.Exists).ToList();
            // 浏览器重复下载会生成 "xxx (1).whl"，pip 解析不了会把整批一起判失败，
            // 所以必须在传给 pip 之前剔掉，不能等它报错。
            var bad = files.Where(f => !IsValidWheel(f)).ToList();
            files = files.Where(IsValidWheel).ToList();
            foreach (var f in bad)
                AppendLog("已忽略非法文件名：" + Path.GetFileName(f)
                          + "（浏览器重复下载产生的副本，删掉或重命名成不带空格括号的名字）");
            if (files.Count == 0)
            {
                AppendLog("还没有拖入任何 .whl 文件，请从浏览器下载后拖进上面的虚线框。");
                SetStatus("请先拖入安装包");
                return;
            }

            string venvPy = Path.Combine(TrainerForm.AppRoot, VenvRel);
            if (!File.Exists(venvPy))
            {
                AppendLog("未找到 " + venvPy + "，请先安装 Python。");
                return;
            }

            var sb = new StringBuilder();
            sb.Append("-m pip install --no-index --disable-pip-version-check");
            foreach (var dir in files.Select(f => Path.GetDirectoryName(f)).Distinct())
                sb.Append(" --find-links \"").Append(dir).Append("\"");
            foreach (var f in files)
                sb.Append(" \"").Append(f).Append("\"");

            SetBusy(true);
            SetStatus("正在从本地文件安装（不联网）…");
            Task.Run(() =>
            {
                try
                {
                    AppendLog("========== 从本地文件安装 " + files.Count + " 个包 ==========");
                    RunCmd(venvPy, sb.ToString());
                    AppendLog("========== 本地安装完成 ==========");
                }
                catch (Exception ex)
                {
                    AppendLog("安装失败：" + ex.Message);
                    AppendLog("这是离线安装：清单里的包缺一个都装不上（--no-index 不联网）。");
                    AppendLog("点「下载清单」看还剩哪些是红色的「未下载」，补齐后重新拖入。");
                }
                UiInvoke(() => { SetBusy(false); StartCheck(); });
            });
        }

        /// <summary>解析全部依赖链，生成带直链的 HTML 清单并用浏览器打开。</summary>
        private void GenerateWheelList()
        {
            if (_busy) return;
            string venvPy = Path.Combine(TrainerForm.AppRoot, VenvRel);
            if (!File.Exists(venvPy))
            {
                AppendLog("未找到 .venv，请先安装 Python。");
                return;
            }
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            if (!File.Exists(script))
            {
                AppendLog("未找到 env_check.py：" + script);
                return;
            }

            // 把已拖入文件所在的目录也交给脚本，好让它核对"哪些已经下好了"
            var sbArgs = new StringBuilder("\"" + script + "\" --wheel-list");
            foreach (var dir in _droppedWheels.Select(Path.GetDirectoryName)
                                            .Where(d => !string.IsNullOrEmpty(d))
                                            .Distinct())
                sbArgs.Append(" --extra-dir \"").Append(dir).Append("\"");
            string listArgs = sbArgs.ToString();

            SetBusy(true);
            SetStatus("正在核对下载情况（约 15 秒）…");
            AppendLog("正在读取镜像版本信息，并核对本机已下载的安装包，请稍候…");
            Task.Run(() =>
            {
                string html = null;
                try
                {
                    string o = RunCaptureStream(venvPy, listArgs, 600000);
                    foreach (var line in (o ?? "").Split('\n'))
                    {
                        string t = line.Trim();
                        if (t.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) html = t;
                    }
                }
                catch (Exception ex) { AppendLog("解析失败：" + ex.Message); }

                if (html != null && File.Exists(html))
                {
                    AppendLog("清单已生成，正在用浏览器打开（状态列会标出哪些已下载）。");
                    AppendLog("把「未下载」的全部下完，再拖进虚线框点「安装拖入文件」。");
                    try { Process.Start(new ProcessStartInfo(html) { UseShellExecute = true }); }
                    catch (Exception ex) { AppendLog("打开浏览器失败：" + ex.Message + "，路径：" + html); }
                }
                else AppendLog("清单生成失败，请确认网络后重试。");
                UiInvoke(() => SetBusy(false));
            });
        }

        private void StartInstall()
        {
            if (_busy || _pyExe == null) return;
            SetBusy(true);
            _log.Clear();
            _lblStatus.Text = "正在安装，请勿关闭窗口…";
            _lblStatus.ForeColor = Ui.Muted;

            string py = _pyExe;
            string pre = _pyPre;
            string root = TrainerForm.AppRoot;
            string venvDir = Path.Combine(root, ".venv");
            string venvPy = Path.Combine(root, VenvRel);
            bool hasNv = _last != null && GpuCount(_last) > 0;
            bool cuda = _last != null && _last.ContainsKey("torch_cuda")
                        && _last["torch_cuda"] is bool && (bool)_last["torch_cuda"];

            // 只装用户勾选的项
            var tasks = new List<Dictionary<string, object>>();
            foreach (ListViewItem it in _list.CheckedItems)
            {
                var pkg = it.Tag as Dictionary<string, object>;
                if (pkg != null) tasks.Add(pkg);
            }
            if (tasks.Count == 0)
            {
                AppendLog("请先勾选要安装的组件。");
                SetBusy(false);
                return;
            }

            Thread t = new Thread(() =>
            {
                bool torchDone = false;
                try
                {
                    // 前置：虚拟环境（只有不存在时才建）
                    if (!File.Exists(venvPy))
                    {
                        AppendLog("准备：创建虚拟环境 .venv …");
                        RunCmd(py, pre + " -m venv \"" + venvDir + "\"");
                        if (!File.Exists(venvPy)) throw new Exception("虚拟环境创建失败");
                        AppendLog("虚拟环境创建完成。");
                        AppendLog("准备：升级 pip …");
                        // 只走国内镜像；失败就跳过，绝不回退到官方源
                        try { RunCmd(venvPy, "-m pip install -U pip -i " + MirrorPyPI); }
                        catch { AppendLog("  pip 升级失败，跳过（不影响后续安装）。"); }
                    }

                    int idx = 0;
                    foreach (var pkg in tasks)
                    {
                        idx++;
                        string module = S(pkg, "module");
                        string dist = S(pkg, "dist");
                        string rec = S(pkg, "recommend");
                        string head = "【" + idx + "/" + tasks.Count + "】";

                        // torch 与 torchvision 必须一起装，且按显卡选 CPU / CUDA
                        if (module == "torch" || module == "torchvision")
                        {
                            if (torchDone)
                            {
                                AppendLog(head + dist + " 已随 torch 一并安装，跳过。");
                                continue;
                            }
                            torchDone = true;
                            // 只要机器有 N 卡就装 CUDA 版：即使当前 is_available()==true，
                            // 也可能是 cu116 这类不含新架构的旧版本（40 系需 cu118+）
                            string tag = GetPyTag(venvPy);
                            string lTorch = FindWheel("torch", tag);
                            string lTv = FindWheel("torchvision", tag);

                            if (hasNv)
                            {
                                if (lTorch == null)
                                {
                                    // 内置 HTTP 下载器在公司网络下比浏览器慢一个量级，一律交给浏览器
                                    AppendLog(head + "本地没有 torch，改用浏览器从国内镜像下载…");
                                    OpenUrl(TorchWheelUrl("torch", tag), "torch");
                                    AppendLog("  下载完成后把 .whl 拖进本窗口，再点一次安装即可（安装不联网）。");
                                    continue;
                                }
                                AppendLog(head + "发现已下载的 torch：" + Path.GetFileName(lTorch));
                                AppendLog("  直接用本地文件安装（不联网）…");
                                RunCmd(venvPy, "-m pip install \"" + lTorch + "\"");

                                if (lTv != null)
                                {
                                    AppendLog("  安装 torchvision…");
                                    RunCmd(venvPy, "-m pip install \"" + lTv + "\"");
                                }
                                else
                                {
                                    AppendLog("  本地没有 torchvision，改用浏览器从国内镜像下载…");
                                    OpenUrl(TorchWheelUrl("torchvision", tag), "torchvision");
                                    AppendLog("  下载完成后把 .whl 拖进本窗口，再点一次安装即可。");
                                }
                            }
                            else
                            {
                                // CPU 版没有 cu126 直链，从阿里云 PyPI 解析适配当前 Python 的 wheel
                                AppendLog(head + "torch + torchvision（CPU 版）…");
                                if (lTorch == null)
                                {
                                    AppendLog("  本地没有 torch，改用浏览器从国内镜像下载…");
                                    OpenUrl(ResolveWheelUrl("torch") ?? MirrorPyPI + "torch/", "torch");
                                    AppendLog("  下载完成后把 .whl 拖进本窗口，再点一次安装即可。");
                                    continue;
                                }
                                RunCmd(venvPy, "-m pip install \"" + lTorch + "\"");
                                if (lTv != null) RunCmd(venvPy, "-m pip install \"" + lTv + "\"");
                                else
                                {
                                    AppendLog("  本地没有 torchvision，改用浏览器从国内镜像下载…");
                                    OpenUrl(ResolveWheelUrl("torchvision") ?? MirrorPyPI + "torchvision/", "torchvision");
                                    AppendLog("  下载完成后把 .whl 拖进本窗口，再点一次安装即可。");
                                }
                            }
                            continue;
                        }

                        AppendLog(head + dist + "（" + rec + "）…");
                        string lw = FindWheel(dist, null);
                        if (lw != null)
                        {
                            AppendLog("  发现已下载：" + Path.GetFileName(lw) + "，用本地文件安装（不联网）…");
                            try { RunCmd(venvPy, "-m pip install \"" + lw + "\""); continue; }
                            catch { AppendLog("  本地安装失败，改为用浏览器重新下载…"); }
                        }
                        // 没有本地安装包就交给浏览器：pip 联网在公司网络下慢且没有进度，
                        // 而且必须锁死在国内镜像，不再回退官方源。
                        AppendLog("  本地没有安装包，改用浏览器从国内镜像下载…");
                        OpenUrl(ResolveWheelUrl(dist) ?? MirrorPyPI + dist + "/", dist);
                        AppendLog("  下载完成后把 .whl 拖进本窗口，再点一次安装即可。");
                    }

                    if (_closing) return;
                    AppendLog("所选组件安装完成，重新检查…");
                    _busy = false;
                    // StartCheck 会操作控件与 Timer，必须回到 UI 线程执行
                    UiInvoke(StartCheck);
                }
                catch (Exception ex)
                {
                    AppendLog("安装中断：" + ex.Message);
                    if (_closing) return;
                    UiInvoke(() =>
                    {
                        _lblStatus.Text = "安装失败：" + ex.Message;
                        _lblStatus.ForeColor = Ui.Danger;
                        SetBusy(false);
                    });
                }
            }) { IsBackground = true };
            t.Start();
        }

        /// <summary>取当前解释器的 wheel 标签，如 cp39 / cp311。</summary>
        private string GetPyTag(string venvPy)
        {
            try
            {
                string o = RunCapture(venvPy,
                    "-c \"import sys;print('cp%d%d' % (sys.version_info[0], sys.version_info[1]))\"",
                    30000);
                string t = (o ?? "").Trim();
                if (t.StartsWith("cp")) return t;
            }
            catch { }
            return "cp39";
        }

        /// <summary>
        /// 在常见目录里找用户用浏览器下载好的 wheel，找到就不必再联网下载。
        /// </summary>
        private static string FindLocalWheel(string dist, string tag)
        {
            string[] dirs =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Path.Combine(TrainerForm.AppRoot, "wheels"),
                TrainerForm.AppRoot,
            };
            // wheel 文件名把 - 换成 _（opencv-python → opencv_python-*.whl），两种都要找
            string[] pats = { dist + "-*.whl", dist.Replace('-', '_') + "-*.whl" };
            foreach (var d in dirs)
            {
                try
                {
                    if (!Directory.Exists(d)) continue;
                    foreach (var pat in pats)
                    {
                        foreach (var f in Directory.GetFiles(d, pat))
                        {
                            string name = Path.GetFileName(f);
                            if (tag != null && !name.Contains(tag) && !name.Contains("none-any")) continue;
                            return f;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>拖入 .whl 时给出"复制"光标，其他文件不接收。</summary>
        private void DropDragEnter(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Any(f => f.EndsWith(".whl", StringComparison.OrdinalIgnoreCase)))
                e.Effect = DragDropEffects.Copy;
        }

        private void DropDragDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null) return;

            int added = 0;
            foreach (var f in files)
            {
                if (!f.EndsWith(".whl", StringComparison.OrdinalIgnoreCase)) continue;
                if (_droppedWheels.Contains(f)) continue;
                _droppedWheels.Add(f);
                added++;
            }
            if (added == 0) return;

            var names = _droppedWheels.Select(Path.GetFileName).ToList();
            string preview = string.Join("、", names.Take(2));
            if (names.Count > 2) preview += " 等 " + names.Count + " 个";
            _lblDrop.Text = "已载入：" + preview + "   （点「安装拖入文件」直接安装，不联网）";
            _lblDrop.ForeColor = Ui.Accent;
            _btnInstallDropped.Enabled = !_busy;
            AppendLog("已载入本地安装包 " + added + " 个，点「安装拖入文件」即可安装。");
        }

        /// <summary>优先用拖入的 wheel，其次扫描常见下载目录。</summary>
        private string FindWheel(string dist, string tag)
        {
            string under = dist.Replace('-', '_');
            foreach (var f in _droppedWheels)
            {
                try
                {
                    string name = Path.GetFileName(f);
                    if (!name.StartsWith(dist + "-", StringComparison.OrdinalIgnoreCase) &&
                        !name.StartsWith(under + "-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (tag != null && !name.Contains(tag) && !name.Contains("none-any")) continue;
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
            return FindLocalWheel(dist, tag);
        }

        /// <summary>torch / torchvision 在阿里云 pytorch 镜像上的固定直链（国内源，交给浏览器下载）。</summary>
        private static string TorchWheelUrl(string pkg, string tag)
        {
            string ver = pkg == "torch" ? "2.8.0" : "0.23.0";
            return MirrorTorch + pkg + "-" + ver + "%2Bcu126-" + tag + "-" + tag + "-win_amd64.whl";
        }

        /// <summary>问 env_check.py 拿某个包适配当前 Python 的国内镜像 wheel 直链；失败返回 null。</summary>
        private string ResolveWheelUrl(string dist)
        {
            string venvPy = Path.Combine(TrainerForm.AppRoot, VenvRel);
            string script = Path.Combine(TrainerForm.AppRoot, "env_check.py");
            if (!File.Exists(venvPy) || !File.Exists(script)) return null;
            try
            {
                string o = RunCaptureStream(venvPy, "\"" + script + "\" --wheel-url " + dist, 300000);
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

        private void RunCmd(string exe, string args)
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
                AppEnv.ApplyPythonLaunch(psi, exe);
                var p = new Process { StartInfo = psi };
                int lines = 0;
                p.OutputDataReceived += (s, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    Interlocked.Increment(ref lines);
                    AppendLog("  " + e.Data);
                    StageFromPip(e.Data);
                };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    Interlocked.Increment(ref lines);
                    AppendLog("  " + e.Data);
                    StageFromPip(e.Data);
                };
                _proc = p;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                if (p.ExitCode == 0) return;

                // 子进程一个字符都没输出就退出了，通常是安全软件瞬时拦截 / 进程创建被拒绝，
                // 不是 pip 本身的报错（pip 出错一定会打印原因），稍等后自动重试。
                if (lines == 0 && attempt < 3)
                {
                    Dbg("RunCmd 第 " + attempt + " 次启动即退 exit=" + p.ExitCode + " args=" + args);
                    AppendLog("  （子进程未产生任何输出，退出码 " + p.ExitCode + "，可能被杀毒/安全软件瞬时拦截，自动重试 " + attempt + "/2 …）");
                    Thread.Sleep(700);
                    continue;
                }
                throw new Exception(exe + " 退出码 " + p.ExitCode + ExitHint(p.ExitCode));
            }
        }

        private static string ExitHint(int code)
        {
            if (code == 5) return "（拒绝访问：多为安全软件拦截子进程或文件被占用，重试或把程序目录加入信任区）";
            return "";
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
        // 工具
        // ============================================================

        private void LocatePython()
        {
            _pyExe = null;
            _pyPre = "";
            string venv = Path.Combine(TrainerForm.AppRoot, VenvRel);
            if (File.Exists(venv)) { _pyExe = venv; return; }

            var candidates = new[]
            {
                new[] { "py", "-3" },
                new[] { "python", "" },
                new[] { "python3", "" },
            };
            foreach (var c in candidates)
            {
                if (CanRun(c[0], c[1]))
                {
                    _pyExe = c[0];
                    _pyPre = c[1];
                    return;
                }
            }
        }

        private static bool CanRun(string exe, string pre)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, pre + " -c \"import sys;print(sys.version_info[0])\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                AppEnv.ApplyPythonLaunch(psi, exe);
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(6000);
                    return p.HasExited && p.ExitCode == 0 && o.Trim().StartsWith("3");
                }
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
                Dbg("RunCapture 第 " + attempt + " 次启动即退 exit=" + code + " exe=" + exe + " args=" + args);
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
            AppEnv.ApplyPythonLaunch(psi, exe);
            using (var p = Process.Start(psi))
            {
                var sb = new StringBuilder();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    throw new Exception("检查超时（" + (timeoutMs / 1000) + " 秒）");
                }
                p.WaitForExit();   // 等异步输出回调把剩下的行读完
                try { exitCode = p.ExitCode; } catch { }
                return sb.ToString();
            }
        }

        /// <summary>和 RunCapture 相同，但把子进程输出实时写进日志区，长任务不会看起来像卡死。</summary>
        private string RunCaptureStream(string exe, string args, int timeoutMs)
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
            AppEnv.ApplyPythonLaunch(psi, exe);
            using (var p = Process.Start(psi))
            {
                var sb = new StringBuilder();
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    sb.AppendLine(e.Data);
                    if (!e.Data.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                        AppendLog("  " + e.Data);
                };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data != null) AppendLog("  " + e.Data);
                };
                _proc = p;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    KillProc();
                    throw new Exception("读取超时（" + (timeoutMs / 1000) + " 秒）");
                }
                p.WaitForExit();
                return sb.ToString();
            }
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

        /// <summary>版本比较：8.0.169 &lt; 8.4 → true。无法解析时返回 false（不误判）。</summary>
        private static bool VersionLess(string v, string target)
        {
            Version a = ParseVer(v), b = ParseVer(target);
            return a != null && b != null && a < b;
        }

        private static Version ParseVer(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(v, @"\d+(\.\d+){0,3}");
            if (!m.Success) return null;
            string s = m.Value;
            // Version 至少要两段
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
                _btnInstall.Enabled = false;
                _btnDownload.Enabled = false;
            }
            else
            {
                _btnDownload.Enabled = SelectedDownloadable();
            }
            if (_btnInstallDropped != null) _btnInstallDropped.Enabled = !busy && _droppedWheels.Count > 0;
            if (_btnWheelList != null) _btnWheelList.Enabled = !busy;

            _bar.Visible = busy;
            if (busy)
            {
                _bar.Style = ProgressBarStyle.Marquee;   // 默认不确定动画，下载时切为Continuous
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

        /// <summary>从 pip 输出里提取当前动作，让用户知道程序在动。</summary>
        private void StageFromPip(string line)
        {
            string t = line.Trim();
            if (t.StartsWith("Collecting "))
            {
                SetStatus("正在准备 " + ShortPkg(t.Substring(11)));
            }
            else if (t.StartsWith("Downloading "))
            {
                SetStatus("正在下载 " + ShortPkg(t.Substring(12)) + "（pip 不显示百分比，请稍候）");
            }
            else if (t.StartsWith("Installing collected"))
            {
                SetStatus("正在解压安装（此步较慢，别关窗口）…");
            }
            else if (t.StartsWith("Successfully installed"))
            {
                SetStatus("安装完成，继续下一项…");
            }
        }

        private static string ShortPkg(string s)
        {
            s = s.Trim();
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
                if (_proc != null && !_proc.HasExited)
                {
                    // 杀进程树：pip 会有子进程，只 Kill 父进程会残留并锁住 .venv
                    using (var k = Process.Start(new ProcessStartInfo(
                        "taskkill", "/PID " + _proc.Id + " /T /F")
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

        /// <summary>静默探测：是否缺少必需组件（含"完全没有 Python"）。</summary>
        public static bool MissingRequired()
        {
            try
            {
                string root = TrainerForm.AppRoot;
                string venv = Path.Combine(root, VenvRel);
                string exe = null, pre = "";

                if (File.Exists(venv)) exe = venv;
                else
                {
                    var cands = new[] { new[] { "py", "-3" }, new[] { "python", "" }, new[] { "python3", "" } };
                    foreach (var c in cands)
                        if (CanRun(c[0], c[1])) { exe = c[0]; pre = c[1]; break; }
                }
                if (exe == null) return true;

                string script = Path.Combine(root, "env_check.py");
                if (!File.Exists(script)) return true;

                string output = RunCapture(exe, pre + " -X utf8 \"" + script + "\"", 180000);
                string line = LastJsonLine(output);
                if (line == null) return true;

                var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(line);
                var pkgs = r.ContainsKey("packages") ? TrainerForm.AsList(r["packages"]) : null;
                if (pkgs == null) return true;
                foreach (var o in pkgs)
                {
                    var p = o as Dictionary<string, object>;
                    if (p == null) continue;
                    bool ok = p.ContainsKey("ok") && p["ok"] is bool && (bool)p["ok"];
                    bool req = p.ContainsKey("required") && p["required"] is bool && (bool)p["required"];
                    if (req && !ok) return true;
                }
                // 用系统 Python（还没建 .venv）也算需要引导
                return !File.Exists(venv);
            }
            catch { return true; }
        }
    }
}
