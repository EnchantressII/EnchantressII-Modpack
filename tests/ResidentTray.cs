using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace Pack
{
    internal static partial class ResidentTray
    {
        static partial void OnReady(Forms.Control dispatcher, Forms.NotifyIcon icon)
            => dispatcher.BeginInvoke(new Action(() => ResidentTrayTests.CheckIcon(icon)));
    }

    // The test executable doubles as the worker and as a stand-in for both menu actions.
    // All child processes are copies in a unique temporary profile, with no real game or installer.
    internal static class ResidentTrayTests
    {
        static readonly string Here = AppDomain.CurrentDomain.BaseDirectory;
        static string mode;
        static Exception failure;
        static bool completed;

        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        static async Task Until(Func<bool> done, string description, int timeout = 3000)
        {
            var elapsed = Stopwatch.StartNew();
            while (!done())
            {
                Check(elapsed.ElapsedMilliseconds < timeout, "Timeout: " + description);
                await Task.Delay(50);
            }
        }

        static void Write(string file, string text)
        {
            File.WriteAllText(file + ".part", text);
            if (File.Exists(file)) File.Replace(file + ".part", file, null);
            else File.Move(file + ".part", file);
        }

        static Color Ink(Forms.NotifyIcon icon)
        {
            using var bitmap = icon.Icon.ToBitmap();
            return bitmap.GetPixel(bitmap.Width * 18 / 32, bitmap.Height * 9 / 32);
        }

        static void Click(Forms.NotifyIcon icon, Forms.MouseButtons button = Forms.MouseButtons.Left) =>
            typeof(Forms.NotifyIcon).GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(icon, new object[] { new Forms.MouseEventArgs(button, 1, 0, 0, 0) });

        static async Task CheckWindowCommands(Forms.NotifyIcon icon)
        {
            var menu = icon.ContextMenu;
            var items = menu.MenuItems;
            var cancel = items.Cast<Forms.MenuItem>().Single(i => i.Text == "Отменить ожидание");
            bool Waiting()
            {
                typeof(Forms.ContextMenu).GetMethod("OnPopup", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(menu, new object[] { EventArgs.Empty });
                return cancel.Visible;
            }
            Check(!Waiting(), "Cancel visible outside a deferred installation");
            // A second executable and both ways of opening from the icon must
            // all reach the window owned by the parent process.
            void Duplicate()
            {
                using var second = ResidentTray.WindowSession.TryOpen(Here.ToUpperInvariant(), () => {}, () => {}, () => {});
                Check(second == null, "Duplicate installer acquired the window");
            }
            Click(icon, Forms.MouseButtons.Right);
            await Task.Delay(150);
            Check(!Waiting(), "Right-click activated the window");
            foreach (Action open in new Action[] { Duplicate, items[0].PerformClick, () => Click(icon) })
            {
                open();
                await Until(Waiting, "window activation");
                cancel.PerformClick();
                await Until(() => !Waiting(), "waiting cancellation");
            }
            Check(Directory.GetFiles(Here, "--updates-*.call").Length == 2, "Launched a duplicate installer");
            items[items.Count - 1].PerformClick();
            Check(!icon.Visible, "Exit left the icon visible");
        }

        internal static async void CheckIcon(Forms.NotifyIcon icon)
        {
            try
            {
                Check(icon.Visible && icon.Icon != null, "Missing NotifyIcon");
                ResidentTray.CheckDpi(icon);
                ResidentTray.CheckIconSizes();
                if (mode == "--commands")
                {
                    await CheckWindowCommands(icon);
                    completed = true;
                    return;
                }
                if (mode == "--wait")
                {
                    File.WriteAllText("ready", "ok");
                    completed = true;
                    return;
                }
                if (mode == "--unexpected-stop")
                {
                    // Abandon the mutex and the visibility events without leaving a stale shell icon.
                    icon.Visible = false;
                    Environment.Exit(0);
                }
                Check(mode == "--test", "Duplicate tray opened");
                Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a =>
                    a.GetName().Name == "PresentationFramework" || a.GetName().Name == "PresentationCore"),
                    "WPF loaded");
                var colour = Ink(icon);
                Check(colour.B > colour.R && colour.R > colour.G, "Expected purple " + colour);
                using var process = Process.GetCurrentProcess();
                await Task.Delay(1000); // Exclude startup and first-use JIT work from the idle sample.
                var cpu = process.TotalProcessorTime;
                await Task.Delay(1500);
                process.Refresh();
                File.WriteAllText("memory", $"Idle working set {process.WorkingSet64 / 1048576d:F1} MiB, " +
                    $"private {process.PrivateMemorySize64 / 1048576d:F1} MiB, " +
                    $"CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms over 1.5 s");

                const string state = "tray-state.txt", client = "watch-client.txt";
                string first = Directory.CreateDirectory("first").FullName;
                string second = Directory.CreateDirectory("second").FullName;
                Write(client, first);
                Write(state, "available\nДва обновления");
                await Until(() => icon.Text.Contains("Два обновления"), "available");
                colour = Ink(icon);
                Check(colour.R > colour.G && colour.G > colour.B, "Expected orange " + colour);
                await Task.Delay(250);
                Write(Path.Combine(first, "version.xml"), "old");
                await Task.Delay(250);
                Write(client, second);
                Write(state, "installed\nГотово");
                await Until(() => icon.Text.Contains("Готово"), "installed");
                colour = Ink(icon);
                Check(colour.G > colour.B && colour.B > colour.R, "Expected turquoise " + colour);
                await Task.Delay(250);
                for (int i = 0; i < 3; i++)
                {
                    Write(Path.Combine(second, "version.xml"), i.ToString());
                    await Task.Delay(75);
                }
                File.WriteAllText(state, "error\nОшибка " + new string('x', 100));
                await Until(() => icon.Text.Contains("Ошибка"), "error");
                colour = Ink(icon);
                Check(colour.R > 2 * colour.G && colour.R > 2 * colour.B && icon.Text.Length <= 63,
                    "Expected red and a short tooltip " + colour);
                File.Delete(state);
                await Until(() => Ink(icon).B > Ink(icon).R, "idle after deletion");

                int Calls(string arg) => Directory.GetFiles(Here, arg + "-*.call").Length;
                var items = icon.ContextMenu.MenuItems;
                items[0].PerformClick();
                await Until(() => Calls("--updates") == 1, "Open");
                Click(icon, Forms.MouseButtons.Right);
                await Task.Delay(150);
                Check(Calls("--updates") == 1, "Right-click opened an installer");
                Click(icon);
                await Until(() => Calls("--updates") == 2, "single left-click");
                items[1].PerformClick();
                await Until(() => Calls("--check-now") == 1, "Check now");
                Check(Calls("--patch-check") == 0, "Patch check before debounce");
                await Until(() => Calls("--patch-check") > 0, "version.xml", 8000);
                await Task.Delay(500);
                Check(Calls("--patch-check") == 1, "Duplicate patch check or old watcher survived");
                completed = true;
                items[items.Count - 1].PerformClick();
            }
            catch (Exception ex) { failure = ex; Forms.Application.ExitThread(); }
        }

        static void Verify(string home)
        {
            var concurrent = new ResidentTray.WindowSession[8];
            try
            {
                Parallel.For(0, concurrent.Length, i => {
                    concurrent[i] = ResidentTray.WindowSession.TryOpen(Path.Combine(home, "startup"),
                        () => {}, () => {}, () => {});
                });
                Check(concurrent.Count(s => s != null) == 1, "Concurrent startup elected multiple windows");
            }
            finally { foreach (var opened in concurrent) opened?.Dispose(); }
            var worker = Path.Combine(home, "worker.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location, worker);
            File.WriteAllText(Path.Combine(home, "isolated-test"), "tray");
            Process Start(string argument) => Process.Start(new ProcessStartInfo(worker, argument) {
                WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true
            });
            void Passed(Process child, int timeout)
            {
                Check(child.WaitForExit(timeout), "Tray did not exit");
                Check(child.ExitCode == 0, "Tray failure: " + child.StandardError.ReadToEnd());
            }
            using (var test = Start("--test")) Passed(test, 25000);
            Console.WriteLine(File.ReadAllText(Path.Combine(home, "memory")));
            int activations = 0, exits = 0, cancels = 0, wrongThread = 0;
            ResidentTray.WindowSession session = null;
            void Count(ref int calls)
            {
                if (!Thread.CurrentThread.IsThreadPoolThread) Interlocked.Increment(ref wrongThread);
                Interlocked.Increment(ref calls);
            }
            using var window = session = ResidentTray.WindowSession.TryOpen(home,
                () => { Count(ref activations); session.SetWaiting(true); },
                () => Count(ref exits),
                () => { Count(ref cancels); session.SetWaiting(false); });
            Check(window != null && !window.ResidentVisible, "A stopped icon was reported visible");
            using var other = ResidentTray.WindowSession.TryOpen(Path.Combine(home, "other"),
                () => Count(ref wrongThread), () => Count(ref wrongThread), () => Count(ref wrongThread));
            Check(other != null, "A distinct profile cannot open its own window");
            using (var commands = Start("--commands")) Passed(commands, 18000);
            Check(SpinWait.SpinUntil(() => Volatile.Read(ref exits) == 1, 2000), "Exit did not reach the window");
            Check(activations == 3 && cancels == 3 && wrongThread == 0, "Incorrect command delivery");
            Check(!window.ResidentVisible && !ResidentTray.IsRunning(home) && window.TryOwnFallback(),
                "Exit did not release tray ownership");
            using var owner = Start("--wait");
            Check(SpinWait.SpinUntil(() => window.ResidentStartingOrRunning, 3000), "No handoff request");
            Check(!window.ResidentVisible && !other.ResidentStartingOrRunning, "Resident overlapped a fallback icon");
            window.ReleaseFallback();
            Check(SpinWait.SpinUntil(() => File.Exists(Path.Combine(home, "ready")), 5000), "No tray owner");
            Check(window.ResidentVisible && !other.ResidentVisible && !window.TryOwnFallback(),
                "Visibility leaked across profiles or a second icon could be created");
            using (var duplicate = Start("--duplicate")) Passed(duplicate, 5000);
            ResidentTray.Stop(Path.Combine(home, "other"));
            Check(!owner.WaitForExit(200), "Stopped a different profile");
            ResidentTray.Stop(home.ToUpperInvariant() + "\\");
            Passed(owner, 5000);
            Check(!window.ResidentVisible && exits == 1, "Programmatic stop closed the installer");
            using (var lost = Start("--unexpected-stop")) Passed(lost, 5000);
            Check(!window.ResidentVisible && !ResidentTray.IsRunning(home) && window.TryOwnFallback() && exits == 1,
                "Unexpected resident exit blocked fallback recovery");
            window.ReleaseFallback();
            Console.WriteLine("OK  Fallback handoff, no duplicate ownership and recovery after unexpected exit");
            Console.WriteLine("OK  NotifyIcon colours, tooltip, menu, single left-click, right-click, patch debounce, single instance, window commands, stop");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length != 0)
                {
                    Check(File.Exists(Path.Combine(Here, "isolated-test")) &&
                        new DirectoryInfo(Here).Name.StartsWith("eii-tray-"), "Missing isolated profile");
                    mode = args.Single();
                    if (mode == "--updates" || mode == "--check-now" || mode == "--patch-check")
                    {
                        File.WriteAllText(Path.Combine(Here, mode + "-" + Guid.NewGuid().ToString("N") + ".call"), mode);
                        return 0;
                    }
                    int result = ResidentTray.Run(Here);
                    if (failure != null) throw failure;
                    Check(completed || mode == "--duplicate", "Unexpected tray exit");
                    return result;
                }
                var temp = Path.GetFullPath(Path.GetTempPath());
                string home = Path.Combine(temp, "eii-tray-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                try { Verify(home); }
                finally
                {
                    ResidentTray.Stop(home);
                    if (Path.GetFullPath(home) == home && Directory.GetParent(home).FullName == temp.TrimEnd('\\'))
                        Directory.Delete(home, true);
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
