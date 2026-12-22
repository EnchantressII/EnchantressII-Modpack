using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Pack
{
    // This opt-in test contacts the public catalog only, without activating Windows settings.
    static class DesktopUsage
    {
        static void Check(bool state, string error)
        {
            if (!state) throw new Exception(error);
        }

        static int Main(string[] args)
        {
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                var dir = Path.GetFullPath(Environment.CurrentDirectory);
                var local = Path.Combine(dir, "User", "AppData", "Local");
                var home = Path.Combine(local, "EnchantressII", "Modpack");
                var exe = Path.Combine(dir, "Installer.exe");
                Check(args.Length == 0 && File.Exists(Path.Combine(dir, "isolated-test")) &&
                      new DirectoryInfo(dir).Name.StartsWith("eii-usage-") &&
                      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) == local &&
                      !File.Exists(Path.Combine(home, "auto.json")) && !File.Exists(Path.Combine(home, "promo.dat")),
                      "Run via tests/usage.py with a fresh profile");
                var asm = Assembly.LoadFile(exe);
                Check((string)asm.GetType("Pack.AutoUpdate").GetProperty("Home").GetValue(null) == home,
                      "Unisolated installer");
                Process Start(string mode) => Process.Start(new ProcessStartInfo(exe, mode) {
                    WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true
                });
                void Measure(string name, string command)
                {
                    var clock = Stopwatch.StartNew();
                    using var worker = Start(command);
                    long peak = 0, privateBytes = 0;
                    while (!worker.WaitForExit(10))
                    {
                        worker.Refresh();
                        try
                        {
                            peak = Math.Max(peak, worker.PeakWorkingSet64);
                            privateBytes = Math.Max(privateBytes, worker.PrivateMemorySize64);
                        }
                        catch (InvalidOperationException) when (worker.HasExited) { }
                        Check(clock.Elapsed.TotalSeconds < 150, "Worker timeout");
                    }
                    Console.WriteLine($"{name}: peak WS {peak/1048576d:F2} MiB, peak private {privateBytes/1048576d:F2} MiB, " +
                         $"CPU {worker.TotalProcessorTime.TotalMilliseconds:F1} ms, wall {clock.Elapsed.TotalSeconds:F2} s, exited {worker.ExitCode}");
                    Check(worker.ExitCode == 0, "Worker error");
                }

                var prefs = Path.Combine(home, "desktop.json");
                File.WriteAllText(prefs, "{\"notify\":true,\"tray\":false}");
                Measure("Cold", "--auto-update");
                Check(File.ReadAllText(Path.Combine(home, "last-check.txt")).Contains("актуальны"),
                      "Unexpected public release or local client");
                Measure("Warm", "--check-now");
                Check(!Directory.EnumerateFiles(home, "*.pkg", SearchOption.AllDirectories).Any(), "Unexpected mod request");
                File.WriteAllText(prefs, "{\"notify\":false,\"tray\":true}");
                using var tray = Start("--tray");
                try
                {
                    Thread.Sleep(3500);
                    Check(!tray.HasExited, "Tray did not start");
                    var start = tray.TotalProcessorTime;
                    Thread.Sleep(10000);
                    tray.Refresh();
                    var used = tray.TotalProcessorTime - start;
                    Console.WriteLine($"Tray: WS {tray.WorkingSet64/1048576d:F2} MiB, private {tray.PrivateMemorySize64/1048576d:F2} MiB, " +
                        $"CPU {used.TotalMilliseconds:F2} ms / 10 s");
                    var modules = tray.Modules.Cast<ProcessModule>().Select(m => m.ModuleName);
                    Check(!modules.Any(s => s.StartsWith("PresentationFramework") || s.StartsWith("PresentationCore")), "WPF loaded");
                    using var duplicate = Start("--tray");
                    Check(duplicate.WaitForExit(5000) && duplicate.ExitCode == 0 && !tray.HasExited, "Duplicate tray");
                }
                finally
                {
                    var stop = asm.GetType("Pack.ResidentTray").GetMethod("Stop", BindingFlags.Static | BindingFlags.NonPublic);
                    stop.Invoke(null, new object[] { home });
                    Check(tray.WaitForExit(5000) && tray.ExitCode == 0, "Tray did not exit");
                }
                Console.WriteLine("OK  No idle worker, no WPF in tray, no extra copy, no .pkg");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
