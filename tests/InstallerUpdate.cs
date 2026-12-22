using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    // Both endpoints are temporary mirrors created by tests/installer_update.py.
    internal static class CheckInstallerUpdate
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        static void Reject<T>(Action request, string scenario) where T : Exception
        {
            try { request(); }
            catch (T) { return; }
            throw new InvalidOperationException("Accepted an invalid installer update: " + scenario);
        }

        public static int Main(string[] args)
        {
            try
            {
                Check(args.Length == 2 && args.All(uri =>
                    Regex.IsMatch(uri, @"\Ahttp://127\.0\.0\.1:[0-9]{1,5}/\z")), "Expected loopback mirrors");
                var work = Environment.CurrentDirectory;
                var folder = Path.Combine(work, "updates");
                Check(File.Exists(Path.Combine(work, "isolated-test")) && !Directory.Exists(folder),
                    "Expected a new isolated test directory");
                var catalog = Catalog.BuiltIn();
                var tag = catalog.tag;
                var file = Feed.InstallerName(tag);
                var version = new Version(tag.Substring(1));
                var wrong = "v" + new Version(version.Major, version.Minor, version.Build + 10);
                var dest = Path.Combine(folder, tag, file);
                var none = CancellationToken.None;
                var original = Directory.CreateDirectory(Path.Combine(folder, "v0.0.1")).FullName;
                var current = Path.Combine(original, file);
                File.WriteAllText(current, "current");
                void Scenario(string name) => File.WriteAllText(Path.Combine(work, "scenario"), name);
                void Clean()
                {
                    Check(File.ReadAllText(current) == "current", "Existing installer changed");
                    Check(!Directory.EnumerateFiles(folder, "*.part", SearchOption.AllDirectories).Any(),
                        "A partial installer survived");
                }

                // This mirror serves the authentic release and checksum under an incorrect version.
                var mismatch = new Feed(catalog, work, testEndpoint: args[1]);
                Reject<InvalidDataException>(() => mismatch.FetchInstaller(wrong, folder, none), "product version");
                Check(!File.Exists(Path.Combine(folder, wrong, Feed.InstallerName(wrong))), "Saved an incorrectly tagged executable");
                Clean();

                catalog = Catalog.BuiltIn();
                catalog.tag = "v0.0.1";
                var feed = new Feed(catalog, work, testEndpoint: args[0]);
                Scenario("Before");
                foreach (var invalid in new[] { null, "", "v0.0.0", "v0.0.1", "v2.0", "v2.0.0.0",
                    "V2.0.0", "v02.0.0", "v2.00.0", "v2.0.01", "v2.0.0\n", "v2.0.0/next",
                    "v2.0.0-beta", "v2147483648.0.0" })
                    Reject<InvalidDataException>(() => feed.FetchInstaller(invalid, folder, none), invalid);
                Reject<OperationCanceledException>(() =>
                    feed.FetchInstaller(tag, folder, new CancellationToken(true)), "pre-cancelled");
                Clean();
                foreach (var fault in new[] { "Missing", "Duplicate", "Malformed", "LargeSums", "LargeExe", "Corrupt" })
                {
                    Scenario(fault);
                    Reject<InvalidDataException>(() => feed.FetchInstaller(tag, folder, none), fault);
                    Check(!File.Exists(dest), "Unverified installer published: " + fault);
                    Clean();
                }
                Scenario("Download");
                Check(feed.FetchInstaller(tag, folder, none) == dest && File.Exists(dest), "Wrong destination");
                Scenario("Reuse");
                Check(feed.FetchInstaller(tag, folder, none) == dest, "Verified copy not reused");
                File.WriteAllText(dest, "damaged");
                Scenario("FailedRepair");
                Reject<InvalidDataException>(() => feed.FetchInstaller(tag, folder, none), "damaged replacement");
                Check(File.ReadAllText(dest) == "damaged", "Failed download overwrote an existing file");
                Clean();
                Scenario("Repair");
                Check(feed.FetchInstaller(tag, folder, none, out var checksum) == dest, "Failed to repair damaged cached installer");
                var copy = Path.Combine(original, "EnchantressII-" + tag.Substring(1) + ".exe");
                int opened = 0;
                void VerifyOpen(string path)
                {
                    Check(path == copy && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(dest)), "Wrong copy");
                    opened++;
                }
                Reject<InvalidDataException>(() => Feed.OpenInstallerCopy(current, copy, tag, checksum, VerifyOpen), "altered source");
                Check(!File.Exists(copy), "Invalid copy saved");
                Reject<InvalidDataException>(() => Feed.OpenInstallerCopy(dest, current, tag, checksum, VerifyOpen), "existing file");
                Check(opened == 0, "Invalid installer passed to launcher");
                Feed.OpenInstallerCopy(dest, copy, tag, checksum, VerifyOpen);
                Feed.OpenInstallerCopy(dest, copy, tag, checksum, VerifyOpen);
                Check(opened == 2, "Verified copy not offered");
                Console.WriteLine("OK  Separate installer copy, verified reuse, original preserved, simulated launch");
                Clean();
                Console.WriteLine("OK  Installer version, tag, limits, checksum, cancellation, reuse and atomic repair");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
