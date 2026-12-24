using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace Pack
{
    // One process per poll, so a 304 must work across separate scheduled executions.
    internal static class CatalogCacheTests
    {
        public static int Main(string[] args)
        {
            try
            {
                var home = AppDomain.CurrentDomain.BaseDirectory;
                if (args.Length != 2 || !File.Exists(Path.Combine(home, "isolated-test")) ||
                    !Uri.TryCreate(args[0], UriKind.Absolute, out var uri) ||
                    uri.Scheme != "http" || uri.Host != "127.0.0.1")
                    throw new InvalidOperationException("Run through tests/catalog_cache.py");
                var catalog = Catalog.BuiltIn();
                var feed = new Feed(catalog, Path.Combine(home, "cache"), testEndpoint: args[0]);
                if (args[1] == "presentation")
                {
                    var item = catalog.items.Single(i => i.key == "Enchantress_Settings");
                    string original = item.sha256;
                    feed.RestorePresentation();
                    if (item.description != "Offline Shift" || item.gifSha256 != new string('b', 64) ||
                        item.sha256 != original) throw new InvalidDataException("Incorrect offline preview metadata");
                    return 0;
                }
                Catalog latest;
                try { latest = feed.Latest(CancellationToken.None); }
                catch (WebException) when (args[1] == "offline") { return 0; }
                catch (InvalidDataException) when (args[1] == "invalid") { return 0; }
                if (latest.tag != args[1] || latest.repo != catalog.repo ||
                    !catalog.Resolve(latest, catalog.game).Select(i => i.id)
                        .SequenceEqual(catalog.items.Select(i => i.id)))
                    throw new InvalidDataException("Stale, incomplete, or unexpected catalog: " + latest.tag);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
