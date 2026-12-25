using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MonitorSwitcher
{
    /// <summary>
    /// Works out how long the PC has been unused. Windows only counts keyboard and mouse, so
    /// this also watches game controllers and wheels; otherwise a long race would look idle.
    /// </summary>
    internal class ActivityMonitor
    {
        private const int MaxJoysticks = 16;
        private const int RescanEveryPolls = 30;
        private const int AxisThreshold = 1500;   // of 65535: ignores sensor jitter at rest

        private readonly JoyInfoEx?[] lastSeen = new JoyInfoEx?[MaxJoysticks];
        private int polls;
        private uint lastOther = GetTickCount();

        /// <summary>Restarts the idle clock.</summary>
        public void Touch() { lastOther = GetTickCount(); }

        public TimeSpan Idle
        {
            get
            {
                var info = new LastInputInfo { Size = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
                uint now = GetTickCount();
                uint idle = unchecked(now - lastOther);
                if (GetLastInputInfo(ref info)) idle = Math.Min(idle, unchecked(now - info.Time));
                return TimeSpan.FromMilliseconds(idle);
            }
        }

        public void PollControllers()
        {
            // Asking about controllers that aren't there is slow, so only look for new ones now and then.
            bool rescan = polls++ % RescanEveryPolls == 0;
            if (rescan) joyConfigChanged(0);
            uint count = Math.Min(joyGetNumDevs(), (uint)MaxJoysticks);
            for (uint i = 0; i < count; i++)
            {
                if (!rescan && lastSeen[i] == null) continue;
                var now = new JoyInfoEx { Size = (uint)Marshal.SizeOf(typeof(JoyInfoEx)), Flags = 0xFF /* JOY_RETURNALL */ };
                if (joyGetPosEx(i, ref now) != 0) { lastSeen[i] = null; continue; }
                if (lastSeen[i] == null) lastSeen[i] = now;
                else if (Moved(lastSeen[i].Value, now)) { lastSeen[i] = now; Touch(); }
            }
        }

        private static bool Moved(JoyInfoEx a, JoyInfoEx b)
        {
            return a.Buttons != b.Buttons || a.Pov != b.Pov
                || Far(a.X, b.X) || Far(a.Y, b.Y) || Far(a.Z, b.Z)
                || Far(a.R, b.R) || Far(a.U, b.U) || Far(a.V, b.V);
        }

        private static bool Far(uint a, uint b) { return Math.Abs((long)a - b) > AxisThreshold; }

        /// <summary>True when any app, even in the background, has asked Windows to keep the screen on.</summary>
        public static bool IsScreenKeptAwake()
        {
            uint state;
            return CallNtPowerInformation(16 /* SystemExecutionState */, IntPtr.Zero, 0, out state, 4) == 0
                && (state & 2 /* ES_DISPLAY_REQUIRED */) != 0;
        }

        /// <summary>True when the app in front fills its whole monitor, as games and full-screen video do.</summary>
        public static bool IsFullScreen()
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero || IsZoomed(window)) return false;

            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            switch (name.ToString())
            {
                case "Progman":
                case "WorkerW":
                case "Shell_TrayWnd":
                case "Windows.UI.Core.CoreWindow":
                case "XamlExplorerHostIslandWindow":
                    return false;   // the desktop, Start menu and task view
            }

            Rect r;
            var info = new MonitorInfoNative { Size = (uint)Marshal.SizeOf(typeof(MonitorInfoNative)) };
            if (!GetWindowRect(window, out r) || !GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return false;
            var m = info.Monitor;
            return r.Left <= m.Left + 2 && r.Top <= m.Top + 2 && r.Right >= m.Right - 2 && r.Bottom >= m.Bottom - 2;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo { public uint Size; public uint Time; }

        [StructLayout(LayoutKind.Sequential)]
        private struct JoyInfoEx
        {
            public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfoNative { public uint Size; public Rect Monitor, Work; public uint Flags; }

        [DllImport("kernel32.dll")] private static extern uint GetTickCount();
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
        [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
        [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref JoyInfoEx info);
        [DllImport("winmm.dll")] private static extern uint joyConfigChanged(uint flags);
        [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputSize, out uint output, uint outputSize);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoNative info);
    }
}
