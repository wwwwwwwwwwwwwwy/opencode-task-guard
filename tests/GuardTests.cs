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

        private static int Main(string[] args)
        {
            // Used by OpenCodeServiceControl tests: GuardTests.exe service stop
            if (args.Length >= 2 && args[0] == "service" && args[1] == "stop")
            {
                string markerPath = Environment.GetEnvironmentVariable("GUARD_TEST_STOP_MARKER");
                bool fail = Environment.GetEnvironmentVariable("GUARD_TEST_STOP_FAIL") == "1";
                if (!string.IsNullOrEmpty(markerPath))
                    File.WriteAllText(markerPath, string.Join(" ", args) + Environment.NewLine + (fail ? "boom" : "ok"), Encoding.UTF8);
                if (fail)
                {
                    Console.Error.WriteLine("boom");
                    return 2;
                }
                Console.WriteLine("service stopped");
                return 0;
            }
            if (args.Length >= 2 && (args[0] == "session" || args[0] == "job"))
            {
                string taskMarker = Environment.GetEnvironmentVariable("GUARD_TEST_TASK_MARKER");
                bool fail = Environment.GetEnvironmentVariable("GUARD_TEST_TASK_FAIL") == "1";
                if (!string.IsNullOrEmpty(taskMarker))
                    File.WriteAllText(taskMarker, args[0] + " " + args[1] + Environment.NewLine + (fail ? "task boom" : "closed"), Encoding.UTF8);
                if (fail)
                {
                    Console.Error.WriteLine("task boom");
                    return 3;
                }
                Console.WriteLine("closed " + args[1]);
                return 0;
            }

            string root = Path.Combine(Path.GetTempPath(), "OpenCodeTaskGuardTests");
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            Directory.CreateDirectory(root);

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
                string cliSource;
                string cliPath = OpenCodeServiceControl.FindCli(out cliSource);
                Console.WriteLine("CLI   path=" + cliPath + " source=" + cliSource);
                Check(!string.IsNullOrEmpty(cliPath) && File.Exists(cliPath) && cliPath.EndsWith("opencode-cli.exe", StringComparison.OrdinalIgnoreCase),
                      "live: locates opencode-cli.exe for stopping the background service");
            }
            else
            {
                Console.WriteLine("PASS  live checks skipped (set GUARD_TEST_LIVE=1 to require a running OpenCode service)");
            }
            if (liveCheck && live.Ok)
            {
                try
                {
                    ServiceEndpoint lep = liveClient.LoadEndpoint(OpenCodeClient.CandidateServicePaths()[0]);
                    liveClient.Post(lep, "/api/experimental/job/job_guard_selftest_missing/cancel");
                    Check(true, "live: POST job cancel route accepts a nonexistent job (204 no-op)");
                }
                catch (Exception ex)
                {
                    Check(false, "live: POST job cancel route failed: " + ex.Message);
                }
                try
                {
                    ServiceEndpoint lep2 = liveClient.LoadEndpoint(OpenCodeClient.CandidateServicePaths()[0]);
                    liveClient.Post(lep2, "/api/session/ses_guard_selftest_missing/interrupt");
                    Check(false, "live: interrupt nonexistent session should return 404");
                }
                catch (ApiException ex)
                {
                    Check(ex.Kind == "http" && ex.Status == 404, "live: interrupt nonexistent session returns HTTP 404");
                }
                catch (Exception ex)
                {
                    Check(false, "live: interrupt nonexistent session failed unexpectedly: " + ex.Message);
                }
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
            Check(e.Mode(t.AddSeconds(22.9)) == GuardMode.Countdown && !e.ActionIssued, "engine: still countdown at 14.9s");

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
            Check(!e.ActionIssued && e.CountdownEndUtc == null, "engine: cancelled countdown never re-arms automatically");
            e.RestoreAutoShutdown();
            e.Tick(t.AddSeconds(50));
            Check(e.Mode(t.AddSeconds(50)) == GuardMode.ConfirmingEmpty, "engine: restore re-enters zero confirm");
            e.Tick(t.AddSeconds(56));
            Check(e.Mode(t.AddSeconds(56)) == GuardMode.Countdown && e.CountdownEndUtc == t.AddSeconds(71), "engine: restore re-arms countdown after confirm");

            // Dry run
            GuardEngine dry = new GuardEngine(new GuardSettings { EmptyConfirmSeconds = 1, CountdownSeconds = 2, DryRun = true, Action = FinalAction.Restart }, new GuardLog(Path.Combine(root, "unit2")));
            DateTime t2 = t;
            dry.OnSnapshot(Snap(true, true, false, false, null), t2);
            dry.Tick(t2);
            dry.Tick(t2.AddSeconds(1));
            Check(dry.Mode(t2.AddSeconds(1)) == GuardMode.Countdown, "dry-run: countdown starts");
            Check(!dry.ActionIssued, "dry-run: engine never marks a real action issued");
            dry.FinishDryRun();
            Check(dry.Mode(t2.AddSeconds(1)) == GuardMode.DryRunDone, "dry-run: finish state");

            // Final action states
            GuardEngine ea = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit-actions")));
            DateTime ta = t;
            ea.OnSnapshot(Snap(true, true, false, false, null), ta);
            ea.Tick(ta);
            ea.Tick(ta.AddSeconds(6));
            Check(ea.Mode(ta.AddSeconds(6)) == GuardMode.Countdown, "actions: countdown reached");
            ea.MarkActionIssued(FinalAction.RestartThenShutdown, "shutdown.exe", "/r /t 0");
            Check(ea.Mode(ta.AddSeconds(7)) == GuardMode.ActionIssued && ea.IssuedAction == FinalAction.RestartThenShutdown && ea.CountdownEndUtc == null,
                  "actions: issued state records the chosen action");
            ea.MarkActionFailed(FinalAction.RestartThenShutdown, "boom");
            Check(ea.Mode(ta.AddSeconds(8)) == GuardMode.ActionFailed && ea.ActionError == "boom" && !ea.ActionIssued && ea.FailedAction == FinalAction.RestartThenShutdown,
                  "actions: failure state clears issued and stores error");
            ea.Tick(ta.AddSeconds(30));
            Check(ea.Mode(ta.AddSeconds(30)) == GuardMode.ActionFailed, "actions: failed state does not auto retry");
            ea.RestoreAutoShutdown();
            ea.Tick(ta.AddSeconds(30));
            Check(ea.Mode(ta.AddSeconds(30)) == GuardMode.ConfirmingEmpty, "actions: retry enters a fresh zero confirm");
            ea.Tick(ta.AddSeconds(36));
            Check(ea.Mode(ta.AddSeconds(36)) == GuardMode.Countdown && ea.CountdownEndUtc == ta.AddSeconds(51), "actions: retry re-arms countdown");
            ea.CancelAutoShutdown();
            ea.RestoreAutoShutdown();
            ea.Tick(ta.AddSeconds(37));
            ea.Tick(ta.AddSeconds(42.9));
            Check(ea.CountdownEndUtc == null, "actions: restored countdown waits full confirm");
            ea.Tick(ta.AddSeconds(43));
            Check(ea.Mode(ta.AddSeconds(43)) == GuardMode.Countdown, "actions: restored countdown starts");
            ea.MarkLocked();
            Check(ea.Mode(ta.AddSeconds(44)) == GuardMode.Locked && ea.Locked && ea.CountdownEndUtc == null, "actions: locked is terminal");
            ea.Tick(ta.AddSeconds(60));
            Check(ea.Mode(ta.AddSeconds(60)) == GuardMode.Locked, "actions: locked state stays terminal");
            ea.RestoreAutoShutdown();
            ea.Tick(ta.AddSeconds(60));
            Check(ea.Mode(ta.AddSeconds(60)) == GuardMode.ConfirmingEmpty, "actions: restore from locked re-enters zero confirm");

            // Manual service stop
            GuardEngine em = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit-stop")));
            DateTime tm = t;
            em.OnSnapshot(Snap(true, true, false, false, null, "任务A"), tm);
            em.Tick(tm);
            DateTime ts = tm.AddSeconds(1);
            em.OnManualServiceStop(ts);
            em.Tick(ts);
            Check(em.ManualServiceStop && em.Mode(ts) == GuardMode.ConfirmingEmpty, "manual stop: enters zero confirm immediately");
            em.Tick(ts.AddSeconds(5.9));
            Check(em.Mode(ts.AddSeconds(5.9)) == GuardMode.ConfirmingEmpty && em.CountdownEndUtc == null, "manual stop: waits full confirm");
            em.Tick(ts.AddSeconds(6.0));
            Check(em.Mode(ts.AddSeconds(6.0)) == GuardMode.Countdown && em.CountdownEndUtc == ts.AddSeconds(21), "manual stop: starts countdown");
            DateTime tf = ts.AddSeconds(7);
            em.OnSnapshot(Snap(false, false, true, false, "连接被拒绝"), tf);
            em.Tick(tf);
            Check(em.Mode(tf) == GuardMode.Countdown && em.CountdownEndUtc == ts.AddSeconds(21), "manual stop: expected transport failures keep countdown");
            em.Tick(ts.AddSeconds(14.9));
            Check(em.Mode(ts.AddSeconds(14.9)) == GuardMode.Countdown, "manual stop: countdown survives before deadline");
            em.Tick(ts.AddSeconds(20.9));
            Check(em.Mode(ts.AddSeconds(20.9)) == GuardMode.Countdown, "manual stop: countdown still active at 14.9s");
            DateTime tr = ts.AddSeconds(22);
            em.OnSnapshot(Snap(true, true, false, false, null, "服务恢复新任务"), tr);
            Check(!em.ManualServiceStop && em.Mode(tr) == GuardMode.Monitoring && em.CountdownEndUtc == null, "manual stop: service back with tasks cancels countdown");
            em.OnSnapshot(Snap(true, true, false, false, null), tr.AddSeconds(1));
            em.OnManualServiceStop(tr.AddSeconds(2));
            em.Tick(tr.AddSeconds(2));
            DateTime tok = tr.AddSeconds(3);
            em.OnSnapshot(Snap(true, true, false, false, null), tok);
            Check(em.Mode(tok) == GuardMode.ConfirmingEmpty && em.CountdownEndUtc == null, "manual stop: service back with zero tasks re-confirms");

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
            GuardEngine ea2 = new GuardEngine(new GuardSettings(), new GuardLog(Path.Combine(root, "unit4")));
            DateTime t4 = t;
            ea2.OnSnapshot(Snap(false, false, false, true, "OpenCode 服务鉴权失败（HTTP 401）"), t4);
            for (int i = 0; i < 100; i++) ea2.Tick(t4.AddSeconds(i));
            Check(ea2.Mode(t4.AddSeconds(100)) == GuardMode.Unknown && ea2.CountdownEndUtc == null, "auth failure: never auto executes");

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

            // Repeated offline failures keep initial offline time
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

            // Post-reboot resume
            GuardEngine ep = new GuardEngine(new GuardSettings { ResumeDelaySeconds = 10 }, new GuardLog(Path.Combine(root, "unit-resume")));
            DateTime tp = t.AddHours(3);
            ep.BeginPostRebootShutdown(tp, 10);
            Check(ep.PostRebootResume && ep.Mode(tp) == GuardMode.Countdown && ep.CountdownEndUtc == tp.AddSeconds(10), "resume: starts 10s shutdown countdown");
            ep.Tick(tp.AddSeconds(9.9));
            Check(ep.Mode(tp.AddSeconds(9.9)) == GuardMode.Countdown, "resume: tick keeps countdown intact");
            ep.CancelAutoShutdown();
            Check(ep.Mode(tp.AddSeconds(10)) == GuardMode.Cancelled && ep.CountdownEndUtc == null, "resume: cancel stops shutdown");
            ep.RestoreAutoShutdown();
            ep.BeginPostRebootShutdown(tp.AddSeconds(20), 10);
            Check(ep.Mode(tp.AddSeconds(20)) == GuardMode.Countdown && ep.CountdownEndUtc == tp.AddSeconds(30) && !ep.Cancelled, "resume: restore re-arms countdown");
            ep.MarkActionFailed(FinalAction.Shutdown, "denied");
            Check(ep.Mode(tp.AddSeconds(21)) == GuardMode.ActionFailed, "resume: failure state");
            ep.RestoreAutoShutdown();
            ep.BeginPostRebootShutdown(tp.AddSeconds(30), 2);
            ep.FinishDryRun();
            Check(ep.Mode(tp.AddSeconds(31)) == GuardMode.DryRunDone, "resume: dry-run finish state");

            // Config store
            string cfg = Path.Combine(root, "cfg", "config.json");
            string cfgErr;
            foreach (FinalAction a in FinalActions.All)
            {
                Check(GuardConfigStore.Save(cfg, a, out cfgErr), "config: save " + FinalActions.Key(a));
                GuardSettings loaded = new GuardSettings();
                GuardConfigStore.Load(cfg, loaded);
                Check(loaded.Action == a && loaded.ConfigError == null, "config: roundtrip " + FinalActions.Key(a));
            }
            File.WriteAllText(cfg, "{\"FinalAction\":\"lock\"}", Encoding.UTF8);
            GuardSettings legacy = new GuardSettings();
            GuardConfigStore.Load(cfg, legacy);
            Check(legacy.Action == FinalAction.Lock, "config: reads legacy FinalAction key");
            File.WriteAllText(cfg, "{\"action\":\"bogus\"}", Encoding.UTF8);
            GuardSettings invalid = new GuardSettings();
            GuardConfigStore.Load(cfg, invalid);
            Check(invalid.Action == FinalAction.Shutdown && !string.IsNullOrEmpty(invalid.ConfigError), "config: invalid action falls back to shutdown with warning");
            GuardSettings missing = new GuardSettings();
            GuardConfigStore.Load(Path.Combine(root, "cfg", "missing.json"), missing);
            Check(missing.Action == FinalAction.Shutdown && missing.ConfigError == null, "config: missing file defaults to shutdown");

            // Shutdown command arguments per action
            GuardSettings sc = new GuardSettings();
            foreach (FinalAction a in FinalActions.All)
            {
                ProcessStartInfo psi = ShutdownCommand.CreateStartInfo(sc, a);
                string expected = a == FinalAction.Restart || a == FinalAction.RestartThenShutdown ? "/r /t 0" : (a == FinalAction.Lock ? "" : "/s /t 0");
                Check(psi.Arguments == expected, "shutdown args: " + FinalActions.Key(a) + " => " + expected);
            }
            ProcessStartInfo shutdownPsi = ShutdownCommand.CreateStartInfo(sc, FinalAction.Shutdown);
            Console.WriteLine("shutdown cmd: " + shutdownPsi.FileName + " " + shutdownPsi.Arguments);
            Check(shutdownPsi.FileName.EndsWith("shutdown.exe", StringComparison.OrdinalIgnoreCase), "shutdown: uses system shutdown.exe");
            Check(File.Exists(shutdownPsi.FileName), "shutdown: shutdown.exe exists");

            // Reboot-then-shutdown registration (test file, never real RunOnce)
            string runOnceFile = Path.Combine(root, "runonce.txt");
            GuardSettings rs = new GuardSettings();
            rs.RunOnceFile = runOnceFile;
            string regDetail;
            bool regOk = RebootResume.Register(rs, out regDetail);
            string regText = File.Exists(runOnceFile) ? File.ReadAllText(runOnceFile) : "";
            Check(regOk && regText.Contains(RebootResume.RunOnceValueName) && regText.Contains(RebootResume.ResumeArgument), "resume: registers post-login command with --after-reboot-shutdown");
            Check(RebootResume.BuildResumeCommand(@"C:\My Dir\OpenCodeTaskGuard.exe") == "\"C:\\My Dir\\OpenCodeTaskGuard.exe\" --after-reboot-shutdown", "resume: command quoting");

            // Lock marker (never locks the real desktop in tests)
            string lockMarker = Path.Combine(root, "lock-marker.txt");
            GuardSettings ls = new GuardSettings();
            ls.LockTestFile = lockMarker;
            string lockErr;
            bool lockOk = WorkstationLocker.Lock(ls, out lockErr);
            Check(lockOk && File.Exists(lockMarker) && File.ReadAllText(lockMarker).Contains("lock-requested"), "lock: lock path marker written");

            // Stop-service runner using this test exe as a fake opencode-cli
            string testExe = Process.GetCurrentProcess().MainModule.FileName;
            string marker = Path.Combine(root, "stop-marker.txt");
            Environment.SetEnvironmentVariable("GUARD_TEST_STOP_MARKER", marker);
            Environment.SetEnvironmentVariable("GUARD_TEST_STOP_FAIL", "0");
            GuardSettings ss = new GuardSettings();
            ss.StopServiceProgram = testExe;
            StopServiceResult sr = OpenCodeServiceControl.Stop(ss, 5000);
            string markerText = File.Exists(marker) ? File.ReadAllText(marker) : "";
            Check(sr.Ok && sr.ExitCode == 0 && markerText.Contains("service stop"), "service stop: invokes <cli> service stop");
            File.Delete(marker);
            Environment.SetEnvironmentVariable("GUARD_TEST_STOP_FAIL", "1");
            sr = OpenCodeServiceControl.Stop(ss, 5000);
            Check(!sr.Ok && sr.ExitCode == 2 && sr.Message.Contains("boom"), "service stop: non-zero exit reported");
            Environment.SetEnvironmentVariable("GUARD_TEST_STOP_FAIL", null);
            Environment.SetEnvironmentVariable("GUARD_TEST_STOP_MARKER", null);

            // Single-task close runner (uses this test exe as a fake task-control program)
            string closeMarker = Path.Combine(root, "task-marker.txt");
            Environment.SetEnvironmentVariable("GUARD_TEST_TASK_MARKER", closeMarker);
            Environment.SetEnvironmentVariable("GUARD_TEST_TASK_FAIL", "0");
            GuardSettings tcs = new GuardSettings();
            tcs.TaskControlProgram = testExe;
            TaskItem closeSession = new TaskItem();
            closeSession.Kind = "session";
            closeSession.Id = "ses_close_test";
            closeSession.Title = "测试会话";
            CloseTaskResult ct1 = OpenCodeTaskControl.Close(tcs, closeSession, 5000);
            Check(ct1.Ok && File.Exists(closeMarker) && File.ReadAllText(closeMarker).Contains("session ses_close_test"), "task close: session uses interrupt program with session id");
            File.Delete(closeMarker);
            TaskItem closeJob = new TaskItem();
            closeJob.Kind = "job";
            closeJob.Id = "job_close_test";
            closeJob.Title = "测试作业";
            CloseTaskResult ct2 = OpenCodeTaskControl.Close(tcs, closeJob, 5000);
            Check(ct2.Ok && File.Exists(closeMarker) && File.ReadAllText(closeMarker).Contains("job job_close_test"), "task close: job uses cancel program with job id");
            Environment.SetEnvironmentVariable("GUARD_TEST_TASK_FAIL", "1");
            CloseTaskResult ct3 = OpenCodeTaskControl.Close(tcs, closeJob, 5000);
            Check(!ct3.Ok && ct3.Message.Contains("task boom"), "task close: program failure is reported");
            Environment.SetEnvironmentVariable("GUARD_TEST_TASK_FAIL", null);
            Environment.SetEnvironmentVariable("GUARD_TEST_TASK_MARKER", null);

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
            string gateMarker = Path.Combine(root, "gate.marker");
            FixtureProvider fg = new FixtureProvider("stopgate:" + gateMarker);
            Check(fg.Poll().Items.Count == 3, "fixture: stopgate reports tasks before marker");
            File.WriteAllText(gateMarker, "stopped");
            Check(fg.Poll().TransportFailure, "fixture: stopgate reports transport failure after marker");
            string taskGateMarker = Path.Combine(root, "taskgate.marker");
            FixtureProvider ftg = new FixtureProvider("taskgate:" + taskGateMarker);
            GuardSnapshot tg0 = ftg.Poll();
            Check(tg0.Items.Count == 2 && tg0.Items[0].Id == "ses_gate_session" && tg0.Items[1].Id == "job_gate_001", "fixture: taskgate starts with session + job");
            File.WriteAllText(taskGateMarker, "job_gate_001");
            GuardSnapshot tg1 = ftg.Poll();
            Check(tg1.Items.Count == 1 && tg1.Items[0].Id == "ses_gate_session", "fixture: taskgate hides a closed job");
            File.WriteAllText(taskGateMarker, "job_gate_001 ses_gate_session");
            Check(ftg.Poll().Items.Count == 0, "fixture: taskgate hides both closed tasks");

            Console.WriteLine(_failed == 0 ? "ALL PASS" : ("FAILURES: " + _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
