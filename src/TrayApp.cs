using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace MonitorSwitcher
{
    /// <summary>Owns the tray icon, the idle timer and all switching. Lives for as long as the app runs.</summary>
    internal class TrayApp : ApplicationContext
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "MonitorSwitcher";
        private const int WarningSeconds = 15;
        private const int IdentifyMs = 5000;

        public readonly Settings Settings;
        private readonly Control ui = new Control();       // only used to get back onto the UI thread
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly Timer idleTimer = new Timer { Interval = 1000 };
        private readonly Timer refreshTimer = new Timer { Interval = 1000 };
        private readonly ActivityMonitor activity = new ActivityMonitor();
        private SettingsForm form;
        private Overlay countdown;
        private bool locked, paused;

        public bool Busy { get; private set; }
        public Icon AppIcon { get; private set; }

        public TrayApp(Settings settings, bool startHidden, EventWaitHandle showSignal)
        {
            Settings = settings;
            ui.CreateControl();
            var handle = ui.Handle;   // forces creation, so BeginInvoke works before any window is shown

            using (var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico"))
                AppIcon = new Icon(stream, SystemInformation.SmallIconSize);

            tray.Icon = AppIcon;
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                BuildMenu();
                e.Cancel = false;     // an empty menu cancels itself on first open
            };
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSettings(); };
            tray.Visible = true;

            idleTimer.Tick += delegate { CheckIdle(); };
            refreshTimer.Tick += delegate { refreshTimer.Stop(); RefreshMonitors(); };
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            // Set by a second copy of the app: show this one instead.
            ThreadPool.RegisterWaitForSingleObject(showSignal, delegate { Post(ShowSettings); }, null, -1, false);

            RefreshMonitors();
            if (!File.Exists(Settings.FilePath)) Save();   // moves settings from an earlier version's location
            UpdateStartupPath();
            if (Settings.LoadWarning != null)
                MessageBox.Show(Settings.LoadWarning, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (!startHidden || Settings.Groups.Count == 0) ShowSettings();
        }

        private void Post(Action action)
        {
            if (!ui.IsDisposed) ui.BeginInvoke(action);
        }

        // ---- Monitors and switching ----

        public void RefreshMonitors()
        {
            try
            {
                if (Settings.Sync(DisplayManager.Query())) Save();
            }
            catch (DisplayException) { return; }   // keep the last known state; another refresh follows any change
            UpdateState();
        }

        public void Save()
        {
            try { Settings.Save(); }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                tray.ShowBalloonTip(5000, "Settings not saved", e.Message, ToolTipIcon.Warning);
            }
            UpdateState();
        }

        private void UpdateState()
        {
            var current = Settings.Groups.FirstOrDefault(g => Settings.IsActive(g));
            string text = Program.Title + (current != null ? " – " + current.Name : "");
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            // Nothing to watch for unless we might need to switch back.
            bool watch = Settings.AutoReturn && !paused && !Busy && Settings.DefaultGroup != null
                && Settings.DefaultGroup.MonitorIds.Count > 0 && !Settings.IsActive(Settings.DefaultGroup);
            if (watch && !idleTimer.Enabled) activity.Touch();
            idleTimer.Enabled = watch;
            if (!watch) HideCountdown();

            if (form != null) form.UpdateView();
        }

        public void SwitchTo(MonitorGroup group, bool automatic)
        {
            if (Busy) return;
            RefreshMonitors();
            List<string> wanted;
            string primary;
            try { Settings.Resolve(group, out wanted, out primary); }
            catch (DisplayException e) { ReportFailure(group, e.Message, automatic); return; }

            string error = null;
            RunBusy(delegate
            {
                try { DisplayManager.Switch(wanted, primary); }
                catch (DisplayException e) { error = e.Message; }
            },
            delegate { if (error != null) ReportFailure(group, error, automatic); });
        }

        private void ReportFailure(MonitorGroup group, string message, bool automatic)
        {
            activity.Touch();   // an automatic switch tries again after another full timeout
            string title = "Couldn't switch to " + group.Name;
            if (automatic) tray.ShowBalloonTip(5000, title, message, ToolTipIcon.Warning);
            else MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
        }

        // Changing monitors takes seconds, so do it off the UI thread.
        private void RunBusy(Action work, Action done)
        {
            Busy = true;
            UpdateState();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Exception crash = null;
                try { work(); }
                catch (Exception e) { crash = e; }
                Post(delegate
                {
                    Busy = false;
                    activity.Touch();
                    RefreshMonitors();
                    UpdateState();
                    if (crash != null) throw new InvalidOperationException("Changing monitors failed.", crash);
                    done();
                });
            });
        }

        // ---- Identify ----

        public void Identify()
        {
            RefreshMonitors();
            CloseLater(Overlay.ShowNumbers(Settings.Monitors, Settings.NumberOf));
        }

        /// <summary>Monitors that are off can't show a number, so turn them on for a moment.</summary>
        public void IdentifyInactive()
        {
            if (Busy) return;
            RefreshMonitors();
            var off = Settings.Monitors.Where(m => m.Live != null && !m.Live.Active).Select(m => m.DevicePath).ToList();
            if (off.Count == 0) return;

            string error = null;
            RunBusy(delegate
            {
                try { ShowTemporarily(off); }
                catch (DisplayException)
                {
                    // Too many for the graphics card at once, perhaps. Go one by one.
                    foreach (var path in off)
                    {
                        try { ShowTemporarily(new List<string> { path }); }
                        catch (DisplayException e) { error = e.Message; }
                    }
                }
            },
            delegate
            {
                if (error != null) MessageBox.Show(error, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
        }

        private void ShowTemporarily(List<string> devicePaths)
        {
            DisplayManager.WithTemporary(devicePaths, delegate(List<MonitorInfo> live)
            {
                List<Overlay> overlays = null;
                ui.Invoke((Action)delegate
                {
                    Settings.Sync(live);
                    overlays = Overlay.ShowNumbers(Settings.Monitors, Settings.NumberOf);
                });
                Thread.Sleep(IdentifyMs);
                ui.Invoke((Action)delegate { foreach (var o in overlays) o.Dispose(); });
            });
        }

        private static void CloseLater(List<Overlay> overlays)
        {
            var timer = new Timer { Interval = IdentifyMs };
            timer.Tick += delegate
            {
                timer.Dispose();
                foreach (var o in overlays) o.Dispose();
            };
            timer.Start();
        }

        // ---- Returning to the default group ----

        private void CheckIdle()
        {
            // Windows doesn't allow monitor changes from behind the lock screen.
            if (locked || Busy) return;
            activity.PollControllers();
            if ((Settings.StayWhileFullScreen && ActivityMonitor.IsFullScreen())
                || (Settings.StayWhileKeptAwake && ActivityMonitor.IsScreenKeptAwake())) activity.Touch();

            double left = Settings.AutoReturnMinutes * 60 - activity.Idle.TotalSeconds;
            if (left > WarningSeconds) { HideCountdown(); return; }
            if (left <= 0)
            {
                HideCountdown();
                SwitchTo(Settings.DefaultGroup, true);
                return;
            }
            if (countdown == null)
            {
                var primary = Settings.Monitors.FirstOrDefault(m => m.Live != null && m.Live.Primary);
                if (primary == null) return;
                countdown = Overlay.ShowCountdown(primary.Live.Bounds,
                    "Switching to " + Settings.DefaultGroup.Name + " – move the mouse to stay here");
            }
            countdown.Headline = ((int)Math.Ceiling(left)).ToString();
        }

        private void HideCountdown()
        {
            if (countdown == null) return;
            countdown.Dispose();
            countdown = null;
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            Post(delegate
            {
                activity.Touch();
                refreshTimer.Stop();   // changes arrive in bursts; wait for them to finish
                refreshTimer.Start();
            });
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            var reason = e.Reason;
            Post(delegate
            {
                if (reason == SessionSwitchReason.SessionLock) { locked = true; HideCountdown(); }
                else if (reason == SessionSwitchReason.SessionUnlock) { locked = false; activity.Touch(); }
            });
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) Post(activity.Touch);
        }

        // ---- Tray menu and window ----

        private void BuildMenu()
        {
            RefreshMonitors();
            var items = tray.ContextMenuStrip.Items;
            while (items.Count > 0) items[0].Dispose();

            foreach (var g in Settings.Groups)
            {
                var group = g;
                var item = new ToolStripMenuItem(Escape(group.Name)) { Checked = Settings.IsActive(group), Enabled = !Busy };
                item.Click += delegate { SwitchTo(group, false); };
                items.Add(item);
            }
            if (Settings.Groups.Count > 0) items.Add(new ToolStripSeparator());

            if (Settings.AutoReturn && Settings.DefaultGroup != null)
            {
                var pause = new ToolStripMenuItem("Pause automatic return") { Checked = paused };
                pause.Click += delegate { paused = !paused; UpdateState(); };
                items.Add(pause);
            }
            items.Add(new ToolStripMenuItem("Identify monitors", null, delegate { Identify(); }));
            items.Add(new ToolStripMenuItem("Settings…", null, delegate { ShowSettings(); }));
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem("Exit", null, delegate { ExitThread(); }) { Enabled = !Busy });
        }

        private static string Escape(string text) { return text.Replace("&", "&&"); }

        public void ShowSettings()
        {
            if (form == null)
            {
                form = new SettingsForm(this);
                form.FormClosed += delegate { form = null; };
            }
            RefreshMonitors();
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        public void ShowTrayHint()
        {
            if (Settings.TrayHintShown) return;
            Settings.TrayHintShown = true;
            Save();
            tray.ShowBalloonTip(5000, Program.Title + " is still running", "Right-click this icon to switch monitors or exit.", ToolTipIcon.Info);
        }

        // ---- Start with Windows ----

        private static string RunCommand { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        public bool StartWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(RunValue) != null;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(RunValue, RunCommand);
                    else key.DeleteValue(RunValue, false);
                }
            }
        }

        // A portable app gets moved around; keep the startup entry pointing at the copy in use.
        private void UpdateStartupPath()
        {
            if (StartWithWindows) StartWithWindows = true;
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            idleTimer.Stop();
            refreshTimer.Stop();
            tray.Visible = false;     // otherwise the icon lingers until hovered
            tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
