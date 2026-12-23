using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace Pack
{
    // Compile with ISOLATED_TESTS. Every package, including the previous backup, is synthetic.
    internal static class OldVersions
    {
        const string Id = "enchantressii.test.oldversions";
        const string Current = "1.10.0";
        const string Previous = "1.9.9";
        const string Name = "EnchantressII_Test_1.10.0.wotmod";
        const string OldName = "EnchantressII_Test_1.9.9.wotmod";
        const string Game = "2.4.2.2";

        static void Check(bool ok, string error)
        {
            if (!ok) throw new Exception(error);
        }

        static void Reject<T>(Action attempt) where T : Exception
        {
            try { attempt(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        static void Package(string path, string version, string marker, string id = Id)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = File.Open(path, FileMode.CreateNew))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                using (var xml = new StreamWriter(zip.CreateEntry("meta.xml").Open()))
                    xml.Write($"<root><id>{id}</id><version>{version}</version></root>");
                using (var data = new StreamWriter(zip.CreateEntry("marker.txt").Open()))
                    data.Write(marker);
            }
        }

        sealed class Client
        {
            readonly string root, backups, source;
            public readonly string Target, Destination, Old;
            public readonly Dictionary<Item, string> Selected;

            public Client(string work, string scenario)
            {
                root = Path.Combine(work, scenario);
                Target = Directory.CreateDirectory(Path.Combine(root, "mods", Game)).FullName;
                File.WriteAllText(Path.Combine(root, "version.xml"),
                    $"<version.xml><version>{Game}</version><meta><realm>EU</realm></meta></version.xml>");
                backups = Path.Combine(root, "EnchantressII_Backups");
                Destination = Path.Combine(Target, Name);
                Old = Path.Combine(Target, OldName);
                source = Path.Combine(root, "download", Name);
                Package(source, Current, "new");
                var item = new Item { id = Id, key = "EnchantressII_Test", version = Current, file = Name };
                using (var file = File.OpenRead(source))
                using (var hash = SHA256.Create())
                {
                    item.size = file.Length;
                    item.sha256 = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                }
                Selected = new Dictionary<Item, string> { { item, source } };
                Package(Path.Combine(backups, "20261201-000000-123456abcdef", OldName), Previous, "earlier backup");
                Package(Path.Combine(root, "mods", "2.4.2.1", OldName), Previous, "previous game patch");
                Package(Path.Combine(Target, "third-party", OldName), Previous, "foreign", "other.publisher");
                Package(Path.Combine(Target, "unselected.wotmod"), Previous, "unselected", Id + ".extra");
                File.WriteAllText(Path.Combine(Target, "unknown.wotmod"), "not a package");
                File.WriteAllText(Path.Combine(Target, "settings.json"), "{}");
            }

            public Dictionary<string, byte[]> Snapshot()
            {
                return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .ToDictionary(path => path, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
            }

            public void Verify(Dictionary<string, byte[]> expected)
            {
                var actual = Snapshot();
                foreach (var pair in expected)
                    Check(actual.TryGetValue(pair.Key, out var bytes) && bytes.SequenceEqual(pair.Value),
                          "Missing or modified file " + pair.Key);
                Check(actual.Count == expected.Count, "Unexpected files in " + root);
                Check(!Directory.EnumerateDirectories(backups, "*.pending").Any(), "Staging directory left behind");
            }

            public Installer.Removal Plan(Item item = null)
            {
                item = item ?? Selected.Keys.Single();
                var candidates = new Dictionary<string, Installer.Removal>();
                var versions = Installer.Scan(Target, new[] { item }, removable: candidates);
                var removal = candidates[item.id];
                Check(removal.Item == item && removal.Version == versions[item.id], "Mismatched installed version");
                return removal;
            }

            public void VerifyRemoval(Dictionary<string, byte[]> expected, string saved, params string[] removed)
            {
                Check(!string.IsNullOrEmpty(saved) && Path.GetDirectoryName(saved) == backups, "Missing removal backup");
                foreach (var path in removed)
                {
                    expected.Add(Path.Combine(saved, path.Substring(Target.Length + 1)), expected[path]);
                    expected.Remove(path);
                }
                Verify(expected);
            }

            public void Update(Func<string, Dictionary<Item, string>, string> apply, params string[] preserved)
            {
                var expected = Snapshot();
                var saved = apply(Target, Selected);
                if (preserved.Length == 0)
                    Check(saved == "", "Empty rollback was advertised");
                else
                    Check(!string.IsNullOrEmpty(saved) && Path.GetDirectoryName(saved) == backups &&
                          Directory.Exists(saved), "Missing rollback path");
                foreach (var path in preserved)
                {
                    expected.Add(Path.Combine(saved, path.Substring(Target.Length + 1)), expected[path]);
                    expected.Remove(path);
                }
                expected.Remove(Old);
                expected[Destination] = expected[source];
                Verify(expected);
            }
        }

        static void Uninstall(string work)
        {
            var none = new Dictionary<Item, string>();
            var client = new Client(work, "uninstall");
            Package(client.Old, Previous, "old");
            var duplicate = Path.Combine(client.Target, "nested", "renamed.wotmod");
            Package(duplicate, Current, "newer");
            var before = client.Snapshot();
            var request = client.Plan();
            Check(request.SameAs(client.Plan()) && request.Count == 2 && request.Version == Current,
                  "Did not capture both installed versions");
            Reject<InvalidOperationException>(() => Installer.Apply(client.Target, none, true, new[] { request, request }));
            Reject<InvalidOperationException>(() => Installer.Apply(client.Target, client.Selected, true, new[] { request }));
            client.Verify(before);
            int commits = 0;
            var saved = Installer.Apply(client.Target, none, true, new[] { request }, () => {
                Check(!File.Exists(client.Old) && !File.Exists(duplicate), "Committed before uninstall");
                commits++;
            });
            Check(commits == 1, "Removal did not commit exactly once");
            client.VerifyRemoval(before, saved, client.Old, duplicate);

            var family = new Client(work, "restricted-family");
            const string key = "EnchantressII_PromoTest";
            var promo = new Item { id = "_" + key + "_" + Current, key = key, version = Current, Restricted = true };
            Package(family.Old, Previous, "granted", "_" + key + "_" + Previous);
            Package(family.Destination, Current, "stranger", "_" + key + "Other_" + Current);
            Package(Path.Combine(family.Target, "retired.wotmod"), Previous, "retired", Installer.LegacyChatId);
            var options = new Dictionary<string, Installer.Removal>();
            Installer.Scan(family.Target, new[] { promo, new Item { id = Installer.LegacyChatId } }, removable: options);
            Check(options.Count == 1 && options[promo.id].Version == Previous, "Wrong family or retired item offered");
            before = family.Snapshot();
            saved = Installer.Apply(family.Target, none, false, options.Values);
            family.VerifyRemoval(before, saved, family.Old);

            var stale = new Client(work, "stale");
            Package(stale.Old, Previous, "first");
            request = stale.Plan();
            void RejectStale()
            {
                var current = stale.Snapshot();
                Reject<InvalidOperationException>(() => Installer.Apply(stale.Target, none, false, new[] { request }));
                stale.Verify(current);
            }
            File.SetLastWriteTimeUtc(stale.Old, File.GetLastWriteTimeUtc(stale.Old).AddMinutes(-2));
            Check(!request.SameAs(stale.Plan()), "Ignored modified timestamp");
            RejectStale();
            request = stale.Plan();
            Package(stale.Destination, Previous, "unexpected duplicate");
            RejectStale();
            File.Delete(stale.Destination);
            File.Move(stale.Old, stale.Destination);
            RejectStale();
            request = stale.Plan();
            File.Delete(stale.Destination);
            Package(stale.Destination, Current, "updated in background");
            RejectStale();
            request = stale.Plan();
            File.Delete(stale.Destination);
            Package(stale.Destination, Current, "changed owner", "other.publisher");
            RejectStale();

            var mixed = new Client(work, "update-and-remove");
            Package(mixed.Old, Previous, "upgrade");
            var extra = new Item { id = Id + ".extra", version = Current };
            var unselected = Path.Combine(mixed.Target, "unselected.wotmod");
            var removeExtra = new[] { mixed.Plan(extra) };
            before = mixed.Snapshot();
            Reject<IOException>(() => Installer.Apply(mixed.Target, mixed.Selected, true, removeExtra, () => {
                Check(!File.Exists(mixed.Old) && !File.Exists(unselected) && File.Exists(mixed.Destination),
                      "Files not ready for profile commit");
                throw new IOException("Synthetic profile failure");
            }));
            mixed.Verify(before);
            saved = Installer.Apply(mixed.Target, mixed.Selected, true, removeExtra);
            before.Remove(mixed.Old);
            before.Add(mixed.Destination, before[mixed.Selected.Values.Single()]);
            mixed.VerifyRemoval(before, saved, unselected);

            var running = new Client(work, "uninstall-running");
            Package(running.Old, Previous, "currently in use");
            var plans = new[] { running.Plan() };
            before = running.Snapshot();
            try
            {
                Installer.TestClientRunning = _ => !File.Exists(running.Old);
                Reject<Installer.ClientRunningException>(() => Installer.Apply(running.Target, none, false, plans));
                running.Verify(before);
                Installer.TestClientRunning = _ => true;
                Reject<Installer.ClientRunningException>(() => Installer.Apply(running.Target, none, false, plans));
                using (File.Open(running.Old, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Reject<IOException>(() => Installer.ApplyNow(running.Target, none, false, plans));
                running.Verify(before);
                saved = Installer.ApplyNow(running.Target, none, false, plans);
                running.VerifyRemoval(before, saved, running.Old);
            }
            finally { Installer.TestClientRunning = _ => false; }
            Console.WriteLine("Uninstall: duplicates, scope, stale selection, profile rollback, update and live lock OK");
        }

        static void Cleanup(string work)
        {
            var root = Path.Combine(work, "manual-cleanup");
            var active = Path.Combine(root, "mods", Game, Name);
            var prior = Path.Combine(root, "mods", "2.4.1.1", "sub", OldName);
            var backup = Path.Combine(root, "EnchantressII_Backups", "20261223-001122-123456abcdef", Name);
            var other = Path.Combine(root, "mods", "2.4.0.0", OldName);
            var future = Path.Combine(root, "mods", "2.4.3.0", OldName);
            var pending = Path.Combine(root, "EnchantressII_Backups", "20261223-001122-123456abcdef.pending", Name);
            var renamed = Path.Combine(root, "mods", "2.4.1.1", "custom.wotmod");
            var keep = new[] { active, other, future, pending, renamed };
            Package(active, Current, "current");
            Package(prior, Previous, "old");
            Package(backup, Current, "backup");
            Package(other, Previous, "foreign", "foreign.mod");
            Package(future, Previous, "future");
            Package(pending, Current, "pending");
            Package(renamed, Previous, "custom");
            var xml = Path.Combine(root, "version.xml");
            void SetGame(string v) => File.WriteAllText(xml,
                $"<version.xml><version>{v}</version><meta><realm>EU</realm></meta></version.xml>");
            SetGame(Game);
            var items = new[] { new Item { id = Id, file = Name, version = Current } };
            var list = Installer.FindOld(root, Game, items);
            Check(list.Length == 2 && list[0].File == prior && list[1].Backup && list[1].File == backup, "Wrong cleanup scope");
            SetGame("2.4.1.1");
            Reject<InvalidOperationException>(() => Installer.DeleteOld(root, Game, items, list));
            SetGame(Game);
            Installer.TestClientRunning = _ => true;
            Reject<Installer.ClientRunningException>(() => Installer.DeleteOld(root, Game, items, list));
            Installer.TestClientRunning = _ => false;
            File.SetLastWriteTimeUtc(prior, DateTime.UtcNow.AddMinutes(-5));
            Reject<InvalidOperationException>(() => Installer.DeleteOld(root, Game, items, list));
            list = Installer.FindOld(root, Game, items);
            Check(Installer.DeleteOld(root, Game, items, list.Take(1).ToArray()) == 1 &&
                  !File.Exists(prior) && File.Exists(backup), "Cleanup changed backups without opt-in");
            Check(Installer.DeleteOld(root, Game, items, list.Skip(1).ToArray()) == 1 &&
                  !File.Exists(backup) && keep.All(File.Exists), "Cleanup changed unrelated files");
            Console.WriteLine("OK  Manual cleanup, stale list, game running, old folders and opt-in backups");
        }

        static void Main()
        {
            var work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "EnchantressII-OldVersions-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Installer.TestClientRunning = _ => false;
                Cleanup(work);
                Uninstall(work);
                var ordinary = new Client(work, "default");
                Package(ordinary.Old, Previous, "old");
                ordinary.Update(Installer.Apply, ordinary.Old);

                var disabled = new Client(work, "disabled");
                Package(disabled.Old, Previous, "old");
                disabled.Update((target, files) => Installer.Apply(target, files, false), disabled.Old);

                var enabled = new Client(work, "enabled");
                Package(enabled.Old, Previous, "old");
                enabled.Update((target, files) => Installer.Apply(target, files, true));
                enabled.Update((target, files) => Installer.Apply(target, files, true)); // Identical reinstall.

                var repair = new Client(work, "repair");
                Package(repair.Destination, Current, "local edits");
                repair.Update((target, files) => Installer.Apply(target, files, true), repair.Destination);

                var mixed = new Client(work, "mixed");
                var duplicate = Path.Combine(mixed.Target, "nested", OldName);
                Package(mixed.Old, Previous, "outdated");
                Package(mixed.Destination, Current, "current");
                Package(duplicate, Current, "same version despite old filename");
                mixed.Update((target, files) => Installer.Apply(target, files, true), mixed.Destination, duplicate);

                var invalid = new Client(work, "corrupt-source");
                Package(invalid.Old, Previous, "keep on verification failure");
                invalid.Selected.Keys.Single().sha256 = new string('0', 64);
                var before = invalid.Snapshot();
                Reject<InvalidOperationException>(() => Installer.Apply(invalid.Target, invalid.Selected, true));
                invalid.Verify(before);

                var interrupted = new Client(work, "interrupted");
                Package(interrupted.Old, Previous, "restore after replacement");
                before = interrupted.Snapshot();
                Installer.TestClientRunning = _ => File.Exists(interrupted.Destination);
                Reject<Installer.ClientRunningException>(() => Installer.Apply(interrupted.Target, interrupted.Selected, true));
                interrupted.Verify(before);
                Installer.TestClientRunning = _ => false;
                interrupted.Update((target, files) => Installer.Apply(target, files, true));

                // The old package can become busy after the new one is in place. A failed
                // cleanup must keep that copy without rolling back a successful installation.
                var busy = new Client(work, "busy-backup");
                Package(busy.Old, Previous, "preserve when busy");
                FileStream locked = null;
                Installer.TestClientRunning = root => {
                    if (locked == null && File.Exists(busy.Destination))
                    {
                        var saved = Directory.GetDirectories(Path.Combine(root, "EnchantressII_Backups"))
                            .Single(p => !p.EndsWith(".pending") && !p.EndsWith("123456abcdef"));
                        locked = File.Open(Path.Combine(saved, OldName), FileMode.Open, FileAccess.Read, FileShare.Read);
                    }
                    return false;
                };
                try
                {
                    busy.Update((target, files) => Installer.Apply(target, files, true), busy.Old);
                    Check(locked != null, "Busy-copy scenario was not exercised");
                }
                finally { locked?.Dispose(); Installer.TestClientRunning = _ => false; }

                var now = new Client(work, "apply-now");
                Package(now.Old, Previous, "locked");
                before = now.Snapshot();
                Installer.TestClientRunning = _ => true;
                using (File.Open(now.Old, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Reject<IOException>(() => Installer.ApplyNow(now.Target, now.Selected, true));
                now.Verify(before);
                now.Update((target, files) => Installer.ApplyNow(target, files, true));
                Console.WriteLine("Old versions: opt-in cleanup, same-version backups, isolation and rollback OK");
            }
            finally
            {
                Installer.TestClientRunning = null;
                Directory.Delete(work, true);
            }
        }
    }
}
