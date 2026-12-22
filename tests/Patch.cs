using System;
using System.IO;
using System.Linq;
using System.Net;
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
            if (Value("s:Triggers/s:TimeTrigger/s:Repetition/s:Interval") != "PT2H" ||
                Value("s:Triggers/s:LogonTrigger/s:Delay") != "PT2M" ||
                Value("s:Triggers/s:LogonTrigger/s:UserId") != System.Security.Principal.WindowsIdentity.GetCurrent().User.Value ||
                Value("s:Principals/s:Principal/s:LogonType") != "InteractiveToken" ||
                Value("s:Settings/s:MultipleInstancesPolicy") != "IgnoreNew" ||
                Value("s:Actions/s:Exec/s:Command") != typeof(Patch).Assembly.Location ||
                Value("s:Actions/s:Exec/s:Arguments") != "--auto-update")
                throw new Exception("Invalid task definition");
            xml.LoadXml(UpdateTask.DefinitionXml(true));
            if (Value("s:Triggers/s:LogonTrigger/s:UserId") != System.Security.Principal.WindowsIdentity.GetCurrent().User.Value ||
                Value("s:Triggers/s:TimeTrigger") != null || Value("s:Actions/s:Exec/s:Arguments") != "--tray")
                throw new Exception("Invalid tray definition");
            Console.WriteLine("OK  Per-user logon, delayed check, two-hour timer, separate tray trigger");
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
                // Simulate only this disposable client. No real process is started or queried.
                bool sawClosed = false, sawRunning = false;
                Installer.TestClientRunning = requested =>
                {
                    if (!string.Equals(Path.GetFullPath(requested), root, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Unexpected client path in process check");
                    bool running = File.Exists(Path.Combine(data, "client-running"));
                    if (running) sawRunning = true;
                    else sawClosed = true;
                    return running;
                };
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
                    case "withdrawn":
                        var visible = feed.Sync(Installer.GameVersion(root), CancellationToken.None);
                        var stale = new[] {
                            new Item { id = "enchantressii.maneuvers", version = "1.3.2" },
                            new Item { id = "enchantressii.local_camouflage", version = "1.3.9" }
                        };
                        if (visible.Any(i => stale.Any(old => old.id == i.id)))
                            throw new Exception("Found withdrawn packages in the old catalog");
                        // Old UI snapshots must not re-enrol installed local test files.
                        job.Enable(root, visible.Concat(stale));
                        job.Record(root, stale);
                        return 0;
                    case "record-feed":
                        var latest = feed.Sync(Installer.GameVersion(root), CancellationToken.None);
                        var selected = latest.Single(i => i.key == "Aurora" && i.camo);
                        job.Record(root, new[] { selected });
                        return 0;
                    case "record":
                        job.Record(root, new[] { catalog.items.Single(i => i.key == "__EnchantressII_DOOM_Collection") });
                        return 0;
                    case "disable":
                        job.Disable();
                        return 0;
                    case "running":
                    case "opened-during-download":
                        if (job.Run(CancellationToken.None) != 0 || !sawRunning ||
                            sawClosed != (args[1] == "opened-during-download"))
                            throw new Exception("Expected update to defer while the game was running");
                        return 0;
                    case "bad-profile":
                        try { job.Run(CancellationToken.None); }
                        catch (InvalidDataException) { return 0; }
                        catch (ArgumentException) { return 0; } // Truncated JSON in JavaScriptSerializer.
                        throw new Exception("Damaged profile was accepted");
                    case "unavailable":
                        try { job.Run(CancellationToken.None); }
                        catch (WebException ex) when (ex.Response is HttpWebResponse response &&
                                                      response.StatusCode == HttpStatusCode.ServiceUnavailable)
                        {
                            ex.Response.Close();
                            return 0;
                        }
                        throw new Exception("Unavailable catalog was accepted");
                    case "client-changed":
                        var initial = Installer.GameVersion(root);
                        try
                        {
                            if (job.Run(CancellationToken.None) == 0 && Installer.GameVersion(root) != initial)
                                return 0;
                        }
                        catch (InvalidOperationException) when (Installer.GameVersion(root) != initial)
                        {
                            return 0;
                        }
                        throw new Exception("Unexpected installation after the client version changed");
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
