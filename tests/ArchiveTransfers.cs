using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    // tests/archive_transfers.py owns the synthetic archives and loopback routes.
    internal static class ArchiveTransfers
    {
        static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }

        static Catalog Read(string path)
        {
            using (var stream = File.OpenRead(path)) return Catalog.Read(stream);
        }

        static void Reject(Feed feed, Item item, string scenario)
        {
            using (var cancel = new CancellationTokenSource())
            {
                bool cancelling = scenario == "CancelTransfer" || scenario == "CancelExtraction";
                try
                {
                    feed.Fetch(item, cancel.Token, bytes =>
                    {
                        Check(bytes >= 0 && bytes <= item.DownloadSize, "Invalid progress in " + scenario);
                        if ((scenario == "CancelTransfer" && bytes > 0 && bytes < item.DownloadSize) ||
                            (scenario == "CancelExtraction" && bytes == item.DownloadSize))
                            cancel.Cancel();
                    });
                }
                catch (Exception ex)
                {
                    var response = (ex as WebException)?.Response as HttpWebResponse;
                    bool unavailable = response?.StatusCode == HttpStatusCode.ServiceUnavailable;
                    response?.Close();
                    if (cancelling)
                        Check(cancel.IsCancellationRequested && (ex is OperationCanceledException ||
                              ex is WebException || ex is IOException || ex is ObjectDisposedException),
                              "Cancellation was not exercised in " + scenario + ": " + ex);
                    else if (scenario == "Unavailable")
                        Check(unavailable, "Expected HTTP 503: " + ex);
                    else
                        Check(ex is InvalidDataException, "Unexpected failure in " + scenario + ": " + ex);
                    return;
                }
                throw new InvalidOperationException("Accepted a bad transfer: " + scenario);
            }
        }

        public static int Main(string[] args)
        {
            try
            {
                Check(args.Length == 1 && Regex.IsMatch(args[0], @"\Ahttp://127\.0\.0\.1:[0-9]{1,5}/\z"),
                      "Expected a loopback mirror");
                string cache = Path.Combine(Environment.CurrentDirectory, "cache");
                Check(File.Exists("isolated-test") && !Directory.Exists(cache), "Expected an isolated directory");
                var previous = Read("legacy.json");
                var raw = previous.items.Single();
                Check(previous.repo == "fixture/zip" && raw.archive == null && raw.DownloadSize == raw.size,
                      "Invalid legacy fixture");
                var invalid = Directory.GetFiles("rejected", "*.json");
                Check(invalid.Length > 0, "Missing invalid catalog tests");
                foreach (var path in invalid)
                {
                    try { Read(path); }
                    catch (InvalidDataException) { continue; }
                    throw new InvalidOperationException("Accepted invalid archive metadata: " + path);
                }
                Console.WriteLine("OK  {0} invalid archive descriptors rejected", invalid.Length);

                var cases = Directory.GetFiles("faults", "*.json");
                foreach (var path in cases)
                {
                    string scenario = Path.GetFileNameWithoutExtension(path);
                    var item = previous.Resolve(Read(path), previous.game).Single();
                    Check(item.DownloadSize == item.archive.size && item.DownloadSize < item.size,
                          "Expected compressed progress in " + scenario);
                    Reject(new Feed(previous, cache, testEndpoint: args[0] + scenario + "/"), item, scenario);
                    Check(!Directory.Exists(cache) || !Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories).Any(),
                          "ZIP, partial file or cache entry survived " + scenario);
                    Check(File.ReadAllText(raw.file) == "untouched", "ZIP wrote outside cache in " + scenario);
                }
                Console.WriteLine("OK  {0} failed ZIP transfers cleaned up with no package committed", cases.Length);

                var current = Read("valid.json");
                var selected = previous.Resolve(current, previous.game).Single();
                Check(previous.Updates(current).Count == 0, "Repackaging alone caused a mod update");
                var feed = new Feed(previous, cache, testEndpoint: args[0] + "Valid/");
                var expected = Path.Combine(cache, raw.sha256 + ".pkg");
                var none = CancellationToken.None;
                void Fetch(Item item)
                {
                    long progress = 0;
                    string result = feed.Fetch(item, none, bytes =>
                    {
                        Check(bytes >= progress && bytes <= item.DownloadSize, "Invalid byte progress");
                        progress = bytes;
                    });
                    Check(progress == item.DownloadSize && result == expected, "Wrong final size or path");
                    Check(Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories).Single() == expected,
                          "Archive or partial file survived extraction");
                    using (var stream = File.OpenRead(result))
                    using (var hash = SHA256.Create())
                        Check(stream.Length == raw.size && BitConverter.ToString(hash.ComputeHash(stream))
                              .Replace("-", "").ToLowerInvariant() == raw.sha256, "Wrong extracted content");
                }
                Fetch(selected);
                Fetch(selected);
                Fetch(raw); // A verified cache entry is reusable by both transport formats.
                File.WriteAllText(expected, "damaged");
                Fetch(selected);
                Console.WriteLine("OK  Verified ZIP, extracted SHA-256, progress, cache reuse and repair");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
