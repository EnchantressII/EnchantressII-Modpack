using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    // The profile is a receipt for one EU installation. It contains no executable paths,
    // URLs, credentials or private package IDs. Protected subscriptions live in PromoVault.
    internal sealed partial class AutoUpdate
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

        Profile Load() => Load(out _);

        Profile Load(out bool retired)
        {
            retired = false;
            if (!File.Exists(profile)) return null;
            var json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 6 };
            using (var file = File.Open(profile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(file))
            {
                if (file.Length > 65536) throw new InvalidDataException("Проверьте настройки автообновления.");
                Profile p;
                try { p = json.Deserialize<Profile>(reader.ReadToEnd()); }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException ||
                                           ex is FormatException || ex is OverflowException)
                { throw new InvalidDataException("Проверьте настройки автообновления.", ex); }
                if (p?.versions == null || p.hashes == null || !Guid.TryParseExact(p.revision, "N", out _) ||
                    p.versions.Any(v => string.IsNullOrWhiteSpace(v.Key) || !Version.TryParse(v.Value, out _)) ||
                    p.hashes.Any(h => !p.versions.ContainsKey(h.Key) ||
                        !Regex.IsMatch(h.Value ?? "", @"\A[0-9a-f]{64}\z")) ||
                    !Version.TryParse(p.game, out var game) || game.Revision < 0 || game.ToString(4) != p.game ||
                    string.IsNullOrWhiteSpace(p.root) || !Path.IsPathRooted(p.root) || !Same(Client(p.root), p.root))
                    throw new InvalidDataException("Проверьте настройки автообновления.");
                // Only forget the subscriptions. Files outside the active catalog may be local test builds.
                foreach (var id in p.versions.Keys.Where(Catalog.Retired).ToArray())
                {
                    p.versions.Remove(id);
                    p.hashes.Remove(id);
                    retired = true;
                }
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

        void Save(Profile p, string rollback = null)
        {
            p.revision = Guid.NewGuid().ToString("N");
            var tmp = profile + "." + p.revision + ".part";
            try
            {
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(p));
                if (rollback != null || File.Exists(profile)) File.Replace(tmp, profile, rollback);
                else File.Move(tmp, profile);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public void Enable(string root, IEnumerable<Item> known = null, ISet<string> unrecognized = null)
        {
            root = Client(root);
            var candidates = (known ?? catalog.items).Where(i => !Catalog.Retired(i.id)).ToArray();
            using (Lock())
            {
                // Read the inventory under the same lock as explicit removals. A stale
                // snapshot must never subscribe a package that has just been removed.
                var game = Installer.GameVersion(root);
                var target = Installer.DetectTarget(root, game);
                var packages = Directory.Exists(target) ? Installer.Inventory(target).ToArray() : Array.Empty<Installer.Package>();
                var installed = Installer.Scan(packages, candidates, null, null);
                // Remember only in memory what was present at opt-in. The online
                // catalog may still be loading when the user clicks the checkbox.
                unrecognized?.UnionWith(packages.Select(p => p.Id).Where(id => !installed.ContainsKey(id)));
                var p = new Profile { root = root, game = game, versions = new Dictionary<string, string>() };
                foreach (var item in candidates)
                    if (!item.Restricted && installed.TryGetValue(item.id, out var version)) p.versions[item.id] = version;
                bool first = !File.Exists(profile);
                if (!sandbox) UpdateTask.Install(folder, catalog.InstallerTag);
                try { Save(p); }
                catch
                {
                    if (first && !sandbox) UpdateTask.Remove();
                    throw;
                }
                TrackPromo(root, game, candidates, installed, reset: true);
            }
        }

        public void Disable()
        {
            using (Lock())
            {
                if (!sandbox) UpdateTask.Remove();
                File.Delete(profile);
                new PromoVault(folder).ClearTracking();
            }
        }

        public void Record(string root, IEnumerable<Item> added, bool completingOptIn = false)
        {
            if (!File.Exists(profile)) return;
            root = Client(root);
            var items = added.Where(i => !Catalog.Retired(i.id)).ToArray();
            if (items.Length == 0) return;
            var game = Installer.GameVersion(root);
            using (Lock())
            {
                var p = Load();
                if (p == null || !Same(p.root, root) || Installer.GameVersion(root) != game) return;
                var path = Installer.DetectTarget(root, game);
                if (!Directory.Exists(path)) return;
                var installed = Installer.Scan(path, items);
                if (completingOptIn)
                {
                    if (p.game != game) return;
                    bool changed = false;
                    foreach (var item in items)
                        if (!item.Restricted && !p.versions.ContainsKey(item.id) && installed.TryGetValue(item.id, out var actual))
                        {
                            p.versions[item.id] = actual;
                            changed = true;
                        }
                    if (changed) Save(p);
                    return;
                }
                var confirmed = items.Where(i => installed.TryGetValue(i.id, out var version) && version == i.version).ToArray();
                if (confirmed.Length == 0) return;
                foreach (var item in confirmed.Where(i => !i.Restricted)) p.Remember(item);
                Save(p);
                TrackPromo(root, game, confirmed, installed, reset: false);
            }
        }

        // All downloads have finished. Take locks in the same order as the worker.
        // The installer calls commit only after checking the final inventory, while
        // it can still roll back every move if the subscription write fails.
        internal string ApplyChanges(string root, string game, IEnumerable<Item> added,
                                    IEnumerable<Item> removed, Func<Action, string> apply)
        {
            root = Client(root);
            var additions = added.Where(i => !Catalog.Retired(i.id)).ToArray();
            var removals = removed.ToArray();
            using (Lock())
            {
                if (Installer.GameVersion(root) != game)
                    throw new InvalidOperationException("Версия игры изменилась. Проверьте выбор.");
                var p = Load();
                if (p == null || !Same(p.root, root)) return apply(null);
                if (new Version(p.game) > new Version(game))
                    throw new InvalidOperationException("Версия игры стала ниже. Проверьте папку клиента.");

                // A launcher can remove the whole previous version directory before
                // the worker's next scan. Forget these IDs now, even on a new patch.
                var ids = new HashSet<string>(removals.Where(i => !i.Restricted).Select(i => i.id),
                                              StringComparer.OrdinalIgnoreCase);
                foreach (var id in p.versions.Keys.Where(ids.Contains).ToArray())
                {
                    p.versions.Remove(id);
                    p.hashes.Remove(id);
                }
                foreach (var item in additions.Where(i => !i.Restricted)) p.Remember(item);
                bool promo = additions.Any(i => i.Restricted) || removals.Any(i => i.Restricted);
                return apply(() =>
                {
                    if (Installer.GameVersion(root) != game || Load()?.revision != p.revision)
                        throw new InvalidOperationException("Папка игры или настройки изменились. Проверьте выбор.");
                    // Even a promo-only change must invalidate transfers using the
                    // previous profile revision. Never store private IDs in auto.json.
                    string rollback = promo ? profile + "." + Guid.NewGuid().ToString("N") + ".bak" : null;
                    Save(p, rollback);
                    if (!promo) return;
                    try { new PromoVault(folder).ChangeTracking(root, game, additions, removals); }
                    catch
                    {
                        File.Replace(rollback, profile, null);
                        throw;
                    }
                    // Both files are committed. A locked backup must not undo the installation.
                    try { File.Delete(rollback); }
                    catch (Exception ex) when (Deferred(ex)) { }
                });
            }
        }

        // The launcher may remove the entire previous version folder. In that case the saved
        // selection is the only inventory left. Otherwise respect individual manual removals.
        bool Reconcile(Profile p, Dictionary<string, string> previous, Dictionary<string, string> installed)
        {
            if (previous == null) return false;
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

        public int Run(CancellationToken token) => Run(token, game => feed.Sync(game, token), null);

        internal int Run(CancellationToken token, Func<string, List<Item>> resolve, Action<int> progress)
        {
            var p = Load(out bool retired);
            if (p == null) return 0;
            // Protected updates must also work with an empty public selection or an unavailable public feed.
            int updated = RunPromo(p, token);
            if (updated > 0) progress?.Invoke(updated);
            if ((!retired && p.versions.Count == 0) || Load()?.revision != p.revision) return updated;
            return updated + RunPublic(p, retired, token, resolve);
        }

        int RunPublic(Profile p, bool retired, CancellationToken token, Func<string, List<Item>> resolve)
        {
            var game = Installer.GameVersion(p.root);
            if (new Version(game) < new Version(p.game))
                throw new InvalidOperationException("Версия игры стала ниже. Проверьте папку клиента.");
            if (Installer.ClientRunning(p.root)) return 0;
            bool patch = game != p.game;
            var path = Installer.DetectTarget(p.root, game);
            // Scan previously selected IDs, including additions missing from this executable or
            // temporarily absent from the latest release. Never use these stubs for downloads.
            var tracked = p.versions.Keys.Select(id => new Item { id = id }).ToArray();
            var oldPath = Path.Combine(p.root, "mods", p.game);
            Dictionary<string, string> Snapshot(string directory, Dictionary<string, Installer.Removal> sources = null) =>
                tracked.Length != 0 && Directory.Exists(directory) ? Installer.Scan(directory, tracked, removable: sources) : null;
            var sources = new Dictionary<string, Installer.Removal>();
            var oldSources = new Dictionary<string, Installer.Removal>();
            var current = Snapshot(path, sources);
            var installed = current ?? new Dictionary<string, string>();
            var previous = patch ? Snapshot(oldPath, oldSources) : current;
            if (Reconcile(p, previous, installed) || retired)
            {
                using (Lock())
                {
                    if (Load()?.revision != p.revision || Installer.GameVersion(p.root) != game) return 0;
                    Save(p);
                }
            }
            if (p.versions.Count == 0) return 0;
            var release = resolve(game).ToDictionary(i => i.id);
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
                if (!sources.TryGetValue(item.id, out var source)) oldSources.TryGetValue(item.id, out source);
                files[item] = feed.Fetch(item, token, _ => { }, source);
            }
            using (Lock())
            {
                token.ThrowIfCancellationRequested();
                if (Load()?.revision != p.revision || Installer.GameVersion(p.root) != game) return 0;
                // A download can take minutes. Respect a manual removal, a new installation
                // or a changed source directory even if the updater profile didn't change.
                bool Unchanged(string directory, Dictionary<string, string> snapshot)
                {
                    var now = Snapshot(directory);
                    return snapshot == null ? now == null : now != null && snapshot.Count == now.Count &&
                        snapshot.All(row => now.TryGetValue(row.Key, out var version) && version == row.Value);
                }
                if (!Unchanged(path, current) || (patch && !Unchanged(oldPath, previous))) return 0;
                token.ThrowIfCancellationRequested();
                try
                {
                    Installer.CheckClosed(p.root);
                    var target = Installer.EnsureTarget(p.root, game);
                    Installer.Apply(target, files);
                }
                catch (Installer.ClientRunningException)
                {
                    // The client started during the transfer or installation. Keep the profile
                    // and verified cache for the next scheduled check after the client exits.
                    return 0;
                }
                p.game = game;
                foreach (var item in pending) p.Remember(item);
                Save(p);
            }
            return files.Count;
        }
    }
}
