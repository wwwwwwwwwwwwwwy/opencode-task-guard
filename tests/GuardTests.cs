using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace OpenCodeTaskGuard
{
    internal static class Tests
    {
        private static int _failed;

        private static void Check(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS  " : "FAIL  ") + name);
            if (!cond) _failed++;
        }

        private static GuardSnapshot Snap(bool ok, bool jobsOk, bool transport, bool auth, string error, params string[] titles)
        {
            if (!ok)
                return GuardSnapshot.Fail(error, transport, auth, false, "http://127.0.0.1:28894");
            GuardSnapshot s = new GuardSnapshot();
            s.Ok = true;
            s.JobsOk = jobsOk;
            s.Endpoint = "http://127.0.0.1:28894";
            s.PolledAtUtc = DateTime.UtcNow;
            s.JobsError = jobsOk ? null : error;
            for (int i = 0; i < titles.Length; i++)
            {
                TaskItem t = new TaskItem();
                t.Kind = "session";
                t.Id = "ses_test000" + i + "abcdef";
                t.Title = titles[i];
                t.Detail = "代理 build  ·  D:\\Temp\\demo";
                s.Items.Add(t);
            }
            return s;
        }

        private static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenCodeTaskGuardTests");
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }

            bool liveCheck = Environment.GetEnvironmentVariable("GUARD_TEST_LIVE") == "1";
            OpenCodeClient liveClient = new OpenCodeClient();
            GuardSnapshot live = liveClient.Poll();
            Console.WriteLine("LIVE(" + (liveCheck ? "required" : "optional") + ") ok=" + live.Ok + " jobsOk=" + live.JobsOk + " transport=" + live.TransportFailure +
                              " auth=" + live.AuthFailure + " config=" + live.ConfigFailure +
                              " sessions=" + live.SessionCount + " jobs=" + live.JobCount +
                              " endpoint=" + live.Endpoint + " error=" + live.Error + " jobsError=" + live.JobsError);
            foreach (TaskItem li in live.Items)
                Console.WriteLine("  TASK  [" + li.Kind + "] " + li.Id + " | " + li.Title + " | " + li.Detail);
            if (liveCheck)
            {
                Check(live.Ok, "live: active session endpoint reachable and authorized");
                Check(live.JobsOk, "live: background job endpoint reachable");
                Check(live.SessionCount >= 1, "live: detects at least this running session");
            }
            else
            {
                Console.WriteLine("PASS  live checks skipped (set GUARD_TEST_LIVE=1 to require a running OpenCode service)");
            }

            DateTime t = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            GuardSettings s = new GuardSettings();
            GuardEngine e = new GuardEngine(s, new GuardLog(Path.Combine(root, "unit1")));

            e.OnSnapshot(Snap(true, true, false, false, null, "任务A", "任务B"), t);
            e.Tick(t);
            Check(e.Mode(t) == GuardMode.Monitoring && e.Last.Items.Count == 2, "engine: monitoring with 2 tasks");

            e.OnSnapshot(Snap(true, true, false, false, null), t.AddSeconds(2));
            e.Tick(t.AddSeconds(2));
            Check(e.Mode(t.AddSeconds(2)) == GuardMode.ConfirmingEmpty, "engine: zero enters confirm phase");
            e.Tick(t.AddSeconds(7.9));
            Check(e.Mode(t.AddSeconds(7.9)) == GuardMode.ConfirmingEmpty && e.CountdownEndUtc == null, "engine: waits full 6s confirm before countdown");
            e.Tick(t.AddSeconds(8.0));
            Check(e.Mode(t.AddSeconds(8.0)) == GuardMode.Countdown, "engine: starts countdown after 6s zero confirm");
            Check(e.CountdownEndUtc == t.AddSeconds(23.0), "engine: countdown lasts 15s");
            Check(e.Mode(t.AddSeconds(22.9)) == GuardMode.Countdown && !e.ShutdownIssued, "engine: still countdown at 14.9s");

            e.OnSnapshot(Snap(true, true, false, false, null, "新任务C"), t.AddSeconds(10));
            Check(e.CountdownEndUtc == null && e.Mode(t.AddSeconds(10)) == GuardMode.Monitoring, "engine: new task cancels countdown");
            e.OnSnapshot(Snap(true, true, false, false, null), t.AddSeconds(12));
            e.Tick(t.AddSeconds(12));
            e.Tick(t.AddSeconds(17.9));
            Check(e.CountdownEndUtc == null, "engine: zero confirm restarts after new task");
            e.Tick(t.AddSeconds(18.0));
            Check(e.CountdownEndUtc == t.AddSeconds(33.0), "engine: second countdown scheduled at +15s");

            Check(e.CancelAutoShutdown(), "engine: cancel accepted during countdown");
            Check(e.Mode(t.AddSeconds(19)) == GuardMode.Cancelled, "engine: mode cancelled");
            e.Tick(t.AddSeconds(50));
            Check(!e.ShutdownIssued && e.CountdownEndUtc == null, "engine: cancelled countdown never re-arms automatically");
            e.RestoreAutoShutdown();
            e.Tick(t.AddSeconds(50));
            Check(e.Mode(t.AddSeconds(50)) == GuardMode.ConfirmingEmpty, "engine: restore re-enters zero confirm");
            e.Tick(t.AddSeconds(56));
            Check(e.Mode(t.AddSeconds(56)) == GuardMode.Countdown && e.CountdownEndUtc == t.AddSeconds(71), "engine: restore re-arms countdown after confirm");

            // Dry run
            GuardEngine dry = new GuardEngine(new GuardSettings { EmptyConfirmSeconds = 1, CountdownSeconds = 2, DryRun = true }, new GuardLog(Path.Combine(root, "unit2")));
            DateTime t2 = t;
            dry.OnSnapshot(Snap(true, true, false, false, null), t2);
            dry.Tick(t2);
            dry.Tick(t2.AddSeconds(1));
            Check(dry.Mode(t2.AddSeconds(1)) == GuardMode.Countdown, "dry-run: countdown starts");
            Check(!dry.ShutdownIssued, "dry-run: engine never marks real shutdown issued");
            dry.FinishDryRun();
            Check(dry.Mode(t2.AddSeconds(1)) == GuardMode.DryRunDone, "dry-run: finish state");

            // Jobs interface unavailable
            GuardEngine ej = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit3")));
            DateTime t3 = t;
            ej.OnSnapshot(Snap(true, false, false, false, "后台任务接口暂时不可用"), t3);
            for (int i = 0; i < 20; i++) ej.Tick(t3.AddSeconds(i));
            Check(ej.Mode(t3.AddSeconds(20)) == GuardMode.Unknown && ej.CountdownEndUtc == null, "jobs unknown + zero sessions: never counts down");
            GuardSnapshot sj = Snap(true, false, false, false, "后台任务接口暂时不可用", "会话X");
            ej.OnSnapshot(sj, t3.AddSeconds(21));
            ej.Tick(t3.AddSeconds(21));
            Check(ej.Mode(t3.AddSeconds(21)) == GuardMode.Monitoring, "jobs unknown + session running: still monitoring");

            // Auth / config errors
            GuardEngine ea = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit4")));
            DateTime t4 = t;
            ea.OnSnapshot(Snap(false, false, false, true, "OpenCode 服务鉴权失败（HTTP 401）"), t4);
            for (int i = 0; i < 100; i++) ea.Tick(t4.AddSeconds(i));
            Check(ea.Mode(t4.AddSeconds(100)) == GuardMode.Unknown && ea.CountdownEndUtc == null, "auth failure: never auto-shuts down");

            // Offline grace
            GuardEngine eo = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit5")));
            DateTime t5 = t;
            eo.OnSnapshot(Snap(false, false, true, false, "连接被拒绝"), t5);
            eo.Tick(t5);
            eo.Tick(t5.AddSeconds(29.9));
            Check(eo.Mode(t5.AddSeconds(29.9)) == GuardMode.Offline && eo.CountdownEndUtc == null, "offline: within 30s grace does not count down");
            eo.Tick(t5.AddSeconds(30.0));
            Check(eo.Mode(t5.AddSeconds(30.0)) == GuardMode.OfflineZero, "offline: at 30s treated as zero tasks");
            eo.Tick(t5.AddSeconds(36.0));
            Check(eo.Mode(t5.AddSeconds(36.0)) == GuardMode.Countdown && eo.CountdownEndUtc == t5.AddSeconds(51.0), "offline: confirm 6s then countdown 15s");
            eo.OnSnapshot(Snap(true, true, false, false, null), t5.AddSeconds(37));
            Check(eo.CountdownEndUtc == null, "offline recovery to connected zero cancels countdown for re-confirm");
            eo.Tick(t5.AddSeconds(37));
            Check(eo.Mode(t5.AddSeconds(37)) == GuardMode.ConfirmingEmpty, "offline recovery: re-confirms zero");

            // Multiple transport failures keep original offline timestamp
            GuardEngine eo2 = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit6")));
            eo2.OnSnapshot(Snap(false, false, true, false, "请求超时"), t5);
            eo2.OnSnapshot(Snap(false, false, true, false, "连接被拒绝"), t5.AddSeconds(10));
            eo2.Tick(t5.AddSeconds(30));
            Check(eo2.IsEffectiveZero(t5.AddSeconds(30)), "offline: repeated failures keep initial offline time");

            // Repeated offline failures during the countdown must not reset the outage clock or restart the countdown.
            GuardEngine eo3 = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit7")));
            DateTime t6 = t;
            eo3.OnSnapshot(Snap(false, false, true, false, "连接被拒绝"), t6);
            eo3.Tick(t6);
            eo3.Tick(t6.AddSeconds(30));
            eo3.Tick(t6.AddSeconds(36));
            Check(eo3.Mode(t6.AddSeconds(36)) == GuardMode.Countdown && eo3.CountdownEndUtc == t6.AddSeconds(51), "offline: countdown starts after grace + confirm");
            eo3.OnSnapshot(Snap(false, false, true, false, "连接被拒绝"), t6.AddSeconds(37));
            eo3.Tick(t6.AddSeconds(37));
            Check(eo3.Mode(t6.AddSeconds(37)) == GuardMode.Countdown && eo3.CountdownEndUtc == t6.AddSeconds(51), "offline: repeated failure during countdown does not restart countdown");
            eo3.OnSnapshot(Snap(false, false, true, false, "请求超时"), t6.AddSeconds(38));
            eo3.Tick(t6.AddSeconds(38));
            Check(eo3.CountdownEndUtc == t6.AddSeconds(51), "offline: countdown end remains fixed across failures");

            // Shutdown command
            ProcessStartInfo psi = ShutdownCommand.CreateStartInfo(new GuardSettings());
            Console.WriteLine("shutdown cmd: " + psi.FileName + " " + psi.Arguments);
            Check(psi.FileName.EndsWith("shutdown.exe", StringComparison.OrdinalIgnoreCase), "shutdown: uses system shutdown.exe");
            Check(psi.Arguments == "/s /t 0", "shutdown: arguments are /s /t 0");
            Check(File.Exists(psi.FileName), "shutdown: shutdown.exe exists");

            // Fixture
            FixtureProvider fp = new FixtureProvider("tasks");
            GuardSnapshot fs = fp.Poll();
            Check(fs.Ok && fs.Items.Count == 3 && fs.SessionCount == 2 && fs.JobCount == 1, "fixture: tasks mix");
            FixtureProvider ff = new FixtureProvider("flip");
            int before = 0, after = 0;
            for (int i = 0; i < 5; i++)
            {
                GuardSnapshot x = ff.Poll();
                if (x.Items.Count > 0) before++; else after++;
            }
            Check(before == 3 && after == 2, "fixture: flip transitions tasks->empty");

            Console.WriteLine(_failed == 0 ? "ALL PASS" : ("FAILURES: " + _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
