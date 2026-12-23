#if !ISOLATED_TESTS
#error Run only in an isolated test build
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pack
{
    internal static class BackgroundTests
    {
        static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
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
            ui.OpenUpdates();
            var until = DateTime.UtcNow.AddSeconds(12);
            while (!Get<Button>("Check").IsEnabled)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                    new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(10);
                Need(DateTime.UtcNow < until, "WPF sync timed out");
            }
            var alerts = Get<CheckBox>("UpdateAlerts");
            var icon = Get<CheckBox>("StartTray");
            var auto = Get<CheckBox>("AutoUpdate");
            Need(Get<RadioButton>("Updates").IsChecked == true && alerts.IsChecked == false &&
                icon.IsChecked == false && auto.IsChecked == false, "Opt-in defaults");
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
                var feed = new Feed(catalog, Path.Combine(home, "cache"), testEndpoint: args[0]);
                var auto = new AutoUpdate(home, catalog, feed, true);
                bool game = false;
                Installer.TestClientRunning = requested => { Need(requested == client, "Real client"); return game; };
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
