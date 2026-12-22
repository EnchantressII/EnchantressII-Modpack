using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    internal sealed class BackgroundCheck
    {
        sealed class Record
        {
            public DateTime checkedUtc;
            public string game, client;
            public string inventory, release;
            public Dictionary<string, string> versions;
            public string[] seen = Array.Empty<string>();
            public int pendingInstalled;
        }

        readonly string home, statePath;
        readonly Catalog catalog;
        readonly Feed feed;
        readonly AutoUpdate job;
        internal Func<string, string, bool> Notify = UpdateNotice.Show;
        internal Func<DateTime> UtcNow = () => DateTime.UtcNow;
        internal BackgroundCheck(string home, Catalog catalog, Feed feed, AutoUpdate job)
        {
            this.home = home;
            this.catalog = catalog;
            this.feed = feed;
            this.job = job;
            statePath = Path.Combine(home, "background.json");
        }

        Record Load()
        {
            if (File.Exists(statePath) && new FileInfo(statePath).Length < 65536)
            {
                try { return new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(statePath)) ?? new Record(); }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) { }
            }
            return new Record();
        }

        internal static void RemindLater(string home)
        {
            if (DesktopOptions.Read(home).notify) DesktopOptions.Write(Path.Combine(home, "remind-later"), "1");
        }

        internal static void SetTray(string home, string state, string summary)
        {
            string file = Path.Combine(home, "tray-state.txt");
            var value = state + "\n" + summary;
            if (!File.Exists(file) || File.ReadAllText(file) != value) DesktopOptions.Write(file, value);
        }

        // Wait on a process handle rather than waking up periodically to scan files or contact GitHub.
        bool WaitForGame(string root)
        {
            while (root != null && Installer.ClientRunning(root, out int pid))
            {
                if (pid <= 0) return false;
                try
                {
                    using (var game = Process.GetProcessById(pid))
                    {
                        while (!game.WaitForExit(60000))
                            if (!File.Exists(Path.Combine(home, "auto.json")) && !DesktopOptions.Read(home).Enabled) return false;
                    }
                }
                catch (ArgumentException) { /* Process exited before the handle opened. */ }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                { return false; }
            }
            return true;
        }

        internal int Run(string mode)
        {
            var options = DesktopOptions.Read(home);
            if (!options.Enabled && job.Root == null) return 0;
            FileStream guard;
            try { guard = File.Open(Path.Combine(home, "background.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when ((e.HResult & 0xffff) == 32 || (e.HResult & 0xffff) == 33) { return 0; }
            using (guard)
            {
                var state = Load();
                try
                {
                    string root = job.Root ?? DesktopOptions.FindClient(home);
                    if (mode == "--patch-check" && (root == null || state.game == Installer.GameVersion(root))) return 0;
                    // Timer and delayed logon may coincide. Explicit requests and detected patches take priority.
                    var elapsed = UtcNow() - state.checkedUtc;
                    if (mode == "--auto-update" && elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(2) &&
                        state.client == root && (root == null || state.game == Installer.GameVersion(root))) return 0;
                    if (!WaitForGame(root)) return 0;
                    options = DesktopOptions.Read(home);
                    if (!options.Enabled && job.Root == null) return 0;
                    root = job.Root ?? DesktopOptions.FindClient(home);
                    if (root != null && Installer.ClientRunning(root)) return 0;
                    return Check(options, root, state);
                }
                catch (Exception)
                {
                    SetTray(home, "error", "Не удалось проверить обновления");
                    Log("Проверка не завершена. Повторите позже.");
                    return 1;
                }
            }
        }

        void Log(string summary) => DesktopOptions.Write(Path.Combine(home, "last-check.txt"),
            DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + summary);

        static Dictionary<string, string> ForDisplay(Record state, string path, Catalog remote, List<Item> items)
        {
            string stamp = Installer.NotificationStamp(path);
            if (state.inventory == stamp && state.release == remote.tag && state.versions != null &&
                state.versions.Values.All(v => Version.TryParse(v, out _)))
                return new Dictionary<string, string>(state.versions, StringComparer.OrdinalIgnoreCase);
            // Only public IDs appear here. Automatic and manual installation always rescan the actual packages.
            var actual = Installer.Scan(path, items);
            state.inventory = stamp;
            state.release = remote.tag;
            state.versions = actual;
            return actual;
        }

        int Check(DesktopOptions options, string root, Record state)
        {
            var token = CancellationToken.None;
            var latest = new Lazy<Catalog>(() => feed.Latest(token));
            var now = UtcNow();
            var game = root == null ? null : Installer.GameVersion(root);
            int installed = 0;
            bool failed = false;
            if (job.Root != null)
            {
                try { installed = job.Run(token, version => catalog.Resolve(latest.Value, version), n => installed = n); }
                catch (Exception) { failed = true; }
            }
            var lines = new List<string>();
            var ids = new List<string>();
            bool pending = false;
            if (options.Enabled)
            {
                try
                {
                    var remote = latest.Value;
                    if (remote.repo != catalog.repo) throw new InvalidDataException();
                    if (feed.NewInstaller(remote.tag))
                    {
                        lines.Add("Доступен установщик " + remote.tag.Substring(1));
                        ids.Add("installer/" + remote.tag);
                    }
                    if (game != null && remote.game != game)
                    {
                        pending = true;
                        lines.Add("Ждём сборку для WoT EU " + game);
                    }
                    else
                    {
                        var items = catalog.Resolve(remote, game ?? remote.game);
                        var history = new DiscoveryHistory(home, catalog);
                        history.Observe(items, now);
                        var fresh = items.Where(i => history.IsNew(i.id, now)).ToList();
                        if (root != null)
                        {
                            var folder = Installer.DetectTarget(root, game);
                            if (Directory.Exists(folder))
                            {
                                var versions = ForDisplay(state, folder, remote, items);
                                var newer = items.Where(i => versions.TryGetValue(i.id, out var current) &&
                                    new Version(current) < new Version(i.version)).ToList();
                                if (newer.Count > 0) lines.Add("Обновлений модов — " + newer.Count);
                                ids.AddRange(newer.Select(i => "update/" + i.id + "/" + i.version));
                                fresh.RemoveAll(i => versions.ContainsKey(i.id));
                            }
                        }
                        if (fresh.Count > 0) lines.Add("Новинок — " + fresh.Count);
                        ids.AddRange(fresh.Select(i => "new/" + i.id));
                    }
                }
                catch (Exception) { failed = true; }
            }
            if (root != null && Installer.GameVersion(root) != game) return 0;
            // Do not leak protected names, paths, codes, exceptions or release links into the shell.
            options = DesktopOptions.Read(home);
            int completed = installed + state.pendingInstalled;
            if (completed > 0) lines.Add("Обновлено пакетов — " + completed);
            string summary = lines.Count > 0 ? string.Join("\n", lines) :
                failed ? "Не удалось проверить обновления" : "Все пакеты актуальны";
            var status = failed ? "error" : ids.Count > 0 || pending ? "available" : completed > 0 ? "installed" : "idle";
            if (options.tray) SetTray(home, status, summary.Replace("\n", " · "));
            var remind = Path.Combine(home, "remind-later");
            var known = state.seen ?? Array.Empty<string>();
            bool again = File.Exists(remind);
            bool show = completed > 0 || ids.Except(known).Any() || (again && ids.Count > 0);
            bool accepted = false;
            if (options.notify && show && (root == null || !Installer.ClientRunning(root)))
                accepted = Notify(home, summary);
            if (!failed && !pending)
            {
                if (accepted || !show) state.seen = ids.ToArray();
                if (again && (accepted || !show)) File.Delete(remind);
            }
            else if (accepted) state.seen = known.Union(ids).ToArray();
            if (!options.notify) state.seen = Array.Empty<string>();
            state.pendingInstalled = options.notify && !accepted ? completed : 0;
            state.checkedUtc = now;
            state.client = root;
            state.game = game;
            DesktopOptions.Write(statePath, new JavaScriptSerializer().Serialize(state));
            Log(summary.Replace("\n", " · "));
            return failed ? 1 : 0;
        }
    }
}
