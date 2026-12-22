using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Xml;
using Microsoft.CSharp;

namespace Pack
{
    // Opt-in Windows integration test. Pass a staged installer path to this standalone test.
    // Only the generated timestamp stub is ever run by Task Scheduler.
    public sealed class SchedulerTests : MarshalByRefObject
    {
        const int CreateOnly = 2, InteractiveToken = 3, Ready = 3;
        const int NotFound = unchecked((int)0x80070002);
        const string StubSource = @"
using System;
using System.IO;
class Stub {
    static int Main(string[] args) {
        if (args.Length != 1 || (args[0] != ""--tray"" && args[0] != ""--auto-update"")) return 1;
        File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ""result.txt""),
            DateTime.UtcNow.ToString(""O"") + "" "" + args[0] + Environment.NewLine);
        return 0;
    }
}";

        static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        // Unload the copied assembly before testing registration. Its entry point never runs.
        public string[] Definitions(string copy)
        {
            var type = Assembly.LoadFile(copy).GetType("Pack.UpdateTask", true);
            var method = type.GetMethod("DefinitionXml", BindingFlags.Static | BindingFlags.NonPublic);
            return new[] { (string)method.Invoke(null, new object[] { false }),
                           (string)method.Invoke(null, new object[] { true }) };
        }

        static string Prepare(string xml, string copy, string stub, string name, string user, bool tray)
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(xml);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("s", "http://schemas.microsoft.com/windows/2004/02/mit/task");
            XmlNode Node(string key) => doc.SelectSingleNode("/s:Task/" + key, ns);
            string Value(string key) => Node(key)?.InnerText;
            int Count(string key) => doc.SelectNodes("/s:Task/" + key, ns).Count;
            Check(Count("s:Principals/*") == 1 && Value("s:Principals/s:Principal/s:UserId") == user &&
                Value("s:Principals/s:Principal/s:LogonType") == "InteractiveToken" &&
                (Value("s:Principals/s:Principal/s:RunLevel") ?? "LeastPrivilege") == "LeastPrivilege",
                "Unexpected user or privilege");
            Check(Count("s:Triggers/*") == (tray ? 1 : 2) &&
                Value("s:Triggers/s:LogonTrigger/s:UserId") == user &&
                (Value("s:Triggers/s:LogonTrigger/s:Delay") ?? "PT0S") == (tray ? "PT0S" : "PT2M") &&
                Count("s:Triggers/*/s:Enabled[text()='false']") == 0, "Invalid logon trigger");
            if (!tray)
            {
                var start = XmlConvert.ToDateTime(Value("s:Triggers/s:TimeTrigger/s:StartBoundary"),
                    XmlDateTimeSerializationMode.Local);
                Check(Math.Abs((start - DateTime.Now).TotalSeconds - 120) < 15 &&
                    Value("s:Triggers/s:TimeTrigger/s:Repetition/s:Interval") == "PT2H" &&
                    Node("s:Triggers/s:TimeTrigger/s:Repetition/s:Duration") == null, "Invalid timer");
            }
            Check(Value("s:Settings/s:MultipleInstancesPolicy") == "IgnoreNew" &&
                Value("s:Settings/s:DisallowStartIfOnBatteries") == "false" &&
                Value("s:Settings/s:StopIfGoingOnBatteries") == "false" &&
                (Value("s:Settings/s:StartWhenAvailable") ?? "false") == (tray ? "false" : "true") &&
                Value("s:Settings/s:ExecutionTimeLimit") == "PT0S", "Invalid task settings");
            Check(Count("s:Actions/*") == 1 && Value("s:Actions/s:Exec/s:Command") == copy &&
                Value("s:Actions/s:Exec/s:Arguments") == (tray ? "--tray" : "--auto-update"),
                "Invalid action");
            // Use an accelerated clock only in the temporary copy. Do not log out the user.
            if (!tray) Node("s:Triggers/s:TimeTrigger/s:StartBoundary").InnerText =
                DateTime.Now.AddSeconds(6).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            Node("s:Actions/s:Exec/s:Command").InnerText = stub;
            Node("s:RegistrationInfo/s:Description").InnerText = name;
            return doc.OuterXml;
        }

        static void Exercise(dynamic root, string name, string user, string xml, string stub, string result, string argument)
        {
            bool created = false;
            try
            {
                var registered = root.RegisterTask(name, xml, CreateOnly, user, null, InteractiveToken, null);
                created = true;
                var definition = registered.Definition;
                Check((int)definition.Principal.RunLevel == 0 &&
                      (int)definition.Principal.LogonType == InteractiveToken &&
                      (string)definition.Actions.Item(1).Path == stub &&
                      (string)definition.Actions.Item(1).Arguments == argument,
                      "Unexpected action or privilege after registration");
                var before = DateTime.UtcNow;
                bool manual = argument == "--tray";
                if (manual) registered.Run(null);
                var timer = Stopwatch.StartNew();
                while (!File.Exists(result) || (int)registered.State != Ready)
                {
                    Check(timer.ElapsedMilliseconds < 30000, "Timed out, result " + registered.LastTaskResult);
                    Thread.Sleep(100);
                }
                var lines = File.ReadAllLines(result);
                Check((int)registered.LastTaskResult == 0 && lines.Length == 1 &&
                    lines[0].EndsWith(" " + argument, StringComparison.Ordinal) &&
                    DateTime.ParseExact(lines[0].Split(' ')[0], "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind) >= before, "Wrong stub result");
                Console.WriteLine("OK  Non-elevated registration and " +
                    (manual ? "manual launch " : "automatic timer launch ") + lines[0]);
                File.Delete(result);
            }
            finally
            {
                if (created)
                {
                    root.DeleteTask(name, 0);
                    try { root.GetTask(name); throw new IOException("Test task still exists: " + name); }
                    catch (Exception ex) when (ex.HResult == NotFound) { }
                    Console.WriteLine("OK  Temporary task removed");
                }
            }
        }

        public static int Main(string[] args)
        {
            try
            {
                Check(args.Length == 1 && File.Exists(args[0]), "Expected a staged installer path");
                using var identity = WindowsIdentity.GetCurrent();
                Check(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
                    "Run this test without elevation");
                string id = Guid.NewGuid().ToString("N");
                string name = "EnchantressII Test " + id;
                string home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "eii-scheduler-" + id)).FullName;
                string copy = Path.Combine(home, "InstallerTestCopy.exe");
                string stub = Path.Combine(home, "SchedulerTestStub.exe");
                string result = Path.Combine(home, "result.txt");
                try
                {
                    File.Copy(args[0], copy);
                    var domain = AppDomain.CreateDomain(name);
                    string[] xml;
                    try
                    {
                        var type = typeof(SchedulerTests);
                        var reader = (SchedulerTests)domain.CreateInstanceFromAndUnwrap(type.Assembly.Location, type.FullName);
                        xml = reader.Definitions(copy);
                    }
                    finally { AppDomain.Unload(domain); }
                    string user = identity.User.Value;
                    string check = Prepare(xml[0], copy, stub, name, user, false);
                    string tray = Prepare(xml[1], copy, stub, name, user, true);
                    Console.WriteLine("OK  Both XML definitions, current SID, least privilege, login delay and interval");
                    using (var provider = new CSharpCodeProvider())
                    {
                        var options = new CompilerParameters {
                            GenerateExecutable = true, OutputAssembly = stub, CompilerOptions = "/target:winexe",
                            TempFiles = new TempFileCollection(home, false)
                        };
                        Check(!provider.CompileAssemblyFromSource(options, StubSource).Errors.HasErrors, "Stub build failed");
                    }
                    dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                    service.Connect();
                    object root = service.GetFolder(@"\");
                    Exercise(root, name, user, check, stub, result, "--auto-update");
                    Exercise(root, name, user, tray, stub, result, "--tray");
                }
                finally
                {
                    File.Delete(result);
                    File.Delete(stub);
                    File.Delete(copy);
                    Directory.Delete(home);
                }
                return 0;
            }
            catch (Exception ex)
            {
                var error = ex.GetBaseException();
                Console.Error.WriteLine($"FAIL  0x{error.HResult:X8} {error}");
                return 1;
            }
        }
    }
}
