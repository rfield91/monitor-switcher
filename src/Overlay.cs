using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorSwitcher
{
    /// <summary>A borderless always-on-top panel that never takes focus or clicks.</summary>
    internal class Overlay : Form
    {
        private readonly Rectangle target;
        private readonly string caption;
        private string headline;

        private Overlay(Rectangle target, string headline, string caption)
        {
            this.target = target;
            this.headline = headline;
            this.caption = caption;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(24, 28, 36);
            Opacity = 0.93;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                // WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                p.ExStyle |= 0x8 | 0x20 | 0x80 | 0x08000000;
                return p;
            }
        }

        public string Headline
        {
            set { if (headline != value) { headline = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var area = ClientRectangle;
            int split = area.Height * 72 / 100;
            using (var big = new Font("Segoe UI", Math.Max(12, area.Height * 0.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var small = new Font("Segoe UI", Math.Max(10, area.Height * 0.1f), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                const TextFormatFlags centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(e.Graphics, headline, big, new Rectangle(0, 0, area.Width, split), Color.White, centre);
                TextRenderer.DrawText(e.Graphics, caption, small,
                    new Rectangle(area.Height / 20, split, area.Width - area.Height / 10, area.Height - split - area.Height / 12),
                    Color.FromArgb(160, 200, 255), centre);
            }
        }

        // Monitor positions are in physical pixels, and monitors often use different scaling.
        // Creating the window as per-monitor aware puts it exactly where asked on all of them.
        private void ShowInPlace()
        {
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4) /* PER_MONITOR_AWARE_V2 */);
            try
            {
                Show();
                SetWindowPos(Handle, new IntPtr(-1), target.X, target.Y, target.Width, target.Height, 0x10 /* SWP_NOACTIVATE */);
            }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        /// <summary>Shows each monitor's number on it. Returns the panels so the caller can close them.</summary>
        public static List<Overlay> ShowNumbers(IEnumerable<KnownMonitor> monitors, Func<KnownMonitor, int> number)
        {
            var overlays = new List<Overlay>();
            foreach (var m in monitors.Where(m => m.Live != null && m.Live.Active))
            {
                var screen = m.Live.Bounds;
                int height = Math.Min(screen.Width, screen.Height) * 2 / 5;
                var overlay = new Overlay(Centre(screen, height * 3 / 2, height), number(m).ToString(), m.DisplayName);
                overlay.ShowInPlace();
                overlays.Add(overlay);
            }
            return overlays;
        }

        public static Overlay ShowCountdown(Rectangle screen, string text)
        {
            int height = Math.Min(screen.Width, screen.Height) / 5;
            var overlay = new Overlay(Centre(screen, Math.Min(screen.Width, height * 5), height), "", text);
            overlay.ShowInPlace();
            return overlay;
        }

        private static Rectangle Centre(Rectangle screen, int width, int height)
        {
            return new Rectangle(screen.X + (screen.Width - width) / 2, screen.Y + (screen.Height - height) / 2, width, height);
        }

        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
