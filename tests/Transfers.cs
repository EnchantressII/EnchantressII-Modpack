using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pack
{
    // tests/transfers.py supplies non-executable fixtures, the cache root and a loopback server.
    internal static class Transfers
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        static void Rejected(string scenario, Action fetch)
        {
            try { fetch(); }
            catch (Exception ex)
            {
                var response = (ex as WebException)?.Response as HttpWebResponse;
                bool outage = response?.StatusCode == HttpStatusCode.ServiceUnavailable;
                response?.Close();
                if (scenario == "Before" || scenario == "Queued")
                    Check(ex is OperationCanceledException, "Expected cancellation before HTTP");
                else if (scenario == "Cancel")
                    Check(ex is OperationCanceledException || ex is WebException ||
                          ex is IOException || ex is ObjectDisposedException, "Unexpected cancellation failure: " + ex);
                else if (scenario == "Disconnect")
                    Check(ex is IOException || ex is WebException || ex is InvalidDataException,
                          "Unexpected disconnect failure: " + ex);
                else if (scenario == "Unavailable")
                    Check(outage, "Expected HTTP 503: " + ex);
                else
                    Check(ex is InvalidDataException, "Unexpected integrity failure: " + ex);
                return;
            }
            throw new InvalidOperationException("Failed transfer returned a usable path: " + scenario);
        }

        static void Retry(Feed feed, Item item, string cache)
        {
            long progress = 0;
            var path = feed.Fetch(item, CancellationToken.None, bytes =>
            {
                Check(bytes >= progress && bytes <= item.size, "Wrong progress for " + item.key);
                progress = bytes;
            });
            Check(path == Path.Combine(cache, item.sha256 + ".pkg") && progress == item.size,
                  "Retry did not complete: " + item.key);
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create())
                Check(stream.Length == item.size &&
                      BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == item.sha256,
                      "Bad cached package: " + item.key);
            Check(feed.Fetch(item, CancellationToken.None, _ => { }) == path, "Cache miss: " + item.key);
            Check(!Directory.EnumerateFiles(cache, "*.part").Any(), "Partial files after retry");
        }

        static void Concurrent(Feed feed, Item same, Item queued, string cache)
        {
            // Hold both HTTP transfers after their first MiB. This makes queued cancellation
            // and the race to commit an identical package independent of network timing.
            using (var ready = new CountdownEvent(2))
            using (var resume = new ManualResetEventSlim())
            {
                string Download()
                {
                    bool paused = false;
                    return feed.Fetch(same, CancellationToken.None, bytes =>
                    {
                        if (paused || bytes >= same.size) return;
                        paused = true;
                        ready.Signal();
                        Check(resume.Wait(TimeSpan.FromSeconds(15)), "Stalled concurrent download");
                    });
                }
                var downloads = Enumerable.Range(0, 2).Select(_ => Task.Factory.StartNew(Download,
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
                try
                {
                    Check(ready.Wait(TimeSpan.FromSeconds(10)), "Both download slots did not become active");
                    using (var cancellation = new CancellationTokenSource())
                    {
                        cancellation.CancelAfter(100);
                        Rejected("Queued", () => feed.Fetch(queued, cancellation.Token, _ => { }));
                    }
                    var partials = Directory.GetFiles(cache, "*.part");
                    Check(partials.Length == 2 && partials.All(p => Path.GetFileName(p).StartsWith(same.sha256)) &&
                          !File.Exists(Path.Combine(cache, same.sha256 + ".pkg")) &&
                          !File.Exists(Path.Combine(cache, queued.sha256 + ".pkg")),
                          "A queued or incomplete package was committed");
                }
                finally
                {
                    resume.Set();
                    Task.WaitAll(downloads);
                }
                Check(downloads[0].Result == downloads[1].Result && !Directory.EnumerateFiles(cache, "*.part").Any(),
                      "Concurrent transfers did not converge on one completed file");
            }
            Retry(feed, same, cache);
            Retry(feed, queued, cache);
            Console.WriteLine("OK  Two concurrent downloads, cancelled queue and successful retry");
        }

        public static int Main(string[] args)
        {
            try
            {
                Check(args.Length == 1 && Regex.IsMatch(args[0], @"\Ahttp://127\.0\.0\.1:[0-9]{1,5}/\z"),
                      "Expected the loopback mirror from tests/transfers.py");
                string work = Environment.CurrentDirectory;
                string cache = Path.Combine(work, "cache");
                Check(File.Exists(Path.Combine(work, "isolated-test")) && !Directory.Exists(cache),
                      "Expected an isolated directory and no existing cache");
                Catalog catalog;
                using (var stream = File.OpenRead(Path.Combine(work, "fixtures", "catalog.json")))
                    catalog = Catalog.Read(stream);
                Check(catalog.repo == "fixture/transfers" && catalog.tag == "v1.0.0", "Expected a synthetic catalog");
                var feed = new Feed(catalog, cache, testEndpoint: args[0]);
                var items = feed.Sync(catalog.game, CancellationToken.None).ToDictionary(i => i.title);
                foreach (string scenario in new[] { "Before", "Cancel", "Disconnect", "Unavailable",
                                                    "Empty", "Short", "Long", "Corrupt" })
                {
                    var item = items[scenario];
                    using (var cancel = new CancellationTokenSource())
                    {
                        if (scenario == "Before") cancel.Cancel();
                        bool interrupted = false;
                        Rejected(scenario, () => feed.Fetch(item, cancel.Token, bytes =>
                        {
                            if (scenario != "Cancel" || bytes <= 0 || bytes >= item.size) return;
                            interrupted = true;
                            cancel.Cancel();
                        }));
                        Check(scenario != "Cancel" || interrupted, "Cancellation was not exercised mid-transfer");
                    }
                    Check(!File.Exists(Path.Combine(cache, item.sha256 + ".pkg")) &&
                          (!Directory.Exists(cache) || !Directory.EnumerateFiles(cache, "*.part").Any()),
                          "Failed transfer left a complete or partial cache entry: " + scenario);
                    Retry(feed, item, cache);
                    Console.WriteLine("OK  " + scenario + " rejected, cleaned up and retried");
                }
                Concurrent(feed, items["Concurrent"], items["Queued"], cache);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
