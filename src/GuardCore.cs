using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace OpenCodeTaskGuard
{
    public enum FinalAction
    {
        Shutdown,
        Restart,
        RestartThenShutdown,
        Lock
    }

    public static class FinalActions
    {
        public static FinalAction[] All = new FinalAction[] { FinalAction.Shutdown, FinalAction.Restart, FinalAction.RestartThenShutdown, FinalAction.Lock };

        public static bool TryParse(string s, out FinalAction action)
        {
            action = FinalAction.Shutdown;
            if (string.IsNullOrEmpty(s)) return false;
            switch (s.Trim().ToLowerInvariant())
            {
                case "shutdown":
                case "off":
                case "关机":
                    action = FinalAction.Shutdown; return true;
                case "restart":
                case "reboot":
                case "重启":
                    action = FinalAction.Restart; return true;
                case "restart-then-shutdown":
                case "restart_then_shutdown":
                case "reboot-shutdown":
                case "reboot_shutdown":
                case "重启后关机":
                case "重启后继续关机":
                    action = FinalAction.RestartThenShutdown; return true;
                case "lock":
                case "锁屏":
                    action = FinalAction.Lock; return true;
            }
            return false;
        }

        public static FinalAction Parse(string s, FinalAction fallback)
        {
            FinalAction a;
            return TryParse(s, out a) ? a : fallback;
        }

        public static string Key(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "restart";
                case FinalAction.RestartThenShutdown: return "restart-then-shutdown";
                case FinalAction.Lock: return "lock";
                default: return "shutdown";
            }
        }

        public static string Label(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "重启";
                case FinalAction.RestartThenShutdown: return "重启后关机";
                case FinalAction.Lock: return "锁屏";
                default: return "关机";
            }
        }

        public static string GoalPhrase(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "全部结束后将自动重启。";
                case FinalAction.RestartThenShutdown: return "全部结束后将先重启，登录 Windows 后再自动关机。";
                case FinalAction.Lock: return "全部结束后将自动锁定屏幕。";
                default: return "全部结束后将自动关机。";
            }
        }

        public static string CountdownTitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "准备重新启动";
                case FinalAction.RestartThenShutdown: return "准备重启并继续关机";
                case FinalAction.Lock: return "准备锁定屏幕";
                default: return "准备自动关机";
            }
        }

        public static string CountdownSubtitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "所有任务已结束，倒计时结束后将重新启动计算机；点击「取消重启」可中止。";
                case FinalAction.RestartThenShutdown: return "所有任务已结束，倒计时结束后先重新启动；重新登录 Windows 后再自动关机。点击「取消重启」可中止。";
                case FinalAction.Lock: return "所有任务已结束，倒计时结束后将锁定屏幕；点击「取消锁屏」可中止。";
                default: return "所有任务已结束，倒计时结束后将关闭计算机；点击「取消关机」可中止。";
            }
        }

        public static string CountdownMetricLabel(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return "秒后重启";
                case FinalAction.Lock: return "秒后锁屏";
                default: return "秒后关机";
            }
        }

        public static string CancelButton(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return "取消重启";
                case FinalAction.Lock: return "取消锁屏";
                default: return "取消关机";
            }
        }

        public static string CountdownLogVerb(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "重启倒计时";
                case FinalAction.RestartThenShutdown: return "重启后关机倒计时";
                case FinalAction.Lock: return "锁屏倒计时";
                default: return "关机倒计时";
            }
        }

        public static string RuleName(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "重启规则";
                case FinalAction.RestartThenShutdown: return "重启后关机规则";
                case FinalAction.Lock: return "锁屏规则";
                default: return "关机规则";
            }
        }

        public static string RuleTail(FinalAction a, double confirmSeconds, double countdownSeconds)
        {
            string c = FormatSeconds(confirmSeconds);
            string n = FormatSeconds(countdownSeconds);
            switch (a)
            {
                case FinalAction.Restart:
                    return "全部任务结束后，确认 " + c + " 秒无新任务 → " + n + " 秒重启倒计时 → 自动重启（可取消）";
                case FinalAction.RestartThenShutdown:
                    return "全部任务结束后，确认 " + c + " 秒无新任务 → " + n + " 秒倒计时 → 先重启，登录后自动关机（可取消）";
                case FinalAction.Lock:
                    return "全部任务结束后，确认 " + c + " 秒无新任务 → " + n + " 秒锁屏倒计时 → 自动锁屏（可取消）";
                default:
                    return "全部任务结束后，确认 " + c + " 秒无新任务 → " + n + " 秒关机倒计时 → 自动关机（可取消）";
            }
        }

        public static string IssuedTitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return "正在重新启动…";
                case FinalAction.Lock: return "已锁定屏幕";
                default: return "正在关闭计算机…";
            }
        }

        public static string IssuedSubtitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart: return "重启命令已经提交（shutdown /r /t 0），计算机即将重新启动。";
                case FinalAction.RestartThenShutdown: return "已登记登录后自动关机；重启命令已提交（shutdown /r /t 0），重新登录 Windows 后会继续关机。";
                case FinalAction.Lock: return "全部任务已结束，屏幕已锁定。";
                default: return "关机命令已经提交（shutdown /s /t 0），系统即将关闭。";
            }
        }

        public static string FailTitle(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return "重启命令执行失败";
                case FinalAction.Lock: return "锁屏失败";
                default: return "关机命令执行失败";
            }
        }

        public static string RetryButton(FinalAction a)
        {
            switch (a)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return "重试重启";
                case FinalAction.Lock: return "重试锁屏";
                default: return "重试关机";
            }
        }

        public static string DryRunSubtitle(FinalAction a)
        {
            return "已满足最终动作条件；本次为试运行模式，没有真正执行「" + Label(a) + "」。";
        }

        private static string FormatSeconds(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.0001) return ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }

    public class GuardSettings
    {
        public double PollIntervalSeconds = 2.0;
        public double EmptyConfirmSeconds = 6.0;
        public double CountdownSeconds = 15.0;
        public double OutageGraceSeconds = 30.0;
        public double ResumeDelaySeconds = 10.0;
        public bool DryRun = false;
        public string LogDir = null;
        public string Fixture = null;
        public string ShutdownProgram = null;
        public double AutoExitSeconds = 0.0;
        public FinalAction Action = FinalAction.Shutdown;
        public string ConfigPath = null;
        public string ConfigError = null;
        public bool AfterRebootShutdown = false;
        public string RunOnceFile = null;
        public string StopServiceProgram = null;
        public string TaskControlProgram = null;
        public string LockTestFile = null;
    }

    public static class GuardConfigStore
    {
        public static string DefaultPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenCodeTaskGuard", "config.json");
        }

        public static string ResolvePath(string configPath)
        {
            if (string.IsNullOrEmpty(configPath)) return DefaultPath();
            return Path.GetFullPath(configPath);
        }

        public static void Load(string configPath, GuardSettings settings)
        {
            settings.Action = FinalAction.Shutdown;
            settings.ConfigError = null;
            string path = ResolvePath(configPath);
            settings.ConfigPath = path;
            if (!File.Exists(path)) return;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 256 * 1024;
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(text);
                if (obj == null) return;
                string raw = Json.Str(obj, "action");
                if (raw.Length == 0) raw = Json.Str(obj, "FinalAction");
                if (raw.Length == 0) return;
                FinalAction a;
                if (FinalActions.TryParse(raw, out a))
                {
                    settings.Action = a;
                }
                else
                {
                    settings.ConfigError = "配置文件中的 action 值无效（" + raw + "），已使用默认值 shutdown";
                }
            }
            catch (Exception ex)
            {
                settings.ConfigError = "读取配置文件失败：" + ex.Message;
            }
        }

        public static bool Save(string configPath, FinalAction action, out string error)
        {
            error = null;
            try
            {
                string path = ResolvePath(configPath);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = "{\n  \"action\": \"" + FinalActions.Key(action) + "\"\n}\n";
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch
                    {
                        File.Copy(tmp, path, true);
                        try { File.Delete(tmp); } catch { }
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    public class TaskItem
    {
        public string Kind;      // "session" or "job"
        public string Id;
        public string Title;
        public string Detail;
        public DateTime? StartedUtc;
    }

    public class GuardSnapshot
    {
        public bool Ok;
        public bool JobsOk;
        public bool TransportFailure;
        public bool AuthFailure;
        public bool ConfigFailure;
        public string Error;
        public string JobsError;
        public string Endpoint;
        public List<TaskItem> Items = new List<TaskItem>();
        public DateTime PolledAtUtc;

        public int SessionCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Items.Count; i++) if (Items[i].Kind == "session") n++;
                return n;
            }
        }

        public int JobCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Items.Count; i++) if (Items[i].Kind == "job") n++;
                return n;
            }
        }

        public static GuardSnapshot Fail(string error, bool transport, bool auth, bool config, string endpoint)
        {
            GuardSnapshot s = new GuardSnapshot();
            s.Ok = false;
            s.TransportFailure = transport;
            s.AuthFailure = auth;
            s.ConfigFailure = config;
            s.Error = error;
            s.Endpoint = endpoint;
            s.PolledAtUtc = DateTime.UtcNow;
            return s;
        }
    }

    public interface IPollProvider
    {
        GuardSnapshot Poll();
    }

    public class ServiceEndpoint
    {
        public string Url;
        public string Password;
        public int Pid;
        public string Version;
        public string SourcePath;
    }

    internal class ApiException : Exception
    {
        public string Kind;   // transport, auth, http, parse, config
        public int Status;

        public ApiException(string kind, string message, Exception inner) : base(message, inner)
        {
            Kind = kind;
        }
    }

    public static class GuardHelpers
    {
        public static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (id.Length <= 16) return id;
            if (id.StartsWith("ses_") || id.StartsWith("job_"))
                return id.Substring(0, 8) + "…" + id.Substring(id.Length - 4);
            return id.Substring(0, 8) + "…" + id.Substring(id.Length - 4);
        }

        public static string OneLine(string s, int max)
        {
            if (s == null) return "";
            string t = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            while (t.IndexOf("  ", StringComparison.Ordinal) >= 0) t = t.Replace("  ", " ");
            if (max > 0 && t.Length > max) t = t.Substring(0, max - 1) + "…";
            return t;
        }

        public static string FormatDuration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return ((int)Math.Ceiling(seconds)) + " 秒";
            int m = (int)(seconds / 60);
            int s = (int)(seconds % 60);
            if (m < 60) return m + " 分 " + s + " 秒";
            int h = m / 60;
            m = m % 60;
            return h + " 小时 " + m + " 分";
        }

        public static string EndpointLabel(string url)
        {
            if (string.IsNullOrEmpty(url)) return "尚未连接";
            try
            {
                Uri u = new Uri(url);
                string host = u.Host;
                if (u.Port > 0 && !u.IsDefaultPort) host += ":" + u.Port;
                return host;
            }
            catch
            {
                return url;
            }
        }
    }

    public class GuardLog
    {
        private readonly string _path;
        private readonly object _lock = new object();

        public GuardLog(string dir)
        {
            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenCodeTaskGuard");
            try { Directory.CreateDirectory(dir); } catch { }
            _path = Path.Combine(dir, "guard.log");
        }

        public string FilePath { get { return _path; } }

        public void Write(string message)
        {
            try
            {
                lock (_lock)
                {
                    File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    public class OpenCodeClient : IPollProvider
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly object _lock = new object();

        public OpenCodeClient()
        {
            _json.MaxJsonLength = 16 * 1024 * 1024;
        }

        public static List<string> CandidateServicePaths()
        {
            List<string> raw = new List<string>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
                raw.Add(Path.Combine(home, ".local", "state", "opencode", "service.json"));
            string xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (!string.IsNullOrEmpty(xdg))
                raw.Add(Path.Combine(xdg, "opencode", "service.json"));
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
                raw.Add(Path.Combine(local, "opencode", "state", "service.json"));

            Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<DateTime, string>> existing = new List<KeyValuePair<DateTime, string>>();
            foreach (string p in raw)
            {
                string full;
                try { full = Path.GetFullPath(p); } catch { continue; }
                if (seen.ContainsKey(full)) continue;
                seen[full] = full;
                try
                {
                    if (File.Exists(full))
                        existing.Add(new KeyValuePair<DateTime, string>(File.GetLastWriteTimeUtc(full), full));
                }
                catch { }
            }
            existing.Sort(delegate(KeyValuePair<DateTime, string> a, KeyValuePair<DateTime, string> b) { return b.Key.CompareTo(a.Key); });
            List<string> result = new List<string>();
            foreach (KeyValuePair<DateTime, string> kv in existing) result.Add(kv.Value);
            return result;
        }

        private static string ReadAllTextShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                return sr.ReadToEnd();
        }

        public ServiceEndpoint LoadEndpoint(string path)
        {
            Dictionary<string, object> obj = _json.Deserialize<Dictionary<string, object>>(ReadAllTextShared(path));
            if (obj == null) throw new ApiException("config", "服务配置文件为空", null);
            ServiceEndpoint ep = new ServiceEndpoint();
            ep.SourcePath = path;
            ep.Url = Json.Str(obj, "url").Trim().TrimEnd('/');
            ep.Password = Json.Str(obj, "password");
            ep.Version = Json.Str(obj, "version");
            ep.Pid = Json.Int(obj, "pid");
            if (string.IsNullOrEmpty(ep.Url) || string.IsNullOrEmpty(ep.Password))
                throw new ApiException("config", "服务配置缺少地址或密钥", null);
            if (!ep.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !ep.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new ApiException("config", "服务地址格式异常", null);
            return ep;
        }

        public GuardSnapshot Poll()
        {
            lock (_lock)
            {
                List<string> paths = CandidateServicePaths();
                if (paths.Count == 0)
                    return GuardSnapshot.Fail("未找到 OpenCode 服务配置（~/.local/state/opencode/service.json）", false, false, true, null);

                GuardSnapshot best = null;
                foreach (string path in paths)
                {
                    ServiceEndpoint ep;
                    try
                    {
                        ep = LoadEndpoint(path);
                    }
                    catch (ApiException ex)
                    {
                        GuardSnapshot cfg = GuardSnapshot.Fail(ex.Message, false, false, true, null);
                        if (best == null) best = cfg;
                        continue;
                    }
                    catch (Exception ex)
                    {
                        GuardSnapshot cfg = GuardSnapshot.Fail("服务配置读取失败：" + ex.Message, false, false, true, null);
                        if (best == null) best = cfg;
                        continue;
                    }

                    GuardSnapshot snap = PollEndpoint(ep);
                    if (snap.Ok) return snap;
                    // Prefer a reachable service's auth/HTTP error over a stale transport failure.
                    if (best == null || (!snap.TransportFailure && best.TransportFailure)) best = snap;
                }
                if (best == null)
                    best = GuardSnapshot.Fail("未找到可用的 OpenCode 服务", false, false, true, null);
                return best;
            }
        }

        private GuardSnapshot PollEndpoint(ServiceEndpoint ep)
        {
            GuardSnapshot snap = new GuardSnapshot();
            snap.Endpoint = ep.Url;
            snap.PolledAtUtc = DateTime.UtcNow;

            string body;
            try
            {
                body = HttpGet(ep, "/api/session/active");
            }
            catch (ApiException ex)
            {
                return GuardSnapshot.Fail(ex.Message, ex.Kind == "transport", ex.Kind == "auth", ex.Kind == "config", ep.Url);
            }

            List<string> activeIds = new List<string>();
            try
            {
                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(body);
                object dataObj;
                if (root == null || !root.TryGetValue("data", out dataObj) || dataObj == null)
                    throw new ApiException("parse", "服务返回格式异常（缺少 data）", null);
                Dictionary<string, object> active = dataObj as Dictionary<string, object>;
                if (active == null)
                    throw new ApiException("parse", "服务返回格式异常（active）", null);
                foreach (KeyValuePair<string, object> kv in active)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Key.StartsWith("ses_", StringComparison.Ordinal))
                        activeIds.Add(kv.Key);
                }
            }
            catch (ApiException ex)
            {
                return GuardSnapshot.Fail(ex.Message, false, false, false, ep.Url);
            }
            catch (Exception ex)
            {
                return GuardSnapshot.Fail("服务返回格式异常：" + ex.Message, false, false, false, ep.Url);
            }

            Dictionary<string, bool> activeSet = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (string id in activeIds) activeSet[id] = true;

            foreach (string id in activeIds)
            {
                TaskItem item = new TaskItem();
                item.Kind = "session";
                item.Id = id;
                item.Title = "OpenCode 会话";
                item.Detail = "会话 " + GuardHelpers.ShortId(id);
                try
                {
                    string detailBody = HttpGet(ep, "/api/session/" + Uri.EscapeDataString(id));
                    Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(detailBody);
                    object dataObj;
                    if (root != null && root.TryGetValue("data", out dataObj))
                    {
                        Dictionary<string, object> d = dataObj as Dictionary<string, object>;
                        if (d != null)
                        {
                            string title = Json.Str(d, "title").Trim();
                            if (title.Length > 0) item.Title = GuardHelpers.OneLine(title, 120);
                            string agent = Json.Str(d, "agent").Trim();
                            string dir = "";
                            Dictionary<string, object> loc = Json.Dict(d, "location");
                            if (loc != null) dir = Json.Str(loc, "directory").Trim();
                            string detail = "";
                            if (agent.Length > 0) detail = "代理 " + agent;
                            if (dir.Length > 0)
                            {
                                if (detail.Length > 0) detail += "  ·  ";
                                detail += dir;
                            }
                            if (detail.Length == 0) detail = "会话 " + GuardHelpers.ShortId(id);
                            item.Detail = detail;
                            item.StartedUtc = Json.TimeMs(d, "time", "created");
                        }
                    }
                }
                catch
                {
                    // Keep the active session visible even if its title lookup failed.
                }
                snap.Items.Add(item);
            }

            bool jobsOk = false;
            string jobsError = null;
            try
            {
                string jobsBody = HttpGet(ep, "/api/experimental/job");
                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(jobsBody);
                object dataObj;
                if (root == null || !root.TryGetValue("data", out dataObj) || dataObj == null)
                    throw new ApiException("parse", "后台任务接口返回格式异常", null);
                IEnumerable jobs = dataObj as IEnumerable;
                if (jobs == null || dataObj is string || dataObj is Dictionary<string, object>)
                    throw new ApiException("parse", "后台任务接口返回格式异常", null);
                foreach (object o in jobs)
                {
                    Dictionary<string, object> jd = o as Dictionary<string, object>;
                    if (jd == null) continue;
                    if (Json.Str(jd, "status") != "running") continue;
                    string kind = Json.Str(jd, "kind");
                    string id = Json.Str(jd, "id");
                    string sessionID = Json.Str(jd, "sessionID");
                    if (kind == "subagent")
                    {
                        string child = Json.Str(jd, "childSessionID");
                        if (child.Length > 0 && activeSet.ContainsKey(child)) continue; // child session is already listed
                    }

                    TaskItem item = new TaskItem();
                    item.Kind = "job";
                    item.Id = id.Length > 0 ? id : (kind + "-" + snap.Items.Count);
                    item.StartedUtc = Json.TimeMs(jd, "time", "started");
                    string title = Json.Str(jd, "title").Trim();
                    string desc = Json.Str(jd, "description").Trim();
                    string agent = Json.Str(jd, "agent").Trim();
                    string command = Json.Str(jd, "command").Trim();

                    if (kind == "subagent")
                    {
                        string t = desc.Length > 0 ? desc : (title.Length > 0 ? title : (agent.Length > 0 ? agent : "子代理"));
                        item.Title = "子代理 · " + GuardHelpers.OneLine(t, 100);
                    }
                    else if (kind == "shell")
                    {
                        string cmd = command.Length > 0 ? command : title;
                        item.Title = cmd.Length > 0 ? GuardHelpers.OneLine(cmd, 110) : "后台命令";
                    }
                    else if (kind == "image")
                    {
                        item.Title = "图像生成" + (title.Length > 0 ? " · " + GuardHelpers.OneLine(title, 90) : "");
                    }
                    else if (kind == "video")
                    {
                        item.Title = "视频生成" + (title.Length > 0 ? " · " + GuardHelpers.OneLine(title, 90) : "");
                    }
                    else if (kind == "codemode")
                    {
                        item.Title = title.Length > 0 ? GuardHelpers.OneLine(title, 110) : "Code Mode 任务";
                    }
                    else
                    {
                        item.Title = title.Length > 0 ? GuardHelpers.OneLine(title, 110) : (kind.Length > 0 ? kind : "后台作业");
                    }
                    string jd1 = "后台作业 " + (kind.Length > 0 ? kind : "job");
                    if (sessionID.Length > 0) jd1 += "  ·  会话 " + GuardHelpers.ShortId(sessionID);
                    item.Detail = jd1;
                    snap.Items.Add(item);
                }
                jobsOk = true;
            }
            catch (ApiException ex)
            {
                if (ex.Kind == "http" && ex.Status == 404)
                {
                    // Endpoint not present on this version: sessions alone are authoritative.
                    jobsOk = true;
                }
                else
                {
                    jobsError = ex.Message;
                }
            }
            catch (Exception ex)
            {
                jobsError = "后台任务接口返回格式异常：" + ex.Message;
            }

            snap.Ok = true;
            snap.JobsOk = jobsOk;
            snap.JobsError = jobsError;
            snap.PolledAtUtc = DateTime.UtcNow;
            return snap;
        }

        public string Post(ServiceEndpoint ep, string path)
        {
            string url = ep.Url + path;
            HttpWebRequest req;
            try
            {
                req = (HttpWebRequest)WebRequest.Create(url);
            }
            catch (Exception ex)
            {
                throw new ApiException("config", "服务地址无效", ex);
            }
            req.Method = "POST";
            req.ContentLength = 0;
            req.Accept = "application/json";
            req.UserAgent = "OpenCodeTaskGuard/2.0";
            req.Timeout = 3500;
            req.ReadWriteTimeout = 3500;
            req.Proxy = null;
            req.KeepAlive = false;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            string token = Convert.ToBase64String(Encoding.UTF8.GetBytes("opencode:" + ep.Password));
            req.Headers["Authorization"] = "Basic " + token;

            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(stream, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    try { resp.Close(); } catch { }
                    if (code == 401 || code == 403)
                        throw new ApiException("auth", "OpenCode 服务鉴权失败（HTTP " + code + "）", wex);
                    ApiException ax = new ApiException("http", "OpenCode 服务返回 HTTP " + code, wex);
                    ax.Status = code;
                    throw ax;
                }
                string msg;
                switch (wex.Status)
                {
                    case WebExceptionStatus.ConnectFailure: msg = "连接被拒绝"; break;
                    case WebExceptionStatus.Timeout: msg = "请求超时"; break;
                    case WebExceptionStatus.NameResolutionFailure: msg = "无法解析服务地址"; break;
                    default: msg = "连接失败（" + wex.Status + "）"; break;
                }
                throw new ApiException("transport", msg, wex);
            }
            catch (IOException ex)
            {
                throw new ApiException("transport", "读取响应中断", ex);
            }
        }

        private string HttpGet(ServiceEndpoint ep, string path)
        {
            string url = ep.Url + path;
            HttpWebRequest req;
            try
            {
                req = (HttpWebRequest)WebRequest.Create(url);
            }
            catch (Exception ex)
            {
                throw new ApiException("config", "服务地址无效", ex);
            }
            req.Method = "GET";
            req.Accept = "application/json";
            req.UserAgent = "OpenCodeTaskGuard/2.0";
            req.Timeout = 3500;
            req.ReadWriteTimeout = 3500;
            req.Proxy = null;
            req.KeepAlive = false;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            string token = Convert.ToBase64String(Encoding.UTF8.GetBytes("opencode:" + ep.Password));
            req.Headers["Authorization"] = "Basic " + token;

            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(stream, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    try { resp.Close(); } catch { }
                    if (code == 401 || code == 403)
                        throw new ApiException("auth", "OpenCode 服务鉴权失败（HTTP " + code + "）", wex);
                    ApiException ax = new ApiException("http", "OpenCode 服务返回 HTTP " + code, wex);
                    ax.Status = code;
                    throw ax;
                }
                string msg;
                switch (wex.Status)
                {
                    case WebExceptionStatus.ConnectFailure: msg = "连接被拒绝"; break;
                    case WebExceptionStatus.Timeout: msg = "请求超时"; break;
                    case WebExceptionStatus.NameResolutionFailure: msg = "无法解析服务地址"; break;
                    case WebExceptionStatus.ConnectionClosed:
                    case WebExceptionStatus.KeepAliveFailure:
                    case WebExceptionStatus.ReceiveFailure:
                    case WebExceptionStatus.SendFailure: msg = "连接中断"; break;
                    default: msg = "连接失败（" + wex.Status + "）"; break;
                }
                throw new ApiException("transport", msg, wex);
            }
            catch (IOException ex)
            {
                throw new ApiException("transport", "读取响应中断", ex);
            }
        }
    }

    internal static class Json
    {
        public static string Str(Dictionary<string, object> d, string key)
        {
            if (d == null) return "";
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return "";
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static int Int(Dictionary<string, object> d, string key)
        {
            if (d == null) return 0;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v;
            if (!d.TryGetValue(key, out v)) return null;
            return v as Dictionary<string, object>;
        }

        public static DateTime? TimeMs(Dictionary<string, object> d, string parent, string child)
        {
            Dictionary<string, object> p = Dict(d, parent);
            if (p == null) return null;
            object v;
            if (!p.TryGetValue(child, out v) || v == null) return null;
            try
            {
                double ms = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (ms <= 0) return null;
                return DateTimeOffset.FromUnixTimeMilliseconds((long)ms).UtcDateTime;
            }
            catch { return null; }
        }
    }

    public enum GuardMode
    {
        Connecting,
        Monitoring,
        ConfirmingEmpty,
        Countdown,
        Offline,
        OfflineZero,
        Unknown,
        Cancelled,
        Locked,
        DryRunDone,
        ActionIssued,
        ActionFailed
    }

    public class GuardEngine
    {
        public readonly GuardSettings Settings;
        public GuardSnapshot Last;
        public DateTime? ZeroSinceUtc;
        public DateTime? CountdownEndUtc;
        public DateTime? OfflineSinceUtc;
        public bool Cancelled;
        public bool ActionIssued;
        public bool Locked;
        public bool DryRunDone;
        public bool ActionFailed;
        public string ActionError;
        public FinalAction? IssuedAction;
        public FinalAction? FailedAction;
        public bool PostRebootResume { get; private set; }
        public bool ManualServiceStop { get { return _manualServiceStop; } }

        private bool _manualServiceStop;
        private readonly GuardLog _log;
        private string _lastSig = null;
        private string _lastErrorSig = null;
        private bool _wasConnected = false;

        public GuardEngine(GuardSettings settings, GuardLog log)
        {
            Settings = settings;
            _log = log;
        }

        private void Log(string msg)
        {
            if (_log != null) _log.Write(msg);
        }

        private static string TaskSig(GuardSnapshot s)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Items.Count; i++)
            {
                if (i > 0) sb.Append("|");
                sb.Append(s.Items[i].Kind).Append(":").Append(s.Items[i].Id).Append(":").Append(s.Items[i].Title);
            }
            return sb.ToString();
        }

        private static string SummaryText(GuardSnapshot s)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(s.Items.Count).Append(" 个（会话 ").Append(s.SessionCount).Append("，作业 ").Append(s.JobCount).Append("）");
            if (s.Items.Count > 0)
            {
                sb.Append("：");
                int shown = 0;
                for (int i = 0; i < s.Items.Count && shown < 8; i++)
                {
                    if (shown > 0) sb.Append("；");
                    sb.Append(s.Items[i].Kind == "session" ? "会话[" : "作业[");
                    sb.Append(GuardHelpers.OneLine(s.Items[i].Title, 30)).Append("]");
                    shown++;
                }
                if (s.Items.Count > shown) sb.Append("；…");
            }
            if (!s.JobsOk && s.JobsError != null) sb.Append("（后台任务接口异常：").Append(s.JobsError).Append("）");
            return sb.ToString();
        }

        public void OnSnapshot(GuardSnapshot s, DateTime now)
        {
            Last = s;
            if (s.Ok)
            {
                _wasConnected = true;
                _lastErrorSig = null;
                string sig = TaskSig(s);
                if (sig != _lastSig)
                {
                    _lastSig = sig;
                    Log("任务快照: " + SummaryText(s));
                }
            }
            else
            {
                string esig = s.Error + "|" + s.TransportFailure + "|" + s.AuthFailure + "|" + s.ConfigFailure;
                if (esig != _lastErrorSig)
                {
                    _lastErrorSig = esig;
                    if (_wasConnected && s.TransportFailure) Log("OpenCode 服务失联：" + s.Error);
                    else if (!s.TransportFailure) Log("状态读取失败：" + s.Error);
                    _wasConnected = false;
                }
            }

            if (PostRebootResume) return;

            if (s.Ok)
            {
                _manualServiceStop = false;
                if (s.Items.Count > 0)
                {
                    OfflineSinceUtc = null;
                    ZeroSinceUtc = null;
                    CancelCountdown("检测到新任务，取消最终动作倒计时");
                    return;
                }
                if (s.JobsOk)
                {
                    bool recovered = OfflineSinceUtc != null;
                    OfflineSinceUtc = null;
                    if (recovered)
                    {
                        ZeroSinceUtc = null;
                        CancelCountdown("OpenCode 服务已恢复，重新确认无任务状态");
                    }
                    return;
                }
                OfflineSinceUtc = null;
                ZeroSinceUtc = null;
                CancelCountdown("后台任务状态未知，暂停最终动作倒计时");
                return;
            }

            if (_manualServiceStop) return; // transport failures are expected after a manual service stop

            if (s.TransportFailure)
            {
                if (OfflineSinceUtc == null)
                {
                    OfflineSinceUtc = now;
                    ZeroSinceUtc = null;
                    Log("OpenCode 服务不可达，开始离线计时（" + Settings.OutageGraceSeconds.ToString("0.#") + " 秒后视为无任务）");
                    CancelCountdown("OpenCode 服务失联，暂停最终动作倒计时");
                }
                // Repeated failures while already offline keep the outage clock and any active countdown.
            }
            else
            {
                OfflineSinceUtc = null;
                ZeroSinceUtc = null;
                CancelCountdown("无法确认任务状态，暂停最终动作倒计时");
            }
        }

        private void CancelCountdown(string reason)
        {
            if (CountdownEndUtc != null && !ActionIssued && !DryRunDone && !ActionFailed && !Locked)
            {
                CountdownEndUtc = null;
                Log(reason);
            }
        }

        public bool IsEffectiveZero(DateTime now)
        {
            if (PostRebootResume || _manualServiceStop) return true;
            if (Last == null) return false;
            if (Last.Ok) return Last.JobsOk && Last.Items.Count == 0;
            if (Last.TransportFailure && OfflineSinceUtc != null &&
                (now - OfflineSinceUtc.Value).TotalSeconds >= Settings.OutageGraceSeconds)
                return true;
            return false;
        }

        public void Tick(DateTime now)
        {
            if (ActionIssued || DryRunDone || ActionFailed || Locked) return;
            if (PostRebootResume) return; // resume countdown is armed explicitly via BeginPostRebootShutdown
            if (Last == null) return;

            bool zero = IsEffectiveZero(now);
            if (!zero)
            {
                if (CountdownEndUtc != null) CancelCountdown("任务状态变化，取消最终动作倒计时");
                if (!(Last.Ok && Last.Items.Count == 0 && Last.JobsOk)) ZeroSinceUtc = null;
                return;
            }

            if (ZeroSinceUtc == null)
            {
                if (_manualServiceStop || Last.Ok)
                    ZeroSinceUtc = now;
                else if (Last.TransportFailure && OfflineSinceUtc != null)
                    ZeroSinceUtc = OfflineSinceUtc.Value.AddSeconds(Settings.OutageGraceSeconds);
                else
                    ZeroSinceUtc = now;
                Log("进入无任务确认期（" + Settings.EmptyConfirmSeconds.ToString("0.#") + " 秒）");
            }

            if (Cancelled || CountdownEndUtc != null) return;

            double elapsed = (now - ZeroSinceUtc.Value).TotalSeconds;
            if (elapsed >= Settings.EmptyConfirmSeconds)
            {
                CountdownEndUtc = now.AddSeconds(Settings.CountdownSeconds);
                Log("连续无运行任务达到确认时间，开始" + FinalActions.CountdownLogVerb(Settings.Action) + " " +
                    Settings.CountdownSeconds.ToString("0.#") + " 秒" + (Settings.DryRun ? "（试运行）" : ""));
            }
        }

        public GuardMode Mode(DateTime now)
        {
            if (ActionIssued) return GuardMode.ActionIssued;
            if (DryRunDone) return GuardMode.DryRunDone;
            if (ActionFailed) return GuardMode.ActionFailed;
            if (Locked) return GuardMode.Locked;
            if (CountdownEndUtc != null) return GuardMode.Countdown;
            if (PostRebootResume)
                return Cancelled ? GuardMode.Cancelled : GuardMode.ConfirmingEmpty;
            if (Last == null) return GuardMode.Connecting;
            if (Cancelled && IsEffectiveZero(now)) return GuardMode.Cancelled;
            if (_manualServiceStop) return GuardMode.ConfirmingEmpty;
            if (Last.Ok)
            {
                if (Last.Items.Count > 0) return GuardMode.Monitoring;
                if (!Last.JobsOk) return GuardMode.Unknown;
                return GuardMode.ConfirmingEmpty;
            }
            if (Last.TransportFailure) return IsEffectiveZero(now) ? GuardMode.OfflineZero : GuardMode.Offline;
            return GuardMode.Unknown;
        }

        public double RemainingCountdown(DateTime now)
        {
            if (CountdownEndUtc == null) return 0;
            double r = (CountdownEndUtc.Value - now).TotalSeconds;
            return r > 0 ? r : 0;
        }

        public double RemainingConfirm(DateTime now)
        {
            if (ZeroSinceUtc == null) return Settings.EmptyConfirmSeconds;
            double r = Settings.EmptyConfirmSeconds - (now - ZeroSinceUtc.Value).TotalSeconds;
            return r > 0 ? r : 0;
        }

        public double OfflineElapsed(DateTime now)
        {
            if (OfflineSinceUtc == null) return 0;
            double r = (now - OfflineSinceUtc.Value).TotalSeconds;
            return r > 0 ? r : 0;
        }

        public bool CancelAutoShutdown()
        {
            if (CountdownEndUtc == null) return false;
            FinalAction action = PostRebootResume ? FinalAction.Shutdown : Settings.Action;
            Cancelled = true;
            CountdownEndUtc = null;
            ZeroSinceUtc = null;
            Log("用户取消" + FinalActions.Label(action) + "倒计时，监测继续");
            return true;
        }

        public void RestoreAutoShutdown()
        {
            bool retry = ActionFailed;
            bool wasLocked = Locked;
            bool wasDry = DryRunDone;
            Cancelled = false;
            DryRunDone = false;
            ActionFailed = false;
            ActionError = null;
            FailedAction = null;
            Locked = false;
            ZeroSinceUtc = null;
            CountdownEndUtc = null;
            if (retry) Log("用户选择重试最终动作，重新进入确认与倒计时");
            else if (wasLocked) Log("用户重新启用监测与自动动作");
            else if (wasDry) Log("用户选择再测一轮，重新进入无任务确认");
            else Log("用户重新启用自动收尾，重新进入无任务确认");
        }

        public void FinishDryRun()
        {
            DryRunDone = true;
            CountdownEndUtc = null;
            Log("DRY-RUN: 已满足最终动作条件，跳过执行「" + FinalActions.Label(Settings.Action) + "」");
        }

        public void MarkActionIssued(FinalAction action, string program, string args)
        {
            ActionIssued = true;
            ActionFailed = false;
            ActionError = null;
            Locked = false;
            IssuedAction = action;
            CountdownEndUtc = null;
            Log("执行最终动作[" + FinalActions.Label(action) + "]: " + program + " " + args);
        }

        public void MarkLocked()
        {
            Locked = true;
            ActionIssued = false;
            ActionFailed = false;
            ActionError = null;
            IssuedAction = FinalAction.Lock;
            CountdownEndUtc = null;
            Log("最终动作[锁屏]: 屏幕已锁定");
        }

        public void MarkActionFailed(FinalAction action, string error)
        {
            ActionFailed = true;
            ActionIssued = false;
            Locked = false;
            ActionError = error;
            FailedAction = action;
            CountdownEndUtc = null;
            Log("最终动作[" + FinalActions.Label(action) + "]执行失败: " + error);
        }

        public void OnManualServiceStop(DateTime now)
        {
            PostRebootResume = false;
            _manualServiceStop = true;
            OfflineSinceUtc = now;
            ZeroSinceUtc = null;
            CancelCountdown("OpenCode 后台服务已手动停止，重新进入无任务确认");
            CountdownEndUtc = null;
            Log("OpenCode 后台服务已手动停止，重新确认无任务状态");
        }

        public void BeginPostRebootShutdown(DateTime now, double delaySeconds)
        {
            PostRebootResume = true;
            Last = null;
            _manualServiceStop = false;
            ActionIssued = false;
            ActionFailed = false;
            ActionError = null;
            FailedAction = null;
            Locked = false;
            DryRunDone = false;
            Cancelled = false;
            ZeroSinceUtc = now;
            CountdownEndUtc = now.AddSeconds(delaySeconds);
            Log("重启后收尾：将在 " + delaySeconds.ToString("0.#") + " 秒后关机（可取消）");
        }
    }

    public static class ShutdownCommand
    {
        public const string ShutdownArguments = "/s /t 0";
        public const string RestartArguments = "/r /t 0";

        public static string ArgumentsFor(FinalAction action)
        {
            switch (action)
            {
                case FinalAction.Restart:
                case FinalAction.RestartThenShutdown: return RestartArguments;
                case FinalAction.Lock: return "";
                default: return ShutdownArguments;
            }
        }

        public static string ProgramPath(GuardSettings settings)
        {
            if (settings != null && !string.IsNullOrEmpty(settings.ShutdownProgram))
                return settings.ShutdownProgram;
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (string.IsNullOrEmpty(sys)) sys = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\System32";
            return Path.Combine(sys, "shutdown.exe");
        }

        public static ProcessStartInfo CreateStartInfo(GuardSettings settings, FinalAction action)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = ProgramPath(settings);
            psi.Arguments = ArgumentsFor(action);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            return psi;
        }

        public static ProcessStartInfo CreateStartInfo(GuardSettings settings)
        {
            return CreateStartInfo(settings, FinalAction.Shutdown);
        }

        public static Process Start(GuardSettings settings, FinalAction action)
        {
            return Process.Start(CreateStartInfo(settings, action));
        }

        public static Process Start(GuardSettings settings)
        {
            return Start(settings, FinalAction.Shutdown);
        }
    }

    public static class RebootResume
    {
        public const string RunOnceValueName = "OpenCodeTaskGuard_PostRebootShutdown";
        public const string ResumeArgument = "--after-reboot-shutdown";

        public static string BuildResumeCommand(string exePath)
        {
            return "\"" + exePath + "\" " + ResumeArgument;
        }

        public static string CurrentExePath()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return null; }
        }

        // Registers the post-login shutdown. If settings.RunOnceFile is set (tests), writes a marker file instead of the registry.
        public static bool Register(GuardSettings settings, out string detail)
        {
            detail = null;
            string exe = CurrentExePath();
            if (string.IsNullOrEmpty(exe))
            {
                detail = "无法获取当前程序路径";
                return false;
            }
            string command = BuildResumeCommand(exe);
            if (settings != null && !string.IsNullOrEmpty(settings.RunOnceFile))
            {
                try
                {
                    string file = Path.GetFullPath(settings.RunOnceFile);
                    string dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(file, RunOnceValueName + "=" + command + Environment.NewLine, new UTF8Encoding(false));
                    detail = "测试登记文件 " + file + " = " + command;
                    return true;
                }
                catch (Exception ex)
                {
                    detail = ex.Message;
                    return false;
                }
            }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                {
                    if (key == null)
                    {
                        detail = "无法打开当前用户的 RunOnce 注册表项";
                        return false;
                    }
                    key.SetValue(RunOnceValueName, command, RegistryValueKind.String);
                }
                detail = "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce\\" + RunOnceValueName + " = " + command;
                return true;
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return false;
            }
        }

        public static bool Unregister(out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce", true))
                {
                    if (key != null) key.DeleteValue(RunOnceValueName, false);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    public static class WorkstationLocker
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool LockWorkStation();

        public static bool Lock(GuardSettings settings, out string error)
        {
            error = null;
            if (settings != null && !string.IsNullOrEmpty(settings.LockTestFile))
            {
                try
                {
                    string file = Path.GetFullPath(settings.LockTestFile);
                    string dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  lock-requested" + Environment.NewLine, new UTF8Encoding(false));
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
            try
            {
                if (LockWorkStation()) return true;
                error = "LockWorkStation 失败（Win32 错误 " + Marshal.GetLastWin32Error() + "）";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    public class StopServiceResult
    {
        public bool Ok;
        public string Message;
        public string CliPath;
        public string CliSource;
        public int ExitCode;
    }

    public static class OpenCodeServiceControl
    {
        public static string FindCli(out string source)
        {
            source = null;
            OpenCodeClient client = new OpenCodeClient();
            foreach (string path in OpenCodeClient.CandidateServicePaths())
            {
                try
                {
                    ServiceEndpoint ep = client.LoadEndpoint(path);
                    if (ep.Pid > 0)
                    {
                        Process p = Process.GetProcessById(ep.Pid);
                        string file = null;
                        try { file = p.MainModule.FileName; } catch { }
                        if (!string.IsNullOrEmpty(file) && File.Exists(file) &&
                            Path.GetFileName(file).IndexOf("opencode", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            source = "service pid " + ep.Pid;
                            return file;
                        }
                    }
                }
                catch { }
            }

            try
            {
                Process[] procs = Process.GetProcessesByName("opencode-cli");
                foreach (Process p in procs)
                {
                    string file = null;
                    try { file = p.MainModule.FileName; } catch { }
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        source = "process " + p.Id;
                        return file;
                    }
                }
            }
            catch { }

            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(roaming) && Directory.Exists(roaming))
                {
                    List<string> cliDirs = new List<string>();
                    foreach (string d in Directory.GetDirectories(roaming, "rune-opencode*"))
                    {
                        string cli = Path.Combine(d, "cli");
                        if (Directory.Exists(cli)) cliDirs.Add(cli);
                    }
                    cliDirs.Sort(StringComparer.OrdinalIgnoreCase);
                    cliDirs.Reverse();
                    foreach (string cli in cliDirs)
                    {
                        List<string> versions = new List<string>(Directory.GetDirectories(cli));
                        versions.Sort(StringComparer.OrdinalIgnoreCase);
                        versions.Reverse();
                        foreach (string vdir in versions)
                        {
                            string cand = Path.Combine(vdir, "opencode-cli.exe");
                            if (File.Exists(cand))
                            {
                                source = "appdata " + Path.GetFileName(vdir);
                                return cand;
                            }
                        }
                    }
                }
            }
            catch { }

            try
            {
                Process[] procs = Process.GetProcessesByName("opencode-desktop");
                foreach (Process p in procs)
                {
                    string file = null;
                    try { file = p.MainModule.FileName; } catch { }
                    if (!string.IsNullOrEmpty(file))
                    {
                        string cand = Path.Combine(Path.GetDirectoryName(file), "opencode-cli.exe");
                        if (File.Exists(cand))
                        {
                            source = "desktop sibling";
                            return cand;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static StopServiceResult Stop(GuardSettings settings, int timeoutMs)
        {
            StopServiceResult r = new StopServiceResult();
            string exe = null;
            string source = null;
            if (settings != null && !string.IsNullOrEmpty(settings.StopServiceProgram))
            {
                exe = settings.StopServiceProgram;
                source = "override";
            }
            else
            {
                exe = FindCli(out source);
            }
            r.CliPath = exe;
            r.CliSource = source;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                r.Ok = false;
                r.Message = "找不到 opencode-cli.exe，无法停止 OpenCode 服务";
                return r;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = "service stop";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                StringBuilder outSb = new StringBuilder();
                StringBuilder errSb = new StringBuilder();
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) outSb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) errSb.AppendLine(e.Data); };
                    if (!p.Start())
                    {
                        r.Message = "无法启动 opencode-cli.exe";
                        return r;
                    }
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        r.Ok = false;
                        r.Message = "停止服务超时（" + timeoutMs + " ms）";
                        return r;
                    }
                    p.WaitForExit();
                    r.ExitCode = p.ExitCode;
                }
                string msg = (outSb.ToString() + " " + errSb.ToString()).Trim();
                if (r.ExitCode == 0)
                {
                    r.Ok = true;
                    r.Message = msg.Length > 0 ? GuardHelpers.OneLine(msg, 160) : "服务已停止";
                }
                else
                {
                    r.Ok = false;
                    r.Message = msg.Length > 0 ? GuardHelpers.OneLine(msg, 200) : ("opencode service stop 退出码 " + r.ExitCode);
                }
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Message = ex.Message;
            }
            return r;
        }
    }

    public class CloseTaskResult
    {
        public bool Ok;
        public string Message;
        public bool NoLongerRunning;
    }

    public static class OpenCodeTaskControl
    {
        public static CloseTaskResult Close(GuardSettings settings, TaskItem item, int timeoutMs)
        {
            CloseTaskResult r = new CloseTaskResult();
            if (item == null)
            {
                r.Message = "任务不存在";
                return r;
            }
            if (settings != null && !string.IsNullOrEmpty(settings.TaskControlProgram))
                return CloseViaProgram(settings.TaskControlProgram, item, timeoutMs);

            OpenCodeClient client = new OpenCodeClient();
            string lastError = null;
            foreach (string path in OpenCodeClient.CandidateServicePaths())
            {
                ServiceEndpoint ep;
                try
                {
                    ep = client.LoadEndpoint(path);
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    continue;
                }
                try
                {
                    if (item.Kind == "session")
                    {
                        string body = client.Post(ep, "/api/session/" + Uri.EscapeDataString(item.Id) + "/interrupt");
                        bool interrupted = true;
                        try
                        {
                            JavaScriptSerializer ser = new JavaScriptSerializer();
                            ser.MaxJsonLength = 256 * 1024;
                            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(body);
                            object dataObj;
                            if (root != null && root.TryGetValue("data", out dataObj))
                            {
                                Dictionary<string, object> d = dataObj as Dictionary<string, object>;
                                object v;
                                if (d != null && d.TryGetValue("interrupted", out v) && v is bool)
                                    interrupted = (bool)v;
                            }
                        }
                        catch { }
                        r.Ok = true;
                        r.Message = interrupted ? "会话已中断" : "会话已不在运行（可能刚刚结束）";
                        return r;
                    }
                    else
                    {
                        client.Post(ep, "/api/experimental/job/" + Uri.EscapeDataString(item.Id) + "/cancel");
                        r.Ok = true;
                        r.Message = "后台作业已停止";
                        return r;
                    }
                }
                catch (ApiException aex)
                {
                    if (aex.Kind == "http" && aex.Status == 404)
                    {
                        r.Ok = true;
                        r.NoLongerRunning = true;
                        r.Message = "任务已不存在（可能刚刚结束）";
                        return r;
                    }
                    lastError = aex.Message;
                    if (aex.Kind == "transport") continue;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    break;
                }
            }
            r.Ok = false;
            r.Message = lastError ?? "关闭任务失败";
            return r;
        }

        private static CloseTaskResult CloseViaProgram(string exe, TaskItem item, int timeoutMs)
        {
            CloseTaskResult r = new CloseTaskResult();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                r.Message = "找不到任务控制程序：" + exe;
                return r;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = (item.Kind == "session" ? "session " : "job ") + item.Id;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        r.Message = "无法启动任务控制程序";
                        return r;
                    }
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        r.Message = "关闭任务超时（" + timeoutMs + " ms）";
                        return r;
                    }
                    p.WaitForExit();
                    string msg = (stdout + " " + stderr).Trim();
                    if (p.ExitCode == 0)
                    {
                        r.Ok = true;
                        r.Message = msg.Length > 0 ? GuardHelpers.OneLine(msg, 120) : "任务已关闭";
                    }
                    else
                    {
                        r.Ok = false;
                        r.Message = msg.Length > 0 ? GuardHelpers.OneLine(msg, 160) : ("任务控制程序退出码 " + p.ExitCode);
                    }
                }
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Message = ex.Message;
            }
            return r;
        }
    }

    // Deterministic provider for UI/logic tests. Selected only through the hidden --fixture flag.
    public class FixtureProvider : IPollProvider
    {
        private readonly string _mode;
        private readonly string _stopMarker;
        private readonly string _taskMarker;
        private readonly DateTime _start = DateTime.UtcNow;
        private int _polls;

        public FixtureProvider(string mode)
        {
            string raw = mode ?? "tasks";
            int idx = raw.IndexOf(':');
            string prefix = idx > 0 ? raw.Substring(0, idx).ToLowerInvariant() : raw.ToLowerInvariant();
            if (idx > 0 && prefix == "stopgate")
            {
                _stopMarker = raw.Substring(idx + 1);
                _mode = "stopgate";
            }
            else if (idx > 0 && prefix == "taskgate")
            {
                _taskMarker = raw.Substring(idx + 1);
                _mode = "taskgate";
            }
            else
            {
                _mode = raw.ToLowerInvariant();
            }
        }

        private GuardSnapshot Base()
        {
            GuardSnapshot s = new GuardSnapshot();
            s.Ok = true;
            s.JobsOk = true;
            s.Endpoint = "http://127.0.0.1:28894";
            s.PolledAtUtc = DateTime.UtcNow;
            return s;
        }

        private TaskItem Session(string id, string title, string detail)
        {
            TaskItem t = new TaskItem();
            t.Kind = "session";
            t.Id = id;
            t.Title = title;
            t.Detail = detail;
            return t;
        }

        private TaskItem Job(string id, string title, string detail)
        {
            TaskItem t = new TaskItem();
            t.Kind = "job";
            t.Id = id;
            t.Title = title;
            t.Detail = detail;
            t.StartedUtc = _start.AddMinutes(-2);
            return t;
        }

        private GuardSnapshot TaskSnapshot()
        {
            GuardSnapshot s = Base();
            s.Items.Add(Session("ses_demo0001aaa", "事件驱动稀疏更新成本实验", "代理 build  ·  D:\\Projects\\demo"));
            s.Items.Add(Session("ses_demo0002bbb", "整理实验数据并生成对比图表", "代理 build  ·  D:\\Temp\\report-lab"));
            s.Items.Add(Job("job_demo0001", "python analyze_results.py --full", "后台作业 shell  ·  会话 ses_demo…0001"));
            return s;
        }

        public GuardSnapshot Poll()
        {
            _polls++;
            string mode = _mode;
            if (mode == "flip")
            {
                if (_polls > 3) mode = "empty";
                else mode = "tasks";
            }
            if (mode == "stopgate")
            {
                if (!string.IsNullOrEmpty(_stopMarker) && File.Exists(_stopMarker))
                    return GuardSnapshot.Fail("连接被拒绝", true, false, false, "http://127.0.0.1:28894");
                return TaskSnapshot();
            }
            if (mode == "taskgate")
            {
                GuardSnapshot s = Base();
                s.Items.Add(Session("ses_gate_session", "可单独关闭的示例会话", "代理 build  ·  D:\\Temp\\gate"));
                s.Items.Add(Job("job_gate_001", "python gate_worker.py --long", "后台作业 shell  ·  会话 ses_gate…sion"));
                if (!string.IsNullOrEmpty(_taskMarker) && File.Exists(_taskMarker))
                {
                    string text = "";
                    try { text = File.ReadAllText(_taskMarker); } catch { }
                    for (int i = s.Items.Count - 1; i >= 0; i--)
                        if (text.Contains(s.Items[i].Id)) s.Items.RemoveAt(i);
                }
                return s;
            }
            if (mode == "tasks")
            {
                return TaskSnapshot();
            }
            if (mode == "many")
            {
                GuardSnapshot s = Base();
                for (int i = 1; i <= 7; i++)
                    s.Items.Add(Session("ses_many" + i.ToString("0000"), "示例任务 " + i + " · 正在分析并生成阶段性结果", "代理 build  ·  D:\\Temp\\demo-" + i));
                return s;
            }
            if (mode == "empty")
            {
                return Base();
            }
            if (mode == "offline")
            {
                return GuardSnapshot.Fail("连接被拒绝", true, false, false, "http://127.0.0.1:28894");
            }
            if (mode == "auth")
            {
                return GuardSnapshot.Fail("OpenCode 服务鉴权失败（HTTP 401）", false, true, false, "http://127.0.0.1:28894");
            }
            if (mode == "jobsfail")
            {
                GuardSnapshot s = Base();
                s.JobsOk = false;
                s.JobsError = "后台任务接口暂时不可用";
                return s;
            }
            if (mode == "nojobs")
            {
                GuardSnapshot s = Base();
                s.Items.Add(Session("ses_demo0003ccc", "仅会话运行，后台作业接口不可用", "代理 build  ·  D:\\Temp\\demo"));
                s.JobsOk = false;
                s.JobsError = "后台任务接口暂时不可用";
                return s;
            }
            return Base();
        }
    }
}
