using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Xml;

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
            Catalog ReadSource(string source)
            {
                var json = "{\"schema\":1,\"tag\":\"v1.1.1\",\"game\":\"2.4.2.2\",\"items\":[{\"id\":\"fixture\"" +
                    (source == null ? "" : ",\"packageTag\":\"" + source + "\"") + "}]}";
                using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))) return Catalog.Read(stream);
            }
            Check(ReadSource(null).items[0].PackageRelease == "v1.1.1", "Legacy package URL broken");
            var inherited = ReadSource("v1.1.0").items[0];
            Check(inherited.PackageRelease == "v1.1.0" && inherited.Release == "v1.1.1", "Preview/package tags mixed");
            Check(ReadSource("v1.1.1").items[0].PackageRelease == "v1.1.1", "New package URL broken");
            foreach (var bad in new[]{"", "../v1.1.0", "v1.1.0/other", "https://example.org", "v1.1.2",
                                      "v1.01.0", "v2147483648.0.0", "v1.1", "v1.1.0?x", "v1.1.0#x"})
                Reject<InvalidDataException>(() => ReadSource(bad), "Invalid package source " + bad);
            var remote = Catalog.BuiltIn();
            var nextGame = new Version(catalog.game);
            remote.game = new Version(nextGame.Major, nextGame.Minor, nextGame.Build, nextGame.Revision + 1).ToString();
            Reject<InvalidDataException>(() => catalog.Resolve(remote, catalog.game), "Wrong game accepted");
            var obj = remote.items.Single(i => i.key == "__EnchantressII_DOOM_Collection");
            obj.group = "Моды";
            obj.title = "unexpected";
            var resolved = catalog.Resolve(remote, remote.game);
            var resolvedObject = resolved.Single(i => i.key == obj.key);
            Check(resolved.Count == catalog.items.Length && resolvedObject.title != "unexpected" && resolvedObject.IsObject,
                "Local category or caption changed by remote manifest");
            remote.repo = "wrong/project";
            Reject<InvalidDataException>(() => catalog.Resolve(remote, remote.game), "Wrong repo accepted");
            var stale = Catalog.BuiltIn();
            stale.tag = "v0.0.0";
            Reject<InvalidDataException>(() => catalog.Resolve(stale, catalog.game), "Stale catalog accepted");
            var other = Catalog.BuiltIn();
            var unknown = other.items[0];
            unknown.id = "test.unapproved";
            SetVersion(unknown, "999.0.0");
            Check(catalog.Updates(other).Count == 0, "Unknown ID offered as an update");

            var sample = new Catalog.Exclusion {
                length = 13, first = "c", last = "e",
                sha256 = "f69726dcfedf4e0c5c5f70c4e166ede5500db0ec13a68ee4ea4682ee7352efcb"
            };
            using (var hash = SHA256.Create())
            {
                Check(sample.Matches("prefixcatalogsamplev2", hash), "Embedded exclusion skipped");
                Check(!sample.Matches("prefixcatalogsimplev2", hash), "Similar name excluded");
            }

            other = Catalog.BuiltIn();
            var rejected = new[] { "BattleChatFocus", "Maneuvers", "LocalCamouflage", "SealGlow", "SoloTraining" };
            foreach (string key in rejected)
            {
                string package = key == "LocalCamouflage" ? "__EnchantressII_" + key : "EnchantressII_" + key;
                var test = new Item {
                    id = "enchantressii." + (key == "LocalCamouflage" ? "local_camouflage" : key.ToLowerInvariant()),
                    key = package, file = package + "_1.0.0.wotmod", version = "1.0.0",
                    title = "Тест", description = "Новая запись", group = "Интерфейс", preview = "",
                    size = 1024, sha256 = new string('a',64), Release = other.tag
                };
                other.items = other.items.Concat(new[]{test}).ToArray();
            }
            Check(catalog.Resolve(other, catalog.game).Count == catalog.items.Length, "Excluded package discovered");
            Check(!catalog.items.Any(i => Catalog.Retired(i.id)), "A retired package was bundled");
            Check(other.Resolve(other, other.game).All(i => !Catalog.Retired(i.id)),
                  "A previously known retired package survived catalog refresh");
            var last = other.items.Last();
            last.key = "EnchantressII_Test";
            last.id = "enchantressii.fresh";
            last.file = last.key + "_1.0.0.wotmod";
            Check(catalog.Resolve(other, catalog.game).Contains(last), "Valid new package rejected");
            last.file = "../" + last.file;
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
            Check(catalog.items.All(i => first.FirstSeen(i.id) ==
                      (catalog.newIds.Contains(i.id) ? (DateTime?)now : null)) &&
                  second.FirstSeen(camo.id) == now && first.FirstSeen(mod.id) == now.AddHours(1),
                  "Discovery history lost another installer's records");
            var legacyFolder = Path.Combine(work, "history-before-news");
            new DiscoveryHistory(legacyFolder, new Catalog { items = catalog.items }).Observe(catalog.items, now);
            var migrated = new DiscoveryHistory(legacyFolder, catalog);
            migrated.Observe(catalog.items, now.AddMinutes(2));
            migrated.Observe(catalog.items, now.AddDays(2));
            Check(catalog.items.All(i => migrated.FirstSeen(i.id) ==
                      (catalog.newIds.Contains(i.id) ? (DateTime?)now.AddMinutes(2) : null)) &&
                  catalog.items.All(i => !migrated.IsNew(i.id, now.AddDays(2))),
                  "Migration of an unmarked preview reset or extended the news window");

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
                Check(n >= progress && n <= item.DownloadSize, "Invalid progress for " + item.file);
                progress = n;
            });
            Check(progress == item.DownloadSize && new FileInfo(path).Length == item.size, "Incomplete " + item.file);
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
                  update.Release == catalog.tag, "Wrong update selected");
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
            FixtureMetadata(file, "<root><id>" + id + "</id><version>" + version + "</version></root>");
        }

        static void FixtureMetadata(string file, params string[] entries)
        {
            using (var stream = File.Create(file))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                foreach (var xml in entries)
                    using (var writer = new StreamWriter(zip.CreateEntry("meta.xml").Open()))
                        writer.Write(xml);
        }

        static void Fingerprint(Item item, string file)
        {
            using (var input = File.OpenRead(file))
            using (var hash = SHA256.Create())
            {
                item.size = input.Length;
                item.sha256 = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
            }
        }

        static void InstallSafetyChecks(string work, string game)
        {
            // These tiny packages and all their neighbours belong to this temporary client only.
            var client = Path.Combine(work, "safety");
            var mods = Path.Combine(client, "mods");
            var target = Directory.CreateDirectory(Path.Combine(mods, game)).FullName;
            var backup = Path.Combine(client, "EnchantressII_Backups");
            File.WriteAllText(Path.Combine(client, "version.xml"),
                $"<version.xml><version>v.{game} #1018</version><meta><realm>EU</realm></meta></version.xml>");
            var first = new Item { id = "test.alpha", file = "Alpha_1.0.wotmod", version = "1.0" };
            var second = new Item { id = "test.beta", file = "Beta_1.0.wotmod", version = "1.0" };
            var old = Path.Combine(target, "Alpha_0.9.wotmod");
            var nested = Directory.CreateDirectory(Path.Combine(target, "prior")).FullName;
            var duplicate = Path.Combine(nested, Path.GetFileName(old));
            var prior = Path.Combine(nested, "Beta_0.8.wotmod");
            Fixture(old, first.id, "0.9");
            Fixture(duplicate, first.id, "0.8");
            Fixture(prior, second.id, "0.8");
            Fixture(Path.Combine(nested, "third-party.wotmod"), "test.foreign", "1.0");
            File.WriteAllText(Path.Combine(target, "unrecognized.wotmod"), "not a package");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(mods, "configs")).FullName,
                                           "settings.json"), "{\"enabled\":true}");
            var originals = Directory.GetFiles(mods, "*", SearchOption.AllDirectories)
                .ToDictionary(path => path, File.ReadAllBytes);
            var files = new[] { first, second }.ToDictionary(i => i, i => Path.Combine(work, i.file));
            void OriginalsIntact()
            {
                Check(Directory.GetFiles(mods, "*", SearchOption.AllDirectories).Length == originals.Count &&
                      originals.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)), "Partial installation");
            }
            void Unchanged()
            {
                OriginalsIntact();
                Check(!Directory.Exists(backup) || !Directory.EnumerateFileSystemEntries(backup).Any(),
                      "Staging or backup survived a failure before commit");
            }
            foreach (var pair in files)
            {
                Fixture(pair.Value, pair.Key.id, pair.Key.version);
                Fingerprint(pair.Key, pair.Value);
            }

            // The backup path is occupied by a user file. Installation must stop without replacing it.
            File.WriteAllText(backup, "keep");
            Reject<IOException>(() => Installer.Apply(target, files), "Backup path conflict ignored");
            Check(File.ReadAllText(backup) == "keep", "Existing file at backup path changed");
            Unchanged();
            File.Delete(backup);

            // A read-sharing lock lets inventory run, but would fail any premature move of the original.
            using (var held = File.Open(old, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                void Invalid<T>(string reason) where T : Exception
                {
                    Fingerprint(second, files[second]); // Valid transport hash isolates archive and metadata validation.
                    Reject<T>(() => Installer.Apply(target, files), reason);
                    Unchanged();
                }
                File.WriteAllText(files[second], new string('x', 64));
                Invalid<InvalidDataException>("Corrupt archive accepted");
                FixtureMetadata(files[second]);
                Invalid<InvalidOperationException>("Missing meta.xml accepted");
                FixtureMetadata(files[second], "<root><id>test.beta</id>");
                Invalid<XmlException>("Incomplete XML accepted");
                const string xml = "<root><id>test.beta</id><version>1.0</version></root>";
                FixtureMetadata(files[second], xml, xml);
                Invalid<InvalidOperationException>("Duplicate meta.xml accepted");
                Fixture(files[second], "test.other", second.version);
                Invalid<InvalidOperationException>("Wrong package ID accepted");
                Fixture(files[second], second.id, "1.1");
                Invalid<InvalidOperationException>("Wrong package version accepted");
                Fixture(files[second], second.id, second.version);
                Fingerprint(second, files[second]);
                second.sha256 = new string('0', 64);
                Reject<InvalidOperationException>(() => Installer.Apply(target, files), "Wrong staged hash accepted");
                Unchanged();
                Fingerprint(second, files[second]);
                using (var busy = File.Open(files[second], FileMode.Open, FileAccess.Read, FileShare.None))
                    Reject<IOException>(() => Installer.Apply(target, files), "Unreadable cache entry accepted");
                Unchanged();
            }

            // Acquire the production lock on one thread and make a real Apply call on another.
            using (var active = new Mutex(false, @"Local\EnchantressII_Modpack_Install"))
            {
                Check(active.WaitOne(0), "Another installer is already running");
                Exception rejected = null;
                var contender = new Thread(() =>
                {
                    try { Installer.Apply(target, files); }
                    catch (Exception ex) { rejected = ex; }
                }) { IsBackground = true };
                try
                {
                    contender.Start();
                    Check(contender.Join(5000) && rejected is InvalidOperationException,
                          "Concurrent installation was not rejected promptly");
                }
                finally { active.ReleaseMutex(); }
            }
            Unchanged();

            // Trigger each simulated launch from disk state, independently of check count or package order.
            void RejectWhileRunning(string stage, Func<bool> started)
            {
                bool running = false;
                Installer.TestClientRunning = root =>
                {
                    Check(string.Equals(root, client, StringComparison.OrdinalIgnoreCase), "Wrong client checked");
                    running = running || started();
                    return running;
                };
                Reject<Installer.ClientRunningException>(() => Installer.Apply(target, files),
                    "Ignored running client during " + stage);
                Check(running, "Did not simulate client launch during " + stage);
                OriginalsIntact();
                Check(!Directory.Exists(backup) ||
                      (!Directory.EnumerateFiles(backup, "*", SearchOption.AllDirectories).Any() &&
                       !Directory.EnumerateDirectories(backup, "*.pending").Any()),
                      "Leftover staged files or backups after " + stage);
            }

            string saved;
            try
            {
                RejectWhileRunning("initial check", () =>
                {
                    Unchanged();
                    return true;
                });
                RejectWhileRunning("staging", () => Directory.Exists(backup) &&
                    Directory.EnumerateDirectories(backup, "*.pending").Any(dir =>
                        files.Keys.All(item => File.Exists(Path.Combine(dir, item.file)))));
                RejectWhileRunning("first backup", () => new[] { old, duplicate, prior }.Count(File.Exists) == 2);
                RejectWhileRunning("first replacement", () =>
                    files.Keys.Count(item => File.Exists(Path.Combine(target, item.file))) == 1);
                RejectWhileRunning("last replacement", () =>
                    files.Keys.All(item => File.Exists(Path.Combine(target, item.file))));

                // Closing the simulated client must allow a retry, preserving both same-named originals.
                Installer.TestClientRunning = root => false;
                saved = Installer.Apply(target, files);
            }
            finally { Installer.TestClientRunning = null; }
            foreach (var entry in originals)
            {
                bool moved = entry.Key == old || entry.Key == duplicate || entry.Key == prior;
                string path = moved ? Path.Combine(saved, entry.Key.Substring(target.Length + 1)) : entry.Key;
                Check((!moved || !File.Exists(entry.Key)) && File.ReadAllBytes(path).SequenceEqual(entry.Value),
                      "Lost original or unrelated file: " + entry.Key);
            }
            Check(files.All(p => File.ReadAllBytes(Path.Combine(target, p.Key.file)).SequenceEqual(File.ReadAllBytes(p.Value))),
                  "Retry did not install the verified files");
        }

        static void InstallNowChecks(string work, string game)
        {
            var client = Path.Combine(work, "install-now");
            var mods = Directory.CreateDirectory(Path.Combine(client, "mods")).FullName;
            var target = Path.Combine(mods, game);
            var backups = Path.Combine(client, "EnchantressII_Backups");
            File.WriteAllText(Path.Combine(client, "version.xml"),
                $"<version.xml><version>v.{game} #1018</version><meta><realm>EU</realm></meta></version.xml>");
            try
            {
                Installer.TestClientRunning = root =>
                {
                    Check(string.Equals(root, client, StringComparison.OrdinalIgnoreCase), "Wrong client checked");
                    return true;
                };
                Reject<Installer.ClientRunningException>(() => Installer.EnsureTarget(client, game),
                    "Created a game folder without explicit consent");
                Check(!Directory.Exists(target), "Deferred install created a folder");
                Reject<InvalidOperationException>(() => Installer.EnsureTargetNow(client, game + ".0"),
                    "Immediate install bypassed game version validation");
                Check(Installer.EnsureTargetNow(client, game) == target && Directory.Exists(target),
                    "Explicit immediate install failed to create target");

                var files = new Dictionary<Item, string>();
                foreach (var name in new[] { "One", "Two" })
                {
                    var item = new Item { id = "test." + name, version = "2.0", file = name + "_2.0.wotmod" };
                    var source = Path.Combine(work, item.file);
                    Fixture(Path.Combine(target, name + "_1.0.wotmod"), item.id, "1.0");
                    Fixture(source, item.id, item.version);
                    Fingerprint(item, source);
                    files.Add(item, source);
                }
                var originals = Directory.GetFiles(target).ToDictionary(path => path, File.ReadAllBytes);
                void Unchanged()
                {
                    Check(Directory.GetFiles(mods, "*", SearchOption.AllDirectories).Length == originals.Count &&
                          originals.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),
                          "Refused immediate installation changed originals");
                    Check(!Directory.Exists(backups) ||
                          (!Directory.EnumerateFiles(backups, "*", SearchOption.AllDirectories).Any() &&
                           !Directory.EnumerateDirectories(backups, "*.pending").Any()),
                          "Refused immediate installation left staged files or backups");
                }
                Reject<Installer.ClientRunningException>(() => Installer.Apply(target, files),
                    "Immediate folder creation disabled normal deferral");
                Unchanged();

                // Allow inspection, but prevent moving a file still held by the simulated client.
                using (var held = File.Open(Path.Combine(target, "Two_1.0.wotmod"), FileMode.Open,
                                            FileAccess.Read, FileShare.Read))
                    Reject<IOException>(() => Installer.ApplyNow(target, files), "Replaced a locked package");
                Unchanged();
                Reject<Installer.ClientRunningException>(() => Installer.Apply(target, files),
                    "Explicit immediate install bypass leaked into a later request");
                Unchanged();

                var saved = Installer.ApplyNow(target, files);
                Check(Directory.GetParent(saved).FullName == backups && originals.All(p => !File.Exists(p.Key) &&
                      File.ReadAllBytes(Path.Combine(saved, Path.GetFileName(p.Key))).SequenceEqual(p.Value)),
                      "Immediate install did not back up both originals");
                Check(files.All(p => File.ReadAllBytes(Path.Combine(target, p.Key.file))
                      .SequenceEqual(File.ReadAllBytes(p.Value))), "Immediate install failed with a running client");
            }
            finally { Installer.TestClientRunning = null; }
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
                InstallSafetyChecks(work, catalog.game);
                Console.WriteLine("OK  Failed staging, metadata, concurrent install, client launch, rollback, retry and nested backups");
                InstallNowChecks(work, catalog.game);
                Console.WriteLine("OK  Running client, explicit immediate install, locked file rollback and backups");
                DiscoveryChecks(work, catalog);
                Console.WriteLine("OK  Shared discovery history, new installer and exact 24-hour expiry");
                var mods = catalog.items.Where(i => !i.camo).OrderBy(i => i.size).ToArray();
                var feed = new Feed(catalog, Path.Combine(work, "cache"), testEndpoint: endpoint.AbsoluteUri);
                Check(feed.Check(None).Count == 0, "Unexpected updates");
                UpdateChecks(catalog, mods[0], endpoint.AbsoluteUri, work);
                Console.WriteLine("OK  Catalog, update, SHA-256 rejection, retry and cache");

                var selected = new Dictionary<Item, string>();
                foreach (var item in catalog.items.Where(i => full || i == mods[0] || i == mods[1] ||
                                                              i.IsObject || i.key == "TankMan"))
                    selected.Add(item, Download(feed, item));
                InstallationChecks(work, catalog, mods[0], mods[1], selected);
                Console.WriteLine("OK  Install, backup, rollback, version scan, preservation of unrelated files");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
