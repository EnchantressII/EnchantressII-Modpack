#if !ISOLATED_TESTS
#error Run only in an isolated test build
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        internal void StartupForTest(bool loading)
        {
            checking = initializing = loading;
            if (!loading) SaveOptions();
            Update();
        }

        internal void WaitForTest(Item item)
        {
            Select(item, true);
            WaitForExit();
        }

        internal bool DownloadVerified(Item item) => selected[item.id].path != null;
        internal bool OptionsIdle => !changingOptions;
        internal void OmitFromInitialCatalog(Item item) => available.Remove(item.id);
    }

    internal static class BackgroundTests
    {
        static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        // Same-version recovery may inspect and run only the existing tray task.
        // The stub deliberately cannot register tasks or change their triggers.
        internal sealed class TrayScheduler
        {
            public bool Enabled = true;
            public int State = 3, Count = 1, Type = 0, Starts;
            public string Path, Arguments = "--tray";
            public TrayScheduler GetFolder(string folder) => folder == @"\" ? this : throw new Exception(folder);
            public TrayScheduler GetTask(string name) =>
                name.StartsWith("EnchantressII Modpack Tray ", StringComparison.Ordinal) ? this : throw new Exception(name);
            public TrayScheduler Definition => this;
            public TrayScheduler Actions => this;
            public TrayScheduler Item(int index) => index == 1 ? this : throw new Exception("Invalid task index");
            public void Run(object args) { Starts++; State = 4; }
        }

        static void CheckTrayRestart(string home, Catalog catalog)
        {
            var tag = catalog.InstallerTag;
            string versionFile = Path.Combine(home, "worker-version.txt");
            var worker = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "worker", tag)).FullName, Feed.InstallerName(tag));
            File.Copy(typeof(BackgroundTests).Assembly.Location, worker);
            File.WriteAllText(versionFile, tag);
            var opt = new DesktopOptions { tray = true };
            opt.Save(home);
            var scheduler = new TrayScheduler { Path = worker };
            UpdateTask.TestScheduler = () => scheduler;
            try
            {
                UpdateTask.Migrate(home, catalog, opt, true);
                UpdateTask.Migrate(home, catalog, opt, true);
                Need(scheduler.Starts == 1, "Reopen did not restore exactly one tray");
                scheduler.State = 3;
                scheduler.Arguments = "--auto-update";
                UpdateTask.EnsureTray(home, tag, CancellationToken.None);
                scheduler.Arguments = "--tray";
                scheduler.Enabled = false;
                UpdateTask.EnsureTray(home, tag, CancellationToken.None);
                scheduler.Enabled = true;
                scheduler.Path = worker + ".other";
                UpdateTask.EnsureTray(home, tag, CancellationToken.None);
                scheduler.Path = worker;
                UpdateTask.EnsureTray(home, tag, new CancellationToken(true));
                File.WriteAllText(versionFile, "v99.0.0");
                UpdateTask.EnsureTray(home, tag, CancellationToken.None);
                File.WriteAllText(versionFile, tag);
                new DesktopOptions().Save(home);
                UpdateTask.EnsureTray(home, tag, CancellationToken.None);
                Need(scheduler.Starts == 1, "Restarted a disabled, stale or unrelated task");
            }
            finally { UpdateTask.TestScheduler = null; }
            Console.WriteLine("OK  Manual reopen restores one matching tray task without scheduling an update");
        }

        static void Ui(string home, string root, Catalog catalog)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var ui = new MainWindow(true);
            var w = ui.window;
            var panel = (FrameworkElement)w.Content;
            T Get<T>(string name) where T : FrameworkElement => (T)w.FindName(name);
            void Click(CheckBox c)
            {
                Need(c.IsEnabled, c.Name + " disabled");
                c.IsChecked = !c.IsChecked;
                c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            void Wait(Func<bool> done)
            {
                var until = DateTime.UtcNow.AddSeconds(12);
                while (!done())
                {
                    var frame = new DispatcherFrame();
                    Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                        new Action(() => frame.Continue = false));
                    Dispatcher.PushFrame(frame);
                    Thread.Sleep(10);
                    Need(DateTime.UtcNow < until, "WPF sync timed out");
                }
            }
            ui.StartupForTest(true);
            ui.OpenUpdates();
            var alerts = Get<CheckBox>("UpdateAlerts");
            var icon = Get<CheckBox>("StartTray");
            var auto = Get<CheckBox>("AutoUpdate");
            Need(Get<RadioButton>("Updates").IsChecked == true && alerts.IsChecked == false &&
                icon.IsChecked == false && auto.IsChecked == false, "Opt-in defaults");
            string profile = Path.Combine(home, "auto.json");
            var item = catalog.items.Single(i => i.key == "Enchantress_Settings");
            ui.OmitFromInitialCatalog(item);
            Click(alerts); Click(icon); Click(auto);
            Need(!DesktopOptions.Read(home).Enabled && !File.Exists(profile), "Preferences raced startup migration");
            ui.StartupForTest(false);
            Need(DesktopOptions.Read(home).notify && DesktopOptions.Read(home).tray && File.Exists(profile),
                "Startup discarded clicks");
            Need(!File.ReadAllText(profile).Contains(item.id), "Unknown file subscribed without catalog");
            var discovery = ui.CheckForUpdates();
            Wait(() => discovery.IsCompleted && ui.OptionsIdle);
            discovery.GetAwaiter().GetResult();
            Need(File.ReadAllText(profile).Contains(item.id) && File.ReadAllText(profile).Contains("2.0.2"),
                "Installed package from the incoming catalog missing or recorded with the wrong version");
            var scan = ui.CheckForUpdates();
            Need(!Get<Button>("Check").IsEnabled, "Expected active catalog request");
            Click(alerts); Click(icon); Click(auto);
            Wait(() => scan.IsCompleted);
            scan.GetAwaiter().GetResult();
            Need(!DesktopOptions.Read(home).Enabled && !File.Exists(profile) && auto.IsChecked == false &&
                alerts.IsChecked == false && icon.IsChecked == false, "Catalog overwrote updated preferences");
            Console.WriteLine("OK  All three preferences during startup and a live catalog check");
            Click(alerts);
            Need(DesktopOptions.Read(home).notify && !DesktopOptions.Read(home).tray &&
                !File.Exists(Path.Combine(home, "auto.json")), "Alert incorrectly enabled another feature");
            Click(icon);
            Need(DesktopOptions.Read(home).tray && File.ReadAllText(Path.Combine(home, "watch-client.txt")) == root,
                "Tray or version watcher missing");
            foreach (var width in new[] {960, 1136})
            {
                int height = width == 960 ? 560 : 750;
                panel.Measure(new Size(width, height));
                panel.Arrange(new Rect(0, 0, width, height));
                panel.UpdateLayout();
                foreach (var box in new[] { alerts, icon, auto })
                {
                    var p = box.TranslatePoint(new Point(box.ActualWidth, box.ActualHeight), panel);
                    Need(box.ActualWidth >= box.DesiredSize.Width - box.Margin.Right - 1 &&
                        p.X <= Get<Button>("Check").TranslatePoint(new Point(), panel).X && p.Y < height,
                        "Clipped control: " + box.Name);
                }
                var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using var f = File.Create("updates-" + width + ".png");
                png.Save(f);
            }
            Click(auto);
            Need(File.Exists(Path.Combine(home, "auto.json")), "Profile was not created");
            Click(alerts);
            Need(!DesktopOptions.Read(home).notify && DesktopOptions.Read(home).tray, "Independent notifications");
            Click(auto);
            Need(!File.Exists(Path.Combine(home, "auto.json")) && DesktopOptions.Read(home).tray, "Independent updates");
            Click(icon);
            Need(!DesktopOptions.Read(home).Enabled && !File.Exists(Path.Combine(home, "watch-client.txt")), "Disable all");

            var cache = Path.Combine(home, "cache", item.sha256 + ".pkg");
            string clientFile = Path.Combine(root, "mods", catalog.game, item.file);
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.BeforeDesktopWrite = () => gate.Task;
            ui.WaitForTest(item);
            Click(alerts);
            Need(ui.Waiting && Get<Button>("Apply").IsEnabled && !ui.OptionsIdle, "Saving blocked deferred cancel");
            ui.ResumeAfterExit();
            Wait(() => ui.DownloadVerified(item));
            Need(ui.Downloading && File.Exists(cache) && !File.Exists(clientFile), "Commit overtook settings");
            Click(alerts); Click(icon); Click(auto); Click(icon); Click(icon);
            Need(!DesktopOptions.Read(home).Enabled && !File.Exists(profile), "Concurrent writes");
            var cancel = Get<Button>("Apply");
            Need(cancel.IsEnabled && Get<TextBlock>("ApplyLabel").Text == "Отменить", "Cannot cancel download");
            cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(() => !ui.Downloading);
            Need(!File.Exists(clientFile) && !ui.OptionsIdle, "Cancel waited on preferences or installed a file");
            gate.SetResult(true);
            Wait(() => ui.OptionsIdle);
            Need(!DesktopOptions.Read(home).notify && DesktopOptions.Read(home).tray && File.Exists(profile) &&
                alerts.IsChecked == false && icon.IsChecked == true && auto.IsChecked == true, "Last clicks lost");
            ui.BeforeDesktopWrite = null;
            Click(auto); Click(icon);
            File.Delete(cache);
            using (File.Open(Path.Combine(home, "update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                Click(auto);
            Need(auto.IsChecked == false && !File.Exists(profile) && Get<TextBlock>("OptionsError").Visibility == Visibility.Visible,
                "Failed write left enabled state or no error");
            Click(auto); Click(auto);
            Need(!File.Exists(profile) && Get<TextBlock>("OptionsError").Visibility == Visibility.Collapsed,
                "Option retry failed");
            Console.WriteLine("OK  Deferred exit, slow preference write, rapid clicks, transfer cancellation, failure and retry");
            ui.RequestExit();
            Console.WriteLine("OK  Three independent opt-ins, WPF at minimum and standard size, no OS changes");
        }

        [STAThread] public static int Main(string[] args)
        {
            try
            {
                var here = AppDomain.CurrentDomain.BaseDirectory;
                if (args.SequenceEqual(new[]{"--installer-tag"}) && File.Exists(Path.Combine(here, "isolated-test")))
                {
                    Console.WriteLine(Catalog.BuiltIn().InstallerTag);
                    return 0;
                }
                if (args.SequenceEqual(new[]{"--mock-client"}) && File.Exists(Path.Combine(here, "isolated-test")))
                {
                    Thread.Sleep(1200);
                    return 0;
                }
                Need(File.Exists(Path.Combine(here, "isolated-test")) && args.Length == 2 &&
                    new Uri(args[0]).IsLoopback, "Use tests/background.py");
                var home = Path.Combine(here, "sandbox");
                var client = Path.Combine(home, "Client");
                var catalog = Catalog.BuiltIn();
                CheckTrayRestart(Path.Combine(here, "tray-recovery"), catalog);
                var feed = new Feed(catalog, Path.Combine(home, "cache"), testEndpoint: args[0]);
                var auto = new AutoUpdate(home, catalog, feed, true);
                bool game = false;
                Installer.TestClientRunning = requested => { Need(requested == client, "Real client"); return game; };
                // This profile has seen the built-in news. Only the extra mirror item is new.
                new DiscoveryHistory(home, catalog).Observe(catalog.items, DateTime.UtcNow.AddDays(-2));
                Ui(home, client, catalog);
                File.WriteAllText(Path.Combine(home, "client.txt"), client);
                var now = DateTime.UtcNow;
                var notices = new List<string>();
                bool permitted = true;
                var check = new BackgroundCheck(home, catalog, feed, auto) {
                    UtcNow = () => now,
                    Notify = (folder, text) => {
                        Need(folder == home && !game, "Incorrect notification context");
                        if (permitted) notices.Add(text);
                        return permitted;
                    }
                };
                void Run(string mode = "--check-now", int expected = 0)
                {
                    Need(check.Run(mode) == expected, "Unexpected exit in " + mode);
                }
                var state = Path.Combine(home, "tray-state.txt");
                var opt = new DesktopOptions { tray = true, notify = true, offered = true };
                Run(); // All off.
                opt.Save(home);
                game = true;
                Run(); // Client is running.
                Need(!File.Exists(Path.Combine(home, "background.json")), "Should not check yet");
                permitted = false;
                // This child only sleeps. Exercise waiting on its real process handle and resuming on exit.
                using (var child = Process.Start(new ProcessStartInfo(Path.Combine(here, "Background.exe"), "--mock-client")
                    { UseShellExecute = false, CreateNoWindow = true }))
                {
                    Installer.TestClientId = () => child.Id;
                    Installer.TestClientRunning = requested => {
                        Need(requested == client, "Real client");
                        return game = !child.HasExited;
                    };
                    Run("--auto-update"); // Simulated OS denial.
                    Need(child.HasExited && !game, "Check ran before closing the client");
                    Installer.TestClientRunning = requested => { Need(requested == client, "Real client"); return game; };
                    Installer.TestClientId = null;
                }
                Console.WriteLine("OK  Waited for the mock process, resumed after exit");
                Need(notices.Count == 0 && File.ReadAllText(state).StartsWith("available"), "Windows notification opt-out");
                Run("--auto-update"); // Duplicate trigger.
                Run("--patch-check"); // Unchanged game.
                permitted = true;
                now = now.AddHours(2);
                Run("--auto-update");
                Need(notices.Count == 1 && notices[0].Contains("установщик " + args[1]) &&
                    notices[0].Contains("модов — 1") && notices[0].Contains("Новинок — 1"), "Missing update summary");
                now = now.AddHours(2);
                Run("--auto-update");
                Need(notices.Count == 1, "Duplicate notification");
                BackgroundCheck.RemindLater(home);
                now = now.AddHours(2);
                Run("--auto-update");
                Need(notices.Count == 2, "Snooze failed");
                Need(!Directory.Exists(Path.Combine(home, "cache")) ||
                    !Directory.GetFiles(Path.Combine(home, "cache"), "*.pkg").Any(), "Notification-only downloaded packages");
                Console.WriteLine("OK  Idle, game deferral, denied notifications, 2h, deduplication, reminder, zero .pkg");
                auto.Enable(client);
                now = now.AddHours(2);
                Run("--auto-update");
                Need(notices.Count == 3 && notices.Last().Contains("Обновлено пакетов — 1") &&
                    !notices.Last().Contains("Обновлений модов"), "No completed summary");
                now = now.AddHours(2);
                Run("--auto-update");
                Need(notices.Count == 3, "Redisplayed a completed update");
                auto.Disable();
                File.WriteAllText("outage", "1");
                Run("--check-now", 1);
                Need(File.ReadAllText(state).StartsWith("error") && notices.Count == 3, "Error state or unsolicited error");
                File.Delete("outage");
                Run();
                Need(File.ReadAllText(state).StartsWith("available") && notices.Count == 3, "Recovery duplicated notification");
                File.WriteAllText(Path.Combine(client, "version.xml"),
                    "<version.xml><version>v.2.4.2.3</version><meta><realm>EU</realm></meta></version.xml>");
                Run("--patch-check");
                Run("--patch-check");
                Need(File.ReadAllText(state).Contains("Ждём сборку") && notices.Count == 3, "Patch detection");
                Console.WriteLine("OK  Automatic update, error and recovery, extra patch check only after a version change");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
