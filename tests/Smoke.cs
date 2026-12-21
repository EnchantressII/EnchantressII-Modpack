using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Pack
{
    // Run via verify.py, which owns the temporary directory and the HTTP mirror.
    internal static class Smoke
    {
        static readonly CancellationToken None = CancellationToken.None;

        static void Check(bool success, string message)
        {
            if (!success) throw new Exception(message);
        }

        static void Reject<T>(Action attempt, string message) where T : Exception
        {
            try { attempt(); }
            catch (T) { return; }
            throw new Exception(message);
        }

        static void SetVersion(Item item, string version)
        {
            item.file = item.file.Substring(0, item.file.Length - item.version.Length - ".wotmod".Length)
                + version + ".wotmod";
            item.version = version;
        }

        static void CatalogChecks(Catalog catalog)
        {
            var remote = Catalog.BuiltIn();
            var nextGame = new Version(catalog.game);
            remote.game = new Version(nextGame.Major, nextGame.Minor, nextGame.Build, nextGame.Revision + 1).ToString();
            Reject<InvalidDataException>(() => catalog.Resolve(remote, catalog.game), "Wrong game accepted");
            var obj = remote.items.Single(i => i.key == "__EnchantressII_DOOM_Collection");
            obj.group = "Моды";
            obj.title = "unexpected";
            obj.bundled = false;
            remote.items.First(i => i.camo).bundled = true;
            var resolved = catalog.Resolve(remote, remote.game);
            Check(resolved.Count == catalog.items.Length && resolved.Single(i => i.key == obj.key).title != "unexpected"
                && resolved.All(i => i.bundled == catalog.items.Single(b => b.id == i.id).bundled),
                "Local category, caption or source changed by remote manifest");
            remote.repo = "wrong/project";
            Reject<InvalidDataException>(() => catalog.Resolve(remote, remote.game), "Wrong repo accepted");
            var other = Catalog.BuiltIn();
            var unknown = other.items[0];
            unknown.id = "test.unapproved";
            SetVersion(unknown, "999.0.0");
            Check(catalog.Updates(other).Count == 0, "Unknown ID offered as an update");

            other = Catalog.BuiltIn();
            var rejected = new[] { "Informer", "ArtiCamera", "AntiSFACDepartment", "EnemyTracker",
                "OnslaughtAssist", "Spot_ChanceMarker", "CleanTanks", "SealGlow", "SoloTraining" };
            foreach (string key in rejected)
            {
                var test = new Item {
                    id = "enchantressii." + key.ToLowerInvariant(), key = "EnchantressII_" + key,
                    file = "EnchantressII_" + key + "_1.0.0.wotmod", version = "1.0.0",
                    title = "Тест", description = "Новая запись", group = "Интерфейс",
                    size = 1024, sha256 = new string('a',64), Release = other.tag
                };
                other.items = other.items.Concat(new[]{test}).ToArray();
            }
            Check(catalog.Resolve(other, catalog.game).Count == catalog.items.Length, "Excluded package discovered");
            var last = other.items.Last();
            last.key = "EnchantressII_Test";
            last.id = "enchantressii.fresh";
            last.file = "../EnchantressII_Test_1.0.0.wotmod";
            Reject<InvalidDataException>(() => catalog.Resolve(other, catalog.game), "Traversal in a new package accepted");

            other = Catalog.BuiltIn();
            SetVersion(other.items[0], "999.0.0");
            other.items[0].file = "../" + other.items[0].file;
            Reject<InvalidDataException>(() => catalog.Updates(other), "Unsafe filename accepted");
            other = Catalog.BuiltIn();
            other.items[0].sha256 = new string('0', 64);
            Reject<InvalidDataException>(() => catalog.Updates(other), "Replaced bytes with unchanged version");
            other = Catalog.BuiltIn();
            other.items = other.items.Concat(other.items.Take(1)).ToArray();
            Reject<InvalidDataException>(() => catalog.Updates(other), "Duplicate ID accepted");
        }

        static void DiscoveryChecks(string work, Catalog catalog)
        {
            var folder = Path.Combine(work, "history");
            var first = new DiscoveryHistory(folder, catalog);
            var second = new DiscoveryHistory(folder, catalog);
            var now = new DateTime(2026, 12, 21, 23, 55, 0, DateTimeKind.Utc).AddTicks(123);
            var camo = new Item { id = "enchantressii.camouflage.aurora", version = "1.0.0", camo = true };
            var mod = new Item { id = "enchantressii.hangarclock", version = "1.0.0" };
            first.Observe(new[] { camo }, now);
            second.Observe(new[] { mod, camo }, now.AddHours(1));
            first.Observe(Array.Empty<Item>(), now.AddHours(2));
            Check(catalog.items.All(i => !first.FirstSeen(i.id).HasValue) &&
                  second.FirstSeen(camo.id) == now && first.FirstSeen(mod.id) == now.AddHours(1),
                  "Discovery history lost another installer's records");

            var extra = new Item { id = "enchantressii.another" };
            var expanded = new Catalog { game = "2.4.2.3", items = catalog.items.Concat(new[] { mod, extra }).ToArray() };
            var restarted = new DiscoveryHistory(folder, expanded);
            restarted.Observe(expanded.items, now.AddHours(3));
            Check(restarted.FirstSeen(extra.id) == now.AddHours(3) && restarted.IsNew(mod.id, now.AddDays(1)),
                  "Expanded installer reset the original baseline");
            camo.version = "1.0.1";
            restarted.Observe(new[] { camo }, now.AddDays(1));
            Check(restarted.FirstSeen(camo.id)?.Kind == DateTimeKind.Utc &&
                  restarted.IsNew(camo.id, now.AddDays(1).AddTicks(-1)) && !restarted.IsNew(camo.id, now.AddDays(1)),
                  "Returning style or version update extended the 24-hour window");
        }

        static string Download(Feed feed, Item item)
        {
            long progress = 0;
            var path = feed.Fetch(item, None, n =>
            {
                Check(n >= progress && n <= item.size, "Invalid progress for " + item.file);
                progress = n;
            });
            Check(progress == item.size && new FileInfo(path).Length == item.size, "Incomplete " + item.file);
            return path;
        }

        static void UpdateChecks(Catalog catalog, Item sample, string endpoint, string work)
        {
            // Simulate an older installation. The server still returns the exact staged release.
            var old = Catalog.BuiltIn();
            old.tag = "v0.0.0";
            SetVersion(old.items.Single(i => i.id == sample.id), "0.0.1");
            var cache = Path.Combine(work, "update-cache");
            var feed = new Feed(old, cache, testEndpoint: endpoint);
            var update = feed.Check(None).Single();
            Check(update.id == sample.id && update.version == sample.version &&
                  update.Release == catalog.tag && !update.bundled, "Wrong update selected");
            // The mirror changes one byte without changing the length on the first attempt.
            Reject<InvalidDataException>(() => Download(feed, update), "Corrupt response accepted");
            Check(!Directory.EnumerateFiles(cache).Any(), "Invalid download left in cache");
            string path = Download(feed, update);
            Check(Download(feed, update) == path, "Cache miss");
            File.WriteAllText(path, "damaged cache");
            Check(Download(feed, update) == path, "Cache was not repaired");
        }

        static void Fixture(string file, string id, string version)
        {
            using (var stream = File.Create(file))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("meta.xml").Open()))
                writer.Write("<root><id>" + id + "</id><version>" + version + "</version></root>");
        }

        static void VersionChecks(string work)
        {
            var root = Directory.CreateDirectory(Path.Combine(work, "patch-client")).FullName;
            var file = Path.Combine(root, "version.xml");
            var mods = Path.Combine(root, "mods");
            const string before = "2.4.2.2", after = "2.4.2.3";
            void WriteVersion(string value, string realm = "EU") =>
                File.WriteAllText(file, $"<version.xml><version> {value} </version>" +
                    $"<meta><realm> {realm} </realm></meta></version.xml>");

            WriteVersion("v.2.4.2.2 #1018", "ASIA");
            Reject<InvalidOperationException>(() => Installer.GameVersion(root), "Non-EU client accepted");
            foreach (var invalid in new[] { "2.4.2", "2.4.2.2.1", "2.4.2.2/../bad", "v.2.4.2.2 #bad",
                                            "2.4.2.2147483648", "2.4.2.2</version><version>2.4.2.3" })
            {
                WriteVersion(invalid);
                Reject<InvalidOperationException>(() => Installer.GameVersion(root), "Bad version accepted: " + invalid);
            }
            WriteVersion("v.2.04.2.2 #1018");
            Check(Installer.GameVersion(root) == before, "Version was not normalized");
            Reject<InvalidOperationException>(() => Installer.EnsureTarget(root, before), "Missing mods accepted");
            Check(!Directory.Exists(mods), "Created a missing mods parent");
            Directory.CreateDirectory(mods);
            Reject<InvalidOperationException>(() => Installer.ValidateRoot(root, before), "Missing target accepted");
            Reject<InvalidOperationException>(() => Installer.EnsureTarget(root, after), "Wrong game folder created");
            Reject<InvalidOperationException>(() => Installer.EnsureTarget(root, "../other"), "Path traversal accepted");
            Check(!Directory.EnumerateFileSystemEntries(mods).Any(), "Detection modified mods");
            var previous = Installer.EnsureTarget(root, before);
            Check(previous == Path.Combine(mods, before) && Directory.Exists(previous), "Target not created");
            var marker = Path.Combine(previous, "unchanged.txt");
            File.WriteAllText(marker, "old");

            WriteVersion(after);
            Check(Installer.GameVersion(root) == after, "Patch not detected");
            Reject<InvalidOperationException>(() => Installer.ValidateRoot(root, before), "Stale version accepted");
            Reject<InvalidOperationException>(() => Installer.EnsureTarget(root, before), "Stale target selected");
            var next = Installer.EnsureTarget(root, after);
            Check(next == Path.Combine(mods, after) && Installer.EnsureTarget(root, after) == next &&
                  !Directory.EnumerateFileSystemEntries(next).Any() && File.ReadAllText(marker) == "old",
                  "Patch folder creation changed existing files");
        }

        static void InstallationChecks(string work, Catalog catalog, Item first, Item second,
                                       Dictionary<Item, string> selected)
        {
            var root = Path.Combine(work, "client");
            var mods = Path.Combine(root, "mods");
            Directory.CreateDirectory(Path.Combine(mods, catalog.game));
            File.WriteAllText(Path.Combine(root, "version.xml"), "<version.xml><version> v." +
                catalog.game + " #1018 </version><meta><realm> EU </realm></meta></version.xml>");
            Reject<InvalidOperationException>(() => Installer.ValidateRoot(root, "99.0.0.0"), "Wrong client accepted");
            var target = Installer.ValidateRoot(root, catalog.game);
            var other = Path.Combine(target, "foreign.wotmod");
            var config = Path.Combine(Directory.CreateDirectory(Path.Combine(mods, "configs")).FullName, "user.json");
            Fixture(other, "test.foreign", "1.0");
            var original = File.ReadAllBytes(other);
            File.WriteAllText(config, "{}");

            var legacy = Path.Combine(target, "obsolete.wotmod");
            Fixture(legacy, "enchantressii.camouflage.sealglow", "1.1.1");
            var reaper = catalog.items.Single(i => i.key == "Reaper");
            Reject<InvalidOperationException>(() => Installer.Apply(target,
                new Dictionary<Item,string> { [reaper] = "unused" }), "SealGlow conflict overlooked");
            File.Delete(legacy);

            var collision = Path.Combine(target, first.file);
            File.Copy(other, collision);
            var pair = new Dictionary<Item, string> { [first] = selected[first], [second] = selected[second] };
            Reject<InvalidOperationException>(() => Installer.Apply(target, pair), "Foreign file overwritten");
            Check(File.ReadAllBytes(collision).SequenceEqual(original), "Foreign bytes changed");
            File.Delete(collision);

            var a = Path.Combine(target, "prior-a.wotmod");
            var b = Path.Combine(target, "prior-b.wotmod");
            Fixture(a, first.id, "999.0.0");
            Reject<InvalidOperationException>(() => Installer.Apply(target, pair), "Downgrade accepted");
            Fixture(a, first.id, "0.0.1");
            Fixture(b, second.id, "0.0.1");
            Fixture(legacy, second.id, second.version);
            var duplicates = new HashSet<string>();
            var scan = Installer.Scan(target, catalog.items, duplicates);
            Check(duplicates.SetEquals(new [] {second.id}) && scan[second.id] == second.version, "Duplicate not found");
            File.Delete(legacy);
            var oldA = File.ReadAllBytes(a);
            var oldB = File.ReadAllBytes(b);
            using (var locked = File.Open(b, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject<IOException>(() => Installer.Apply(target, pair), "Locked package replaced");
            Check(File.ReadAllBytes(a).SequenceEqual(oldA) && File.ReadAllBytes(b).SequenceEqual(oldB)
                  && !File.Exists(collision), "Rollback failed");

            var backup = Installer.Apply(target, selected);
            Check(Directory.GetParent(backup).FullName == Path.Combine(root, "EnchantressII_Backups")
                  && File.ReadAllBytes(Path.Combine(backup, Path.GetFileName(a))).SequenceEqual(oldA)
                  && File.ReadAllBytes(Path.Combine(backup, Path.GetFileName(b))).SequenceEqual(oldB)
                  && !File.Exists(a) && !File.Exists(b), "Backup incomplete");
            var versions = Installer.Scan(target, catalog.items);
            Check(versions.Count == selected.Count && selected.Keys.All(i => versions[i.id] == i.version),
                  "Installed versions differ from selection");
            Check(Installer.Apply(target, pair) == "", "Unnecessary reinstall");
            Check(File.ReadAllBytes(other).SequenceEqual(original) && File.ReadAllText(config) == "{}",
                  "Unrelated files changed");
        }

        public static int Main(string[] args)
        {
            try
            {
                var endpoint = new Uri(args[0]);
                Check(endpoint.Scheme == "http" && endpoint.Host == "127.0.0.1", "Loopback URL required");
                var work = Path.GetFullPath(args[1]);
                Check(!Directory.EnumerateFileSystemEntries(work).Any(), "Empty test folder required");
                bool full = args.Contains("--full");
                VersionChecks(work);
                Console.WriteLine("OK  EU version parsing, read-only detection and patch folder creation");
                var catalog = Catalog.BuiltIn();
                CatalogChecks(catalog);
                DiscoveryChecks(work, catalog);
                Console.WriteLine("OK  Shared discovery history, new installer and exact 24-hour expiry");
                var bundled = catalog.items.Where(i => i.bundled).OrderBy(i => i.size).ToArray();
                var tank = catalog.items.Single(i => i.key == "TankMan");
                var feed = new Feed(catalog, Path.Combine(work, "cache"), testEndpoint: endpoint.AbsoluteUri);
                Check(feed.Check(None).Count == 0, "Unexpected updates");
                UpdateChecks(catalog, bundled[0], endpoint.AbsoluteUri, work);
                Console.WriteLine("OK  Catalog, update, SHA-256 rejection, retry and cache");

                var selected = new Dictionary<Item, string>();
                foreach (var item in bundled) selected.Add(item, Download(feed, item));
                if (full)
                {
                    // Also download normally embedded packages over HTTP, using a distinct cache.
                    var http = new Feed(catalog, Path.Combine(work, "http"), testEndpoint: endpoint.AbsoluteUri);
                    foreach (var item in catalog.items)
                    {
                        item.bundled = false;
                        selected[item] = Download(http, item);
                    }
                }
                else selected.Add(tank, Download(feed, tank));
                InstallationChecks(work, catalog, bundled[0], bundled[1], selected);
                Console.WriteLine("OK  Install, backup, rollback, version scan, preservation of unrelated files");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
