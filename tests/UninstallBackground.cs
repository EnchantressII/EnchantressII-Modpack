#if !ISOLATED_TESTS
#error Run only in an isolated test build
#endif
using System;
using System.Collections.Generic;
using System.IO;

namespace Pack
{
    internal static class CheckUninstallBackground
    {
        static void Need(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        // The fake exposes the Task Scheduler members used by the uninstaller only.
        internal sealed class Registration
        {
            public string Name, UserId = UpdateTask.User, Path, Arguments;
            public int State = 3, Type = 0, Count = 1;
            public Registration Definition => this;
            public Registration Principal => this;
            public Registration Actions => this;
            public Registration Item(int index) => index == 1 ? this : throw new Exception("Invalid action index");
        }

        internal sealed class Scheduler
        {
            internal readonly Dictionary<string, Registration> Tasks = new Dictionary<string, Registration>();
            internal int Stops, Notices;
            public Scheduler GetFolder(string path) => path == @"\" ? this : throw new Exception("Wrong task folder");
            public Registration GetTask(string name) =>
                Tasks.TryGetValue(name, out var item) ? item : throw new FileNotFoundException();
            public void DeleteTask(string name, int flags)
            {
                Need(flags == 0 && Tasks.ContainsKey(name) && Tasks[name].State == 3 && Tasks.Remove(name),
                    "Deleted a missing or active registration");
            }
        }

        public static void Run()
        {
            var home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "eii-uninstall-" + Guid.NewGuid().ToString("N"))).FullName;
            var previousScheduler = UpdateTask.TestScheduler;
            var previousStop = UninstallBackground.TestStopTray;
            var previousNotice = UninstallBackground.TestRemoveNotice;
            try
            {
                const string tag = "v1.3.2";
                string worker = Path.Combine(home, "worker", tag, Feed.InstallerName(tag));
                var fake = new Scheduler();
                UpdateTask.TestScheduler = () => fake;
                UninstallBackground.TestStopTray = path => {
                    Need(path == home, "Unexpected tray profile");
                    fake.Stops++;
                    if (fake.Tasks.TryGetValue(UpdateTask.TrayName, out var tray)) tray.State = 3;
                };
                UninstallBackground.TestRemoveNotice = path => {
                    Need(path == home && fake.Tasks.Count == 0, "Notifications removed before tasks or for another profile");
                    fake.Notices++;
                };

                void Reset()
                {
                    fake = new Scheduler();
                    fake.Tasks.Add(UpdateTask.Name, new Registration {
                        Name = UpdateTask.Name, Path = worker, Arguments = "--auto-update"
                    });
                    fake.Tasks.Add(UpdateTask.TrayName, new Registration {
                        Name = UpdateTask.TrayName, Path = worker, Arguments = "--tray", State = 4
                    });
                }

                void Refuse(Action<Registration> change, bool check = false)
                {
                    Reset();
                    change(fake.Tasks[check ? UpdateTask.Name : UpdateTask.TrayName]);
                    try { UninstallBackground.Remove(home); throw new Exception("Unsafe background removal accepted"); }
                    catch (InvalidOperationException) { }
                    Need(fake.Tasks.Count == 2 && fake.Stops == 0 && fake.Notices == 0, "Partial cleanup on failed preflight");
                }

                Reset();
                UninstallBackground.Remove(home);
                Need(fake.Tasks.Count == 0 && fake.Stops == 1 && fake.Notices == 1, "Incomplete background cleanup");
                UninstallBackground.Remove(home);
                Need(fake.Tasks.Count == 0 && fake.Notices == 2, "Cleanup with missing tasks failed");

                Reset();
                fake.Tasks.Remove(UpdateTask.TrayName);
                fake.Tasks[UpdateTask.Name].Path = Path.Combine(home, "worker", "v1.0.2", "EnchantressII.exe");
                UninstallBackground.Remove(home);
                Need(fake.Tasks.Count == 0 && fake.Notices == 1, "Legacy worker registration remained");

                Refuse(t => t.Name += " copy");
                Refuse(t => t.UserId = "S-1-0-0");
                Refuse(t => t.Count = 2);
                Refuse(t => t.Type = 5);
                Refuse(t => t.Arguments += " --other");
                Refuse(t => t.Arguments = "--tray", check: true);
                Refuse(t => t.Path = Path.Combine(home, "other", tag, Feed.InstallerName(tag)));
                Refuse(t => t.Path = Path.Combine(home, "worker", tag, "EnchantressII_v1.3.1.exe"));
                Refuse(t => t.State = 4, check: true);
                Refuse(t => t.State = 2, check: true);
                string guard = Path.Combine(home, "background.lock");
                try
                {
                    using var held = File.Open(guard, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    Refuse(t => { });
                }
                finally { File.Delete(guard); }
                Console.WriteLine("OK  Background uninstall, missing and legacy registrations, task ownership, actions and active check lock");
            }
            finally
            {
                UpdateTask.TestScheduler = previousScheduler;
                UninstallBackground.TestStopTray = previousStop;
                UninstallBackground.TestRemoveNotice = previousNotice;
                Directory.Delete(home);
            }
        }
    }
}
