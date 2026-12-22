using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Forms = System.Windows.Forms;

namespace Pack
{
    // A standalone STA message loop. Only the worker and installer read the catalog or use the network.
    internal static partial class ResidentTray
    {
        // The worker path changes with every installer upgrade. The profile and Windows session do not.
        static string Instance(string home)
        {
            string path = Path.GetFullPath(home).TrimEnd('\\', '/').ToUpperInvariant();
            using var hash = SHA256.Create();
            return @"Local\EnchantressII_Tray_" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path)));
        }

        static bool Acquire(Mutex gate, int timeout)
        {
            try { return gate.WaitOne(timeout); }
            catch (AbandonedMutexException) { return true; }
        }

        internal static void Stop(string home)
        {
            string name = Instance(home);
            if (!EventWaitHandle.TryOpenExisting(name + "_Stop", out var signal)) return;
            using (signal) signal.Set();
            // Wait for the old icon to be removed before its replacement starts.
            if (!Mutex.TryOpenExisting(name, out var gate)) return;
            using (gate)
                if (Acquire(gate, 3000)) gate.ReleaseMutex();
        }

        internal static int Run(string home, Func<bool> enabled = null)
        {
            try
            {
                string name = Instance(home);
                using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, name + "_Stop");
                using var gate = new Mutex(false, name);
                if (!Acquire(gate, 0)) return 0;
                try { if (enabled == null || enabled()) Show(Directory.CreateDirectory(home).FullName, signal); }
                finally { gate.ReleaseMutex(); }
                return 0;
            }
            catch (Exception) { return 1; } // A background worker must never present a modal dialog.
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        // Recolour the purple ink of the original logo in proportion to blue minus green.
        // Neutral areas, including the white gear, keep their original colour.
        static Icon Tint(Image logo, float red, float green, float blue)
        {
            using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var colours = new ImageAttributes())
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                colours.SetColorMatrix(new ColorMatrix {
                    Matrix10 = -red, Matrix11 = 1 - green, Matrix12 = -blue,
                    Matrix20 = red, Matrix21 = green, Matrix22 = 1 + blue
                });
                graphics.DrawImage(logo, new Rectangle(0, 0, 32, 32), 0, 0, logo.Width, logo.Height,
                    GraphicsUnit.Pixel, colours);
            }
            var handle = bitmap.GetHicon();
            try { return (Icon)Icon.FromHandle(handle).Clone(); }
            finally { DestroyIcon(handle); }
        }

        static string Tooltip(string summary)
        {
            string text = "EnchantressII • " + summary;
            // .NET Framework NotifyIcon supports up to 63 UTF-16 code units.
            if (text.Length <= 63) return text;
            return text.Substring(0, char.IsHighSurrogate(text[61]) ? 61 : 62) + "…";
        }

        // Debounce bursts of writes and atomic renames. No timer runs while idle.
        sealed class Watch : IDisposable
        {
            readonly FileSystemWatcher changes;
            readonly Forms.Timer timer;
            bool disposed;

            public Watch(string directory, string file, Action<Action> post, Action refresh, int delay = 120,
                bool readAtStart = true)
            {
                changes = new FileSystemWatcher(directory, file) {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                timer = new Forms.Timer { Interval = delay };
                int retries = 0;
                void Changed(object sender, EventArgs args) => post(() => {
                    if (disposed) return;
                    retries = 0;
                    timer.Stop();
                    timer.Start();
                });
                void Update(object sender, EventArgs args)
                {
                    timer.Stop();
                    if (disposed) return;
                    try { refresh(); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        if (++retries <= 4) timer.Start();
                    }
                }
                timer.Tick += Update;
                changes.Changed += Changed;
                changes.Created += Changed;
                changes.Deleted += Changed;
                changes.Renamed += Changed;
                changes.Error += Changed;
                try
                {
                    changes.EnableRaisingEvents = true;
                    if (readAtStart) Update(null, EventArgs.Empty);
                }
                catch { Dispose(); throw; }
            }

            public void Dispose()
            {
                disposed = true;
                changes.Dispose();
                timer.Dispose();
            }
        }

        static (string first, string second) Read(string file)
        {
            try
            {
                using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > 4096) return default;
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return (reader.ReadLine()?.Trim(), reader.ReadLine()?.Trim());
            }
            catch (FileNotFoundException) { return default; }
        }

        static void Show(string home, WaitHandle stop)
        {
            Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.ThrowException);
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream("brand.png");
            using var logo = Image.FromStream(stream);
            using var idle = Tint(logo, 0, 0, 0);
            using var available = Tint(logo, .91f, .5f, -1.12f);
            using var installed = Tint(logo, -.34f, .94f, -.3f);
            using var error = Tint(logo, .89f, .07f, -.86f);
            using var dispatcher = new Forms.Control();
            dispatcher.CreateControl();
            using var menu = new Forms.ContextMenu();
            using var icon = new Forms.NotifyIcon { ContextMenu = menu, Icon = idle, Text = "EnchantressII" };

            void Refresh()
            {
                var (state, text) = Read(Path.Combine(home, "tray-state.txt"));
                icon.Icon = state == "available" ? available : state == "installed" ? installed :
                    state == "error" ? error : idle;
                icon.Text = Tooltip(string.IsNullOrWhiteSpace(text) ? "Модпак" : text);
            }

            void Launch(string argument)
            {
                try
                {
                    using var process = Process.Start(new ProcessStartInfo(assembly.Location, argument) {
                        UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(assembly.Location),
                        CreateNoWindow = true
                    });
                }
                catch (Exception ex) when (ex is Win32Exception || ex is IOException || ex is InvalidOperationException)
                {
                    icon.Icon = error;
                    icon.Text = Tooltip("Не удалось запустить установщик");
                }
            }

            void Post(Action action)
            {
                try { dispatcher.BeginInvoke(action); }
                catch (InvalidOperationException) { /* Message loop has ended. */ }
            }
            Watch patch = null;
            string watching = null;
            void WatchClient()
            {
                var path = Read(Path.Combine(home, "watch-client.txt")).first;
                if (string.Equals(watching, path, StringComparison.OrdinalIgnoreCase)) return;
                patch?.Dispose();
                patch = null;
                watching = null;
                // This file may select a local directory, never a command or network share.
                if (path == null || path.Length < 3 || path[1] != ':' || path[2] != '\\') return;
                try
                {
                    var drive = new DriveInfo(path.Substring(0, 3));
                    if (drive.DriveType == DriveType.Network || !Directory.Exists(path)) return;
                    patch = new Watch(path, "version.xml", Post, () => Launch("--patch-check"),
                        delay: 5000, readAtStart: false);
                    watching = path;
                }
                catch (ArgumentException) { /* Invalid client path. */ }
            }
            using var status = new Watch(home, "tray-state.txt", Post, Refresh);
            using var client = new Watch(home, "watch-client.txt", Post, WatchClient);
            menu.MenuItems.Add("Открыть", (s, e) => Launch("--updates"));
            menu.MenuItems.Add("Проверить сейчас", (s, e) => Launch("--check-now"));
            menu.MenuItems.Add("-");
            menu.MenuItems.Add("Выход", (s, e) => Forms.Application.ExitThread());
            icon.MouseDoubleClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Launch("--updates"); };
            icon.Visible = true;
            var registration = ThreadPool.RegisterWaitForSingleObject(stop,
                (s, t) => Post(Forms.Application.ExitThread), null, Timeout.Infinite, true);
            try
            {
                OnReady(dispatcher, icon);
                Forms.Application.Run();
            }
            finally
            {
                registration.Unregister(null);
                patch?.Dispose();
                icon.Visible = false;
            }
        }

        static partial void OnReady(Forms.Control dispatcher, Forms.NotifyIcon icon);
    }
}
