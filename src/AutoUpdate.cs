using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    // The profile is a receipt for one EU installation. It contains no executable paths,
    // URLs, or package filenames. Only Feed.Sync supplies installable packages.
    internal sealed class AutoUpdate
    {
        sealed class Profile
        {
            public string root, game, revision;
            public Dictionary<string, string> versions;
            public Dictionary<string, string> hashes = new Dictionary<string, string>();

            public void Remember(Item item)
            {
                versions[item.id] = item.version;
                hashes[item.id] = item.sha256;
            }
        }

        readonly string folder, profile;
        readonly Catalog catalog;
        readonly Feed feed;
        readonly bool sandbox;

        public static string Home => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "EnchantressII", "Modpack");

        public AutoUpdate(string dataFolder, Catalog catalog, Feed feed, bool sandbox)
        {
            folder = Path.GetFullPath(dataFolder);
            profile = Path.Combine(folder, "auto.json");
            this.catalog = catalog;
            this.feed = feed;
            this.sandbox = sandbox;
        }

        public string Root => Load()?.root;
        public DateTime Modified => File.GetLastWriteTimeUtc(profile);
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        string Client(string root)
        {
            var path = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            if (sandbox && !Same(path, Path.Combine(folder, "Client")))
                throw new InvalidOperationException("Для проверки используйте тестовую папку.");
            return path;
        }

        Profile Load()
        {
            if (!File.Exists(profile)) return null;
            var json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 6 };
            using (var file = File.Open(profile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(file))
            {
                if (file.Length > 65536) throw new InvalidDataException("Проверьте настройки автообновления.");
                var p = json.Deserialize<Profile>(reader.ReadToEnd());
                if (p?.versions == null || p.hashes == null || string.IsNullOrEmpty(p.revision) ||
                    !Version.TryParse(p.game, out var game) || game.Revision < 0 || game.ToString(4) != p.game ||
                    !Path.IsPathRooted(p.root) || !Same(Client(p.root), p.root))
                    throw new InvalidDataException("Проверьте настройки автообновления.");
                return p;
            }
        }

        // Never hold this lock while accessing the network. A disabled or changed profile
        // invalidates any transfers in progress before they can touch the game folder.
        FileStream Lock()
        {
            Directory.CreateDirectory(folder);
            return File.Open(Path.Combine(folder, "update.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }

        void Save(Profile p)
        {
            p.revision = Guid.NewGuid().ToString("N");
            var tmp = profile + "." + p.revision + ".part";
            try
            {
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(p));
                if (File.Exists(profile)) File.Replace(tmp, profile, null);
                else File.Move(tmp, profile);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public void Enable(string root, IEnumerable<Item> known = null)
        {
            root = Client(root);
            var game = Installer.GameVersion(root);
            var target = Installer.DetectTarget(root, game);
            var candidates = (known ?? catalog.items).ToArray();
            var installed = Directory.Exists(target) ? Installer.Scan(target, candidates)
                : new Dictionary<string, string>();
            var p = new Profile { root = root, game = game, versions = new Dictionary<string, string>() };
            foreach (var item in candidates)
                if (installed.TryGetValue(item.id, out var version)) p.versions[item.id] = version;
            using (Lock())
            {
                bool first = !File.Exists(profile);
                if (!sandbox) UpdateTask.Install(folder, catalog.tag);
                try { Save(p); }
                catch
                {
                    if (first && !sandbox) UpdateTask.Remove();
                    throw;
                }
            }
        }

        public void Disable()
        {
            using (Lock())
            {
                File.Delete(profile);
                if (!sandbox) UpdateTask.Remove();
            }
        }

        public void Record(string root, IEnumerable<Item> added)
        {
            if (!File.Exists(profile)) return;
            root = Client(root);
            var items = added.ToArray();
            var path = Installer.DetectTarget(root, Installer.GameVersion(root));
            if (!Directory.Exists(path)) return;
            var installed = Installer.Scan(path, items);
            var confirmed = items.Where(i => installed.TryGetValue(i.id, out var version) && version == i.version).ToArray();
            if (confirmed.Length == 0) return;
            using (Lock())
            {
                var p = Load();
                if (p == null || !Same(p.root, root)) return;
                foreach (var item in confirmed) p.Remember(item);
                Save(p);
            }
        }

        // The launcher may remove the entire previous version folder. In that case the saved
        // selection is the only inventory left. Otherwise respect individual manual removals.
        bool Reconcile(Profile p, string game, Item[] tracked, Dictionary<string, string> installed)
        {
            var oldPath = Path.Combine(p.root, "mods", p.game);
            if (!Directory.Exists(oldPath)) return false;
            var previous = game == p.game ? installed : Installer.Scan(oldPath, tracked);
            if (game != p.game && !previous.Keys.Any(p.versions.ContainsKey)) return false;
            bool changed = false;
            foreach (var id in p.versions.Keys.ToArray())
            {
                if (previous.TryGetValue(id, out var version) || installed.TryGetValue(id, out version))
                {
                    if (new Version(version) <= new Version(p.versions[id])) continue;
                    p.versions[id] = version;
                }
                else p.versions.Remove(id);
                p.hashes.Remove(id);
                changed = true;
            }
            return changed;
        }

        public int Run(CancellationToken token)
        {
            var p = Load();
            if (p == null || p.versions.Count == 0) return 0;
            var game = Installer.GameVersion(p.root);
            if (new Version(game) < new Version(p.game))
                throw new InvalidOperationException("Версия игры стала ниже. Проверьте папку клиента.");
            Installer.CheckClosed(p.root);
            bool patch = game != p.game;
            var path = Installer.DetectTarget(p.root, game);
            // Scan previously selected IDs, including additions missing from this executable or
            // temporarily absent from the latest release. Never use these stubs for downloads.
            var tracked = p.versions.Keys.Select(id => new Item { id = id }).ToArray();
            var installed = Directory.Exists(path)
                ? Installer.Scan(path, tracked)
                : new Dictionary<string, string>();
            if (Reconcile(p, game, tracked, installed))
            {
                using (Lock())
                {
                    if (Load()?.revision != p.revision || Installer.GameVersion(p.root) != game) return 0;
                    Save(p);
                }
            }
            if (p.versions.Count == 0) return 0;
            var release = feed.Sync(game, token).ToDictionary(i => i.id);
            try { new DiscoveryHistory(folder, catalog).Observe(release.Values, DateTime.UtcNow); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException)
            { /* An unavailable history must not block patch migration. */ }
            var pending = new List<Item>();
            foreach (var pair in p.versions)
            {
                if (!release.TryGetValue(pair.Key, out var item) || new Version(item.version) < new Version(pair.Value))
                {
                    if (!patch) continue;
                    throw new InvalidDataException("В выпуске пока нет полного набора для этой версии игры.");
                }
                if (item.version == pair.Value && p.hashes.TryGetValue(pair.Key, out var hash) && hash != item.sha256)
                    throw new InvalidDataException("Содержимое изменено без повышения версии — " + item.title);
                if (installed.TryGetValue(pair.Key, out var actual))
                {
                    if (new Version(actual) > new Version(item.version))
                    {
                        if (!patch) continue;
                        throw new InvalidDataException("Уже установлена более новая версия — " + item.title);
                    }
                    if (actual == item.version && !patch) continue;
                }
                else if (!patch) continue; // Respect manual removal within the current client.
                pending.Add(item);
            }
            if (pending.Count == 0) return 0;
            var files = new Dictionary<Item, string>();
            foreach (var item in pending)
            {
                token.ThrowIfCancellationRequested();
                if (Load()?.revision != p.revision) return 0;
                files[item] = feed.Fetch(item, token, _ => { });
            }
            using (Lock())
            {
                token.ThrowIfCancellationRequested();
                if (Load()?.revision != p.revision) return 0;
                var target = Installer.EnsureTarget(p.root, game);
                Installer.Apply(target, files);
                p.game = game;
                foreach (var item in pending) p.Remember(item);
                Save(p);
            }
            return files.Count;
        }
    }
}
