using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Monitor Switcher")]
[assembly: AssemblyProduct("Monitor Switcher")]
// The version comes from build.ps1.

namespace MonitorSwitcher
{
    internal static class Program
    {
        public const string Title = "Monitor Switcher";

        /// <summary>
        /// No arguments       open the window (or bring up the copy already running)
        /// --tray             start hidden in the system tray
        /// --switch "Name"    switch to a group and exit; exit code 1 if it failed
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length == 2 && args[0] == "--switch") return SwitchAndExit(args[1]);
            bool tray = args.Length == 1 && args[0] == "--tray";
            if (args.Length > 0 && !tray)
            {
                ShowError("Usage:\n\nMonitorSwitcher.exe\nMonitorSwitcher.exe --tray\nMonitorSwitcher.exe --switch \"Group name\"");
                return 2;
            }

            bool first;
            using (var instance = new Mutex(true, @"Local\MonitorSwitcher.Instance", out first))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MonitorSwitcher.Show"))
            {
                if (!first)
                {
                    if (!tray) showSignal.Set();
                    return 0;
                }
                using (var app = new TrayApp(Settings.Load(), tray, showSignal)) Application.Run(app);
                GC.KeepAlive(instance);
            }
            return 0;
        }

        private static int SwitchAndExit(string name)
        {
            // Never saves: the tray app may be running and owns the settings file.
            try
            {
                var settings = Settings.Load();
                settings.Sync(DisplayManager.Query());
                var group = settings.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (group == null) throw new DisplayException("There is no group called \"" + name + "\".");
                List<string> wanted;
                string primary;
                settings.Resolve(group, out wanted, out primary);
                DisplayManager.Switch(wanted, primary);
                return 0;
            }
            catch (DisplayException e)
            {
                ShowError(e.Message);
                return 1;
            }
        }

        private static void ShowError(string message)
        {
            MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
