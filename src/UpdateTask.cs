using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;

namespace Pack
{
    // One short-lived check and, only if requested, a separate per-session tray icon.
    internal static class UpdateTask
    {
        internal static string User => WindowsIdentity.GetCurrent().User.Value;
        internal static string Name => "EnchantressII Modpack " + User;
        internal static string TrayName => "EnchantressII Modpack Tray " + User;
        const int InteractiveToken = 3;

#if ISOLATED_TESTS
        internal static Func<dynamic> TestScheduler;
#endif

        internal static dynamic Scheduler()
        {
#if ISOLATED_TESTS
            if (TestScheduler != null) return TestScheduler();
#endif
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            scheduler.Connect();
            return scheduler;
        }

        static dynamic Definition(dynamic service, string executable, bool tray)
        {
            dynamic task = service.NewTask(0);
            task.RegistrationInfo.Description = tray ? "Значок модпака EnchantressII в области уведомлений." :
                "Проверка обновлений EnchantressII через две минуты после входа и каждые два часа.";
            task.Principal.UserId = User;
            task.Principal.LogonType = InteractiveToken;
            task.Principal.RunLevel = 0;
            task.Settings.MultipleInstances = 2; // IgnoreNew
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.StartWhenAvailable = !tray;
            task.Settings.ExecutionTimeLimit = "PT0S";
            dynamic login = task.Triggers.Create(9); // TASK_TRIGGER_LOGON
            login.UserId = User;
            if (!tray)
            {
                login.Delay = "PT2M";
                dynamic timer = task.Triggers.Create(1);
                timer.StartBoundary = DateTime.Now.AddMinutes(2).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                timer.Repetition.Interval = "PT2H";
            }
            dynamic run = task.Actions.Create(0);
            run.Path = executable;
            run.Arguments = tray ? "--tray" : "--auto-update";
            return task;
        }

        internal static string DefinitionXml(bool tray = false) =>
            Definition(Scheduler(), Assembly.GetExecutingAssembly().Location, tray).XmlText;

        internal static void Delete(dynamic root, string name)
        {
            try { root.DeleteTask(name, 0); }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002)) { }
        }

        static string CopyWorker(string folder, string tag)
        {
            var source = Assembly.GetExecutingAssembly().Location;
            string directory = Directory.CreateDirectory(Path.Combine(folder, "worker", tag)).FullName;
            string worker = Path.Combine(directory, Feed.InstallerName(tag));
            // Avoid replacing a running tray worker when its contents already match.
            if (string.Equals(source, worker, StringComparison.OrdinalIgnoreCase) ||
                (File.Exists(worker) && SameFile(source, worker))) return worker;
            string tmp = worker + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.Copy(source, tmp);
                if (File.Exists(worker)) File.Replace(tmp, worker, null);
                else File.Move(tmp, worker);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            return worker;
        }

        static bool SameFile(string first, string second)
        {
            using (var a = File.OpenRead(first))
            using (var b = File.OpenRead(second))
            using (var h = System.Security.Cryptography.SHA256.Create())
                return a.Length == b.Length && Convert.ToBase64String(h.ComputeHash(a)) == Convert.ToBase64String(h.ComputeHash(b));
        }

        public static void Install(string folder, string tag) =>
            Configure(folder, tag, DesktopOptions.Read(folder), true);

        public static void Remove() =>
            Configure(AutoUpdate.Home, Catalog.BuiltIn().InstallerTag, DesktopOptions.Read(AutoUpdate.Home), false);

        // Only called on explicit changes or when migrating already enabled features to a newer worker.
        internal static void Configure(string home, string tag, DesktopOptions options, bool automatic)
        {
            string saved = Path.Combine(home, "worker-version.txt");
            var previous = File.Exists(saved) ? File.ReadAllText(saved).Trim() : "";
            if (previous != "" && previous != tag &&
                Version.TryParse(previous.TrimStart('v'), out var newer) && newer > new Version(tag.Substring(1)))
                throw new InvalidOperationException("Откройте более новую версию установщика.");
            bool active = automatic || options.Enabled;
            var worker = active ? CopyWorker(home, tag) : null;
            dynamic service = Scheduler();
            dynamic root = service.GetFolder(@"\");
            if (options.notify) UpdateNotice.Install(home, worker);
            else UpdateNotice.Remove(home);
            if (active) root.RegisterTaskDefinition(Name, Definition(service, worker, false), 6, User, null, InteractiveToken, null);
            else Delete(root, Name);
            if (!options.tray || previous != tag) ResidentTray.Stop(home);
            if (options.tray)
            {
                dynamic task = root.RegisterTaskDefinition(TrayName, Definition(service, worker, true), 6,
                                                            User, null, InteractiveToken, null);
                if (previous != tag)
                {
                    // Task Scheduler may still be reporting the old process after it released its icon.
                    for (int i = 0; i < 30 && (int)task.State == 4; i++) Thread.Sleep(50);
                }
                if ((int)task.State != 4) task.Run(null);
            }
            else Delete(root, TrayName);
            if (active) DesktopOptions.Write(saved, tag);
            else File.Delete(saved);
        }

        // A registered logon task can be idle after Exit. Only restart the existing
        // tray action. Re-registering the check task would reset its two-hour timer.
        internal static void EnsureTray(string home, string tag, CancellationToken token)
        {
            if (token.IsCancellationRequested || ResidentTray.IsRunning(home)) return;
            string worker = Path.Combine(home, "worker", tag, Feed.InstallerName(tag));
            if (!File.Exists(worker) || File.ReadAllText(Path.Combine(home, "worker-version.txt")).Trim() != tag)
                return;
            dynamic task = Scheduler().GetFolder(@"\").GetTask(TrayName);
            if (!task.Enabled || (int)task.State != 3) return; // TASK_STATE_READY
            dynamic actions = task.Definition.Actions;
            if ((int)actions.Count != 1) return;
            dynamic action = actions.Item(1);
            if ((int)action.Type != 0 || !string.Equals((string)action.Path, worker, StringComparison.OrdinalIgnoreCase)
                || (string)action.Arguments != "--tray") return;
            if (DesktopOptions.Read(home).tray && !token.IsCancellationRequested && !ResidentTray.IsRunning(home))
                task.Run(null);
        }

        internal static void Migrate(string home, Catalog builtIn, DesktopOptions options, bool automatic)
        {
            if (!automatic && !options.Enabled) return;
            string tag = builtIn.InstallerTag;
            var path = Path.Combine(home, "worker-version.txt");
            if (File.Exists(path) && File.ReadAllText(path).Trim() == tag &&
                File.Exists(Path.Combine(home, "worker", tag, Feed.InstallerName(tag))))
            {
                // A published build can replace a local preview with the same version.
                CopyWorker(home, tag);
                if (options.tray) EnsureTray(home, tag, CancellationToken.None);
                return;
            }
            Configure(home, tag, options, automatic);
        }

        public static int Run(string mode)
        {
            var home = AutoUpdate.Home;
            try
            {
                var catalog = Catalog.BuiltIn();
                var feed = new Feed(catalog, Path.Combine(home, "cache"));
                var job = new AutoUpdate(home, catalog, feed, false);
                return new BackgroundCheck(home, catalog, feed, job).Run(mode);
            }
            catch (Exception) { return 1; } // Never display modal UI from the scheduler.
        }
    }
}
