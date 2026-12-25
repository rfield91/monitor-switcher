using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Api = MonitorSwitcher.DisplayApi;

namespace MonitorSwitcher
{
    internal class DisplayException : Exception
    {
        public DisplayException(string message) : base(message) { }
    }

    /// <summary>A monitor Windows can currently see, whether or not it is switched on.</summary>
    internal class MonitorInfo
    {
        public string DevicePath;
        public string Model;
        public bool Active;
        public bool Primary;
        public Rectangle Bounds;   // physical pixels; empty when inactive
        public double RefreshHz;
    }

    /// <summary>Reads and changes which monitors are active. Knows nothing about groups or settings.</summary>
    internal static class DisplayManager
    {
        private const int Passes = 3;
        private const int WakeTimeoutMs = 8000;
        private const int SettleMs = 1500;

        private class Config
        {
            public Api.PathInfo[] Paths;
            public Api.ModeInfo[] Modes;
        }

        private struct PortKey
        {
            public Api.LUID Adapter;
            public uint Id;
        }

        public static List<MonitorInfo> Query()
        {
            return Query(QueryConfig(Api.QDC_ALL_PATHS));
        }

        private static List<MonitorInfo> Query(Config config)
        {
            // "All paths" lists every graphics output / monitor combination, so each monitor
            // appears many times. Keep one entry each, preferring the active one.
            var best = new Dictionary<PortKey, Api.PathInfo>();
            foreach (var path in config.Paths)
            {
                bool active = IsActive(path);
                if (!active && path.Target.TargetAvailable == 0) continue;
                var key = TargetKey(path);
                if (active || !best.ContainsKey(key)) best[key] = path;
            }

            var result = new List<MonitorInfo>();
            foreach (var path in best.Values)
            {
                var name = GetTargetName(path);
                if (string.IsNullOrEmpty(name.DevicePath)) continue;

                var info = new MonitorInfo { DevicePath = name.DevicePath, Model = name.FriendlyName };
                if (string.IsNullOrWhiteSpace(info.Model))
                    info.Model = name.OutputTechnology == Api.OUTPUT_TECHNOLOGY_INTERNAL ? "Built-in display" : "Generic monitor";

                uint idx = path.Source.ModeInfoIdx;
                if (IsActive(path) && idx < config.Modes.Length && config.Modes[idx].InfoType == Api.MODE_TYPE_SOURCE)
                {
                    var mode = config.Modes[idx];
                    info.Active = true;
                    info.Bounds = new Rectangle(mode.SourceX, mode.SourceY, (int)mode.SourceWidth, (int)mode.SourceHeight);
                    info.Primary = mode.SourceX == 0 && mode.SourceY == 0;
                    if (path.Target.RefreshDenominator != 0)
                        info.RefreshHz = (double)path.Target.RefreshNumerator / path.Target.RefreshDenominator;
                }
                result.Add(info);
            }
            return result.OrderBy(m => m.DevicePath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static bool Matches(List<MonitorInfo> state, ICollection<string> wanted, string primary)
        {
            var active = state.Where(m => m.Active).ToList();
            return SameSet(active, wanted) && active.Any(m => m.Primary && SamePath(m.DevicePath, primary));
        }

        /// <summary>
        /// Makes exactly the wanted monitors active. Blocks for several seconds while monitors wake.
        /// Goes back to the previous arrangement if it can't finish.
        /// </summary>
        public static void Switch(ICollection<string> wanted, string primary)
        {
            // The tray app and a "--switch" shortcut are separate processes; don't let them overlap.
            using (var gate = new Mutex(false, @"Local\MonitorSwitcher.Switch"))
            {
                bool held;
                try { held = gate.WaitOne(30000); }
                catch (AbandonedMutexException) { held = true; }
                if (!held) throw new DisplayException("Another switch is still in progress.");
                try { SwitchCore(wanted, primary); }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static void SwitchCore(ICollection<string> wanted, string primary)
        {
            if (Matches(Query(), wanted, primary)) return;

            var original = QueryConfig(Api.QDC_ONLY_ACTIVE_PATHS);
            int error = 0;

            // Monitors can drop out or rearrange as they wake, so check the result and retry.
            for (int pass = 0; pass < Passes; pass++)
            {
                if (!SameSet(Query().Where(m => m.Active), wanted))
                {
                    // Prefer the arrangement Windows remembers for these monitors. If that
                    // didn't stick the first time, let Windows work out a fresh one.
                    error = Activate(wanted, primary, pass == 0, true);
                    if (error == Api.ERROR_ACCESS_DENIED) break;
                    if (error != 0) { Thread.Sleep(1000); continue; }
                    WaitUntil(() => SameSet(Query().Where(m => m.Active), wanted));
                }

                if (SameSet(Query().Where(m => m.Active), wanted))
                {
                    error = SetPrimaryAndSave(primary);
                    Thread.Sleep(SettleMs);
                    if (error == 0 && Matches(Query(), wanted, primary)) return;
                }
            }

            string reason = error == Api.ERROR_ACCESS_DENIED
                ? "Windows refused the change. This happens when the PC is locked or in a remote session."
                : "Windows couldn't turn on that combination of monitors"
                    + (error != 0 ? " (error " + error + ")" : "")
                    + ". Check that they are powered on, and that your graphics card can drive this many at once.";

            bool restored = Matches(Query(), original) || Restore(original) == 0;
            throw new DisplayException(reason + (restored ? "\n\nYour previous monitors are still in use." : ""));
        }

        /// <summary>Asks Windows whether a combination would work, without changing anything.</summary>
        public static int Validate(ICollection<string> wanted, string primary)
        {
            return Activate(wanted, primary, true, false);
        }

        /// <summary>
        /// Briefly turns on only the given monitors, runs an action, then restores the original
        /// arrangement. Nothing is saved, so even a crash part way through is undone by a restart.
        /// </summary>
        public static void WithTemporary(ICollection<string> wanted, Action<List<MonitorInfo>> action)
        {
            var original = QueryConfig(Api.QDC_ONLY_ACTIVE_PATHS);
            try
            {
                int error = Activate(wanted, wanted.First(), true, true);
                if (error != 0) throw new DisplayException("Windows couldn't turn on those monitors (error " + error + ").");
                WaitUntil(() => SameSet(Query().Where(m => m.Active), wanted));
                Thread.Sleep(SettleMs);
                action(Query());
            }
            finally
            {
                for (int i = 0; i < Passes && Restore(original) != 0; i++) Thread.Sleep(1000);
            }
        }

        // Returns a Windows error code; 0 is success.
        private static int Activate(ICollection<string> wanted, string primary, bool useRemembered, bool apply)
        {
            var paths = ChoosePaths(wanted, primary);
            uint action = apply ? Api.SDC_APPLY : Api.SDC_VALIDATE;

            if (useRemembered)
            {
                int error = Api.SetDisplayConfig((uint)paths.Length, paths, 0, null,
                    action | Api.SDC_TOPOLOGY_SUPPLIED | Api.SDC_ALLOW_PATH_ORDER_CHANGES);
                if (error == 0 || error == Api.ERROR_ACCESS_DENIED) return error;
            }
            return Api.SetDisplayConfig((uint)paths.Length, paths, 0, null,
                action | Api.SDC_USE_SUPPLIED_DISPLAY_CONFIG | Api.SDC_ALLOW_CHANGES);
        }

        /// <summary>Picks one graphics output per wanted monitor, never sharing (sharing would mirror them).</summary>
        private static Api.PathInfo[] ChoosePaths(ICollection<string> wanted, string primary)
        {
            var all = QueryConfig(Api.QDC_ALL_PATHS);
            var pathNames = new Dictionary<PortKey, string>();
            var options = new Dictionary<string, List<Api.PathInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in all.Paths)
            {
                if (path.Target.TargetAvailable == 0 && !IsActive(path)) continue;
                var key = TargetKey(path);
                string name;
                if (!pathNames.TryGetValue(key, out name))
                    pathNames[key] = name = GetTargetName(path).DevicePath ?? "";
                if (!options.ContainsKey(name)) options[name] = new List<Api.PathInfo>();
                options[name].Add(path);
            }

            var order = wanted.OrderBy(w => SamePath(w, primary) ? 0 : 1).ToList();
            var candidates = new List<List<Api.PathInfo>>();
            foreach (var w in order)
            {
                List<Api.PathInfo> list;
                if (!options.TryGetValue(w, out list))
                    throw new DisplayException("A monitor in this group is no longer detected.");
                candidates.Add(list.OrderBy(p => IsActive(p) ? 0 : 1).ToList());
            }

            var chosen = new Api.PathInfo[order.Count];
            if (!Assign(candidates, chosen, 0, new HashSet<PortKey>()))
                throw new DisplayException("Your graphics card can't drive this many monitors at once.");

            for (int i = 0; i < chosen.Length; i++)
            {
                chosen[i].Flags = Api.PATH_ACTIVE;
                chosen[i].Source.ModeInfoIdx = Api.MODE_IDX_INVALID;
                chosen[i].Target.ModeInfoIdx = Api.MODE_IDX_INVALID;
                chosen[i].Target.RefreshNumerator = 0;
                chosen[i].Target.RefreshDenominator = 0;
                chosen[i].Target.ScanLineOrdering = 0;
            }
            return chosen;
        }

        private static bool Assign(List<List<Api.PathInfo>> candidates, Api.PathInfo[] chosen, int index, HashSet<PortKey> used)
        {
            if (index == chosen.Length) return true;
            foreach (var path in candidates[index])
            {
                var source = new PortKey { Adapter = path.Source.AdapterId, Id = path.Source.Id };
                if (!used.Add(source)) continue;
                chosen[index] = path;
                if (Assign(candidates, chosen, index + 1, used)) return true;
                used.Remove(source);
            }
            return false;
        }

        /// <summary>
        /// The primary monitor is simply the one at 0,0, so slide the whole desktop until the
        /// wanted one is there. Also saves, so the arrangement survives a restart.
        /// </summary>
        private static int SetPrimaryAndSave(string primary)
        {
            var config = QueryConfig(Api.QDC_ONLY_ACTIVE_PATHS);
            foreach (var path in config.Paths)
            {
                if (!SamePath(GetTargetName(path).DevicePath, primary)) continue;
                uint idx = path.Source.ModeInfoIdx;
                if (idx >= config.Modes.Length) break;
                int dx = config.Modes[idx].SourceX, dy = config.Modes[idx].SourceY;
                for (int i = 0; i < config.Modes.Length; i++)
                {
                    if (config.Modes[i].InfoType != Api.MODE_TYPE_SOURCE) continue;
                    config.Modes[i].SourceX -= dx;
                    config.Modes[i].SourceY -= dy;
                }
                return ApplyExact(config, Api.SDC_SAVE_TO_DATABASE);
            }
            return 1168; // ERROR_NOT_FOUND
        }

        private static int Restore(Config config)
        {
            return ApplyExact(config, 0);
        }

        private static int ApplyExact(Config config, uint extraFlags)
        {
            uint flags = Api.SDC_APPLY | Api.SDC_USE_SUPPLIED_DISPLAY_CONFIG | extraFlags;
            int error = SetConfig(config, flags);
            return error == 0 ? 0 : SetConfig(config, flags | Api.SDC_ALLOW_CHANGES);
        }

        private static int SetConfig(Config config, uint flags)
        {
            return Api.SetDisplayConfig((uint)config.Paths.Length, config.Paths,
                (uint)config.Modes.Length, config.Modes, flags);
        }

        private static bool Matches(List<MonitorInfo> state, Config config)
        {
            var before = Query(config).Where(m => m.Active).ToList();
            var primary = before.FirstOrDefault(m => m.Primary);
            return primary != null && Matches(state, before.Select(m => m.DevicePath).ToList(), primary.DevicePath);
        }

        private static Config QueryConfig(uint flags)
        {
            int error = 0;
            // The sizes can change between the two calls while monitors are coming and going.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                uint pathCount, modeCount;
                error = Api.GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
                if (error != 0) break;
                var paths = new Api.PathInfo[pathCount];
                var modes = new Api.ModeInfo[modeCount];
                error = Api.QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (error == 0)
                {
                    Array.Resize(ref paths, (int)pathCount);
                    Array.Resize(ref modes, (int)modeCount);
                    return new Config { Paths = paths, Modes = modes };
                }
                if (error != Api.ERROR_INSUFFICIENT_BUFFER) break;
            }
            throw new DisplayException("Windows couldn't list the monitors (error " + error + ").");
        }

        private static Api.TargetDeviceName GetTargetName(Api.PathInfo path)
        {
            var request = new Api.TargetDeviceName
            {
                Type = Api.DEVICE_INFO_GET_TARGET_NAME,
                Size = (uint)Marshal.SizeOf(typeof(Api.TargetDeviceName)),
                AdapterId = path.Target.AdapterId,
                Id = path.Target.Id
            };
            Api.DisplayConfigGetDeviceInfo(ref request);
            return request;
        }

        private static void WaitUntil(Func<bool> condition)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && timer.ElapsedMilliseconds < WakeTimeoutMs) Thread.Sleep(300);
        }

        private static bool IsActive(Api.PathInfo path) { return (path.Flags & Api.PATH_ACTIVE) != 0; }

        private static PortKey TargetKey(Api.PathInfo path)
        {
            return new PortKey { Adapter = path.Target.AdapterId, Id = path.Target.Id };
        }

        private static bool SamePath(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static bool SameSet(IEnumerable<MonitorInfo> active, IEnumerable<string> wanted)
        {
            return new HashSet<string>(active.Select(m => m.DevicePath), StringComparer.OrdinalIgnoreCase).SetEquals(wanted);
        }
    }
}
