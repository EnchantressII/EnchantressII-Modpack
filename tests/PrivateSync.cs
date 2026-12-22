using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    internal static class PrivateSync
    {
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length != 1 || !Regex.IsMatch(args[0], @"\Ahttp://127\.0\.0\.1:[0-9]+/(?:[0-9a-f]{48}/)?\z"))
                    throw new ArgumentException("Expected a loopback URL");
                var work = new DirectoryInfo(Environment.CurrentDirectory);
                var marker = Path.Combine(work.FullName, "isolated-test");
                if (!File.Exists(marker) || File.GetAttributes(marker).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidOperationException("Missing isolated-test marker in working directory");
                for (var dir = work; dir != null; dir = dir.Parent)
                    if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new InvalidOperationException("Test path contains a link");
                if (work.EnumerateFileSystemInfos().Any(f => f.Name.Equals("Client", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Equals("cache", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Use a fresh directory without Client or cache");

                var catalog = Catalog.BuiltIn();
                var expected = catalog.items.ToDictionary(i => i.id);
                var feed = new Feed(catalog, Path.Combine(work.FullName, "cache"), testEndpoint: args[0]);
                var remote = feed.Sync(catalog.game, CancellationToken.None);
                if (remote.Count != expected.Count || remote.Select(i => i.id).Distinct().Count() != expected.Count)
                    throw new InvalidDataException("Expected the complete release catalog");
                foreach (var item in remote)
                {
                    if (!expected.TryGetValue(item.id, out var local) || item.Release != catalog.tag ||
                        item.PackageRelease != local.PackageRelease || item.DownloadRelease != local.DownloadRelease ||
                        item.DownloadFile != local.DownloadFile || item.DownloadSize != local.DownloadSize ||
                        item.archive?.sha256 != local.archive?.sha256 ||
                        item.file != local.file || item.version != local.version ||
                        item.sha256 != local.sha256 || item.size != local.size)
                        throw new InvalidDataException("Catalog mismatch for " + item.id);
                }
                Console.WriteLine($"OK  Catalog {catalog.tag}, WoT EU {catalog.game}, {remote.Count} packages");
                var files = new Dictionary<Item, string>();
                foreach (var item in remote)
                    files.Add(item, feed.Fetch(item, CancellationToken.None, _ => { }));
                Console.WriteLine($"OK  HTTP downloads verified, {remote.Sum(i => i.DownloadSize)} bytes");

                var client = Path.Combine(work.FullName, "Client");
                if (Directory.Exists(client)) throw new IOException("Client already exists");
                Directory.CreateDirectory(Path.Combine(client, "mods"));
                using (var xml = new StreamWriter(File.Open(Path.Combine(client, "version.xml"), FileMode.CreateNew)))
                    xml.Write($"<version.xml><version>v.{catalog.game} #1018</version><meta><realm>EU</realm></meta></version.xml>");
                var target = Installer.EnsureTarget(client, catalog.game);
                Installer.Apply(target, files);
                var installed = Installer.Scan(target, catalog.items);
                if (installed.Count != expected.Count || Directory.EnumerateFiles(target).Count() != expected.Count ||
                    catalog.items.Any(i => !installed.TryGetValue(i.id, out var version) || version != i.version))
                    throw new InvalidDataException("Installed versions differ from the embedded catalog");
                Console.WriteLine($"OK  {installed.Count} packages installed and scanned");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
