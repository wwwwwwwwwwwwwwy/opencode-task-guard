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
                else if (key == "--fixture" || key == "--confirm" || key == "--countdown" || key == "--interval" ||
                         key == "--outage" || key == "--log-dir" || key == "--shutdown-program" || key == "--exit-after")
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
                }
            }

            if (s.PollIntervalSeconds < 0.1) s.PollIntervalSeconds = 0.1;
            if (s.EmptyConfirmSeconds < 0) s.EmptyConfirmSeconds = 0;
            if (s.CountdownSeconds < 0.2) s.CountdownSeconds = 0.2;
            if (s.OutageGraceSeconds < 0.5) s.OutageGraceSeconds = 0.5;
            if (s.AutoExitSeconds < 0) s.AutoExitSeconds = 0;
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
            return "OpenCode 任务守卫 v1.0\n\n" +
                   "双击后自动识别正在运行的 OpenCode 会话与后台作业，持续监测；\n" +
                   "全部结束后，确认 6 秒无新任务 → 15 秒关机倒计时 → 关闭计算机。\n\n" +
                   "参数：\n" +
                   "  --dry-run          试运行：只监测和记录日志，不真正关机\n" +
                   "  --interval=秒      刷新间隔（默认 2）\n" +
                   "  --confirm=秒       无任务确认时长（默认 6）\n" +
                   "  --countdown=秒     关机倒计时时长（默认 15）\n" +
                   "  --outage=秒        服务离线多久后视为无任务（默认 30）\n" +
                   "  --log-dir=目录     日志目录（默认 %LOCALAPPDATA%\\OpenCodeTaskGuard）\n" +
                   "  --help             显示本帮助\n";
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool help;
            GuardSettings settings = GuardOptions.Parse(args, out help);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\OpenCodeTaskGuard.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    if (help)
                    {
                        MessageBox.Show(GuardOptions.HelpText(), "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                    }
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
                    return 0;
                }

                if (help)
                {
                    MessageBox.Show(GuardOptions.HelpText(), "OpenCode 任务守卫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                try { NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
                catch { try { NativeMethods.SetProcessDPIAware(); } catch { } }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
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
            }
            return 0;
        }
    }

    public class GuardForm : Form
    {
        private const int LogicalW = 880;
        private const int LogicalH = 680;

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
        private Font _fMetric, _fMetricLabel, _fCardTitle, _fCardDetail, _fBadge, _fLive, _fEmptyTitle, _fEmptySub, _fButton;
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

        public GuardForm(GuardSettings settings)
        {
            _settings = settings;
            _log = new GuardLog(settings.LogDir);
            _engine = new GuardEngine(settings, _log);
            _provider = string.IsNullOrEmpty(settings.Fixture)
                ? (IPollProvider)new OpenCodeClient()
                : (IPollProvider)new FixtureProvider(settings.Fixture);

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
        }

        private Font MakeFont(float size, FontStyle style)
        {
            return new Font(_family, size, style, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            Font[] fonts = new Font[] { _fTitlebar, _fTiny, _fSmall, _fBody, _fH2, _fHeroLabel, _fHeroTitle, _fHeroSub,
                _fMetric, _fMetricLabel, _fCardTitle, _fCardDetail, _fBadge, _fLive, _fEmptyTitle, _fEmptySub, _fButton };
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
            _log.Write("==== OpenCode 任务守卫 v1.0 启动" + (_settings.DryRun ? " [DRY-RUN 试运行]" : "") + " ====");
            _log.Write("配置: 轮询 " + FmtNum(_settings.PollIntervalSeconds) + "s，无任务确认 " + FmtNum(_settings.EmptyConfirmSeconds) +
                       "s，关机倒计时 " + FmtNum(_settings.CountdownSeconds) + "s，离线宽限 " + FmtNum(_settings.OutageGraceSeconds) + "s" +
                       (string.IsNullOrEmpty(_settings.Fixture) ? "" : "，fixture=" + _settings.Fixture));
            if (_settings.AutoExitSeconds > 0)
                _autoExitAtUtc = DateTime.UtcNow.AddSeconds(_settings.AutoExitSeconds);
            _timer.Start();
            StartPolling();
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
                    ExecuteShutdown();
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

        private void ExecuteShutdown()
        {
            if (_engine.ShutdownIssued) return;
            try
            {
                string program = ShutdownCommand.ProgramPath(_settings);
                _engine.MarkShutdownIssued(program, ShutdownCommand.Arguments);
                Process p = ShutdownCommand.Start(_settings);
                if (p == null)
                    _engine.MarkShutdownFailed("未能启动关机程序");
                else
                    _log.Write("关机程序已启动，PID " + p.Id);
            }
            catch (Exception ex)
            {
                _engine.MarkShutdownFailed(ex.Message);
            }
            Invalidate();
        }

        private void RequestExit()
        {
            if (_closing) return;
            GuardMode mode = _engine.Mode(DateTime.UtcNow);
            if (mode == GuardMode.Cancelled || mode == GuardMode.DryRunDone || mode == GuardMode.ShutdownFailed)
            {
                _allowClose = true;
                Close();
                return;
            }
            string msg;
            if (mode == GuardMode.Countdown)
                msg = "关机倒计时正在进行。\n\n现在退出会取消自动关机，电脑将保持开机。\n确定退出吗？";
            else if (mode == GuardMode.ShutdownIssued)
                msg = "关机命令已经提交，系统即将关闭。\n\n确定关闭这个监视窗口吗？";
            else
                msg = "退出后将停止监测 OpenCode 任务，也不会自动关机。\n\n确定退出吗？";
            DialogResult r = MessageBox.Show(this, msg, "OpenCode 任务守卫", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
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
                string extra = mode == GuardMode.ShutdownIssued ? "（关机命令已提交）" : (_engine.Cancelled ? "（自动关机已取消）" : "");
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
            public RectangleF Refresh, Exit;
            public RectangleF Cancel, Restore, Retry, Recycle;
            public bool HasCancel, HasRestore, HasRetry, HasRecycle;
            public RectangleF Viewport, Rule, ScrollTrack, ScrollThumb;
            public bool HasScroll;
            public float MaxScroll;
            public float CardWidth;
        }

        private LayoutMap ComputeLayout(GuardMode mode)
        {
            LayoutMap m = new LayoutMap();
            m.Close = new RectangleF(846, 8, 26, 26);
            m.Min = new RectangleF(810, 8, 26, 26);
            m.Exit = new RectangleF(778, 620, 74, 34);
            m.Refresh = new RectangleF(682, 620, 88, 34);

            float thirdRight = 682 - 8;
            if (mode == GuardMode.Countdown)
            {
                m.Cancel = new RectangleF(thirdRight - 112, 620, 112, 34);
                m.HasCancel = true;
            }
            else if (mode == GuardMode.ShutdownFailed)
            {
                m.Retry = new RectangleF(thirdRight - 100, 620, 100, 34);
                m.HasRetry = true;
            }
            else if (mode == GuardMode.DryRunDone)
            {
                m.Recycle = new RectangleF(thirdRight - 100, 620, 100, 34);
                m.HasRecycle = true;
            }
            else if (_engine.Cancelled && mode != GuardMode.ShutdownIssued)
            {
                m.Restore = new RectangleF(thirdRight - 118, 620, 118, 34);
                m.HasRestore = true;
            }

            m.Viewport = new RectangleF(28, 232, 824, 316);
            m.Rule = new RectangleF(28, 560, 824, 46);

            bool hasTasks = mode == GuardMode.Monitoring && _engine.Last != null && _engine.Last.Items.Count > 0;
            int n = hasTasks ? _engine.Last.Items.Count : 0;
            float contentH = n > 0 ? n * 72 + (n - 1) * 8 : 0;
            m.HasScroll = hasTasks && contentH > m.Viewport.Height + 0.01f;
            m.MaxScroll = m.HasScroll ? contentH - m.Viewport.Height : 0;
            if (_scroll > m.MaxScroll) _scroll = m.MaxScroll;
            if (_scroll < 0) _scroll = 0;
            m.CardWidth = m.HasScroll ? 810 : 824;
            if (m.HasScroll)
            {
                float trackW = 4;
                float x = m.Viewport.Right - trackW;
                m.ScrollTrack = new RectangleF(x, m.Viewport.Y, trackW, m.Viewport.Height);
                float thumbH = Math.Max(30, m.Viewport.Height * m.Viewport.Height / contentH);
                float thumbY = m.Viewport.Y + (_scroll / m.MaxScroll) * (m.Viewport.Height - thumbH);
                m.ScrollThumb = new RectangleF(x, thumbY, trackW, thumbH);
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
            if (m.Exit.Contains(q)) return "exit";
            if (m.Refresh.Contains(q)) return "refresh";
            if (m.HasCancel && m.Cancel.Contains(q)) return "cancel";
            if (m.HasRestore && m.Restore.Contains(q)) return "restore";
            if (m.HasRetry && m.Retry.Contains(q)) return "retry";
            if (m.HasRecycle && m.Recycle.Contains(q)) return "recycle";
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
                _engine.RestoreAutoShutdown();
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

        private void DrawButton(Graphics g, string text, RectangleF rect, string style, bool hover)
        {
            Color fill, border, textColor;
            if (style == "primary")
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
            else
            {
                fill = hover ? Color.FromArgb(28, 49, 80) : Color.FromArgb(20, 35, 58);
                border = hover ? Color.FromArgb(63, 99, 146) : Color.FromArgb(43, 70, 104);
                textColor = Color.FromArgb(220, 232, 247);
            }
            FillRound(g, rect, 9, fill);
            DrawRound(g, rect, 9, border, 1f);
            DrawText(g, text, _fButton, textColor, rect, FmtCC);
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
            // Subtle top sheen, no hard-edged shapes.
            using (LinearGradientBrush sheen = new LinearGradientBrush(new PointF(0, 0), new PointF(0, D(220)),
                Color.FromArgb(26, 38, 92, 180), Color.FromArgb(0, 38, 92, 180)))
                g.FillRectangle(sheen, new RectangleF(0, 0, ClientSize.Width, D(220)));

            DrawTitlebar(g, map);
            DrawHero(g, now, mode);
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
            DrawText(g, "v1.0", _fTiny, ColMuted, new RectangleF(60 + tw + 8, 12, 40, 24), FmtLC);
            float vw = MeasureDip(g, "v1.0", _fTiny, FmtSeg);
            if (_settings.DryRun)
            {
                RectangleF pill = new RectangleF(60 + tw + 8 + vw + 8, 15, 48, 18);
                DrawPill(g, pill, "试运行", _fBadge, Color.FromArgb(58, 42, 14), Color.FromArgb(180, 110, 20), ColAmber, 9);
            }

            bool closeHover = _hover == "close";
            bool minHover = _hover == "min";
            if (closeHover)
            {
                FillRound(g, m.Close, 6, Color.FromArgb(196, 43, 28));
            }
            else if (minHover)
            {
                FillRound(g, m.Min, 6, Color.FromArgb(27, 43, 68));
            }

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

        private struct HeroInfo
        {
            public string Title, Subtitle, Metric, MetricLabel;
            public Color Accent;
            public bool Pulse;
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
                    sub += "；全部结束后将自动关机。";
                    if (!s.JobsOk) sub += " 后台作业接口异常，仅显示会话。";
                    if (_engine.Cancelled) sub += " 自动关机已取消。";
                    h.Subtitle = sub;
                    break;
                }
                case GuardMode.ConfirmingEmpty:
                {
                    int rem = (int)Math.Ceiling(_engine.RemainingConfirm(now));
                    h.Title = "任务已全部结束";
                    h.Subtitle = "正在确认没有新任务，约 " + rem + " 秒后进入关机倒计时。";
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
                    h.Title = "准备自动关机";
                    h.Subtitle = "所有任务已结束，倒计时结束后将关闭计算机；点击「取消关机」可中止。";
                    h.Accent = ColAmber;
                    h.Metric = sec.ToString();
                    h.MetricLabel = "秒后关机";
                    h.Pulse = true;
                    break;
                }
                case GuardMode.Cancelled:
                {
                    h.Title = "已取消自动关机";
                    h.Subtitle = "任务监测仍在继续，但不会自动关机；点击「恢复自动关机」可重新启用。";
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
                    h.Subtitle = "OpenCode 已离线超过 " + FmtNum(_settings.OutageGraceSeconds) + " 秒，视为没有运行中的任务；还需 " + rem + " 秒确认后进入关机倒计时。";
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
                    h.Subtitle = reason + "；正在重试，状态不明时不会自动关机。";
                    h.Accent = ColRed;
                    h.Metric = "?";
                    h.MetricLabel = "暂不关机";
                    break;
                }
                case GuardMode.DryRunDone:
                {
                    h.Title = "试运行完成（未关机）";
                    h.Subtitle = "已满足自动关机条件。本次使用 --dry-run 试运行，没有执行真正的关机命令。";
                    h.Accent = ColGreen;
                    h.Metric = "0";
                    h.MetricLabel = "个任务运行中";
                    break;
                }
                case GuardMode.ShutdownIssued:
                {
                    h.Title = "正在关闭计算机…";
                    h.Subtitle = "关机命令已经提交（shutdown /s /t 0），系统即将关闭。";
                    h.Accent = ColAmber;
                    h.Metric = "0";
                    h.MetricLabel = "任务已结束";
                    break;
                }
                case GuardMode.ShutdownFailed:
                {
                    h.Title = "关机命令执行失败";
                    h.Subtitle = "错误：" + (_engine.ShutdownError ?? "未知错误") + "；请点击「重试关机」，或手动关闭计算机。";
                    h.Accent = ColRed;
                    h.Metric = "!";
                    h.MetricLabel = "关机失败";
                    break;
                }
            }
            return h;
        }

        private void DrawHero(Graphics g, DateTime now, GuardMode mode)
        {
            HeroInfo h = Hero(now, mode);
            RectangleF r = new RectangleF(28, 56, 824, 132);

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

            DrawText(g, "当前状态", _fHeroLabel, ColMuted, new RectangleF(r.X + 24, r.Y + 13, 120, 20), FmtLC);
            DrawStatusDot(g, r.X + 32, r.Y + 57, 4.6f, h.Accent, h.Pulse, Pulse());
            DrawText(g, h.Title, _fHeroTitle, ColText, new RectangleF(r.X + 48, r.Y + 35, r.Width - 48 - 166, 42), FmtLC);
            DrawText(g, h.Subtitle, _fHeroSub, ColSub, new RectangleF(r.X + 24, r.Y + 80, r.Width - 24 - 166 - 24, 44), FmtWrapLeft);

            using (Pen pen = new Pen(Color.FromArgb(38, 70, 104), D(1f)))
                g.DrawLine(pen, D(r.Right - 150), D(r.Y + 24), D(r.Right - 150), D(r.Y + 108));

            DrawText(g, h.Metric, _fMetric, h.Accent, new RectangleF(r.Right - 150, r.Y + 16, 128, 58), FmtCC);
            DrawText(g, h.MetricLabel, _fMetricLabel, ColSub, new RectangleF(r.Right - 150, r.Y + 82, 128, 22), FmtCC);
        }

        private void DrawSectionHeader(Graphics g, DateTime now, GuardMode mode)
        {
            string label = mode == GuardMode.Monitoring ? "正在运行的任务" : "任务状态";
            DrawText(g, label, _fH2, ColText, new RectangleF(28, 202, 220, 26), FmtLC);
            float lw = MeasureDip(g, label, _fH2, FmtSeg);
            if (mode == GuardMode.Monitoring && _engine.Last != null && _engine.Last.Items.Count > 0)
            {
                string cnt = _engine.Last.Items.Count.ToString();
                float cw = Math.Max(26, MeasureDip(g, cnt, _fBadge, FmtSeg) + 16);
                RectangleF pill = new RectangleF(28 + lw + 10, 205, cw, 20);
                DrawPill(g, pill, cnt, _fBadge, Color.FromArgb(18, 48, 78), Color.FromArgb(40, 96, 142), ColLightCyan, 10);
            }
            string right;
            if (_engine.Last == null)
                right = "每 " + FmtNum(_settings.PollIntervalSeconds) + " 秒自动刷新  ·  等待首次检查";
            else
                right = "每 " + FmtNum(_settings.PollIntervalSeconds) + " 秒自动刷新  ·  最近检查 " + _engine.Last.PolledAtUtc.ToLocalTime().ToString("HH:mm:ss");
            DrawText(g, right, _fSmall, ColMuted, new RectangleF(432, 202, 420, 26), FmtRC);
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
                float y = vp.Y + i * 80 - _scroll;
                if (y + 72 <= vp.Y || y >= vp.Bottom) continue;
                DrawTaskCard(g, _engine.Last.Items[i], new RectangleF(vp.X, y, map.CardWidth, 72), pulse);
            }
            g.Restore(st);

            if (map.HasScroll)
            {
                FillRound(g, map.ScrollTrack, 2, Color.FromArgb(22, 39, 62));
                bool hot = _hover == "scroll" || _draggingScroll;
                FillRound(g, map.ScrollThumb, 2, hot ? Color.FromArgb(96, 146, 198) : Color.FromArgb(58, 96, 140));
            }
        }

        private void DrawTaskCard(Graphics g, TaskItem it, RectangleF c, float pulse)
        {
            bool session = it.Kind == "session";
            using (GraphicsPath p = RoundedPath(R(c), D(12)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(17, 29, 48)))
                g.FillPath(b, p);
            DrawRound(g, c, 12, Color.FromArgb(33, 55, 84), 1f);

            Color accent = session ? ColCyan : ColViolet;
            FillRound(g, new RectangleF(c.X + 14, c.Y + 18, 3, 36), 1.5f, accent);

            RectangleF badge = new RectangleF(c.X + 26, c.Y + 14, 44, 20);
            Color bFill = session ? Color.FromArgb(15, 51, 75) : Color.FromArgb(36, 28, 69);
            Color bBorder = session ? Color.FromArgb(30, 90, 126) : Color.FromArgb(70, 55, 138);
            Color bText = session ? Color.FromArgb(125, 211, 252) : Color.FromArgb(196, 181, 253);
            DrawPill(g, badge, session ? "会话" : "作业", _fBadge, bFill, bBorder, bText, 10);

            DrawText(g, it.Title, _fCardTitle, ColText, new RectangleF(c.X + 80, c.Y + 10, c.Width - 172, 24), FmtLC);

            RectangleF live = new RectangleF(c.Right - 82, c.Y + 13, 68, 22);
            FillRound(g, live, 11, Color.FromArgb(13, 44, 39));
            DrawRound(g, live, 11, Color.FromArgb(27, 96, 78), 1f);
            DrawStatusDot(g, live.X + 12, live.Y + 11, 3.0f, ColGreen, true, pulse);
            DrawText(g, "运行中", _fLive, Color.FromArgb(110, 231, 183), new RectangleF(live.X + 19, live.Y, 44, 22), FmtLC);

            DrawText(g, it.Detail, _fCardDetail, Color.FromArgb(147, 168, 196), new RectangleF(c.X + 80, c.Y + 38, c.Width - 80 - 26, 22), FmtLC);
        }

        private void DrawIconCircle(Graphics g, float cx, float cy, float rad, Color accent, int fillAlpha, int borderAlpha)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(fillAlpha, accent)))
                g.FillEllipse(b, D(cx - rad), D(cy - rad), D(rad * 2f), D(rad * 2f));
            using (Pen p = new Pen(Color.FromArgb(borderAlpha, accent), D(1.25f)))
                g.DrawEllipse(p, D(cx - rad), D(cy - rad), D(rad * 2f), D(rad * 2f));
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
        }

        private void DrawEmptyState(Graphics g, DateTime now, GuardMode mode, RectangleF vp)
        {
            FillRound(g, vp, 14, Color.FromArgb(14, 24, 41));
            DrawRound(g, vp, 14, Color.FromArgb(30, 49, 74), 1f);

            string icon = "spinner";
            Color accent = ColLightCyan;
            string title = "正在连接 OpenCode 服务";
            string sub = "正在读取本机 OpenCode 服务与运行中的任务，请稍候…";

            switch (mode)
            {
                case GuardMode.ConfirmingEmpty:
                {
                    int rem = (int)Math.Ceiling(_engine.RemainingConfirm(now));
                    icon = "check"; accent = ColGreen;
                    title = "任务已全部结束";
                    sub = "未检测到运行中的任务，正在确认没有新任务… 还需 " + rem + " 秒进入关机倒计时。";
                    break;
                }
                case GuardMode.Countdown:
                {
                    int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                    icon = "power"; accent = ColAmber;
                    title = "所有任务已结束";
                    sub = "正在等待关机倒计时结束（" + sec + " 秒）；如需继续使用电脑，请点击「取消关机」。";
                    break;
                }
                case GuardMode.Cancelled:
                {
                    icon = "pause"; accent = Color.FromArgb(148, 163, 184);
                    title = "已取消自动关机";
                    sub = "任务监测仍在继续，但不会自动关机。点击右下角「恢复自动关机」可重新启用。";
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
                    sub = "OpenCode 离线已超过 " + FmtNum(_settings.OutageGraceSeconds) + " 秒，视为没有运行中的任务。正在确认结束状态，确认后将进入关机倒计时。";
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
                    sub = reason + "。正在自动重试；状态不明时不会自动关机。";
                    break;
                }
                case GuardMode.DryRunDone:
                {
                    icon = "check"; accent = ColGreen;
                    title = "试运行完成（未执行关机）";
                    sub = "已满足全部自动关机条件；本次为试运行模式，仅记录日志，没有真正关闭计算机。";
                    break;
                }
                case GuardMode.ShutdownIssued:
                {
                    icon = "power"; accent = ColAmber;
                    title = "正在关闭计算机";
                    sub = "关机命令已经提交，系统即将关闭。";
                    break;
                }
                case GuardMode.ShutdownFailed:
                {
                    icon = "warn"; accent = ColRed;
                    title = "关机命令执行失败";
                    sub = (_engine.ShutdownError ?? "未知错误") + "。请点击「重试关机」，或手动关闭计算机。";
                    break;
                }
            }

            float cx = vp.X + vp.Width / 2f;
            float cy = vp.Y + 86f;
            DrawEmptyIcon(g, icon, cx, cy, accent);
            DrawText(g, title, _fEmptyTitle, ColText, new RectangleF(vp.X + 40, vp.Y + 128, vp.Width - 80, 30), FmtCC);
            DrawText(g, sub, _fEmptySub, ColSub, new RectangleF(vp.X + 72, vp.Y + 162, vp.Width - 144, 70), FmtWrapCenter);
        }

        private void DrawRuleStrip(Graphics g, DateTime now, GuardMode mode)
        {
            RectangleF r = new RectangleF(28, 560, 824, 46);
            Color fill = Color.FromArgb(15, 26, 44);
            Color border = Color.FromArgb(29, 48, 73);
            Color dot = ColCyan;
            bool pulse = false;
            TextSeg[] segs;

            if (mode == GuardMode.Countdown)
            {
                fill = Color.FromArgb(43, 32, 15); border = Color.FromArgb(161, 98, 7); dot = ColAmber; pulse = true;
                int sec = (int)Math.Ceiling(_engine.RemainingCountdown(now));
                segs = new TextSeg[] {
                    new TextSeg("关机倒计时", _fButton, Color.FromArgb(253, 230, 138)),
                    new TextSeg("  ·  所有任务已结束，剩余 " + sec + " 秒将关闭计算机；可点击「取消关机」中止。", _fSmall, Color.FromArgb(254, 243, 199))
                };
            }
            else if (mode == GuardMode.Cancelled)
            {
                fill = Color.FromArgb(27, 35, 48); border = Color.FromArgb(51, 70, 95); dot = Color.FromArgb(148, 163, 184);
                segs = new TextSeg[] {
                    new TextSeg("自动关机已取消", _fButton, Color.FromArgb(203, 213, 225)),
                    new TextSeg("  ·  仅继续监测任务，不会关机；点击「恢复自动关机」可重新启用。", _fSmall, Color.FromArgb(148, 163, 184))
                };
            }
            else if (mode == GuardMode.DryRunDone)
            {
                fill = Color.FromArgb(14, 41, 36); border = Color.FromArgb(30, 106, 88); dot = ColGreen;
                segs = new TextSeg[] {
                    new TextSeg("试运行完成", _fButton, Color.FromArgb(110, 231, 183)),
                    new TextSeg("  ·  已满足关机条件；--dry-run 模式未调用关机命令。", _fSmall, Color.FromArgb(167, 243, 208))
                };
            }
            else if (mode == GuardMode.ShutdownFailed)
            {
                fill = Color.FromArgb(42, 21, 24); border = Color.FromArgb(127, 29, 29); dot = ColRed;
                segs = new TextSeg[] {
                    new TextSeg("关机失败", _fButton, Color.FromArgb(252, 165, 165)),
                    new TextSeg("  ·  " + GuardHelpers.OneLine(_engine.ShutdownError ?? "未知错误", 64) + "；请点击「重试关机」。", _fSmall, Color.FromArgb(254, 202, 202))
                };
            }
            else if (mode == GuardMode.Unknown)
            {
                fill = Color.FromArgb(38, 29, 14); border = Color.FromArgb(124, 84, 21); dot = ColAmber;
                segs = new TextSeg[] {
                    new TextSeg("安全保护", _fButton, Color.FromArgb(253, 230, 138)),
                    new TextSeg("  ·  无法确认任务状态时不会自动关机，正在自动重试…", _fSmall, Color.FromArgb(254, 243, 199))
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
                    new TextSeg("自动关机已取消", _fButton, Color.FromArgb(203, 213, 225)),
                    new TextSeg("  ·  当前仅监测任务；点击「恢复自动关机」可重新启用。", _fSmall, Color.FromArgb(148, 163, 184))
                };
            }
            else
            {
                segs = new TextSeg[] {
                    new TextSeg("关机规则", _fButton, Color.FromArgb(215, 230, 247)),
                    new TextSeg("  ·  全部任务结束后，确认 " + FmtNum(_settings.EmptyConfirmSeconds) + " 秒无新任务 → " +
                                FmtNum(_settings.CountdownSeconds) + " 秒关机倒计时 → 自动关机（可取消）", _fSmall, Color.FromArgb(147, 168, 196))
                };
            }

            FillRound(g, r, 11, fill);
            DrawRound(g, r, 11, border, 1f);
            DrawStatusDot(g, r.X + 20, r.Y + r.Height / 2f, 3.5f, dot, pulse, Pulse());
            DrawInlineSegments(g, r.X + 34, r.Y + r.Height / 2f, r.Right - 14, segs);
        }

        private void DrawFooter(Graphics g, DateTime now, GuardMode mode, LayoutMap m)
        {
            string info;
            if (_engine.Last == null)
            {
                info = "正在读取 OpenCode 服务…";
            }
            else
            {
                string ep = GuardHelpers.EndpointLabel(_engine.Last.Endpoint);
                info = "OpenCode 服务 " + ep + "  ·  最近检查 " + _engine.Last.PolledAtUtc.ToLocalTime().ToString("HH:mm:ss");
            }
            if (_settings.DryRun) info += "  ·  DRY-RUN 试运行（不会真正关机）";

            float buttonsLeft = m.Exit.X;
            if (m.HasCancel) buttonsLeft = Math.Min(buttonsLeft, m.Cancel.X);
            if (m.HasRestore) buttonsLeft = Math.Min(buttonsLeft, m.Restore.X);
            if (m.HasRetry) buttonsLeft = Math.Min(buttonsLeft, m.Retry.X);
            if (m.HasRecycle) buttonsLeft = Math.Min(buttonsLeft, m.Recycle.X);
            DrawText(g, info, _fSmall, Color.FromArgb(107, 126, 154), new RectangleF(30, 620, Math.Max(80, buttonsLeft - 30 - 14), 34), FmtLC);

            DrawButton(g, "退出", m.Exit, "secondary", _hover == "exit");
            DrawButton(g, "立即刷新", m.Refresh, "secondary", _hover == "refresh");
            if (m.HasCancel) DrawButton(g, "取消关机", m.Cancel, "amber", _hover == "cancel");
            if (m.HasRestore) DrawButton(g, "恢复自动关机", m.Restore, "primary", _hover == "restore");
            if (m.HasRetry) DrawButton(g, "重试关机", m.Retry, "danger", _hover == "retry");
            if (m.HasRecycle) DrawButton(g, "再测一轮", m.Recycle, "primary", _hover == "recycle");
        }

        private static string FmtNum(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.0001) return ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
