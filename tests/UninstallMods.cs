#if !ISOLATED_TESTS
#error Run only in an isolated test build
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;

namespace Pack
{
    internal static class CheckUninstallMods
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateHardLink(string link,string source,IntPtr security);
        const string Game = "2.4.2.2", Id = "enchantressii.test.uninstall", Key = "EnchantressII_TestUninstall";
        const string Current = "1.10.0", Previous = "1.9.9", Future = "1.11.0";
        static string Name(string version) => Key + "_" + version + ".wotmod";

        static void Check(bool success, string message)
        {
            if (!success) throw new Exception(message);
        }

        static void Package(string path, string version, string id = Id, bool duplicateMeta = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var file = File.Open(path, FileMode.CreateNew);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            void Metadata()
            {
                using var xml = new StreamWriter(zip.CreateEntry("meta.xml").Open());
                xml.Write($"<root><id>{id}</id><version>{version}</version></root>");
            }
            Metadata();
            if (duplicateMeta) Metadata();
        }

        public static void Run()
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "eii-test-uninstall-mods-" + Guid.NewGuid().ToString("N"))).FullName;
            var previousCheck = Installer.TestClientRunning;
            var previousId = Installer.TestClientId;
            try
            {
                int checks = 0, startsAt = int.MaxValue;
                Installer.TestClientId = null;
                Installer.TestClientRunning = path => {
                    Check(string.Equals(Path.GetFullPath(path), root, StringComparison.OrdinalIgnoreCase),
                          "Unexpected client path in full uninstall");
                    return ++checks >= startsAt;
                };
                File.WriteAllText(Path.Combine(root, "version.xml"),
                    $"<version.xml><version>{Game}</version><meta><realm>EU</realm></meta></version.xml>");
                var known = new[] { new Item { key = Key, id = Id, version = Current, file = Name(Current) } };
                var expected = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                string Add(string folder, string version, bool backup = false)
                {
                    string path = Path.Combine(folder, Name(version));
                    Package(path, version);
                    expected.Add(path, backup);
                    return path;
                }
                var mods = Path.Combine(root, "mods");
                var active = Path.Combine(mods, Game);
                var backups = Path.Combine(root, "EnchantressII_Backups");
                Add(active, Current);
                Add(Path.Combine(active, "nested"), Future);
                Add(Path.Combine(mods, "2.4.1.1", "subfolder"), Previous);
                Add(Path.Combine(mods, "2.4.3.0"), Future);
                var legacy=Add(Path.Combine(mods, "_backup", Game), Previous, true);
                string outside=Path.Combine(root,"other.wotmod");
                Check(CreateHardLink(outside,legacy,IntPtr.Zero), "Hard link setup failed");
                const string style="__EnchantressII_Camouflage_Agate_1.0.0.wotmod";
                string archive=Path.Combine(mods,"_backup",style);
                using (var file=File.Create(archive))
                using (var zip=new ZipArchive(file,ZipArchiveMode.Create))
                {
                    zip.CreateEntry("res/scripts/client/gui/mods/mod_enchantressii_camo_agate.pyc",CompressionLevel.NoCompression);
                    zip.CreateEntry("res/gui/flash/EnchantressII_Agate.swf",CompressionLevel.NoCompression);
                }
                known=known.Append(new Item { key="Agate",file=style,id="enchantressii.camouflage.agate",camo=true,version="1.0.0" }).ToArray();
                expected.Add(archive,true);
                Add(Path.Combine(backups, "20261223-001122-123456abcdef"), Current, true);

                // Neither a matching filename nor a familiar publisher prefix proves ownership.
                Package(Path.Combine(active, "foreign", Name(Current)), Current, "other.publisher");
                Package(Path.Combine(active, "unknown", Name(Previous)), Previous, Id + ".unknown");
                Package(Path.Combine(active, "wrong-version", Name(Current)), Previous);
                Package(Path.Combine(active, "duplicate-meta", Name(Current)), Current, duplicateMeta: true);
                Package(Path.Combine(active, "renamed.wotmod"), Current);
                Package(Path.Combine(root, "personal", Name(Current)), Current);
                File.WriteAllText(Path.Combine(active, Name(Previous)), "not a ZIP archive");
                File.WriteAllText(Path.Combine(active, "settings.json"), "{}");

                Dictionary<string, byte[]> Snapshot() => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .ToDictionary(path => path, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
                void Verify(Dictionary<string, byte[]> files, string context)
                {
                    var actual = Snapshot();
                    foreach (var pair in files)
                        Check(actual.TryGetValue(pair.Key, out var bytes) && bytes.SequenceEqual(pair.Value),
                              context + ": missing or modified " + pair.Key);
                    Check(files.Count == actual.Count, context + ": unexpected files or backups");
                }
                Installer.OldPackage[] Scan()
                {
                    var plan = Installer.FindForUninstall(root, known);
                    var paths = new HashSet<string>(plan.Select(p => p.File), StringComparer.OrdinalIgnoreCase);
                    Check(paths.Count == plan.Length && paths.SetEquals(expected.Keys) &&
                          plan.All(p => p.Backup == expected[p.File]),
                          "Unexpected uninstall plan: " + string.Join(", ", plan.Select(p => p.File)));
                    return plan;
                }
                void Refuse(Installer.OldPackage[] pending, string reason, int start = int.MaxValue)
                {
                    var snapshot = Snapshot();
                    checks = 0;
                    startsAt = start;
                    try { Installer.DeleteForUninstall(root, known, pending); }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is IOException)
                    {
                        if (start != int.MaxValue) Check(checks >= start, "Missed client check: " + reason);
                        Verify(snapshot, reason);
                        return;
                    }
                    finally { startsAt = int.MaxValue; }
                    throw new Exception("Unsafe full uninstall accepted: " + reason);
                }

                var initial = Snapshot();
                var requested = Scan();
                Verify(initial, "Inventory must be read-only");
                Refuse(requested, "Client already running", 1);
                Refuse(requested, "Client restarted during removal", 2);
                string extra = Add(Path.Combine(active, "added-later"), Current);
                Refuse(requested, "Package added after confirmation");
                requested = Scan();
                File.Delete(extra);
                Package(extra, Current, "other.publisher");
                expected.Remove(extra);
                Refuse(requested, "Confirmed package replaced by an unrelated mod");

                requested = Scan();
                var remaining = Snapshot();
                foreach (string path in expected.Keys) remaining.Remove(path);
                Installer.DeleteForUninstall(root, known, requested);
                Verify(remaining, "Full uninstall");
                expected.Clear();
                Scan();
                Verify(remaining, "Second scan after full uninstall");
                Console.WriteLine("OK  Full mod uninstall across patches and backups, stale plans, client restart and unrelated files");
            }
            finally
            {
                Installer.TestClientRunning = previousCheck;
                Installer.TestClientId = previousId;
                Directory.Delete(root, true);
            }
        }
    }
}
