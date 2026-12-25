using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace MonitorSwitcher
{
    /// <summary>
    /// Run with "build.ps1 -Test". Reads the real monitors but never changes them: combinations
    /// are only checked with Windows' "validate" mode.
    /// </summary>
    internal static class SelfTest
    {
        private static int failures;

        private static void Check(string what, bool ok)
        {
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
            if (!ok) failures++;
        }

        private static int Main(string[] args)
        {
            Console.WriteLine("Native struct sizes");
            Check("path = 72", Marshal.SizeOf(typeof(DisplayApi.PathInfo)) == 72);
            Check("mode = 64", Marshal.SizeOf(typeof(DisplayApi.ModeInfo)) == 64);
            Check("target name = 420", Marshal.SizeOf(typeof(DisplayApi.TargetDeviceName)) == 420);

            Console.WriteLine("Monitor matching");
            var a = Fake("AAA1111", "5&1&0&UID1", true, true);
            var b = Fake("AAA1111", "5&1&0&UID2", true, false);
            var c = Fake("BBB2222", "5&1&0&UID3", false, false);
            var s = new Settings { Monitors = new List<KnownMonitor>(), Groups = new List<MonitorGroup>() };
            Check("new monitors are added", s.Sync(new List<MonitorInfo> { a, b, c }) && s.Monitors.Count == 3);
            Check("nothing to save second time", !s.Sync(new List<MonitorInfo> { c, b, a }));
            string idB = s.Monitors[1].Id;
            var moved = Fake("AAA1111", "9&77&0&UID2", true, false);
            Check("survives a driver reinstall", s.Sync(new List<MonitorInfo> { a, moved, c }) && s.Monitors.Count == 3
                && s.FindMonitor(idB).Live == moved);
            s.Sync(new List<MonitorInfo> { a, b });
            Check("unplugged monitor is kept", s.Monitors.Count == 3 && s.Monitors[2].Live == null);

            Console.WriteLine("Groups");
            var group = new MonitorGroup { Name = "G", MonitorIds = new List<string> { s.Monitors[0].Id, idB }, PrimaryId = s.Monitors[0].Id };
            Check("active group recognised", s.IsActive(group));
            group.PrimaryId = idB;
            Check("different primary is not a match", !s.IsActive(group));
            group.MonitorIds.Add(s.Monitors[2].Id);
            Check("missing monitor is reported", Throws(s, group));
            group.MonitorIds.Remove(idB);
            Settings.FixPrimary(group);
            Check("primary moves when removed", group.PrimaryId == s.Monitors[0].Id);
            group.MonitorIds.Clear();
            Check("empty group is reported", Throws(s, group));

            Console.WriteLine("Settings file");
            string dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string saved = Path.Combine(dir, "new", "s.json"), old = Path.Combine(dir, "old.json");
            Directory.CreateDirectory(dir);
            try
            {
                Check("starts fresh when there is no file", Settings.Load(saved, old).Groups.Count == 0);
                File.WriteAllText(old, "{\"Groups\":[{\"Id\":\"a\",\"Name\":\"Old\"}]}");
                var loaded = Settings.Load(saved, old);
                Check("reads the old location", loaded.Groups.Count == 1 && loaded.Groups[0].Name == "Old");
                loaded.Groups[0].Name = "New";
                loaded.Save();
                Check("saves to the new location", File.Exists(saved) && File.ReadAllText(old).Contains("Old"));
                Check("then prefers the new location", Settings.Load(saved, old).Groups[0].Name == "New");
                File.WriteAllText(saved, "{broken");
                Check("keeps a copy of a damaged file", Settings.Load(saved, old).LoadWarning != null && File.Exists(saved + ".bad"));
            }
            finally { Directory.Delete(dir, true); }

            if (args.Contains("--skip-hardware")) Console.WriteLine("This PC: skipped");
            else CheckThisPc();

            Console.WriteLine(failures == 0 ? "All passed." : failures + " FAILED.");
            return failures == 0 ? 0 : 1;
        }

        private static void CheckThisPc()
        {
            Console.WriteLine("This PC");
            var live = DisplayManager.Query();
            foreach (var m in live)
                Console.WriteLine("        {0,-20} {1,-14} {2} {3}", m.Model, m.Active ? (m.Primary ? "on, primary" : "on") : "off",
                    m.Active ? m.Bounds + " " + m.RefreshHz.ToString("0") + "Hz" : "", Settings.ModelAndPort(m.DevicePath));
            Check("at least one monitor", live.Count > 0);
            Check("exactly one primary", live.Count(m => m.Primary) == 1);

            var on = live.Where(m => m.Active).Select(m => m.DevicePath).ToList();
            var off = live.Where(m => !m.Active).Select(m => m.DevicePath).ToList();
            Check("current setup matches itself", DisplayManager.Matches(live, on, live.First(m => m.Primary).DevicePath));
            Validate("current monitors", on);
            if (off.Count > 0) Validate("only the monitors that are off", off);
            foreach (var m in live) Validate("only " + m.Model + " " + Settings.ModelAndPort(m.DevicePath), new List<string> { m.DevicePath });

            var timer = System.Diagnostics.Stopwatch.StartNew();
            var activity = new ActivityMonitor();
            activity.PollControllers();
            Console.WriteLine("        first controller scan {0} ms", timer.ElapsedMilliseconds);
            timer.Restart();
            activity.PollControllers();
            Console.WriteLine("        next controller poll  {0} ms", timer.ElapsedMilliseconds);
            Console.WriteLine("        idle {0:0.0}s, full screen: {1}, screen kept awake: {2}",
                activity.Idle.TotalSeconds, ActivityMonitor.IsFullScreen(), ActivityMonitor.IsScreenKeptAwake());

        }

        private static void Validate(string what, List<string> paths)
        {
            int error = DisplayManager.Validate(paths, paths[0]);
            Check("Windows accepts: " + what + (error == 0 ? "" : " (error " + error + ")"), error == 0);
        }

        private static bool Throws(Settings s, MonitorGroup group)
        {
            List<string> wanted;
            string primary;
            try { s.Resolve(group, out wanted, out primary); return false; }
            catch (DisplayException) { return true; }
        }

        private static MonitorInfo Fake(string model, string instance, bool active, bool primary)
        {
            return new MonitorInfo { Model = model, DevicePath = @"\\?\DISPLAY#" + model + "#" + instance + "#{x}", Active = active, Primary = primary };
        }
    }
}
