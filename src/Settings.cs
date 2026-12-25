using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace MonitorSwitcher
{
    /// <summary>A monitor we've seen at some point. Its position in the list is its number.</summary>
    [DataContract]
    internal class KnownMonitor
    {
        [DataMember(Order = 1)] public string Id;
        [DataMember(Order = 2)] public string Name;    // the user's own name, or null
        [DataMember(Order = 3)] public string Model;
        [DataMember(Order = 4)] public string DevicePath;

        public MonitorInfo Live;                       // null when Windows can't see it

        public string DisplayName { get { return string.IsNullOrEmpty(Name) ? Model : Name; } }
    }

    [DataContract]
    internal class MonitorGroup
    {
        [DataMember(Order = 1)] public string Id;
        [DataMember(Order = 2)] public string Name;
        [DataMember(Order = 3)] public List<string> MonitorIds;
        [DataMember(Order = 4)] public string PrimaryId;
    }

    [DataContract]
    internal class Settings
    {
        public const int MinMinutes = 1, MaxMinutes = 1440;
        private const string FileName = "MonitorSwitcher.json";

        [DataMember(Order = 1)] public List<KnownMonitor> Monitors;
        [DataMember(Order = 2)] public List<MonitorGroup> Groups;
        [DataMember(Order = 3)] public string DefaultGroupId;
        [DataMember(Order = 4)] public bool AutoReturn;
        [DataMember(Order = 5)] public int AutoReturnMinutes;
        [DataMember(Order = 6)] public bool StayWhileFullScreen;
        [DataMember(Order = 7)] public bool StayWhileKeptAwake;
        [DataMember(Order = 8)] public bool TrayHintShown;

        public string FilePath { get; private set; }
        public string LoadWarning { get; private set; }

        public MonitorGroup DefaultGroup { get { return Groups.FirstOrDefault(g => g.Id == DefaultGroupId); } }

        public static Settings Load()
        {
            return Load(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorSwitcher", FileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName));
        }

        /// <summary>Earlier versions kept settings next to the .exe; those are used until there are some in the new place.</summary>
        internal static Settings Load(string savePath, string oldPath)
        {
            string path = !File.Exists(savePath) && File.Exists(oldPath) ? oldPath : savePath;
            Settings settings = null;
            string warning = null;
            if (File.Exists(path))
            {
                try
                {
                    using (var stream = File.OpenRead(path))
                        settings = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(stream);
                }
                catch (Exception e)
                {
                    if (!(e is SerializationException || e is IOException || e is UnauthorizedAccessException)) throw;
                    string backup = path + ".bad";
                    try { File.Copy(path, backup, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    warning = "The settings file couldn't be read, so you're starting fresh. The old file was kept as:\n" + backup;
                }
            }
            if (settings == null) settings = new Settings { AutoReturnMinutes = 30, StayWhileFullScreen = true };
            settings.FilePath = savePath;
            settings.LoadWarning = warning;
            settings.Repair();
            return settings;
        }

        // The file can be edited by hand, so don't trust it to be consistent.
        private void Repair()
        {
            Monitors = (Monitors ?? new List<KnownMonitor>()).Where(m => m != null && m.Id != null && m.DevicePath != null).ToList();
            Groups = (Groups ?? new List<MonitorGroup>()).Where(g => g != null).ToList();
            foreach (var group in Groups)
            {
                if (group.Id == null) group.Id = NewId();
                if (string.IsNullOrWhiteSpace(group.Name)) group.Name = "Unnamed";
                group.MonitorIds = (group.MonitorIds ?? new List<string>())
                    .Where(id => Monitors.Any(m => m.Id == id)).Distinct().ToList();
                FixPrimary(group);
            }
            if (DefaultGroup == null) DefaultGroupId = null;
            AutoReturnMinutes = Math.Max(MinMinutes, Math.Min(MaxMinutes, AutoReturnMinutes));
        }

        public static void FixPrimary(MonitorGroup group)
        {
            if (!group.MonitorIds.Contains(group.PrimaryId)) group.PrimaryId = group.MonitorIds.FirstOrDefault();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temp = FilePath + ".tmp";
            using (var stream = File.Create(temp))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), true, true, "  "))
                new DataContractJsonSerializer(typeof(Settings)).WriteObject(writer, this);
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }

        /// <summary>Matches what Windows sees now against known monitors. Returns true if anything needs saving.</summary>
        public bool Sync(List<MonitorInfo> live)
        {
            bool changed = false;
            foreach (var known in Monitors) known.Live = null;

            var unmatched = new List<MonitorInfo>();
            foreach (var info in live)
            {
                var known = Monitors.FirstOrDefault(m => m.Live == null
                    && string.Equals(m.DevicePath, info.DevicePath, StringComparison.OrdinalIgnoreCase));
                if (known != null) known.Live = info;
                else unmatched.Add(info);
            }

            foreach (var info in unmatched)
            {
                // Part of the path can change after a graphics driver reinstall, but the model and
                // port don't. Only use that looser match when there is no doubt which one it is.
                string port = ModelAndPort(info.DevicePath);
                var matches = Monitors.Where(m => m.Live == null && ModelAndPort(m.DevicePath) == port).ToList();
                bool unique = matches.Count == 1 && unmatched.Count(u => ModelAndPort(u.DevicePath) == port) == 1;
                KnownMonitor known;
                if (unique) known = matches[0];
                else
                {
                    known = new KnownMonitor { Id = NewId(), Model = info.Model };
                    Monitors.Add(known);
                }
                known.DevicePath = info.DevicePath;
                known.Live = info;
                changed = true;
            }
            return changed;
        }

        // \\?\DISPLAY#GSM5B09#5&2f1a&0&UID512#{guid}  ->  GSM5B09#UID512
        internal static string ModelAndPort(string devicePath)
        {
            var parts = devicePath.ToUpperInvariant().Split('#');
            if (parts.Length < 3) return devicePath.ToUpperInvariant();
            return parts[1] + "#" + parts[2].Substring(parts[2].LastIndexOf('&') + 1);
        }

        public KnownMonitor FindMonitor(string id) { return Monitors.FirstOrDefault(m => m.Id == id); }

        public int NumberOf(KnownMonitor monitor) { return Monitors.IndexOf(monitor) + 1; }

        public string Label(KnownMonitor monitor) { return NumberOf(monitor) + "  –  " + monitor.DisplayName; }

        public bool IsActive(MonitorGroup group)
        {
            if (group == null || group.MonitorIds.Count == 0) return false;
            var active = Monitors.Where(m => m.Live != null && m.Live.Active).ToList();
            var primary = FindMonitor(group.PrimaryId);
            return new HashSet<string>(active.Select(m => m.Id)).SetEquals(group.MonitorIds)
                && primary != null && primary.Live != null && primary.Live.Primary;
        }

        /// <summary>Turns a group into something to switch to, or explains why it can't be used right now.</summary>
        public void Resolve(MonitorGroup group, out List<string> devicePaths, out string primaryPath)
        {
            if (group.MonitorIds.Count == 0)
                throw new DisplayException("\"" + group.Name + "\" has no monitors in it yet.");
            var members = group.MonitorIds.Select(FindMonitor).ToList();
            var missing = members.Where(m => m.Live == null).ToList();
            if (missing.Count > 0)
                throw new DisplayException("Windows can't see: " + string.Join(", ", missing.Select(m => Label(m)))
                    + ".\n\nCheck power and cables. Nothing was changed.");
            devicePaths = members.Select(m => m.DevicePath).ToList();
            primaryPath = FindMonitor(group.PrimaryId).DevicePath;
        }

        public static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 8); }
    }
}
