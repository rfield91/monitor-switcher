using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MonitorSwitcher
{
    /// <summary>The main window. Every change is saved as it is made, so there is no OK or Cancel.</summary>
    internal class SettingsForm : Form
    {
        private class Choice
        {
            public string Id;
            public string Text;
            public override string ToString() { return Text; }
        }

        private readonly TrayApp app;
        private bool loading;
        private string selectedGroupId;

        private readonly ListView monitorList = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            AccessibleName = "Monitors"
        };
        private readonly Button identify = MakeButton("&Identify");
        private readonly Button identifyOff = MakeButton("Identify &off monitors…");
        private readonly Button renameMonitor = MakeButton("&Rename…");
        private readonly Button forgetMonitor = MakeButton("&Forget");
        private readonly Button refresh = MakeButton("Re&fresh");

        private readonly ListBox groupList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Groups" };
        private readonly Button addGroup = MakeButton("&New group");
        private readonly Button deleteGroup = MakeButton("&Delete");
        private readonly TextBox groupName = new TextBox { Dock = DockStyle.Fill, MaxLength = 40 };
        private readonly CheckedListBox members = new CheckedListBox
        {
            Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, AccessibleName = "Monitors in this group"
        };
        private readonly ComboBox primary = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Button switchNow = MakeButton("&Switch to this group");

        private readonly ComboBox defaultGroup = new ComboBox { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Default group" };
        private readonly CheckBox autoReturn = new CheckBox { AutoSize = true, Text = "Switch back to it after", Margin = new Padding(3, 6, 0, 3) };
        private readonly NumericUpDown minutes = new NumericUpDown
        {
            Width = 60, Minimum = Settings.MinMinutes, Maximum = Settings.MaxMinutes, AccessibleName = "Minutes without activity"
        };
        private readonly CheckBox stayFullScreen = new CheckBox { AutoSize = true, Text = "Stay put while a full-screen app is running" };
        private readonly CheckBox stayAwake = new CheckBox { AutoSize = true, Text = "Stay put while any app is keeping the screen awake, such as a video in a window" };
        private readonly CheckBox startWithWindows = new CheckBox { AutoSize = true, Text = "Start with &Windows" };

        public SettingsForm(TrayApp app)
        {
            this.app = app;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            Text = Program.Title;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(700, 640);
            MinimumSize = new Size(620, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BuildLayout();
            WireEvents();
            ResumeLayout(true);
        }

        private Settings Settings { get { return app.Settings; } }

        private MonitorGroup SelectedGroup { get { return Settings.Groups.FirstOrDefault(g => g.Id == selectedGroupId); } }

        private KnownMonitor SelectedMonitor
        {
            get { return monitorList.SelectedItems.Count == 0 ? null : Settings.FindMonitor((string)monitorList.SelectedItems[0].Tag); }
        }

        // ---- Layout ----

        private static Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(6, 1, 6, 1), UseVisualStyleBackColor = true };
        }

        private static Label MakeLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            row.Controls.AddRange(controls);
            return row;
        }

        private static GroupBox Section(string title, Control content, bool autoSize)
        {
            var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 6), AutoSize = autoSize };
            box.Controls.Add(content);
            return box;
        }

        private static TableLayoutPanel Table(int columns, bool autoSize)
        {
            return new TableLayoutPanel { ColumnCount = columns, Dock = DockStyle.Fill, AutoSize = autoSize, Margin = Padding.Empty };
        }

        private void BuildLayout()
        {
            monitorList.Columns.Add("#", 36);
            monitorList.Columns.Add("Name", 200);
            monitorList.Columns.Add("Model", 160);
            monitorList.Columns.Add("Status", 110);
            monitorList.Columns.Add("Resolution", 140);

            var monitors = Table(1, false);
            monitors.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            monitors.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            monitors.Controls.Add(monitorList, 0, 0);
            monitors.Controls.Add(Row(identify, identifyOff, renameMonitor, forgetMonitor, refresh), 0, 1);

            var left = Table(1, false);
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(groupList, 0, 0);
            left.Controls.Add(Row(addGroup, deleteGroup), 0, 1);

            var right = Table(2, false);
            right.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.Controls.Add(MakeLabel("Name"), 0, 0);
            right.Controls.Add(groupName, 1, 0);
            var use = MakeLabel("Monitors");
            use.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            right.Controls.Add(use, 0, 1);
            right.Controls.Add(members, 1, 1);
            right.Controls.Add(MakeLabel("Primary"), 0, 2);
            right.Controls.Add(primary, 1, 2);
            right.Controls.Add(Row(switchNow), 1, 3);

            var groups = Table(2, false);
            groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            groups.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            groups.Controls.Add(left, 0, 0);
            groups.Controls.Add(right, 1, 0);

            var automatic = Table(1, true);
            automatic.Controls.Add(Row(MakeLabel("Default group"), defaultGroup));
            automatic.Controls.Add(Row(autoReturn, minutes, MakeLabel("minutes without activity")));
            automatic.Controls.Add(stayFullScreen);
            automatic.Controls.Add(stayAwake);

            var root = Table(1, false);
            root.Padding = new Padding(8);
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(Section("Monitors", monitors, false));
            root.Controls.Add(Section("Groups", groups, false));
            root.Controls.Add(Section("Default group", automatic, true));
            root.Controls.Add(startWithWindows);
            Controls.Add(root);
        }

        // ---- Showing current state ----

        public void UpdateView()
        {
            if (loading) return;
            loading = true;
            try
            {
                UpdateMonitorList();
                UpdateGroups();
                UpdateAutomatic();
                UpdateButtons();
            }
            finally { loading = false; }
        }

        private void UpdateMonitorList()
        {
            var selected = SelectedMonitor;
            monitorList.BeginUpdate();
            monitorList.Items.Clear();
            foreach (var m in Settings.Monitors)
            {
                string status = "Not detected", resolution = "";
                if (m.Live != null && m.Live.Active)
                {
                    status = m.Live.Primary ? "On (primary)" : "On";
                    resolution = string.Format("{0} × {1}, {2:0} Hz", m.Live.Bounds.Width, m.Live.Bounds.Height, m.Live.RefreshHz);
                }
                else if (m.Live != null) status = "Off";

                var item = new ListViewItem(new[] { Settings.NumberOf(m).ToString(), m.DisplayName, m.Model, status, resolution }) { Tag = m.Id };
                if (m.Live == null || !m.Live.Active) item.ForeColor = SystemColors.GrayText;
                item.Selected = m == selected;
                monitorList.Items.Add(item);
            }
            monitorList.EndUpdate();
        }

        private void UpdateGroups()
        {
            if (SelectedGroup == null) selectedGroupId = Settings.Groups.Select(g => g.Id).FirstOrDefault();
            Fill(groupList, Settings.Groups.Select(g => new Choice
            {
                Id = g.Id,
                Text = g.Name + (Settings.IsActive(g) ? "  (in use)" : "")
            }).ToArray(), selectedGroupId);

            var group = SelectedGroup;
            // Rewriting the text while someone is typing in it would move their cursor.
            if (!groupName.Focused || group == null) groupName.Text = group == null ? "" : group.Name;

            int scroll = members.TopIndex, focus = members.SelectedIndex;
            members.BeginUpdate();
            members.Items.Clear();
            if (group != null)
                foreach (var m in Settings.Monitors)
                    members.Items.Add(new Choice { Id = m.Id, Text = Settings.Label(m) + (m.Live == null ? "  (not detected)" : "") },
                        group.MonitorIds.Contains(m.Id));
            if (focus < members.Items.Count) members.SelectedIndex = focus;
            if (scroll >= 0 && scroll < members.Items.Count) members.TopIndex = scroll;
            members.EndUpdate();

            Fill(primary, group == null ? new Choice[0] : Settings.Monitors.Where(m => group.MonitorIds.Contains(m.Id))
                .Select(m => new Choice { Id = m.Id, Text = Settings.Label(m) }).ToArray(), group == null ? null : group.PrimaryId);
        }

        private void UpdateAutomatic()
        {
            var choices = new[] { new Choice { Text = "(none)" } }
                .Concat(Settings.Groups.Select(g => new Choice { Id = g.Id, Text = g.Name })).ToArray();
            Fill(defaultGroup, choices, Settings.DefaultGroupId);
            autoReturn.Checked = Settings.AutoReturn;
            if (!minutes.Focused) minutes.Value = Settings.AutoReturnMinutes;
            stayFullScreen.Checked = Settings.StayWhileFullScreen;
            stayAwake.Checked = Settings.StayWhileKeptAwake;
            startWithWindows.Checked = app.StartWithWindows;
        }

        private void UpdateButtons()
        {
            var group = SelectedGroup;
            var monitor = SelectedMonitor;
            renameMonitor.Enabled = monitor != null;
            forgetMonitor.Enabled = monitor != null && monitor.Live == null;
            identifyOff.Enabled = !app.Busy && Settings.Monitors.Any(m => m.Live != null && !m.Live.Active);
            identify.Enabled = !app.Busy;

            deleteGroup.Enabled = groupName.Enabled = members.Enabled = group != null;
            primary.Enabled = group != null && group.MonitorIds.Count > 0;
            switchNow.Enabled = !app.Busy && group != null && group.MonitorIds.Count > 0 && !Settings.IsActive(group);
            switchNow.Text = app.Busy ? "Switching…" : "&Switch to this group";

            bool hasDefault = Settings.DefaultGroup != null;
            autoReturn.Enabled = hasDefault;
            minutes.Enabled = stayFullScreen.Enabled = stayAwake.Enabled = hasDefault && Settings.AutoReturn;
        }

        private static void Fill(ListControl list, Choice[] choices, string selectedId)
        {
            var combo = list as ComboBox;
            var box = list as ListBox;
            var items = combo != null ? (System.Collections.IList)combo.Items : box.Items;
            items.Clear();
            foreach (var c in choices) items.Add(c);
            list.SelectedIndex = Array.FindIndex(choices, c => c.Id == selectedId);
        }

        // ---- Making changes ----

        private void WireEvents()
        {
            monitorList.SelectedIndexChanged += delegate { if (!loading) UpdateButtons(); };
            monitorList.DoubleClick += delegate { RenameMonitor(); };
            identify.Click += delegate { app.Identify(); };
            identifyOff.Click += delegate { IdentifyOff(); };
            renameMonitor.Click += delegate { RenameMonitor(); };
            forgetMonitor.Click += delegate { ForgetMonitor(); };
            refresh.Click += delegate { app.RefreshMonitors(); };

            groupList.SelectedIndexChanged += delegate
            {
                if (loading || groupList.SelectedItem == null) return;
                selectedGroupId = ((Choice)groupList.SelectedItem).Id;
                UpdateView();
            };
            addGroup.Click += delegate { AddGroup(); };
            deleteGroup.Click += delegate { DeleteGroup(); };
            groupName.TextChanged += delegate
            {
                if (loading || SelectedGroup == null || groupName.Text.Trim().Length == 0) return;
                SelectedGroup.Name = groupName.Text.Trim();
                app.Save();
            };
            groupName.Leave += delegate { if (SelectedGroup != null) groupName.Text = SelectedGroup.Name; };
            members.ItemCheck += OnMemberCheck;
            primary.SelectedIndexChanged += delegate
            {
                if (loading || primary.SelectedItem == null) return;
                SelectedGroup.PrimaryId = ((Choice)primary.SelectedItem).Id;
                app.Save();
            };
            switchNow.Click += delegate { app.SwitchTo(SelectedGroup, false); };

            defaultGroup.SelectedIndexChanged += delegate
            {
                if (loading || defaultGroup.SelectedItem == null) return;
                Settings.DefaultGroupId = ((Choice)defaultGroup.SelectedItem).Id;
                app.Save();
            };
            autoReturn.CheckedChanged += delegate { if (!loading) { Settings.AutoReturn = autoReturn.Checked; app.Save(); } };
            minutes.ValueChanged += delegate { if (!loading) { Settings.AutoReturnMinutes = (int)minutes.Value; app.Save(); } };
            stayFullScreen.CheckedChanged += delegate { if (!loading) { Settings.StayWhileFullScreen = stayFullScreen.Checked; app.Save(); } };
            stayAwake.CheckedChanged += delegate { if (!loading) { Settings.StayWhileKeptAwake = stayAwake.Checked; app.Save(); } };
            startWithWindows.CheckedChanged += delegate { if (!loading) app.StartWithWindows = startWithWindows.Checked; };
        }

        private void OnMemberCheck(object sender, ItemCheckEventArgs e)
        {
            if (loading) return;
            string id = ((Choice)members.Items[e.Index]).Id;
            var group = SelectedGroup;
            group.MonitorIds.Remove(id);
            if (e.NewValue == CheckState.Checked) group.MonitorIds.Add(id);
            Settings.FixPrimary(group);
            // The list can't be rebuilt from inside its own event.
            BeginInvoke((Action)app.Save);
        }

        private void AddGroup()
        {
            int n = Settings.Groups.Count + 1;
            while (Settings.Groups.Any(g => g.Name == "Group " + n)) n++;
            var active = Settings.Monitors.Where(m => m.Live != null && m.Live.Active).ToList();
            var primaryNow = active.FirstOrDefault(m => m.Live.Primary);
            var group = new MonitorGroup
            {
                Id = Settings.NewId(),
                Name = "Group " + n,
                MonitorIds = active.Select(m => m.Id).ToList(),
                PrimaryId = primaryNow == null ? null : primaryNow.Id
            };
            Settings.FixPrimary(group);
            Settings.Groups.Add(group);
            selectedGroupId = group.Id;
            app.Save();
            groupName.Focus();
            groupName.SelectAll();
        }

        private void DeleteGroup()
        {
            var group = SelectedGroup;
            if (MessageBox.Show(this, "Delete the group \"" + group.Name + "\"?", Program.Title,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Settings.Groups.Remove(group);
            if (Settings.DefaultGroupId == group.Id) { Settings.DefaultGroupId = null; Settings.AutoReturn = false; }
            app.Save();
        }

        private void IdentifyOff()
        {
            if (MessageBox.Show(this, "Your current monitors will go dark for about 10 seconds while the ones that are off "
                + "turn on and show their numbers. Everything then goes back to how it is now.", "Identify off monitors",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK) app.IdentifyInactive();
        }

        private void RenameMonitor()
        {
            var monitor = SelectedMonitor;
            if (monitor == null) return;
            string name = Prompt("Name for monitor " + Settings.NumberOf(monitor) + " (" + monitor.Model + "):", monitor.DisplayName);
            if (name == null) return;
            monitor.Name = name.Length == 0 || name == monitor.Model ? null : name;
            app.Save();
        }

        private void ForgetMonitor()
        {
            var monitor = SelectedMonitor;
            if (monitor == null || monitor.Live != null) return;
            if (MessageBox.Show(this, "Forget \"" + monitor.DisplayName + "\" and remove it from all groups? "
                + "Monitors after it in the list will be renumbered.", Program.Title,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Settings.Monitors.Remove(monitor);
            foreach (var group in Settings.Groups)
            {
                group.MonitorIds.Remove(monitor.Id);
                Settings.FixPrimary(group);
            }
            app.Save();
        }

        private string Prompt(string question, string value)
        {
            using (var dialog = new Form())
            {
                var box = new TextBox { Text = value, Width = 320, MaxLength = 40 };
                var ok = MakeButton("OK");
                var cancel = MakeButton("Cancel");
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                var table = Table(1, true);
                table.Padding = new Padding(10);
                table.Controls.Add(MakeLabel(question));
                table.Controls.Add(box);
                table.Controls.Add(Row(ok, cancel));

                dialog.AutoScaleDimensions = new SizeF(96, 96);
                dialog.AutoScaleMode = AutoScaleMode.Dpi;
                dialog.Font = Font;
                dialog.Text = "Rename monitor";
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = dialog.MaximizeBox = dialog.ShowInTaskbar = false;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.AutoSize = true;
                dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                dialog.Controls.Add(table);
                return dialog.ShowDialog(this) == DialogResult.OK ? box.Text.Trim() : null;
            }
        }

        // ---- Collapsing to the tray ----

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && Visible) CollapseToTray();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            CollapseToTray();
        }

        private void CollapseToTray()
        {
            Hide();
            app.ShowTrayHint();
        }
    }
}
