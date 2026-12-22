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

        internal static async void CheckIcon(Forms.NotifyIcon icon)
        {
            try
            {
                Check(icon.Visible && icon.Icon != null, "Missing NotifyIcon");
                if (mode == "--wait")
                {
                    File.WriteAllText("ready", "ok");
                    completed = true;
                    return;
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
                typeof(Forms.NotifyIcon).GetMethod("OnMouseDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(icon, new object[] { new Forms.MouseEventArgs(Forms.MouseButtons.Left, 2, 0, 0, 0) });
                await Until(() => Calls("--updates") == 2, "double-click");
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
            using var owner = Start("--wait");
            Check(SpinWait.SpinUntil(() => File.Exists(Path.Combine(home, "ready")), 5000), "No tray owner");
            using (var duplicate = Start("--duplicate")) Passed(duplicate, 5000);
            ResidentTray.Stop(Path.Combine(home, "other"));
            Check(!owner.WaitForExit(200), "Stopped a different profile");
            ResidentTray.Stop(home.ToUpperInvariant() + "\\");
            Passed(owner, 5000);
            Console.WriteLine("OK  NotifyIcon colours, tooltip, menu, double-click, patch debounce, single instance, stop");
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
