using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace OpenCodeTaskGuard
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int cmd);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    }

    internal static class GuardOptions
    {
        public static GuardSettings Parse(string[] args, out bool help)
        {
            help = false;
            GuardSettings s = new GuardSettings();
            bool actionSpecified = false;
            bool actionInvalid = false;
            FinalAction cliAction = FinalAction.Shutdown;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                string key = a;
                string val = null;
                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    int eq = a.IndexOf('=');
                    if (eq > 0)
                    {
                        key = a.Substring(0, eq);
                        val = a.Substring(eq + 1);
                    }
                }

                if (key == "--help" || key == "-h" || key == "/?")
                {
                    help = true;
                }
                else if (key == "--dry-run")
                {
                    s.DryRun = true;
                }
                else if (key == "--after-reboot-shutdown")
                {
                    s.AfterRebootShutdown = true;
                }
                else if (key == "--fixture" || key == "--confirm" || key == "--countdown" || key == "--interval" ||
                         key == "--outage" || key == "--log-dir" || key == "--shutdown-program" || key == "--exit-after" ||
                         key == "--action" || key == "--config" || key == "--resume-delay" || key == "--runonce-file" ||
                         key == "--stop-service-program" || key == "--lock-test-file" || key == "--task-control-program")
                {
                    if (val == null && i + 1 < args.Length) val = args[++i];
                    if (val == null) continue;
                    if (key == "--fixture") s.Fixture = val;
                    else if (key == "--log-dir") s.LogDir = val;
                    else if (key == "--shutdown-program") s.ShutdownProgram = val;
                    else if (key == "--confirm") s.EmptyConfirmSeconds = ParseDouble(val, s.EmptyConfirmSeconds);
                    else if (key == "--countdown") s.CountdownSeconds = ParseDouble(val, s.CountdownSeconds);
                    else if (key == "--interval") s.PollIntervalSeconds = ParseDouble(val, s.PollIntervalSeconds);
                    else if (key == "--outage") s.OutageGraceSeconds = ParseDouble(val, s.OutageGraceSeconds);
                    else if (key == "--exit-after") s.AutoExitSeconds = ParseDouble(val, s.AutoExitSeconds);
                    else if (key == "--config") s.ConfigPath = val;
                    else if (key == "--resume-delay") s.ResumeDelaySeconds = ParseDouble(val, s.ResumeDelaySeconds);
                    else if (key == "--runonce-file") s.RunOnceFile = val;
                    else if (key == "--stop-service-program") s.StopServiceProgram = val;
                    else if (key == "--task-control-program") s.TaskControlProgram = val;
                    else if (key == "--lock-test-file") s.LockTestFile = val;
                    else if (key == "--action")
                    {
                        actionSpecified = true;
                        FinalAction parsed;
                        if (FinalActions.TryParse(val, out parsed))
                        {
                            cliAction = parsed;
                            actionInvalid = false;
                        }
                        else
                        {
                            actionInvalid = true;
                            s.ConfigError = "命令行 --action 参数无效（" + val + "），已使用默认值 shutdown";
                        }
                    }
                }
            }

            if (s.PollIntervalSeconds < 0.1) s.PollIntervalSeconds = 0.1;
            if (s.EmptyConfirmSeconds < 0) s.EmptyConfirmSeconds = 0;
            if (s.CountdownSeconds < 0.2) s.CountdownSeconds = 0.2;
            if (s.OutageGraceSeconds < 0.5) s.OutageGraceSeconds = 0.5;
            if (s.ResumeDelaySeconds < 0.2) s.ResumeDelaySeconds = 0.2;
            if (s.AutoExitSeconds < 0) s.AutoExitSeconds = 0;

            s.ConfigPath = GuardConfigStore.ResolvePath(s.ConfigPath);
            if (s.AfterRebootShutdown)
            {
                s.Action = FinalAction.Shutdown;
            }
            else if (actionSpecified)
            {
                s.Action = actionInvalid ? FinalAction.Shutdown : cliAction;
            }
            else
            {
                GuardConfigStore.Load(s.ConfigPath, s);
            }
            return s;
        }

        private static double ParseDouble(string s, double fallback)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        public static string HelpText()
        {
            return "OpenCode 任务守卫 v2.0\n\n" +
                   "自动识别正在运行的 OpenCode 会话与后台作业，持续监测；\n" +
                   "全部结束后，确认 6 秒无新任务 → 15 秒倒计时 → 执行所选最终动作。\n" +
                   "可选最终动作：关机 / 重启 / 重启后关机（下次登录后自动关机）/ 锁屏。\n\n" +
                   "参数：\n" +
                   "  --action=shutdown|restart|restart-then-shutdown|lock  本次最终动作（默认读取配置文件）\n" +
                   "  --config=文件       配置文件路径（默认 %LOCALAPPDATA%\\OpenCodeTaskGuard\\config.json）\n" +
                   "  --dry-run           试运行：只监测和记录日志，不真正执行最终动作\n" +
                   "  --interval=秒       刷新间隔（默认 2）\n" +
                   "  --confirm=秒        无任务确认时长（默认 6）\n" +
                   "  --countdown=秒      最终动作倒计时时长（默认 15）\n" +
                   "  --outage=秒         服务离线多久后视为无任务（默认 30）\n" +
                   "  --log-dir=目录      日志目录（默认 %LOCALAPPDATA%\\OpenCodeTaskGuard）\n" +
                   "  --help              显示本帮助\n";
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool help;
            GuardSettings settings = GuardOptions.Parse(args, out help);
            if (help)
            {
                MessageBox.Show(GuardOptions.HelpText(), "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Mutex mutex = null;
            bool createdNew = false;
            if (!settings.AfterRebootShutdown)
            {
                mutex = new Mutex(true, "Local\\OpenCodeTaskGuard.SingleInstance", out createdNew);
                if (!createdNew)
                {
                    IntPtr h = NativeMethods.FindWindow(null, "OpenCode 任务守卫");
                    if (h != IntPtr.Zero)
                    {
                        NativeMethods.ShowWindow(h, 9);
                        NativeMethods.SetForegroundWindow(h);
                    }
                    else
                    {
                        MessageBox.Show("OpenCode 任务守卫已经在运行，请查看任务栏。", "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    mutex.Dispose();
                    return 0;
                }
            }

            try
            {
                try { NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
                catch { try { NativeMethods.SetProcessDPIAware(); } catch { } }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new GuardForm(settings));
            }
            catch (Exception ex)
            {
                try
                {
                    GuardLog log = new GuardLog(settings.LogDir);
                    log.Write("未处理异常: " + ex.ToString());
                }
                catch { }
                MessageBox.Show("OpenCode 任务守卫遇到错误：\n" + ex.Message, "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally
            {
                if (mutex != null)
                {
                    try { if (createdNew) mutex.ReleaseMutex(); } catch { }
                    try { mutex.Dispose(); } catch { }
                }
            }
            return 0;
        }
    }

    public class GuardForm : Form
    {
        private const int LogicalW = 880;
        private const int LogicalH = 680;
        private const string AppVersion = "2.0";

        // Palette
        private static readonly Color ColBgTop = Color.FromArgb(9, 17, 32);
        private static readonly Color ColBgBottom = Color.FromArgb(12, 23, 42);
        private static readonly Color ColText = Color.FromArgb(241, 245, 249);
        private static readonly Color ColSub = Color.FromArgb(167, 184, 207);
        private static readonly Color ColMuted = Color.FromArgb(112, 134, 163);
        private static readonly Color ColCyan = Color.FromArgb(56, 189, 248);
        private static readonly Color ColLightCyan = Color.FromArgb(125, 211, 252);
        private static readonly Color ColGreen = Color.FromArgb(52, 211, 153);
        private static readonly Color ColAmber = Color.FromArgb(251, 191, 36);
        private static readonly Color ColRed = Color.FromArgb(248, 113, 113);
        private static readonly Color ColViolet = Color.FromArgb(167, 139, 250);

        private static readonly StringFormat FmtLC;
        private static readonly StringFormat FmtRC;
        private static readonly StringFormat FmtCC;
        private static readonly StringFormat FmtWrapLeft;
        private static readonly StringFormat FmtWrapCenter;
        private static readonly StringFormat FmtSeg;

        static GuardForm()
        {
            FmtLC = CloneFormat(StringFormat.GenericDefault);
            FmtLC.FormatFlags = StringFormatFlags.NoWrap;
            FmtLC.Alignment = StringAlignment.Near;
            FmtLC.LineAlignment = StringAlignment.Center;
            FmtLC.Trimming = StringTrimming.EllipsisCharacter;

            FmtRC = CloneFormat(StringFormat.GenericDefault);
            FmtRC.FormatFlags = StringFormatFlags.NoWrap;
            FmtRC.Alignment = StringAlignment.Far;
            FmtRC.LineAlignment = StringAlignment.Center;
            FmtRC.Trimming = StringTrimming.EllipsisCharacter;

            FmtCC = CloneFormat(StringFormat.GenericDefault);
            FmtCC.FormatFlags = StringFormatFlags.NoWrap;
            FmtCC.Alignment = StringAlignment.Center;
            FmtCC.LineAlignment = StringAlignment.Center;
            FmtCC.Trimming = StringTrimming.EllipsisCharacter;

            FmtWrapLeft = CloneFormat(StringFormat.GenericDefault);
            FmtWrapLeft.FormatFlags = 0;
            FmtWrapLeft.Alignment = StringAlignment.Near;
            FmtWrapLeft.LineAlignment = StringAlignment.Near;
            FmtWrapLeft.Trimming = StringTrimming.EllipsisCharacter;

            FmtWrapCenter = CloneFormat(StringFormat.GenericDefault);
            FmtWrapCenter.FormatFlags = 0;
            FmtWrapCenter.Alignment = StringAlignment.Center;
            FmtWrapCenter.LineAlignment = StringAlignment.Near;
            FmtWrapCenter.Trimming = StringTrimming.EllipsisCharacter;

            FmtSeg = CloneFormat(StringFormat.GenericTypographic);
            FmtSeg.FormatFlags = StringFormatFlags.NoWrap;
            FmtSeg.Alignment = StringAlignment.Near;
            FmtSeg.LineAlignment = StringAlignment.Center;
            FmtSeg.Trimming = StringTrimming.None;
        }

        private static StringFormat CloneFormat(StringFormat src)
        {
            StringFormat f = (StringFormat)src.Clone();
            f.HotkeyPrefix = HotkeyPrefix.None;
            return f;
        }

        private readonly GuardSettings _settings;
        private readonly GuardLog _log;
        private readonly GuardEngine _engine;
        private readonly IPollProvider _provider;

        private FontFamily _family;
        private Font _fTitlebar, _fTiny, _fSmall, _fBody, _fH2, _fHeroLabel, _fHeroTitle, _fHeroSub;
        private Font _fMetric, _fMetricLabel, _fCardTitle, _fCardDetail, _fBadge, _fLive, _fEmptyTitle, _fEmptySub, _fButton, _fAction, _fStop;
        private Icon _appIcon;

        private Thread _pollThread;
        private readonly ManualResetEvent _wake = new ManualResetEvent(false);
        private volatile bool _closing;
        private System.Windows.Forms.Timer _timer;
        private float _scale = 1f;
        private string _hover = "";
        private bool _allowClose;
        private float _scroll;
        private bool _draggingScroll;
        private float _dragStartMouseY;
        private float _dragStartScroll;
        private float _dragRangeDip = 1f;
        private float _dragMaxScroll = 1f;
        private DateTime? _autoExitAtUtc;
        private bool _started;
        private volatile bool _stopBusy;
        private volatile string _taskStopBusyId = null;

        public GuardForm(GuardSettings settings)
        {
            _settings = settings;
            if (settings.AfterRebootShutdown) settings.Action = FinalAction.Shutdown;
            _log = new GuardLog(settings.LogDir);
            _engine = new GuardEngine(settings, _log);
            if (!settings.AfterRebootShutdown)
            {
                _provider = string.IsNullOrEmpty(settings.Fixture)
                    ? (IPollProvider)new OpenCodeClient()
                    : (IPollProvider)new FixtureProvider(settings.Fixture);
            }

            InitFonts();
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            UpdateStyles();
            Text = "OpenCode 任务守卫";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            MaximizeBox = false;
            MinimizeBox = true;
            BackColor = ColBgTop;
            KeyPreview = true;
            DoubleBuffered = true;

            try
            {
                _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (_appIcon != null) Icon = _appIcon;
            }
            catch { }

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 125;
            _timer.Tick += Timer_Tick;
        }

        private void InitFonts()
        {
            string[] wanted = new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" };
            foreach (string name in wanted)
            {
                try
                {
                    FontFamily f = new FontFamily(name);
                    _family = f;
                    break;
                }
                catch { }
            }
            if (_family == null) _family = FontFamily.GenericSansSerif;

            _fTitlebar = MakeFont(10f, FontStyle.Bold);
            _fTiny = MakeFont(7.6f, FontStyle.Regular);
            _fSmall = MakeFont(8.1f, FontStyle.Regular);
            _fBody = MakeFont(9f, FontStyle.Regular);
            _fH2 = MakeFont(10.6f, FontStyle.Bold);
            _fHeroLabel = MakeFont(8.1f, FontStyle.Regular);
            _fHeroTitle = MakeFont(19f, FontStyle.Bold);
            _fHeroSub = MakeFont(9f, FontStyle.Regular);
            _fMetric = MakeFont(33f, FontStyle.Bold);
            _fMetricLabel = MakeFont(8.1f, FontStyle.Regular);
            _fCardTitle = MakeFont(10.2f, FontStyle.Bold);
            _fCardDetail = MakeFont(8.1f, FontStyle.Regular);
            _fBadge = MakeFont(7.5f, FontStyle.Bold);
            _fLive = MakeFont(7.7f, FontStyle.Bold);
            _fEmptyTitle = MakeFont(11.6f, FontStyle.Bold);
            _fEmptySub = MakeFont(8.8f, FontStyle.Regular);
            _fButton = MakeFont(9f, FontStyle.Bold);
            _fAction = MakeFont(8.7f, FontStyle.Bold);
            _fStop = MakeFont(8.4f, FontStyle.Bold);
        }

        private Font MakeFont(float size, FontStyle style)
        {
            return new Font(_family, size, style, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            Font[] fonts = new Font[] { _fTitlebar, _fTiny, _fSmall, _fBody, _fH2, _fHeroLabel, _fHeroTitle, _fHeroSub,
                _fMetric, _fMetricLabel, _fCardTitle, _fCardDetail, _fBadge, _fLive, _fEmptyTitle, _fEmptySub, _fButton, _fAction, _fStop };
            foreach (Font f in fonts)
            {
                try { if (f != null) f.Dispose(); } catch { }
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 2; // DWMWCP_ROUND
                NativeMethods.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
            }
            catch { }
            try
            {
                int dark = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            using (Graphics g = CreateGraphics())
                _scale = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(LogicalW * _scale), (int)Math.Round(LogicalH * _scale));
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _started = true;
            _log.Write("==== OpenCode 任务守卫 v" + AppVersion + " 启动" +
                       (_settings.AfterRebootShutdown ? " [重启后收尾]" : "") +
                       (_settings.DryRun ? " [DRY-RUN 试运行]" : "") + " ====");
            if (!string.IsNullOrEmpty(_settings.ConfigError)) _log.Write("配置警告: " + _settings.ConfigError);

            if (_settings.AfterRebootShutdown)
            {
                _log.Write("配置: 重启后收尾模式，将在 " + FmtNum(_settings.ResumeDelaySeconds) + " 秒后执行关机（可取消）");
                if (_settings.AutoExitSeconds > 0) _autoExitAtUtc = DateTime.UtcNow.AddSeconds(_settings.AutoExitSeconds);
                _engine.BeginPostRebootShutdown(DateTime.UtcNow, _settings.ResumeDelaySeconds);
            }
            else
            {
                _log.Write("配置: 轮询 " + FmtNum(_settings.PollIntervalSeconds) + "s，无任务确认 " + FmtNum(_settings.EmptyConfirmSeconds) +
                           "s，倒计时 " + FmtNum(_settings.CountdownSeconds) + "s，离线宽限 " + FmtNum(_settings.OutageGraceSeconds) +
                           "s，最终动作 " + FinalActions.Label(_settings.Action) + "（" + FinalActions.Key(_settings.Action) + "）" +
                           (_settings.DryRun ? "，试运行" : "") +
                           (string.IsNullOrEmpty(_settings.Fixture) ? "" : "，fixture=" + _settings.Fixture));
                _log.Write("配置文件: " + _settings.ConfigPath);
                if (_settings.AutoExitSeconds > 0) _autoExitAtUtc = DateTime.UtcNow.AddSeconds(_settings.AutoExitSeconds);
            }

            _timer.Start();
            if (!_settings.AfterRebootShutdown) StartPolling();
            try { NativeMethods.ShowWindow(Handle, 5); } catch { } // ensure visible even if launched with hidden startup info
            Activate();
            Invalidate();
        }

        private void StartPolling()
        {
            _pollThread = new Thread(PollLoop);
            _pollThread.IsBackground = true;
            _pollThread.Name = "OpenCodeTaskGuardPoller";
            _pollThread.Start();
        }

        private void PollLoop()
        {
            while (!_closing)
            {
                GuardSnapshot snap;
                try
                {
                    snap = _provider.Poll();
                }
                catch (Exception ex)
                {
                    snap = GuardSnapshot.Fail("轮询异常：" + ex.Message, true, false, false, null);
                }
                if (_closing) break;
                try
                {
                    if (IsHandleCreated && !IsDisposed)
                        BeginInvoke(new Action<GuardSnapshot>(HandleSnapshot), snap);
                }
                catch { }
                _wake.WaitOne((int)Math.Round(_settings.PollIntervalSeconds * 1000.0));
                _wake.Reset();
            }
        }

        private void HandleSnapshot(GuardSnapshot snap)
        {
            if (_closing) return;
            DateTime now = DateTime.UtcNow;
            _engine.OnSnapshot(snap, now);
            _engine.Tick(now);
            Invalidate();
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            if (_closing) return;
            DateTime now = DateTime.UtcNow;
            _engine.Tick(now);
            GuardMode mode = _engine.Mode(now);

            if (mode == GuardMode.Countdown && _engine.CountdownEndUtc.HasValue && now >= _engine.CountdownEndUtc.Value)
            {
                if (_settings.DryRun)
                    _engine.FinishDryRun();
                else
                    ExecuteFinalAction();
            }

            if (_autoExitAtUtc.HasValue && now >= _autoExitAtUtc.Value)
            {
                _autoExitAtUtc = null;
                _log.Write("到达测试自动退出时间，正常退出");
                _allowClose = true;
                Close();
                return;
            }
            Invalidate();
        }

        private void ExecuteFinalAction()
        {
            if (_engine.ActionIssued) return;
            FinalAction action = _settings.Action;

            if (action == FinalAction.Lock)
            {
                string lockError;
                bool locked = WorkstationLocker.Lock(_settings, out lockError);
                if (locked)
                {
                    _engine.MarkLocked();
                    _log.Write("锁屏动作已执行");
                }
                else
                {
                    _engine.MarkActionFailed(action, lockError ?? "锁屏失败");
                }
                Invalidate();
                return;
            }

            bool registered = false;
            try
            {
                if (action == FinalAction.RestartThenShutdown)
                {
                    string regDetail;
                    if (!RebootResume.Register(_settings, out regDetail))
                    {
                        _engine.MarkActionFailed(action, "无法登记登录后关机计划：" + regDetail);
                        Invalidate();
                        return;
                    }
                    registered = true;
                    _log.Write("已登记登录后关机计划: " + regDetail);
                }

                string program = ShutdownCommand.ProgramPath(_settings);
                string args = ShutdownCommand.ArgumentsFor(action);
                _engine.MarkActionIssued(action, program, args);
                Process p = ShutdownCommand.Start(_settings, action);
                if (p == null)
                {
                    if (registered)
                    {
                        string ignored;
                        RebootResume.Unregister(out ignored);
                    }
                    _engine.MarkActionFailed(action, "未能启动系统电源程序");
                }
                else
                {
                    _log.Write("电源程序已启动，PID " + p.Id);
                }
            }
            catch (Exception ex)
            {
                if (registered)
                {
                    string ignored;
                    RebootResume.Unregister(out ignored);
                }
                _engine.MarkActionFailed(action, ex.Message);
            }
            Invalidate();
        }

        private bool StopServiceAllowed(GuardMode mode)
        {
            if (_stopBusy || _engine.PostRebootResume) return false;
            if (mode == GuardMode.Cancelled || mode == GuardMode.DryRunDone || mode == GuardMode.Locked ||
                mode == GuardMode.ActionIssued || mode == GuardMode.ActionFailed) return false;
            return true;
        }

        private void RequestStopService()
        {
            GuardMode mode = _engine.Mode(DateTime.UtcNow);
            if (!StopServiceAllowed(mode) || _stopBusy) return;

            string msg = "停止 OpenCode 后台服务？\n\n" +
                         "这会立即中断所有正在运行的 OpenCode 会话和后台命令（包括其他窗口里的任务），未保存的工作可能丢失。\n\n" +
                         "停止后，任务守卫会重新确认无任务状态，并进入「" + FinalActions.Label(_settings.Action) + "」倒计时，可在倒计时内取消。";
            DialogResult r = MessageBox.Show(this, msg, "停止 OpenCode 服务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            _stopBusy = true;
            _log.Write("用户确认停止 OpenCode 后台服务，正在调用 opencode-cli service stop");
            Invalidate();
            Thread t = new Thread(delegate()
            {
                StopServiceResult res;
                try { res = OpenCodeServiceControl.Stop(_settings, 12000); }
                catch (Exception ex)
                {
                    res = new StopServiceResult();
                    res.Ok = false;
                    res.Message = ex.Message;
                }
                try
                {
                    if (IsHandleCreated && !IsDisposed)
                        BeginInvoke(new Action<StopServiceResult>(OnStopServiceCompleted), res);
                }
                catch { }
            });
            t.IsBackground = true;
            t.Name = "OpenCodeServiceStop";
            t.Start();
        }

        private void OnStopServiceCompleted(StopServiceResult res)
        {
            _stopBusy = false;
            if (_closing) return;
            if (res != null && res.Ok)
            {
                _log.Write("停止服务命令成功（" + (res.CliSource ?? "?") + " -> " + res.CliPath + "）: " + res.Message);
                DateTime now = DateTime.UtcNow;
                _engine.OnManualServiceStop(now);
                _engine.Tick(now);
                Invalidate();
            }
            else
            {
                string err = res == null ? "未知错误" : res.Message;
                _log.Write("停止服务失败: " + err + (res != null ? " cli=" + res.CliPath : ""));
                MessageBox.Show(this, "停止 OpenCode 后台服务失败：\n\n" + err, "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Invalidate();
            }
        }

        private void RequestCloseTask(int index)
        {
            if (_taskStopBusyId != null) return;
            GuardSnapshot snap = _engine.Last;
            if (snap == null || index < 0 || index >= snap.Items.Count) return;
            if (_engine.Mode(DateTime.UtcNow) != GuardMode.Monitoring) return;
            TaskItem item = snap.Items[index];
            bool session = item.Kind == "session";
            string msg;
            if (session)
            {
                msg = "关闭这个会话任务？\n\n会立即中断该会话正在运行的代理（不删除会话记录），不影响其他任务和后台作业。\n\n任务：「" +
                      GuardHelpers.OneLine(item.Title, 80) + "」";
            }
            else
            {
                msg = "关闭这个后台作业？\n\n会取消这个后台作业及其启动的工作，不影响其他任务。\n\n任务：「" +
                      GuardHelpers.OneLine(item.Title, 80) + "」";
            }
            DialogResult r = MessageBox.Show(this, msg, "关闭任务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            TaskItem target = item;
            _taskStopBusyId = target.Id;
            _log.Write("用户确认关闭单个任务[" + (session ? "会话" : "作业") + "] " + target.Id + "：「" + GuardHelpers.OneLine(target.Title, 80) + "」");
            Invalidate();
            Thread t = new Thread(delegate()
            {
                CloseTaskResult res;
                try { res = OpenCodeTaskControl.Close(_settings, target, 8000); }
                catch (Exception ex)
                {
                    res = new CloseTaskResult();
                    res.Ok = false;
                    res.Message = ex.Message;
                }
                try
                {
                    if (IsHandleCreated && !IsDisposed)
                        BeginInvoke(new Action<CloseTaskResult>(delegate(CloseTaskResult r2) { OnCloseTaskCompleted(r2, target); }), res);
                }
                catch { }
            });
            t.IsBackground = true;
            t.Name = "OpenCodeTaskClose";
            t.Start();
        }

        private void OnCloseTaskCompleted(CloseTaskResult res, TaskItem item)
        {
            _taskStopBusyId = null;
            if (_closing) return;
            if (res != null && res.Ok)
            {
                _log.Write("关闭单个任务成功[" + (item.Kind == "session" ? "会话" : "作业") + "] " + item.Id + ": " + res.Message +
                           (res.NoLongerRunning ? "（已不在运行）" : ""));
                _wake.Set();
                Invalidate();
            }
            else
            {
                string err = res == null ? "未知错误" : res.Message;
                _log.Write("关闭单个任务失败[" + item.Id + "]: " + err);
                MessageBox.Show(this, "关闭任务失败：\n\n" + err, "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Invalidate();
            }
        }

        private void SelectAction(FinalAction action)
        {
            if (_settings.AfterRebootShutdown) return;
            FinalAction old = _settings.Action;
            if (old == action) return;
            _settings.Action = action;
            string err;
            bool saved = GuardConfigStore.Save(_settings.ConfigPath, action, out err);
            _log.Write("最终动作切换: " + FinalActions.Label(old) + " -> " + FinalActions.Label(action) + (saved ? "（已保存配置）" : "（保存失败：" + err + "）"));
            if (!saved)
            {
                MessageBox.Show(this, "保存最终动作设置失败：\n\n" + err + "\n\n本次运行仍会使用新选择的动作，但下次启动不会保留。", "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Invalidate();
        }

        private void RequestExit()
        {
            if (_closing) return;
            DateTime now = DateTime.UtcNow;
            GuardMode mode = _engine.Mode(now);
            if (mode == GuardMode.Cancelled || mode == GuardMode.DryRunDone || mode == GuardMode.ActionFailed || mode == GuardMode.Locked)
            {
                _allowClose = true;
                Close();
                return;
            }
            FinalAction action = _settings.Action;
            string msg;
            if (mode == GuardMode.Countdown)
            {
                msg = "「" + FinalActions.Label(action) + "」倒计时正在进行。\n\n现在退出会取消自动" + FinalActions.Label(action) + "。\n确定退出吗？";
            }
            else if (mode == GuardMode.ActionIssued)
            {
                msg = "最终动作已经提交。\n\n确定关闭这个监视窗口吗？";
            }
            else
            {
                msg = "退出后将停止监测 OpenCode 任务，也不会自动" + FinalActions.Label(action) + "。\n\n确定退出吗？";
            }
            DialogResult r = MessageBox.Show(this, msg, "OpenCode 任务守卫", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r == DialogResult.Yes)
            {
                _allowClose = true;
                Close();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                RequestExit();
                return;
            }
            _closing = true;
            _wake.Set();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closing = true;
            _wake.Set();
            try { _timer.Stop(); } catch { }
            if (_pollThread != null && _pollThread.IsAlive)
            {
                try { _pollThread.Join(250); } catch { }
            }
            if (_started)
            {
                GuardMode mode = _engine.Mode(DateTime.UtcNow);
                string extra = "";
                if (mode == GuardMode.ActionIssued) extra = "（" + FinalActions.Label(_engine.IssuedAction ?? _settings.Action) + "动作已提交）";
                else if (_engine.Cancelled) extra = "（最终动作已取消）";
                _log.Write("窗口关闭，任务守卫退出" + extra + (e.CloseReason == CloseReason.WindowsShutDown ? "，原因 WindowsShutDown" : ""));
            }
            try { _timer.Dispose(); } catch { }
            DisposeFonts();
            try { if (_appIcon != null) _appIcon.Dispose(); } catch { }
            base.OnFormClosed(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                DateTime now = DateTime.UtcNow;
                if (_engine.Mode(now) == GuardMode.Countdown)
                {
                    if (_engine.CancelAutoShutdown()) Invalidate();
                    e.Handled = true;
                }
            }
        }

        // ===================== Layout =====================

        private class LayoutMap
        {
            public RectangleF Close, Min;
            public RectangleF[] ActionRects;
            public bool HasActionOptions;
            public RectangleF StopService;
            public bool ShowRefresh;
            public bool ShowStop;
            public bool StopEnabled;
            public RectangleF Refresh, Exit;
            public RectangleF Cancel, Restore, Retry, Recycle;
            public bool HasCancel, HasRestore, HasRetry, HasRecycle;
            public RectangleF Viewport, Rule, ScrollTrack, ScrollThumb;
            public bool HasScroll;
            public float MaxScroll;
            public float CardWidth;
            public RectangleF[] TaskCloseRects;
            public bool TaskButtonsEnabled;
        }

        private LayoutMap ComputeLayout(GuardMode mode)
        {
            LayoutMap m = new LayoutMap();
            m.Close = new RectangleF(846, 8, 26, 26);
            m.Min = new RectangleF(810, 8, 26, 26);
            m.Exit = new RectangleF(778, 614, 74, 34);

            bool resume = _engine.PostRebootResume;
            m.ShowRefresh = !resume;
            m.ShowStop = !resume;
            m.StopEnabled = StopServiceAllowed(mode);
            m.Exit = new RectangleF(778, 614, 74, 34);

            float right = 674f; // left edge available to the button immediately left of refresh/exit
            m.Cancel = RectangleF.Empty;
            m.Restore = RectangleF.Empty;
            m.Retry = RectangleF.Empty;
            m.Recycle = RectangleF.Empty;

            if (mode == GuardMode.Countdown)
            {
                m.Cancel = new RectangleF(right - 100, 614, 100, 34);
                m.HasCancel = true;
            }
            else if (mode == GuardMode.ActionFailed)
            {
                m.Retry = new RectangleF(right - 100, 614, 100, 34);
                m.HasRetry = true;
            }
            else if (mode == GuardMode.DryRunDone)
            {
                m.Recycle = new RectangleF(right - 100, 614, 100, 34);
                m.HasRecycle = true;
            }
            else if (_engine.Cancelled || _engine.Locked)
            {
                m.Restore = new RectangleF(right - 100, 614, 100, 34);
                m.HasRestore = true;
            }

            if (m.ShowRefresh)
            {
                m.Refresh = new RectangleF(682, 614, 88, 34);
                float stopRight = (m.HasCancel || m.HasRestore || m.HasRetry || m.HasRecycle) ? (right - 100 - 8) : 674f;
                m.StopService = new RectangleF(stopRight - 152, 614, 152, 34);
            }

            m.ActionRects = new RectangleF[4];
            RectangleF bar = new RectangleF(28, 182, 824, 48);
            if (!resume)
            {
                float optionW = 159f;
                float gap = 8f;
                float startX = 180f;
                for (int i = 0; i < 4; i++)
                {
                    m.ActionRects[i] = new RectangleF(startX + i * (optionW + gap), 190, optionW, 32);
                }
                m.HasActionOptions = true;
            }

            m.Viewport = new RectangleF(28, 264, 824, 282);
            m.Rule = new RectangleF(28, 556, 824, 44);

            bool hasTasks = mode == GuardMode.Monitoring && _engine.Last != null && _engine.Last.Items.Count > 0;
            int n = hasTasks ? _engine.Last.Items.Count : 0;
            float contentH = n > 0 ? n * 66 + (n - 1) * 6 : 0;
            m.HasScroll = hasTasks && contentH > m.Viewport.Height + 0.01f;
            m.MaxScroll = m.HasScroll ? contentH - m.Viewport.Height : 0;
            if (_scroll > m.MaxScroll) _scroll = m.MaxScroll;
            if (_scroll < 0) _scroll = 0;
            m.CardWidth = m.HasScroll ? 810 : 824;
            if (m.HasScroll)
            {
                float trackW = 4;
                float x = m.Viewport.Right - trackW;
                float trackH = m.Viewport.Height;
                m.ScrollTrack = new RectangleF(x, m.Viewport.Y, trackW, trackH);
                float thumbH = Math.Max(30, trackH * trackH / contentH);
                float thumbY = m.Viewport.Y + (_scroll / m.MaxScroll) * (trackH - thumbH);
                m.ScrollThumb = new RectangleF(x, thumbY, trackW, thumbH);
            }
            m.TaskButtonsEnabled = hasTasks && _taskStopBusyId == null;
            if (hasTasks)
            {
                m.TaskCloseRects = new RectangleF[n];
                for (int i = 0; i < n; i++)
                {
                    float cy = m.Viewport.Y + i * 72 - _scroll + 10;
                    m.TaskCloseRects[i] = new RectangleF(m.Viewport.X + m.CardWidth - 68, cy, 54, 22);
                }
            }
            return m;
        }

        private PointF ToDip(Point p)
        {
            return new PointF(p.X / _scale, p.Y / _scale);
        }

        private string HitButton(PointF q, LayoutMap m)
        {
            if (m.Close.Contains(q)) return "close";
            if (m.Min.Contains(q)) return "min";
            if (m.HasActionOptions)
            {
                for (int i = 0; i < 4; i++)
                    if (m.ActionRects[i].Contains(q)) return "action" + i;
            }
            if (m.ShowStop && m.StopService.Contains(q)) return m.StopEnabled ? "stop" : "";
            if (m.ShowRefresh && m.Refresh.Contains(q)) return "refresh";
            if (m.Exit.Contains(q)) return "exit";
            if (m.HasCancel && m.Cancel.Contains(q)) return "cancel";
            if (m.HasRestore && m.Restore.Contains(q)) return "restore";
            if (m.HasRetry && m.Retry.Contains(q)) return "retry";
            if (m.HasRecycle && m.Recycle.Contains(q)) return "recycle";
            if (m.TaskCloseRects != null && m.Viewport.Contains(q))
            {
                for (int i = 0; i < m.TaskCloseRects.Length; i++)
                {
                    if (!m.TaskCloseRects[i].Contains(q)) continue;
                    return m.TaskButtonsEnabled ? "taskstop:" + i : "";
                }
            }
            if (m.HasScroll && m.ScrollTrack.Contains(q)) return "scroll";
            return "";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingScroll)
            {
                float dy = (e.Y - _dragStartMouseY) / _scale;
                if (_dragRangeDip > 0.5f)
                {
                    _scroll = _dragStartScroll + dy / _dragRangeDip * _dragMaxScroll;
                    if (_scroll < 0) _scroll = 0;
                    if (_scroll > _dragMaxScroll) _scroll = _dragMaxScroll;
                    Invalidate();
                }
                return;
            }
            GuardMode mode = _engine.Mode(DateTime.UtcNow);
            LayoutMap m = ComputeLayout(mode);
            PointF q = ToDip(e.Location);
            string h = HitButton(q, m);
            if (h != _hover)
            {
                _hover = h;
                Invalidate();
            }
            Cursor = (h.Length > 0 && h != "scroll") ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_draggingScroll && _hover.Length > 0)
            {
                _hover = "";
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            DateTime now = DateTime.UtcNow;
            GuardMode mode = _engine.Mode(now);
            LayoutMap m = ComputeLayout(mode);
            PointF q = ToDip(e.Location);
            string id = HitButton(q, m);

            if (id == "close" || id == "exit") { RequestExit(); return; }
            if (id == "min") { WindowState = FormWindowState.Minimized; return; }
            if (id.StartsWith("action", StringComparison.Ordinal) && id.Length == 7)
            {
                int idx;
                if (int.TryParse(id.Substring(6), out idx) && idx >= 0 && idx < FinalActions.All.Length)
                    SelectAction(FinalActions.All[idx]);
                return;
            }
            if (id == "stop")
            {
                RequestStopService();
                return;
            }
            if (id.StartsWith("taskstop:", StringComparison.Ordinal))
            {
                int taskIndex;
                if (int.TryParse(id.Substring(9), out taskIndex))
                    RequestCloseTask(taskIndex);
                return;
            }
            if (id == "refresh")
            {
                _log.Write("用户点击立即刷新");
                _wake.Set();
                Invalidate();
                return;
            }
            if (id == "cancel")
            {
                if (_engine.CancelAutoShutdown()) Invalidate();
                return;
            }
            if (id == "restore" || id == "recycle" || id == "retry")
            {
                bool resume = _engine.PostRebootResume;
                _engine.RestoreAutoShutdown();
                if (resume)
                    _engine.BeginPostRebootShutdown(DateTime.UtcNow, _settings.ResumeDelaySeconds);
                else
                    _engine.Tick(DateTime.UtcNow);
                Invalidate();
                return;
            }
            if (id == "scroll" && m.HasScroll)
            {
                if (m.ScrollThumb.Contains(q))
                {
                    _draggingScroll = true;
                    _dragStartMouseY = e.Y;
                    _dragStartScroll = _scroll;
                    _dragMaxScroll = m.MaxScroll;
                    _dragRangeDip = m.ScrollTrack.Height - m.ScrollThumb.Height;
                    Capture = true;
                    return;
                }
                float rel = (q.Y - m.ScrollTrack.Y - m.ScrollThumb.Height / 2f) / (m.ScrollTrack.Height - m.ScrollThumb.Height);
                if (rel < 0) rel = 0;
                if (rel > 1) rel = 1;
                _scroll = rel * m.MaxScroll;
                Invalidate();
                return;
            }

            if (q.Y >= 0 && q.Y <= 44)
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingScroll)
            {
                _draggingScroll = false;
                Capture = false;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            LayoutMap m = ComputeLayout(_engine.Mode(DateTime.UtcNow));
            if (m.HasScroll && e.Delta != 0)
            {
                _scroll -= (e.Delta / 120f) * 64f;
                if (_scroll < 0) _scroll = 0;
                if (_scroll > m.MaxScroll) _scroll = m.MaxScroll;
                Invalidate();
            }
        }

        // ===================== Drawing helpers =====================

        private float D(float dip) { return dip * _scale; }

        private RectangleF R(float x, float y, float w, float h)
        {
            return new RectangleF(x * _scale, y * _scale, w * _scale, h * _scale);
        }

        private RectangleF R(RectangleF d)
        {
            return new RectangleF(d.X * _scale, d.Y * _scale, d.Width * _scale, d.Height * _scale);
        }

        private static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.01f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void FillRound(Graphics g, RectangleF dip, float radDip, Color color)
        {
            using (GraphicsPath p = RoundedPath(R(dip), D(radDip)))
            using (SolidBrush b = new SolidBrush(color))
                g.FillPath(b, p);
        }

        private void DrawRound(Graphics g, RectangleF dip, float radDip, Color color, float widthDip)
        {
            using (GraphicsPath p = RoundedPath(R(dip), D(radDip)))
            using (Pen pen = new Pen(color, D(widthDip)))
                g.DrawPath(pen, p);
        }

        private void DrawPill(Graphics g, RectangleF dip, string text, Font font, Color fill, Color border, Color textColor, float radDip)
        {
            FillRound(g, dip, radDip, fill);
            DrawRound(g, dip, radDip, border, 1f);
            DrawText(g, text, font, textColor, dip, FmtCC);
        }

        private float MeasureDip(Graphics g, string text, Font font, StringFormat fmt)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return g.MeasureString(text, font, 10000, fmt).Width / _scale;
        }

        private void DrawText(Graphics g, string text, Font font, Color color, RectangleF dip, StringFormat fmt)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, R(dip), fmt);
        }

        private struct TextSeg
        {
            public string Text;
            public Font Font;
            public Color Color;
            public TextSeg(string text, Font font, Color color) { Text = text; Font = font; Color = color; }
        }

        private void DrawInlineSegments(Graphics g, float xDip, float cyDip, float rightDip, params TextSeg[] segs)
        {
            GraphicsState st = g.Save();
            g.SetClip(R(xDip, cyDip - 15, rightDip - xDip, 30), CombineMode.Intersect);
            float x = D(xDip);
            float h = D(30);
            float y = D(cyDip) - h / 2f;
            foreach (TextSeg seg in segs)
            {
                if (string.IsNullOrEmpty(seg.Text)) continue;
                SizeF sz = g.MeasureString(seg.Text, seg.Font, 10000, FmtSeg);
                using (SolidBrush b = new SolidBrush(seg.Color))
                    g.DrawString(seg.Text, seg.Font, b, new RectangleF(x, y, D(1800), h), FmtSeg);
                x += sz.Width;
            }
            g.Restore(st);
        }

        private float Pulse()
        {
            return (Environment.TickCount % 1500) / 1500f;
        }

        private void DrawStatusDot(Graphics g, float cx, float cy, float rad, Color c, bool pulse, float phase)
        {
            if (pulse)
            {
                float grow = 1.0f + phase * 1.7f;
                int alpha = (int)(90 * (1f - phase));
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(alpha, c)))
                    g.FillEllipse(halo, D(cx - rad * grow), D(cy - rad * grow), D(rad * grow * 2f), D(rad * grow * 2f));
            }
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(55, c)))
                g.FillEllipse(glow, D(cx - rad * 1.8f), D(cy - rad * 1.8f), D(rad * 3.6f), D(rad * 3.6f));
            using (SolidBrush b = new SolidBrush(c))
                g.FillEllipse(b, D(cx - rad), D(cy - rad), D(rad * 2f), D(rad * 2f));
        }

        private void DrawPowerGlyph(Graphics g, float cx, float cy, float r, Color color, float widthDip, float startAngle, float sweep)
        {
            using (Pen pen = new Pen(color, D(widthDip)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, R(cx - r, cy - r, r * 2f, r * 2f), startAngle, sweep);
                g.DrawLine(pen, D(cx), D(cy - r * 1.38f), D(cx), D(cy - r * 0.28f));
            }
        }

        private void DrawButton(Graphics g, string text, RectangleF rect, string style, bool hover, bool enabled = true)
        {
            Color fill, border, textColor;
            if (!enabled)
            {
                fill = Color.FromArgb(19, 28, 42);
                border = Color.FromArgb(36, 50, 68);
                textColor = Color.FromArgb(90, 110, 136);
            }
            else if (style == "primary")
            {
                fill = hover ? Color.FromArgb(40, 112, 220) : Color.FromArgb(29, 95, 196);
                border = hover ? Color.FromArgb(125, 200, 255) : Color.FromArgb(59, 130, 246);
                textColor = Color.White;
            }
            else if (style == "amber")
            {
                fill = hover ? Color.FromArgb(251, 191, 36) : Color.FromArgb(245, 158, 11);
                border = hover ? Color.FromArgb(254, 240, 138) : Color.FromArgb(253, 224, 71);
                textColor = Color.FromArgb(26, 19, 4);
            }
            else if (style == "danger")
            {
                fill = hover ? Color.FromArgb(220, 38, 38) : Color.FromArgb(185, 28, 28);
                border = Color.FromArgb(248, 113, 113);
                textColor = Color.White;
            }
            else if (style == "stop")
            {
                fill = hover ? Color.FromArgb(70, 28, 34) : Color.FromArgb(46, 22, 27);
                border = hover ? Color.FromArgb(185, 70, 70) : Color.FromArgb(120, 44, 50);
                textColor = hover ? Color.FromArgb(254, 202, 202) : Color.FromArgb(245, 170, 172);
            }
            else
            {
                fill = hover ? Color.FromArgb(28, 49, 80) : Color.FromArgb(20, 35, 58);
                border = hover ? Color.FromArgb(63, 99, 146) : Color.FromArgb(43, 70, 104);
                textColor = Color.FromArgb(220, 232, 247);
            }
            FillRound(g, rect, 9, fill);
            DrawRound(g, rect, 9, border, 1f);
            DrawText(g, text, style == "stop" ? _fStop : _fButton, textColor, rect, FmtCC);
        }

        // ===================== Painting =====================

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            DateTime now = DateTime.UtcNow;
            GuardMode mode = _engine.Mode(now);
            LayoutMap map = ComputeLayout(mode);

            using (LinearGradientBrush bg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, ClientSize.Height), ColBgTop, ColBgBottom))
                g.FillRectangle(bg, ClientRectangle);
            using (LinearGradientBrush sheen = new LinearGradientBrush(new PointF(0, 0), new PointF(0, D(220)),
                Color.FromArgb(26, 38, 92, 180), Color.FromArgb(0, 38, 92, 180)))
                g.FillRectangle(sheen, new RectangleF(0, 0, ClientSize.Width, D(220)));

            DrawTitlebar(g, map);
            DrawHero(g, now, mode);
            DrawActionBar(g, map);
            DrawSectionHeader(g, now, mode);
            DrawTaskArea(g, now, mode, map);
            DrawRuleStrip(g, now, mode);
            DrawFooter(g, now, mode, map);
        }

        private void DrawTitlebar(Graphics g, LayoutMap m)
        {
            RectangleF badge = R(28, 12, 24, 24);
            using (GraphicsPath p = RoundedPath(badge, D(7)))
            using (LinearGradientBrush b = new LinearGradientBrush(badge, Color.FromArgb(37, 99, 235), Color.FromArgb(14, 165, 233), 45f))
                g.FillPath(b, p);
            using (GraphicsPath p = RoundedPath(badge, D(7)))
            using (Pen pen = new Pen(Color.FromArgb(110, 186, 230, 253), D(1f)))
                g.DrawPath(pen, p);
            DrawPowerGlyph(g, 40f, 24.6f, 5.3f, Color.White, 1.65f, -50f, 280f);

            DrawText(g, "OpenCode 任务守卫", _fTitlebar, ColText, new RectangleF(60, 12, 160, 24), FmtLC);
            float tw = MeasureDip(g, "OpenCode 任务守卫", _fTitlebar, FmtSeg);
            DrawText(g, "v" + AppVersion, _fTiny, ColMuted, new RectangleF(60 + tw + 8, 12, 40, 24), FmtLC);
            float vw = MeasureDip(g, "v" + AppVersion, _fTiny, FmtSeg);
            float pillX = 60 + tw + 8 + vw + 8;
            if (_settings.AfterRebootShutdown)
            {
                DrawPill(g, new RectangleF(pillX, 15, 58, 18), "重启收尾", _fBadge, Color.FromArgb(18, 43, 72), Color.FromArgb(46, 98, 146), ColLightCyan, 9);
            }
            else if (_settings.DryRun)
            {
                DrawPill(g, new RectangleF(pillX, 15, 48, 18), "试运行", _fBadge, Color.FromArgb(58, 42, 14), Color.FromArgb(180, 110, 20), ColAmber, 9);
            }

            bool closeHover = _hover == "close";
            bool minHover = _hover == "min";
            if (closeHover) FillRound(g, m.Close, 6, Color.FromArgb(196, 43, 28));
            else if (minHover) FillRound(g, m.Min, 6, Color.FromArgb(27, 43, 68));

            Color glyph = closeHover ? Color.White : Color.FromArgb(180, 198, 222);
            float cxm = m.Close.X + m.Close.Width / 2f;
            float cym = m.Close.Y + m.Close.Height / 2f;
            using (Pen pen = new Pen(glyph, D(1.3f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, D(cxm - 4.2f), D(cym - 4.2f), D(cxm + 4.2f), D(cym + 4.2f));
                g.DrawLine(pen, D(cxm + 4.2f), D(cym - 4.2f), D(cxm - 4.2f), D(cym + 4.2f));
            }
            float mx = m.Min.X + m.Min.Width / 2f;
            float my = m.Min.Y + m.Min.Height / 2f;
            using (Pen pen = new Pen(glyph, D(1.35f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, D(mx - 5f), D(my), D(mx + 5f), D(my));
            }
        }

        private void DrawActionBar(Graphics g, LayoutMap m)
        {
            RectangleF bar = new RectangleF(28, 182, 824, 48);
            if (_engine.PostRebootResume)
            {
                FillRound(g, bar, 12, Color.FromArgb(18, 31, 50));
                DrawRound(g, bar, 12, Color.FromArgb(36, 62, 94), 1f);
                DrawText(g, "重启后收尾", _fButton, ColLightCyan, new RectangleF(46, 191, 110, 30), FmtLC);
                using (Pen sep = new Pen(Color.FromArgb(45, 72, 104), D(1f)))
                    g.DrawLine(sep, D(156), D(194), D(156), D(218));
                DrawText(g, "登录后继续执行关机：倒计时结束即关机，可在下方取消。", _fSmall, ColSub, new RectangleF(170, 191, 660, 30), FmtLC);
                return;
            }

            FillRound(g, bar, 12, Color.FromArgb(15, 27, 45));
            DrawRound(g, bar, 12, Color.FromArgb(33, 56, 84), 1f);
            DrawText(g, "最终动作", _fButton, ColText, new RectangleF(46, 188, 128, 20), FmtLC);
            DrawText(g, "全部任务结束后", _fTiny, ColMuted, new RectangleF(46, 207, 128, 16), FmtLC);

            for (int i = 0; i < FinalActions.All.Length; i++)
            {
                FinalAction a = FinalActions.All[i];
                RectangleF r = m.ActionRects[i];
                bool selected = _settings.Action == a;
                bool hover = _hover == "action" + i;
                Color fill, border, textColor;
                if (selected)
                {
                    fill = hover ? Color.FromArgb(40, 112, 220) : Color.FromArgb(29, 95, 196);
                    border = hover ? Color.FromArgb(147, 197, 253) : Color.FromArgb(96, 165, 250);
                    textColor = Color.White;
                }
                else
                {
                    fill = hover ? Color.FromArgb(27, 48, 80) : Color.FromArgb(19, 34, 58);
                    border = hover ? Color.FromArgb(57, 93, 137) : Color.FromArgb(36, 61, 94);
                    textColor = Color.FromArgb(185, 203, 225);
                }
                FillRound(g, r, 9, fill);
                DrawRound(g, r, 9, border, 1f);
                DrawText(g, FinalActions.Label(a), _fAction, textColor, r, FmtCC);
                if (selected)
                {
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                        g.FillEllipse(dot, D(r.X + 11), D(r.Y + r.Height / 2f - 2.3f), D(4.6f), D(4.6f));
                }
            }
        }

        private struct HeroInfo
        {
            public string Title, Subtitle, Metric, MetricLabel;
            public Color Accent;
            public bool Pulse;
        }

        private static string CancelledTitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "已取消自动重启";
                case FinalAction.RestartThenShutdown: return "已取消重启后关机";
                case FinalAction.Lock: return "已取消自动锁屏";
                default: return "已取消自动关机";
            }
        }

        private static string CountdownActionPhrase(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "重新启动计算机";
                case FinalAction.RestartThenShutdown: return "先重启，登录后自动关机";
                case FinalAction.Lock: return "锁定屏幕";
                default: return "关闭计算机";
            }
        }

        private HeroInfo Hero(DateTime now, GuardMode mode)
        {
            HeroInfo h = new HeroInfo();
            h.Accent = ColLightCyan;
            h.Pulse = false;
            h.Metric = "–";
            h.MetricLabel = "正在读取状态";
            h.Title = "正在连接 OpenCode";
            h.Subtitle = "正在读取本机 OpenCode 服务与运行中的任务…";
            FinalAction action = _settings.Action;
            bool resume = _engine.PostRebootResume;

            if (resume)
            {
                switch (mode)
                {
                    case GuardMode.Countdown:
                    {
                        int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                        if (sec < 0) sec = 0;
                        h.Title = "登录完成，继续关机";
                        h.Subtitle = "重启后收尾：倒计时结束后将关闭计算机；点击「取消关机」可中止。";
                        h.Accent = ColAmber;
                        h.Metric = sec.ToString();
                        h.MetricLabel = "秒后关机";
                        h.Pulse = true;
                        return h;
                    }
                    case GuardMode.Cancelled:
                    {
                        h.Title = "已取消重启后关机";
                        h.Subtitle = "重启后的收尾关机已取消；点击「重新启用」可再次进入关机倒计时。";
                        h.Accent = Color.FromArgb(148, 163, 184);
                        h.Metric = "0";
                        h.MetricLabel = "等待操作";
                        return h;
                    }
                    case GuardMode.ActionIssued:
                    {
                        h.Title = "正在关闭计算机…";
                        h.Subtitle = "关机命令已经提交（shutdown /s /t 0），系统即将关闭。";
                        h.Accent = ColAmber;
                        h.Metric = "0";
                        h.MetricLabel = "关机";
                        return h;
                    }
                    case GuardMode.ActionFailed:
                    {
                        h.Title = "关机命令执行失败";
                        h.Subtitle = "错误：" + (_engine.ActionError ?? "未知错误") + "；请点击「重试关机」，或手动处理。";
                        h.Accent = ColRed;
                        h.Metric = "!";
                        h.MetricLabel = "关机失败";
                        return h;
                    }
                    case GuardMode.DryRunDone:
                    {
                        h.Title = "试运行完成（未关机）";
                        h.Subtitle = "重启后收尾已到达关机条件；--dry-run 模式未执行真正关机。";
                        h.Accent = ColGreen;
                        h.Metric = "0";
                        h.MetricLabel = "等待操作";
                        return h;
                    }
                    default:
                    {
                        h.Title = "重启后收尾";
                        h.Subtitle = "正在准备执行关机倒计时…";
                        h.Accent = ColAmber;
                        return h;
                    }
                }
            }

            switch (mode)
            {
                case GuardMode.Monitoring:
                {
                    GuardSnapshot s = _engine.Last;
                    h.Title = "正在监测任务";
                    h.Pulse = true;
                    h.Accent = ColLightCyan;
                    h.Metric = s.Items.Count.ToString();
                    h.MetricLabel = "个任务运行中";
                    string sub = "发现 " + s.SessionCount + " 个运行中的会话";
                    if (s.JobCount > 0) sub += "、" + s.JobCount + " 个后台作业";
                    sub += "；" + FinalActions.GoalPhrase(action);
                    if (!s.JobsOk) sub += " 后台作业接口异常，仅显示会话。";
                    if (_engine.Cancelled) sub += " 自动收尾已取消。";
                    h.Subtitle = sub;
                    break;
                }
                case GuardMode.ConfirmingEmpty:
                {
                    int rem = (int)Math.Ceiling(_engine.RemainingConfirm(now));
                    h.Title = "任务已全部结束";
                    if (_engine.ManualServiceStop)
                        h.Subtitle = "OpenCode 后台服务已手动停止，正在确认没有残留任务；约 " + rem + " 秒后进入" + FinalActions.CountdownLogVerb(action) + "。";
                    else
                        h.Subtitle = "正在确认没有新任务，约 " + rem + " 秒后进入" + FinalActions.CountdownLogVerb(action) + "。";
                    h.Accent = ColGreen;
                    h.Metric = "0";
                    h.MetricLabel = "个任务运行中";
                    h.Pulse = true;
                    break;
                }
                case GuardMode.Countdown:
                {
                    int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                    if (sec < 0) sec = 0;
                    h.Title = FinalActions.CountdownTitle(action);
                    h.Subtitle = FinalActions.CountdownSubtitle(action);
                    h.Accent = ColAmber;
                    h.Metric = sec.ToString();
                    h.MetricLabel = FinalActions.CountdownMetricLabel(action);
                    h.Pulse = true;
                    break;
                }
                case GuardMode.Cancelled:
                {
                    h.Title = CancelledTitle(action);
                    h.Subtitle = "任务监测仍在继续，但不会执行「" + FinalActions.Label(action) + "」；点击「重新启用」可再次启用。";
                    h.Accent = Color.FromArgb(148, 163, 184);
                    h.Metric = "0";
                    h.MetricLabel = "个任务运行中";
                    break;
                }
                case GuardMode.Offline:
                {
                    double el = _engine.OfflineElapsed(now);
                    h.Title = "OpenCode 服务未连接";
                    h.Subtitle = (_engine.Last != null ? _engine.Last.Error : "连接失败") + "；已离线 " + (int)el + " 秒，" +
                                 "持续离线 " + FmtNum(_settings.OutageGraceSeconds) + " 秒将视为没有运行任务。正在自动重试…";
                    h.Accent = ColAmber;
                    h.Metric = "–";
                    h.MetricLabel = "等待重连";
                    h.Pulse = true;
                    break;
                }
                case GuardMode.OfflineZero:
                {
                    int rem = (int)Math.Ceiling(_engine.RemainingConfirm(now));
                    h.Title = "服务离线，正在确认结束";
                    h.Subtitle = "OpenCode 已离线超过 " + FmtNum(_settings.OutageGraceSeconds) + " 秒，视为没有运行中的任务；还需 " + rem + " 秒确认后进入" + FinalActions.CountdownLogVerb(action) + "。";
                    h.Accent = ColAmber;
                    h.Metric = "0";
                    h.MetricLabel = "个任务运行中";
                    h.Pulse = true;
                    break;
                }
                case GuardMode.Unknown:
                {
                    string reason = "OpenCode 服务状态异常";
                    if (_engine.Last != null)
                    {
                        if (!string.IsNullOrEmpty(_engine.Last.Error)) reason = _engine.Last.Error;
                        else if (!string.IsNullOrEmpty(_engine.Last.JobsError)) reason = _engine.Last.JobsError;
                    }
                    h.Title = "无法确认任务状态";
                    h.Subtitle = reason + "；正在重试，状态不明时不会自动执行任何动作。";
                    h.Accent = ColRed;
                    h.Metric = "?";
                    h.MetricLabel = "暂不执行";
                    break;
                }
                case GuardMode.DryRunDone:
                {
                    h.Title = "试运行完成（未执行）";
                    h.Subtitle = "已满足「" + FinalActions.Label(action) + "」条件；本次为 --dry-run 试运行，没有真正执行。";
                    h.Accent = ColGreen;
                    h.Metric = "0";
                    h.MetricLabel = "试运行通过";
                    break;
                }
                case GuardMode.ActionIssued:
                {
                    FinalAction issued = _engine.IssuedAction ?? action;
                    h.Title = FinalActions.IssuedTitle(issued);
                    h.Subtitle = FinalActions.IssuedSubtitle(issued);
                    h.Accent = ColAmber;
                    h.Metric = "0";
                    h.MetricLabel = "任务已结束";
                    break;
                }
                case GuardMode.Locked:
                {
                    h.Title = "已锁定屏幕";
                    h.Subtitle = "全部任务已结束，屏幕已锁定；解锁后可点击「重新启用」继续监测。";
                    h.Accent = ColLightCyan;
                    h.Metric = "0";
                    h.MetricLabel = "任务已结束";
                    break;
                }
                case GuardMode.ActionFailed:
                {
                    FinalAction failed = _engine.FailedAction ?? action;
                    h.Title = FinalActions.FailTitle(failed);
                    h.Subtitle = "错误：" + (_engine.ActionError ?? "未知错误") + "；请点击「" + FinalActions.RetryButton(action) + "」，或手动处理。";
                    h.Accent = ColRed;
                    h.Metric = "!";
                    h.MetricLabel = "执行失败";
                    break;
                }
            }
            return h;
        }

        private void DrawHero(Graphics g, DateTime now, GuardMode mode)
        {
            HeroInfo h = Hero(now, mode);
            RectangleF r = new RectangleF(28, 52, 824, 122);

            using (GraphicsPath sh = RoundedPath(R(r.X, r.Y + 4, r.Width, r.Height), D(17)))
            using (SolidBrush shb = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                g.FillPath(shb, sh);

            using (GraphicsPath p = RoundedPath(R(r), D(16)))
            using (LinearGradientBrush b = new LinearGradientBrush(R(r), Color.FromArgb(20, 38, 64), Color.FromArgb(13, 27, 49), 12f))
                g.FillPath(b, p);
            DrawRound(g, r, 16, Color.FromArgb(40, 74, 111), 1f);

            float ly = r.Y + 2f;
            using (LinearGradientBrush lb = new LinearGradientBrush(new PointF(D(r.X + 22), D(ly)), new PointF(D(r.X + 190), D(ly)),
                Color.FromArgb(190, h.Accent), Color.FromArgb(0, h.Accent)))
            using (Pen lp = new Pen(lb, D(2f)))
            {
                lp.StartCap = LineCap.Round;
                lp.EndCap = LineCap.Round;
                g.DrawLine(lp, D(r.X + 24), D(ly + 1), D(r.X + 172), D(ly + 1));
            }

            DrawText(g, "当前状态", _fHeroLabel, ColMuted, new RectangleF(r.X + 24, r.Y + 10, 120, 20), FmtLC);
            DrawStatusDot(g, r.X + 32, r.Y + 52, 4.6f, h.Accent, h.Pulse, Pulse());
            DrawText(g, h.Title, _fHeroTitle, ColText, new RectangleF(r.X + 48, r.Y + 30, r.Width - 48 - 166, 42), FmtLC);
            DrawText(g, h.Subtitle, _fHeroSub, ColSub, new RectangleF(r.X + 24, r.Y + 73, r.Width - 24 - 166 - 24, 42), FmtWrapLeft);

            using (Pen pen = new Pen(Color.FromArgb(38, 70, 104), D(1f)))
                g.DrawLine(pen, D(r.Right - 150), D(r.Y + 20), D(r.Right - 150), D(r.Y + 100));

            DrawText(g, h.Metric, _fMetric, h.Accent, new RectangleF(r.Right - 150, r.Y + 12, 128, 56), FmtCC);
            DrawText(g, h.MetricLabel, _fMetricLabel, ColSub, new RectangleF(r.Right - 150, r.Y + 76, 128, 22), FmtCC);
        }

        private void DrawSectionHeader(Graphics g, DateTime now, GuardMode mode)
        {
            string label = mode == GuardMode.Monitoring ? "正在运行的任务" : "任务状态";
            DrawText(g, label, _fH2, ColText, new RectangleF(28, 236, 220, 24), FmtLC);
            float lw = MeasureDip(g, label, _fH2, FmtSeg);
            if (mode == GuardMode.Monitoring && _engine.Last != null && _engine.Last.Items.Count > 0)
            {
                string cnt = _engine.Last.Items.Count.ToString();
                float cw = Math.Max(26, MeasureDip(g, cnt, _fBadge, FmtSeg) + 16);
                RectangleF pill = new RectangleF(28 + lw + 10, 238, cw, 20);
                DrawPill(g, pill, cnt, _fBadge, Color.FromArgb(18, 48, 78), Color.FromArgb(40, 96, 142), ColLightCyan, 10);
            }
            string right;
            if (_engine.PostRebootResume)
                right = "重启后收尾  ·  可取消下方倒计时";
            else if (_engine.Last == null)
                right = "每 " + FmtNum(_settings.PollIntervalSeconds) + " 秒自动刷新  ·  等待首次检查";
            else
                right = "每 " + FmtNum(_settings.PollIntervalSeconds) + " 秒自动刷新  ·  最近检查 " + _engine.Last.PolledAtUtc.ToLocalTime().ToString("HH:mm:ss");
            DrawText(g, right, _fSmall, ColMuted, new RectangleF(432, 236, 420, 24), FmtRC);
        }

        private void DrawTaskArea(Graphics g, DateTime now, GuardMode mode, LayoutMap map)
        {
            if (mode == GuardMode.Monitoring && _engine.Last != null && _engine.Last.Items.Count > 0)
                DrawTaskCards(g, map);
            else
                DrawEmptyState(g, now, mode, map.Viewport);
        }

        private void DrawTaskCards(Graphics g, LayoutMap map)
        {
            RectangleF vp = map.Viewport;
            int count = _engine.Last.Items.Count;
            float pulse = Pulse();

            GraphicsState st = g.Save();
            g.SetClip(R(vp), CombineMode.Intersect);
            for (int i = 0; i < count; i++)
            {
                float y = vp.Y + i * 72 - _scroll;
                if (y + 66 <= vp.Y || y >= vp.Bottom) continue;
                RectangleF closeRect = map.TaskCloseRects != null && i < map.TaskCloseRects.Length
                    ? map.TaskCloseRects[i]
                    : new RectangleF(vp.X + map.CardWidth - 68, y + 10, 54, 22);
                DrawTaskCard(g, _engine.Last.Items[i], new RectangleF(vp.X, y, map.CardWidth, 66), pulse, closeRect,
                    map.TaskButtonsEnabled, _taskStopBusyId == _engine.Last.Items[i].Id, _hover == "taskstop:" + i);
            }
            g.Restore(st);

            if (map.HasScroll)
            {
                FillRound(g, map.ScrollTrack, 2, Color.FromArgb(22, 39, 62));
                bool hot = _hover == "scroll" || _draggingScroll;
                FillRound(g, map.ScrollThumb, 2, hot ? Color.FromArgb(96, 146, 198) : Color.FromArgb(58, 96, 140));
            }
        }

        private void DrawTaskCard(Graphics g, TaskItem it, RectangleF c, float pulse, RectangleF closeRect, bool closeEnabled, bool closeBusy, bool closeHover)
        {
            bool session = it.Kind == "session";
            using (GraphicsPath p = RoundedPath(R(c), D(12)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(17, 29, 48)))
                g.FillPath(b, p);
            DrawRound(g, c, 12, Color.FromArgb(33, 55, 84), 1f);

            Color accent = session ? ColCyan : ColViolet;
            FillRound(g, new RectangleF(c.X + 14, c.Y + 15, 3, 36), 1.5f, accent);

            RectangleF badge = new RectangleF(c.X + 26, c.Y + 11, 44, 20);
            Color bFill = session ? Color.FromArgb(15, 51, 75) : Color.FromArgb(36, 28, 69);
            Color bBorder = session ? Color.FromArgb(30, 90, 126) : Color.FromArgb(70, 55, 138);
            Color bText = session ? Color.FromArgb(125, 211, 252) : Color.FromArgb(196, 181, 253);
            DrawPill(g, badge, session ? "会话" : "作业", _fBadge, bFill, bBorder, bText, 10);

            DrawText(g, it.Title, _fCardTitle, ColText, new RectangleF(c.X + 80, c.Y + 8, c.Width - 234, 22), FmtLC);

            RectangleF live = new RectangleF(c.Right - 144, c.Y + 10, 68, 22);
            FillRound(g, live, 11, Color.FromArgb(13, 44, 39));
            DrawRound(g, live, 11, Color.FromArgb(27, 96, 78), 1f);
            DrawStatusDot(g, live.X + 12, live.Y + 11, 3.0f, ColGreen, true, pulse);
            DrawText(g, "运行中", _fLive, Color.FromArgb(110, 231, 183), new RectangleF(live.X + 19, live.Y, 44, 22), FmtLC);

            Color cf, cb, ct;
            if (closeBusy)
            {
                cf = Color.FromArgb(26, 36, 49); cb = Color.FromArgb(44, 60, 82); ct = Color.FromArgb(144, 164, 188);
            }
            else if (!closeEnabled)
            {
                cf = Color.FromArgb(24, 32, 45); cb = Color.FromArgb(44, 58, 77); ct = Color.FromArgb(115, 135, 160);
            }
            else if (closeHover)
            {
                cf = Color.FromArgb(74, 35, 45); cb = Color.FromArgb(199, 106, 117); ct = Color.FromArgb(255, 228, 228);
            }
            else
            {
                cf = Color.FromArgb(38, 26, 34); cb = Color.FromArgb(90, 48, 59); ct = Color.FromArgb(247, 180, 180);
            }
            FillRound(g, closeRect, 11, cf);
            DrawRound(g, closeRect, 11, cb, 1f);
            DrawText(g, closeBusy ? "关闭中" : "关闭", _fBadge, ct, closeRect, FmtCC);

            DrawText(g, it.Detail, _fCardDetail, Color.FromArgb(147, 168, 196), new RectangleF(c.X + 80, c.Y + 34, c.Width - 80 - 26, 22), FmtLC);
        }

        private void DrawIconCircle(Graphics g, float cx, float cy, float rad, Color accent, int fillAlpha, int borderAlpha)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(fillAlpha, accent)))
                g.FillEllipse(b, D(cx - rad), D(cy - rad), D(rad * 2f), D(rad * 2f));
            using (Pen p = new Pen(Color.FromArgb(borderAlpha, accent), D(1.25f)))
                g.DrawEllipse(p, D(cx - rad), D(cy - rad), D(rad * 2f), D(rad * 2f));
        }

        private void DrawLockGlyph(Graphics g, float cx, float cy, Color accent, float widthDip)
        {
            using (Pen pen = new Pen(accent, D(widthDip)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, D(cx - 6.5f), D(cy - 12.5f), D(13f), D(14f), 180f, 180f);
                g.DrawLine(pen, D(cx - 6.5f), D(cy - 5.5f), D(cx - 6.5f), D(cy - 2.5f));
                g.DrawLine(pen, D(cx + 6.5f), D(cy - 5.5f), D(cx + 6.5f), D(cy - 2.5f));
            }
            FillRound(g, new RectangleF(cx - 10f, cy - 3f, 20f, 15f), 3.5f, accent);
            using (SolidBrush dark = new SolidBrush(Color.FromArgb(12, 24, 40)))
            {
                g.FillEllipse(dark, D(cx - 2.2f), D(cy + 2f), D(4.4f), D(4.4f));
                g.FillRectangle(dark, D(cx - 1f), D(cy + 4.5f), D(2f), D(5.5f));
            }
        }

        private void DrawEmptyIcon(Graphics g, string icon, float cx, float cy, Color accent)
        {
            DrawIconCircle(g, cx, cy, 27f, accent, 30, 120);
            if (icon == "spinner")
            {
                using (Pen track = new Pen(Color.FromArgb(50, accent), D(3.2f)))
                    g.DrawEllipse(track, D(cx - 12.5f), D(cy - 12.5f), D(25), D(25));
                float spin = (Environment.TickCount % 1100) / 1100f;
                using (Pen arc = new Pen(accent, D(3.2f)))
                {
                    arc.StartCap = LineCap.Round;
                    arc.EndCap = LineCap.Round;
                    g.DrawArc(arc, D(cx - 12.5f), D(cy - 12.5f), D(25), D(25), -90f + spin * 360f, 250f);
                }
            }
            else if (icon == "check")
            {
                using (Pen pen = new Pen(accent, D(3.8f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    PointF[] pts = new PointF[] { new PointF(D(cx - 11f), D(cy + 1f)), new PointF(D(cx - 3f), D(cy + 9f)), new PointF(D(cx + 12f), D(cy - 8f)) };
                    g.DrawLines(pen, pts);
                }
            }
            else if (icon == "warn")
            {
                using (Pen pen = new Pen(accent, D(3.6f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, D(cx), D(cy - 11f), D(cx), D(cy + 2f));
                }
                using (SolidBrush b = new SolidBrush(accent))
                    g.FillEllipse(b, D(cx - 2.4f), D(cy + 7.2f), D(4.8f), D(4.8f));
            }
            else if (icon == "power")
            {
                DrawPowerGlyph(g, cx, cy + 1f, 11.5f, accent, 3.2f, -50f, 280f);
            }
            else if (icon == "pause")
            {
                using (Pen pen = new Pen(accent, D(4.2f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, D(cx - 5.5f), D(cy - 9f), D(cx - 5.5f), D(cy + 9f));
                    g.DrawLine(pen, D(cx + 5.5f), D(cy - 9f), D(cx + 5.5f), D(cy + 9f));
                }
            }
            else if (icon == "lock")
            {
                DrawLockGlyph(g, cx, cy + 1f, accent, 3.0f);
            }
        }

        private void DrawEmptyState(Graphics g, DateTime now, GuardMode mode, RectangleF vp)
        {
            FillRound(g, vp, 14, Color.FromArgb(14, 24, 41));
            DrawRound(g, vp, 14, Color.FromArgb(30, 49, 74), 1f);

            FinalAction action = _settings.Action;
            bool resume = _engine.PostRebootResume;
            string icon = "spinner";
            Color accent = ColLightCyan;
            string title = "正在连接 OpenCode 服务";
            string sub = "正在读取本机 OpenCode 服务与运行中的任务，请稍候…";

            if (resume)
            {
                switch (mode)
                {
                    case GuardMode.Countdown:
                    {
                        int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                        icon = "power"; accent = ColAmber;
                        title = "重启后继续关机";
                        sub = "已重新登录 Windows，正在等待关机倒计时结束（" + sec + " 秒）；如需继续使用电脑，请点击「取消关机」。";
                        break;
                    }
                    case GuardMode.Cancelled:
                    {
                        icon = "pause"; accent = Color.FromArgb(148, 163, 184);
                        title = "已取消重启后关机";
                        sub = "重启后的收尾关机已取消；点击右下角「重新启用」可再次进入关机倒计时。";
                        break;
                    }
                    case GuardMode.ActionIssued:
                    {
                        icon = "power"; accent = ColAmber;
                        title = "正在关闭计算机";
                        sub = "关机命令已经提交，系统即将关闭。";
                        break;
                    }
                    case GuardMode.ActionFailed:
                    {
                        icon = "warn"; accent = ColRed;
                        title = "关机命令执行失败";
                        sub = (_engine.ActionError ?? "未知错误") + "。请点击「重试关机」，或手动关闭计算机。";
                        break;
                    }
                    case GuardMode.DryRunDone:
                    {
                        icon = "check"; accent = ColGreen;
                        title = "试运行完成（未执行关机）";
                        sub = "已满足重启后收尾的关机条件；本次为试运行，没有真正关闭计算机。";
                        break;
                    }
                }
            }
            else
            {
                switch (mode)
                {
                    case GuardMode.ConfirmingEmpty:
                    {
                        int rem = (int)Math.Ceiling(_engine.RemainingConfirm(now));
                        icon = "check"; accent = ColGreen;
                        if (_engine.ManualServiceStop)
                        {
                            title = "服务已手动停止";
                            sub = "OpenCode 后台服务已停止，正在确认没有残留任务… 还需 " + rem + " 秒进入" + FinalActions.CountdownLogVerb(action) + "。";
                        }
                        else
                        {
                            title = "任务已全部结束";
                            sub = "未检测到运行中的任务，正在确认没有新任务… 还需 " + rem + " 秒进入" + FinalActions.CountdownLogVerb(action) + "。";
                        }
                        break;
                    }
                    case GuardMode.Countdown:
                    {
                        int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                        icon = action == FinalAction.Lock ? "lock" : "power";
                        accent = ColAmber;
                        title = FinalActions.CountdownTitle(action);
                        sub = "正在等待倒计时结束（" + sec + " 秒）；如需继续使用电脑，请点击「" + FinalActions.CancelButton(action) + "」。";
                        break;
                    }
                    case GuardMode.Cancelled:
                    {
                        icon = "pause"; accent = Color.FromArgb(148, 163, 184);
                        title = CancelledTitle(action);
                        sub = "任务监测仍在继续，但不会执行「" + FinalActions.Label(action) + "」。点击右下角「重新启用」可再次启用。";
                        break;
                    }
                    case GuardMode.Offline:
                    {
                        icon = "spinner"; accent = ColAmber;
                        title = "正在重连 OpenCode 服务";
                        sub = "暂时连不上本机 OpenCode 服务（已离线 " + (int)_engine.OfflineElapsed(now) + " 秒）。连接恢复后会继续监测；离线满 " +
                              FmtNum(_settings.OutageGraceSeconds) + " 秒仍未连上，将按任务已结束处理。";
                        break;
                    }
                    case GuardMode.OfflineZero:
                    {
                        icon = "spinner"; accent = ColAmber;
                        title = "OpenCode 服务离线，按任务结束处理";
                        sub = "OpenCode 离线已超过 " + FmtNum(_settings.OutageGraceSeconds) + " 秒，视为没有运行中的任务。正在确认结束状态，确认后将进入" + FinalActions.CountdownLogVerb(action) + "。";
                        break;
                    }
                    case GuardMode.Unknown:
                    {
                        string reason = "OpenCode 服务状态异常";
                        if (_engine.Last != null)
                        {
                            if (!string.IsNullOrEmpty(_engine.Last.Error)) reason = _engine.Last.Error;
                            else if (!string.IsNullOrEmpty(_engine.Last.JobsError)) reason = _engine.Last.JobsError;
                        }
                        icon = "warn"; accent = ColAmber;
                        title = "暂时无法确认任务状态";
                        sub = reason + "。正在自动重试；状态不明时不会自动执行任何动作。";
                        break;
                    }
                    case GuardMode.DryRunDone:
                    {
                        icon = "check"; accent = ColGreen;
                        title = "试运行完成（未执行）";
                        sub = FinalActions.DryRunSubtitle(action);
                        break;
                    }
                    case GuardMode.ActionIssued:
                    {
                        FinalAction issued = _engine.IssuedAction ?? action;
                        icon = "power"; accent = ColAmber;
                        title = FinalActions.IssuedTitle(issued);
                        sub = FinalActions.IssuedSubtitle(issued);
                        break;
                    }
                    case GuardMode.Locked:
                    {
                        icon = "lock"; accent = ColLightCyan;
                        title = "已锁定屏幕";
                        sub = "全部任务已结束，屏幕已锁定。解锁后点击右下角「重新启用」可继续监测。";
                        break;
                    }
                    case GuardMode.ActionFailed:
                    {
                        FinalAction failed = _engine.FailedAction ?? action;
                        icon = "warn"; accent = ColRed;
                        title = FinalActions.FailTitle(failed);
                        sub = (_engine.ActionError ?? "未知错误") + "。请点击「" + FinalActions.RetryButton(action) + "」，或手动处理。";
                        break;
                    }
                }
            }

            float cx = vp.X + vp.Width / 2f;
            float cy = vp.Y + 67f;
            DrawEmptyIcon(g, icon, cx, cy, accent);
            DrawText(g, title, _fEmptyTitle, ColText, new RectangleF(vp.X + 40, vp.Y + 104, vp.Width - 80, 28), FmtCC);
            DrawText(g, sub, _fEmptySub, ColSub, new RectangleF(vp.X + 70, vp.Y + 136, vp.Width - 140, 64), FmtWrapCenter);
        }

        private void DrawRuleStrip(Graphics g, DateTime now, GuardMode mode)
        {
            RectangleF r = new RectangleF(28, 556, 824, 44);
            Color fill = Color.FromArgb(15, 26, 44);
            Color border = Color.FromArgb(29, 48, 73);
            Color dot = ColCyan;
            bool pulse = false;
            TextSeg[] segs;
            FinalAction action = _settings.Action;
            bool resume = _engine.PostRebootResume;

            if (mode == GuardMode.Countdown)
            {
                fill = Color.FromArgb(43, 32, 15); border = Color.FromArgb(161, 98, 7); dot = ColAmber; pulse = true;
                int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                if (resume)
                {
                    segs = new TextSeg[] {
                        new TextSeg("重启后收尾", _fButton, Color.FromArgb(253, 230, 138)),
                        new TextSeg("  ·  已重新登录，剩余 " + sec + " 秒将关闭计算机；可点击「取消关机」中止。", _fSmall, Color.FromArgb(254, 243, 199))
                    };
                }
                else
                {
                    segs = new TextSeg[] {
                        new TextSeg(FinalActions.Label(action) + "倒计时", _fButton, Color.FromArgb(253, 230, 138)),
                        new TextSeg("  ·  所有任务已结束，剩余 " + sec + " 秒将" + CountdownActionPhrase(action) + "；可点击「" + FinalActions.CancelButton(action) + "」中止。", _fSmall, Color.FromArgb(254, 243, 199))
                    };
                }
            }
            else if (mode == GuardMode.Cancelled)
            {
                fill = Color.FromArgb(27, 35, 48); border = Color.FromArgb(51, 70, 95); dot = Color.FromArgb(148, 163, 184);
                if (resume)
                {
                    segs = new TextSeg[] {
                        new TextSeg("重启后关机已取消", _fButton, Color.FromArgb(203, 213, 225)),
                        new TextSeg("  ·  不会关闭计算机；点击「重新启用」可再次进入关机倒计时。", _fSmall, Color.FromArgb(148, 163, 184))
                    };
                }
                else
                {
                    segs = new TextSeg[] {
                        new TextSeg("「" + FinalActions.Label(action) + "」已取消", _fButton, Color.FromArgb(203, 213, 225)),
                        new TextSeg("  ·  仅继续监测任务，不会执行该动作；点击「重新启用」可重新启用。", _fSmall, Color.FromArgb(148, 163, 184))
                    };
                }
            }
            else if (mode == GuardMode.DryRunDone)
            {
                fill = Color.FromArgb(14, 41, 36); border = Color.FromArgb(30, 106, 88); dot = ColGreen;
                segs = new TextSeg[] {
                    new TextSeg("试运行完成", _fButton, Color.FromArgb(110, 231, 183)),
                    new TextSeg("  ·  已满足「" + FinalActions.Label(resume ? FinalAction.Shutdown : action) + "」条件；--dry-run 模式未执行任何电源动作。", _fSmall, Color.FromArgb(167, 243, 208))
                };
            }
            else if (mode == GuardMode.ActionFailed)
            {
                fill = Color.FromArgb(42, 21, 24); border = Color.FromArgb(127, 29, 29); dot = ColRed;
                FinalAction failed = _engine.FailedAction ?? action;
                segs = new TextSeg[] {
                    new TextSeg("执行失败", _fButton, Color.FromArgb(252, 165, 165)),
                    new TextSeg("  ·  " + GuardHelpers.OneLine(_engine.ActionError ?? "未知错误", 56) + "；请点击「" + FinalActions.RetryButton(action) + "」，或手动处理。", _fSmall, Color.FromArgb(254, 202, 202))
                };
            }
            else if (mode == GuardMode.ActionIssued)
            {
                fill = Color.FromArgb(38, 29, 14); border = Color.FromArgb(124, 84, 21); dot = ColAmber; pulse = true;
                FinalAction issued = _engine.IssuedAction ?? action;
                segs = new TextSeg[] {
                    new TextSeg(FinalActions.Label(issued) + "中", _fButton, Color.FromArgb(253, 230, 138)),
                    new TextSeg("  ·  " + FinalActions.IssuedSubtitle(issued), _fSmall, Color.FromArgb(254, 243, 199))
                };
            }
            else if (mode == GuardMode.Locked)
            {
                fill = Color.FromArgb(15, 36, 46); border = Color.FromArgb(31, 106, 122); dot = ColLightCyan;
                segs = new TextSeg[] {
                    new TextSeg("屏幕已锁定", _fButton, Color.FromArgb(186, 230, 253)),
                    new TextSeg("  ·  全部任务已结束；解锁后可点击「重新启用」继续监测与自动锁屏。", _fSmall, Color.FromArgb(186, 230, 253))
                };
            }
            else if (mode == GuardMode.Unknown)
            {
                fill = Color.FromArgb(38, 29, 14); border = Color.FromArgb(124, 84, 21); dot = ColAmber;
                segs = new TextSeg[] {
                    new TextSeg("安全保护", _fButton, Color.FromArgb(253, 230, 138)),
                    new TextSeg("  ·  无法确认任务状态时不会自动执行任何动作，正在自动重试…", _fSmall, Color.FromArgb(254, 243, 199))
                };
            }
            else if (mode == GuardMode.Offline || mode == GuardMode.OfflineZero)
            {
                fill = Color.FromArgb(38, 29, 14); border = Color.FromArgb(124, 84, 21); dot = ColAmber; pulse = true;
                segs = new TextSeg[] {
                    new TextSeg("服务离线", _fButton, Color.FromArgb(253, 230, 138)),
                    new TextSeg("  ·  离线满 " + FmtNum(_settings.OutageGraceSeconds) + " 秒仍未连上，将视为任务全部结束。", _fSmall, Color.FromArgb(254, 243, 199))
                };
            }
            else if (_engine.Cancelled)
            {
                fill = Color.FromArgb(27, 35, 48); border = Color.FromArgb(51, 70, 95); dot = Color.FromArgb(148, 163, 184);
                segs = new TextSeg[] {
                    new TextSeg("自动收尾已取消", _fButton, Color.FromArgb(203, 213, 225)),
                    new TextSeg("  ·  当前仅监测任务，不会执行「" + FinalActions.Label(action) + "」；点击「重新启用」可重新启用。", _fSmall, Color.FromArgb(148, 163, 184))
                };
            }
            else
            {
                segs = new TextSeg[] {
                    new TextSeg(FinalActions.RuleName(action), _fButton, Color.FromArgb(215, 230, 247)),
                    new TextSeg("  ·  " + FinalActions.RuleTail(action, _settings.EmptyConfirmSeconds, _settings.CountdownSeconds), _fSmall, Color.FromArgb(147, 168, 196))
                };
            }

            FillRound(g, r, 11, fill);
            DrawRound(g, r, 11, border, 1f);
            DrawStatusDot(g, r.X + 20, r.Y + r.Height / 2f, 3.5f, dot, pulse, Pulse());
            DrawInlineSegments(g, r.X + 34, r.Y + r.Height / 2f, r.Right - 14, segs);
        }

        private void DrawFooter(Graphics g, DateTime now, GuardMode mode, LayoutMap m)
        {
            FinalAction action = _settings.Action;
            bool resume = _engine.PostRebootResume;
            string info;
            if (resume)
            {
                info = "重启后收尾  ·  登录后自动关机  ·  可取消";
            }
            else if (_engine.Last == null)
            {
                info = "正在读取 OpenCode 服务…";
            }
            else
            {
                string ep = GuardHelpers.EndpointLabel(_engine.Last.Endpoint);
                info = "服务 " + ep + "  ·  最近检查 " + _engine.Last.PolledAtUtc.ToLocalTime().ToString("HH:mm:ss");
            }
            if (_settings.DryRun) info += "  ·  DRY-RUN 试运行";

            float buttonsLeft = m.Exit.X;
            if (m.ShowRefresh) buttonsLeft = Math.Min(buttonsLeft, m.Refresh.X);
            if (m.ShowStop) buttonsLeft = Math.Min(buttonsLeft, m.StopService.X);
            if (m.HasCancel) buttonsLeft = Math.Min(buttonsLeft, m.Cancel.X);
            if (m.HasRestore) buttonsLeft = Math.Min(buttonsLeft, m.Restore.X);
            if (m.HasRetry) buttonsLeft = Math.Min(buttonsLeft, m.Retry.X);
            if (m.HasRecycle) buttonsLeft = Math.Min(buttonsLeft, m.Recycle.X);
            DrawText(g, info, _fSmall, Color.FromArgb(107, 126, 154), new RectangleF(30, 614, Math.Max(80, buttonsLeft - 30 - 12), 34), FmtLC);

            DrawButton(g, "退出", m.Exit, "secondary", _hover == "exit");
            if (m.ShowRefresh) DrawButton(g, "立即刷新", m.Refresh, "secondary", _hover == "refresh");
            if (m.ShowStop)
            {
                string stopLabel = _stopBusy ? "正在停止服务…" : "停止 OpenCode 服务";
                DrawButton(g, stopLabel, m.StopService, "stop", _hover == "stop", m.StopEnabled);
            }
            if (m.HasCancel)
            {
                string label = resume ? "取消关机" : FinalActions.CancelButton(action);
                DrawButton(g, label, m.Cancel, "amber", _hover == "cancel");
            }
            if (m.HasRestore) DrawButton(g, "重新启用", m.Restore, "primary", _hover == "restore");
            if (m.HasRetry)
            {
                string label = resume ? "重试关机" : FinalActions.RetryButton(action);
                DrawButton(g, label, m.Retry, "danger", _hover == "retry");
            }
            if (m.HasRecycle) DrawButton(g, "再测一轮", m.Recycle, "primary", _hover == "recycle");
        }

        private static string FmtNum(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.0001) return ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
