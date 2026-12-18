using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OpenCodeTaskGuard
{
    public class GuardSettings
    {
        public double PollIntervalSeconds = 2.0;
        public double EmptyConfirmSeconds = 6.0;
        public double CountdownSeconds = 15.0;
        public double OutageGraceSeconds = 30.0;
        public bool DryRun = false;
        public string LogDir = null;
        public string Fixture = null;
        public string ShutdownProgram = null;
        public double AutoExitSeconds = 0.0;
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
            while (t.IndexOf("  ") >= 0) t = t.Replace("  ", " ");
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
            req.UserAgent = "OpenCodeTaskGuard/1.0";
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
        DryRunDone,
        ShutdownIssued,
        ShutdownFailed
    }

    public class GuardEngine
    {
        public readonly GuardSettings Settings;
        public GuardSnapshot Last;
        public DateTime? ZeroSinceUtc;
        public DateTime? CountdownEndUtc;
        public DateTime? OfflineSinceUtc;
        public bool Cancelled;
        public bool ShutdownIssued;
        public bool DryRunDone;
        public bool ShutdownFailed;
        public string ShutdownError;

        private readonly GuardLog _log;
        private string _lastSummary = null;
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
                    _lastSummary = SummaryText(s);
                    Log("任务快照: " + _lastSummary);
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

            if (s.Ok && s.Items.Count > 0)
            {
                OfflineSinceUtc = null;
                ZeroSinceUtc = null;
                CancelCountdown("检测到新任务，取消关机倒计时");
                return;
            }

            if (s.Ok && s.Items.Count == 0)
            {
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
                CancelCountdown("后台任务状态未知，暂停关机倒计时");
                return;
            }

            // Not ok.
            if (s.TransportFailure)
            {
                if (OfflineSinceUtc == null)
                {
                    OfflineSinceUtc = now;
                    ZeroSinceUtc = null;
                    Log("OpenCode 服务不可达，开始离线计时（" + Settings.OutageGraceSeconds.ToString("0.#") + " 秒后视为无任务）");
                    CancelCountdown("OpenCode 服务失联，暂停关机倒计时");
                }
                // Repeated failures while already offline keep the outage clock and any active countdown.
            }
            else
            {
                OfflineSinceUtc = null;
                ZeroSinceUtc = null;
                CancelCountdown("无法确认任务状态，暂停关机倒计时");
            }
        }

        private void CancelCountdown(string reason)
        {
            if (CountdownEndUtc != null && !ShutdownIssued && !DryRunDone)
            {
                CountdownEndUtc = null;
                Log(reason);
            }
        }

        public bool IsEffectiveZero(DateTime now)
        {
            if (Last == null) return false;
            if (Last.Ok) return Last.JobsOk && Last.Items.Count == 0;
            if (Last.TransportFailure && OfflineSinceUtc != null &&
                (now - OfflineSinceUtc.Value).TotalSeconds >= Settings.OutageGraceSeconds)
                return true;
            return false;
        }

        public void Tick(DateTime now)
        {
            if (ShutdownIssued || DryRunDone || ShutdownFailed) return;
            if (Last == null) return;

            bool zero = IsEffectiveZero(now);
            if (!zero)
            {
                if (CountdownEndUtc != null) CancelCountdown("任务状态变化，取消关机倒计时");
                if (!(Last.Ok && Last.Items.Count == 0 && Last.JobsOk)) ZeroSinceUtc = null;
                return;
            }

            if (ZeroSinceUtc == null)
            {
                if (Last.Ok) ZeroSinceUtc = now;
                else ZeroSinceUtc = OfflineSinceUtc.Value.AddSeconds(Settings.OutageGraceSeconds);
                Log("进入无任务确认期（" + Settings.EmptyConfirmSeconds.ToString("0.#") + " 秒）");
            }

            if (Cancelled || CountdownEndUtc != null) return;

            double elapsed = (now - ZeroSinceUtc.Value).TotalSeconds;
            if (elapsed >= Settings.EmptyConfirmSeconds)
            {
                CountdownEndUtc = now.AddSeconds(Settings.CountdownSeconds);
                Log("连续无运行任务达到确认时间，开始关机倒计时 " + Settings.CountdownSeconds.ToString("0.#") + " 秒" + (Settings.DryRun ? "（试运行）" : ""));
            }
        }

        public GuardMode Mode(DateTime now)
        {
            if (ShutdownIssued) return GuardMode.ShutdownIssued;
            if (DryRunDone) return GuardMode.DryRunDone;
            if (ShutdownFailed) return GuardMode.ShutdownFailed;
            if (CountdownEndUtc != null) return GuardMode.Countdown;
            if (Last == null) return GuardMode.Connecting;
            if (Cancelled && IsEffectiveZero(now)) return GuardMode.Cancelled;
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
            Cancelled = true;
            CountdownEndUtc = null;
            ZeroSinceUtc = null;
            Log("用户取消自动关机，监测继续");
            return true;
        }

        public void RestoreAutoShutdown()
        {
            bool retry = ShutdownFailed;
            Cancelled = false;
            DryRunDone = false;
            ShutdownFailed = false;
            ShutdownError = null;
            ZeroSinceUtc = null;
            CountdownEndUtc = null;
            Log(retry ? "用户选择重试关机，重新进入确认与倒计时" : "用户恢复自动关机，重新进入无任务确认");
        }

        public void FinishDryRun()
        {
            DryRunDone = true;
            CountdownEndUtc = null;
            Log("DRY-RUN: 已满足关机条件，跳过关闭计算机");
        }

        public void MarkShutdownIssued(string program, string args)
        {
            ShutdownIssued = true;
            CountdownEndUtc = null;
            Log("执行关机命令: " + program + " " + args);
        }

        public void MarkShutdownFailed(string error)
        {
            ShutdownFailed = true;
            ShutdownIssued = false;
            ShutdownError = error;
            CountdownEndUtc = null;
            Log("关机命令执行失败: " + error);
        }
    }

    public static class ShutdownCommand
    {
        public const string Arguments = "/s /t 0";

        public static string ProgramPath(GuardSettings settings)
        {
            if (settings != null && !string.IsNullOrEmpty(settings.ShutdownProgram))
                return settings.ShutdownProgram;
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (string.IsNullOrEmpty(sys)) sys = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\System32";
            return Path.Combine(sys, "shutdown.exe");
        }

        public static ProcessStartInfo CreateStartInfo(GuardSettings settings)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = ProgramPath(settings);
            psi.Arguments = Arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            return psi;
        }

        public static Process Start(GuardSettings settings)
        {
            return Process.Start(CreateStartInfo(settings));
        }
    }

    // Deterministic provider for UI/logic tests. Selected only through the hidden --fixture flag.
    public class FixtureProvider : IPollProvider
    {
        private readonly string _mode;
        private readonly DateTime _start = DateTime.UtcNow;
        private int _polls;

        public FixtureProvider(string mode)
        {
            _mode = (mode ?? "tasks").ToLowerInvariant();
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

        public GuardSnapshot Poll()
        {
            _polls++;
            string mode = _mode;
            if (mode == "flip")
            {
                if (_polls > 3) mode = "empty";
                else mode = "tasks";
            }
            if (mode == "tasks")
            {
                GuardSnapshot s = Base();
                s.Items.Add(Session("ses_demo0001aaa", "事件驱动稀疏更新成本实验", "代理 build  ·  D:\\Projects\\默认项目"));
                s.Items.Add(Session("ses_demo0002bbb", "整理实验数据并生成对比图表", "代理 build  ·  D:\\Temp\\report-lab"));
                s.Items.Add(Job("job_demo0001", "python analyze_results.py --full", "后台作业 shell  ·  会话 ses_demo…0001"));
                return s;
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
