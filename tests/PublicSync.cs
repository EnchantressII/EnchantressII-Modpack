using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Pack
{
    // Explicit, post-release test. No mirrors, profile, scheduled tasks or real client.
    internal static class PublicSync
    {
        static DirectoryInfo IsolatedFolder(string path)
        {
            if (!Path.IsPathRooted(path) || Path.GetPathRoot(path).Length != 3)
                throw new ArgumentException("Expected a local absolute path to an empty temporary folder");
            var work = new DirectoryInfo(path);
            if (!work.Exists || work.Parent == null)
                throw new ArgumentException("Create a new temporary directory before running PublicSync");
            for (var dir = work; dir != null; dir = dir.Parent)
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Temporary path contains a link");
            if (work.EnumerateFileSystemInfos().Any())
                throw new IOException("Use an empty temporary directory for each run");
            return work;
        }

        static bool Transient(Exception error)
        {
            if (error is WebException web)
            {
                if (web.Response is HttpWebResponse response)
                {
                    int code = (int)response.StatusCode;
                    return code == 408 || code == 429 || (code >= 500 && code < 600);
                }
                switch (web.Status)
                {
                    case WebExceptionStatus.Timeout:
                    case WebExceptionStatus.NameResolutionFailure:
                    case WebExceptionStatus.ConnectFailure:
                    case WebExceptionStatus.ReceiveFailure:
                    case WebExceptionStatus.SendFailure:
                    case WebExceptionStatus.ConnectionClosed:
                    case WebExceptionStatus.KeepAliveFailure:
                    case WebExceptionStatus.PipelineFailure:
                        return true;
                }
            }
            return error is SocketException || (error is IOException && error.InnerException != null &&
                                                Transient(error.InnerException));
        }

        static T Retry<T>(string name, Func<T> request)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return request(); }
                catch (Exception ex)
                {
                    bool retry = attempt < 3 && Transient(ex);
                    (ex as WebException)?.Response?.Close();
                    if (!retry) throw new IOException("Failed to retrieve " + name + " — " + ex.Message, ex);
                    Console.WriteLine($"Retry {attempt + 1}/3  {name}");
                    Thread.Sleep(TimeSpan.FromSeconds(attempt * 3));
                }
            }
        }

        public static int Main(string[] args)
        {
            try
            {
                bool sample = args.Length == 2 && args[1] == "--sample";
                if (args.Length != 1 && !sample)
                    throw new ArgumentException("Usage: PublicSync.exe <empty-temporary-directory> [--sample]");
                var work = IsolatedFolder(args[0]);
                var catalog = Catalog.BuiltIn();
                if (typeof(PublicSync).Assembly.GetManifestResourceNames()
                    .Any(n => n.EndsWith(".wotmod", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("This test must be built without embedded packages");

                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                var token = CancellationToken.None;
                var feed = new Feed(catalog, Path.Combine(work.FullName, "cache"));
                var latest = Retry("catalog.json", () => feed.Latest(token));
                var expected = catalog.items.ToDictionary(i => i.id);
                if (latest.tag != catalog.tag || latest.items.Length != expected.Count)
                    throw new InvalidDataException($"Expected {catalog.tag} ({expected.Count}), got {latest.tag} ({latest.items.Length})");
                var remote = catalog.Resolve(latest, catalog.game);
                if (remote.Count != expected.Count ||
                    remote.Select(i => i.sha256).Distinct().Count() != expected.Count)
                    throw new InvalidDataException("Expected a distinct download for every package");
                foreach (var item in remote)
                    if (!expected.TryGetValue(item.id, out var local) || item.Release != catalog.tag ||
                        item.file != local.file || item.version != local.version ||
                        item.sha256 != local.sha256 || item.size != local.size)
                        throw new InvalidDataException("Catalog mismatch for " + item.id);

                var selected = sample ? new[] {
                    remote.Where(i => !i.camo && !i.IsObject).OrderBy(i => i.size).First(),
                    remote.Where(i => i.camo).OrderBy(i => i.size).First(),
                    remote.Single(i => i.key == "__EnchantressII_DOOM_Collection" && i.IsObject)
                } : remote.ToArray();
                long total = selected.Sum(i => i.size);
                Console.WriteLine($"OK  Anonymous catalog {catalog.repo} {catalog.tag}, EU {catalog.game}, {remote.Count} packages");
                if (feed.NewInstaller(latest.tag)) throw new InvalidDataException("Self-update to the same version");
                var simulated = Catalog.BuiltIn();
                simulated.tag = "v1.0.1";
                var older = new Feed(simulated, Path.Combine(work.FullName, "cache"));
                if (!older.NewInstaller(latest.tag)) throw new InvalidDataException("Missing installer update");
                var saved = Retry("EnchantressII.exe", () =>
                    older.FetchInstaller(latest.tag, Path.Combine(work.FullName, "installer"), token));
                Console.WriteLine($"OK  Simulated older version, anonymous verified EXE {latest.tag}, {new FileInfo(saved).Length} bytes, no launch");
                Console.WriteLine($"Downloading {selected.Length} packages, {total} bytes");
                var files = new ConcurrentDictionary<Item, string>();
                Parallel.ForEach(selected.OrderByDescending(i => i.size),
                    new ParallelOptions { MaxDegreeOfParallelism = 2 }, item =>
                {
                    files[item] = Retry(item.file, () => feed.Fetch(item, token, _ => { }));
                    Console.WriteLine($"OK  SHA-256 {files.Count}/{selected.Length}  {item.file}");
                });

                var client = Path.Combine(work.FullName, "Client");
                if (Directory.Exists(client)) throw new IOException("Unexpected existing client folder");
                Directory.CreateDirectory(Path.Combine(client, "mods"));
                using (var xml = new StreamWriter(File.Open(Path.Combine(client, "version.xml"), FileMode.CreateNew)))
                    xml.Write($"<version.xml><version>v.{catalog.game} #1018</version><meta><realm>EU</realm></meta></version.xml>");
                var target = Installer.EnsureTarget(client, catalog.game);
                Installer.Apply(target, new Dictionary<Item, string>(files));
                var installed = Installer.Scan(target, catalog.items);
                if (installed.Count != selected.Length || Directory.EnumerateFiles(target).Count() != selected.Length ||
                    selected.Any(i => !installed.TryGetValue(i.id, out var version) || version != i.version ||
                                      !File.Exists(Path.Combine(target, i.file))))
                    throw new InvalidDataException("Installed filenames, IDs or versions differ from the requested set");
                Console.WriteLine($"OK  {installed.Count} packages ({total} bytes) downloaded anonymously, installed and scanned");
                return 0;
            }
            catch (Exception ex)
            {
                if (ex is AggregateException aggregate)
                    foreach (var error in aggregate.Flatten().InnerExceptions) Console.Error.WriteLine(error.Message);
                else Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
