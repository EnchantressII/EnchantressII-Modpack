using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;

namespace Pack
{
    // Per-user Windows Task Scheduler registration. Only an explicit opt-in in the release UI
    // calls Install. Preview uses the same profile/installer with no OS integration.
    internal static class UpdateTask
    {
        static string User => WindowsIdentity.GetCurrent().User.Value;
        static string Name => "EnchantressII Modpack " + User;
        const int InteractiveToken = 3;

        static dynamic Scheduler()
        {
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            scheduler.Connect();
            return scheduler;
        }

        static dynamic Definition(dynamic service, string executable)
        {
            dynamic task = service.NewTask(0);
            task.RegistrationInfo.Description = "Обновление модпака EnchantressII и перенос после патчей WoT EU.";
            task.Principal.UserId = User;
            task.Principal.LogonType = InteractiveToken;
            task.Principal.RunLevel = 0;
            task.Settings.MultipleInstances = 2; // IgnoreNew
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.StartWhenAvailable = true;
            task.Settings.ExecutionTimeLimit = "PT0S";
            dynamic timer = task.Triggers.Create(1); // TASK_TRIGGER_TIME, indefinite repetition
            timer.StartBoundary = DateTime.Now.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            timer.Repetition.Interval = "PT15M";
            dynamic run = task.Actions.Create(0);
            run.Path = executable;
            run.Arguments = "--auto-update";
            return task;
        }

        // Build an in-memory definition for inspection. This does not register or start a task.
        internal static string DefinitionXml() => Definition(Scheduler(), Assembly.GetExecutingAssembly().Location).XmlText;

        public static void Install(string folder, string tag)
        {
            var source = Assembly.GetExecutingAssembly().Location;
            string directory = Directory.CreateDirectory(Path.Combine(folder, "worker", tag)).FullName;
            string worker = Path.Combine(directory, Feed.InstallerName(tag));
            if (!string.Equals(source, worker, StringComparison.OrdinalIgnoreCase))
            {
                string tmp = worker + "." + Guid.NewGuid().ToString("N") + ".part";
                try
                {
                    File.Copy(source, tmp);
                    if (File.Exists(worker)) File.Replace(tmp, worker, null);
                    else File.Move(tmp, worker);
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            dynamic service = Scheduler();
            dynamic task = Definition(service, worker);
            service.GetFolder(@"\").RegisterTaskDefinition(Name, task, 6, User, null, InteractiveToken, null);
        }

        public static void Remove()
        {
            try { Scheduler().GetFolder(@"\").DeleteTask(Name, 0); }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002)) { } // Already removed
        }

        public static int Run()
        {
            var home = AutoUpdate.Home;
            string log = Path.Combine(home, "last-check.txt");
            try
            {
                var catalog = Catalog.BuiltIn();
                var job = new AutoUpdate(home, catalog, new Feed(catalog, Path.Combine(home, "cache")), false);
                if (job.Root == null) return 0;
                int count = job.Run(CancellationToken.None);
                File.WriteAllText(log, DateTime.Now + "  Обновлено пакетов — " + count);
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(log, DateTime.Now + "  " + ex.Message); }
                catch (Exception) { /* A background check must never display a dialog. */ }
                return 1;
            }
        }
    }
}
