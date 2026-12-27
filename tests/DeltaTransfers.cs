using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace Pack
{
    internal static class DeltaTransfers
    {
        static void Check(bool ok, string error)
        {
            if (!ok) throw new Exception(error);
        }

        static void CheckPreviousInstaller(string directory, Catalog latest, List<Item> updates)
        {
            // Read only the pinned public EXE's in-memory catalog and comparison methods.
            // This must not run its entry point or download any files.
            var bytes = File.ReadAllBytes(Path.Combine(directory, "EnchantressII_v1.3.8.exe"));
            using (var hash = SHA256.Create())
                Check(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "") ==
                    "7389B396F17F3C9F982A846ED54E6D5A234F01249434F06EDEB459578FC0F511", "Wrong 1.3.8 fixture");
            var legacy = Assembly.Load(bytes);
            var catalog = legacy.GetType("Pack.Catalog", true);
            var feed = legacy.GetType("Pack.Feed", true);
            var embedded = catalog.GetMethod("BuiltIn").Invoke(null, null);
            object remote;
            using (var input = File.OpenRead("latest.json"))
                remote = catalog.GetMethod("Read", new[] { typeof(Stream) }).Invoke(null, new object[] { input });
            var local = Environment.CurrentDirectory;
            var source = feed.GetConstructors().Single().Invoke(new object[] { embedded, local, local, null });
            Check((bool)feed.GetMethod("NewInstaller", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(source, new object[] { latest.tag }), "1.3.8 did not offer the new installer");
            var rows = (System.Collections.IEnumerable)catalog.GetMethod("Updates").Invoke(embedded, new[] { remote });
            var expected = updates.ToDictionary(i => i.id);
            foreach (var row in rows)
            {
                var type = row.GetType();
                var id = (string)type.GetField("id").GetValue(row);
                var current = expected[id];
                Check((string)type.GetProperty("DownloadFile").GetValue(row) == current.DownloadFile &&
                      (string)type.GetProperty("DownloadRelease").GetValue(row) == current.DownloadRelease &&
                      (long)type.GetProperty("DownloadSize").GetValue(row) == current.DownloadSize &&
                      (string)type.GetField("sha256").GetValue(row) == current.sha256,
                      "Wrong legacy download for " + id);
                expected.Remove(id);
            }
            Check(expected.Count == 0, "Missing legacy updates");
            Console.WriteLine("OK  Original 1.3.8 EXE recognizes 1.3.9 and all full package transports");
        }

        static int Main(string[] args)
        {
            try
            {
                string mode = args[1];
                Check(File.Exists("isolated-test") && new Uri(args[0]).Host == "127.0.0.1",
                      "Run through tests/delta.py only.");
                var home = Environment.CurrentDirectory;
                var root = Path.Combine(home, "Client");
                Installer.TestClientRunning = requested => {
                    Check(Path.GetFullPath(requested) == root, "Unexpected test client");
                    return false;
                };
                Catalog previous;
                using (var stream = File.OpenRead("previous.json")) previous = Catalog.Read(stream);
                var feed = new Feed(previous, Path.Combine(home, "cache"), testEndpoint: args[0]);
                using var cancel = new CancellationTokenSource();
                if (mode == "auto" || mode == "migrate")
                {
                    var worker = new AutoUpdate(home, previous, feed, true);
                    worker.Enable(root);
                    if (mode == "migrate")
                        File.Copy("next-version.xml", Path.Combine(root, "version.xml"), true);
                    Check(worker.Run(cancel.Token) == 1, "Background patch not installed");
                    return 0;
                }
                var latest = feed.Latest(cancel.Token);
                bool upgrade = latest.tag != previous.tag;
                Check(feed.NewInstaller(latest.tag) == upgrade, "Wrong installer update decision");
                var updates = previous.Updates(latest);
                Check(updates.Count > 0, "No updates found");
                if (mode == "verify" && upgrade)
                {
                    // Use the actual target build's embedded catalog to select the patch.
                    var current = Catalog.BuiltIn();
                    feed = new Feed(current, Path.Combine(home, "cache"), testEndpoint: args[0]);
                    Check(current.tag == latest.tag && !feed.NewInstaller(latest.tag), "Unexpected second installer update");
                    var ids = new HashSet<string>(updates.Select(i => i.id));
                    updates = current.Resolve(latest, latest.game).Where(i => ids.Contains(i.id)).ToList();
                    Check(updates.Count == ids.Count, "Missing package in the target release");
                    if (previous.tag == "v1.3.8" && latest.tag == "v1.3.9")
                        CheckPreviousInstaller(args[2], latest, updates);
                }
                var sources = new Dictionary<string, Installer.Removal>();
                var directory = mode == "verify" ? args[2] : Installer.ValidateRoot(root, previous.game);
                Installer.Scan(directory, updates, removable: sources);
                foreach (var item in updates)
                {
                    sources.TryGetValue(item.id, out var source);
                    bool fallback = false;
                    long progress = 0;
                    string result;
                    try
                    {
                        result = feed.Fetch(item, cancel.Token, bytes => {
                            Check(bytes >= progress && bytes <= item.DownloadSize, "Invalid progress");
                            progress = bytes;
                            if (mode == "cancel") cancel.Cancel();
                        }, source, () => {
                            fallback = true;
                            progress = 0;
                        });
                    }
                    catch (OperationCanceledException) when (mode == "cancel") { return 0; }
                    catch (InvalidDataException) when (mode == "broken") { return 0; }
                    bool patched = mode == "verify" || mode == "manual";
                    Check(mode != "cancel" && mode != "broken", "Unexpected transfer success");
                    Check(fallback == (mode == "fallback"), "Wrong fallback behavior");
                    Check(progress == (patched ? item.delta.size : item.DownloadSize), "Wrong transfer size");
                    Check(feed.Fetch(item, cancel.Token, _ => { }, source) == result, "Cache miss");
                    if (mode == "verify")
                    {
                        // The supplied package folder is read-only. Validate one patch at a time.
                        File.Delete(result);
                        continue;
                    }
                    Installer.Apply(directory, new Dictionary<Item,string> { [item] = result });
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
