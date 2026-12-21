using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;

namespace Pack
{
    // One process per operation. The only state shared between invocations is the test profile on disk.
    internal static class Patch
    {
        static void ValidateSchedule()
        {
            var xml = new XmlDocument { XmlResolver = null };
            xml.LoadXml(UpdateTask.DefinitionXml());
            var ns = new XmlNamespaceManager(xml.NameTable);
            ns.AddNamespace("s", xml.DocumentElement.NamespaceURI);
            string Value(string query) => xml.SelectSingleNode("/s:Task/" + query, ns)?.InnerText;
            if (Value("s:Triggers/s:TimeTrigger/s:Repetition/s:Interval") != "PT15M" ||
                Value("s:Principals/s:Principal/s:LogonType") != "InteractiveToken" ||
                Value("s:Settings/s:MultipleInstancesPolicy") != "IgnoreNew" ||
                Value("s:Actions/s:Exec/s:Command") != typeof(Patch).Assembly.Location ||
                Value("s:Actions/s:Exec/s:Arguments") != "--auto-update")
                throw new Exception("Invalid task definition");
            Console.WriteLine("OK  In-memory Windows task definition, no registration");
        }

        public static int Main(string[] args)
        {
            try
            {
                var endpoint = new Uri(args[0]);
                var here = AppDomain.CurrentDomain.BaseDirectory;
                if (endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1" ||
                    !File.Exists(Path.Combine(here, "isolated-test")))
                    throw new InvalidOperationException("Run through tests/patch.py in an isolated directory.");

                var data = Path.Combine(here, "sandbox");
                var root = Path.Combine(data, "Client");
                var catalog = Catalog.BuiltIn();
                var feed = new Feed(catalog, Path.Combine(data, "cache"), testEndpoint: endpoint.AbsoluteUri);
                var job = new AutoUpdate(data, catalog, feed, true);
                switch (args[1])
                {
                    case "enable":
                        ValidateSchedule();
                        job.Enable(root);
                        return 0;
                    case "enable-feed":
                        job.Enable(root, feed.Sync(Installer.GameVersion(root), CancellationToken.None));
                        return 0;
                    case "record-feed":
                        var latest = feed.Sync(Installer.GameVersion(root), CancellationToken.None);
                        var selected = latest.Single(i => i.key == "Aurora" && i.camo && !i.bundled);
                        job.Record(root, new[] { selected });
                        return 0;
                    case "record":
                        job.Record(root, new[] { catalog.items.Single(i => i.key == "__EnchantressII_DOOM_Collection") });
                        return 0;
                    case "disable":
                        job.Disable();
                        return 0;
                    case "reject":
                        try { job.Run(CancellationToken.None); }
                        catch (Exception ex)
                        {
                            Console.WriteLine("Expected rejection: " + ex.Message);
                            return 0;
                        }
                        throw new Exception("Incompatible or incomplete catalog accepted");
                    default:
                        int expected = int.Parse(args[1]);
                        int installed = job.Run(CancellationToken.None);
                        if (installed != expected)
                            throw new Exception($"Expected {expected} packages, installed {installed}");
                        return 0;
                }
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
