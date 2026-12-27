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

        // The installer can run from a download or a worker folder. Keep window
        // commands local to this Windows session, profile and installer version.
        static string Channel(string home) => Instance(home) + "_v" + Assembly.GetExecutingAssembly().GetName().Version;

        internal static bool IsRunning(string home) => IsSet(Channel(home) + "_Resident");
        internal static bool HasWindow(string home, Version version)
        {
            string channel = Instance(home) + "_v" + version.ToString(3) + ".0";
            if (!EventWaitHandle.TryOpenExisting(channel + "_Activate", out var signal)) return false;
            signal.Dispose();
            return true;
        }

        static bool Send(string name)
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var signal)) return false;
            using (signal) return signal.Set();
        }

        static bool IsSet(string name)
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var signal)) return false;
            using (signal) return signal.WaitOne(0);
        }

        internal sealed class WindowSession : IDisposable
        {
            readonly string channel;
            readonly EventWaitHandle activate, exit, cancel, waiting;
            readonly RegisteredWaitHandle onActivate, onExit, onCancel;
            Mutex fallback;
            int disposed;

            internal static WindowSession TryOpen(string home, Action activate, Action exit, Action cancel)
            {
                string channel = Channel(home);
                // Creation elects one owner even if the installer is launched twice
                // before either window has appeared. An early activation stays queued.
                var signal = new EventWaitHandle(false, EventResetMode.AutoReset, channel + "_Activate", out bool owner);
                if (owner) return new WindowSession(channel, signal, activate, exit, cancel);
                using (signal) signal.Set();
                return null;
            }

            WindowSession(string channel, EventWaitHandle signal, Action show, Action close, Action stopWaiting)
            {
                this.channel = channel;
                activate = signal;
                try
                {
                    exit = new EventWaitHandle(false, EventResetMode.AutoReset, channel + "_Exit");
                    cancel = new EventWaitHandle(false, EventResetMode.AutoReset, channel + "_Cancel");
                    waiting = new EventWaitHandle(false, EventResetMode.ManualReset, channel + "_Waiting");
                    onExit = Listen(exit, close);
                    onCancel = Listen(cancel, stopWaiting);
                    onActivate = Listen(activate, show);
                }
                catch { Dispose(); throw; }
            }

            RegisteredWaitHandle Listen(WaitHandle signal, Action command) =>
                ThreadPool.RegisterWaitForSingleObject(signal, (s, t) => {
                    if (Volatile.Read(ref disposed) != 0) return;
                    try { command(); }
                    catch (InvalidOperationException) { /* The UI dispatcher has shut down. */ }
                }, null, Timeout.Infinite, false);

            internal bool ResidentVisible => IsSet(channel + "_Visible");
            internal bool ResidentStartingOrRunning => IsSet(channel + "_Resident");

            // Both the WPF window and the worker own their icons on an STA thread.
            // Serialize the actual NotifyIcon lifetimes, not just the visibility checks.
            internal bool TryOwnFallback()
            {
                if (ResidentStartingOrRunning) return false;
                if (fallback != null) return true;
                var gate = new Mutex(false, channel + "_Icon");
                if (Acquire(gate, 0)) { fallback = gate; return true; }
                gate.Dispose();
                return false;
            }

            internal void ReleaseFallback()
            {
                if (fallback == null) return;
                fallback.ReleaseMutex();
                fallback.Dispose();
                fallback = null;
            }

            internal void SetWaiting(bool waiting)
            {
                if (waiting) this.waiting.Set();
                else this.waiting.Reset();
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                ReleaseFallback();
                onActivate?.Unregister(null);
                onExit?.Unregister(null);
                onCancel?.Unregister(null);
                waiting?.Dispose();
                cancel?.Dispose();
                exit?.Dispose();
                activate.Dispose();
            }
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
                try
                {
                    if (enabled != null && !enabled()) return 0;
                    string channel = Channel(home);
                    // Announce the handoff before waiting for a temporary window icon.
                    // Only this process holds the signal open between checks, so a crash
                    // automatically makes the fallback available again.
                    using var resident = new EventWaitHandle(true, EventResetMode.ManualReset, channel + "_Resident");
                    using var icon = new Mutex(false, channel + "_Icon");
                    if (!Acquire(icon, 5000)) return 1;
                    try
                    {
                        if (!signal.WaitOne(0) && (enabled == null || enabled()))
                            Show(Directory.CreateDirectory(home).FullName, signal);
                    }
                    finally { icon.ReleaseMutex(); }
                }
                finally { gate.ReleaseMutex(); }
                return 0;
            }
            catch (Exception) { return 1; } // A background worker must never present a modal dialog.
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        // The shell displays a small icon. Rasterize from the original PNG once
        // at the system's actual pixel size instead of resampling a 32 px HICON.
        internal static Icon CreateIcon()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png");
            using var logo = Image.FromStream(stream);
            return Tint(logo, Forms.SystemInformation.SmallIconSize.Width, 0, 0, 0);
        }

        // Recolour the purple ink of the original logo in proportion to blue minus green.
        // Neutral areas, including the white gear, keep their original colour.
        static Icon Tint(Image logo, int pixels, float red, float green, float blue)
        {
            using var bitmap = new Bitmap(pixels, pixels, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var colours = new ImageAttributes())
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                colours.SetColorMatrix(new ColorMatrix {
                    Matrix10 = -red, Matrix11 = 1 - green, Matrix12 = -blue,
                    Matrix20 = red, Matrix21 = green, Matrix22 = 1 + blue
                });
                graphics.DrawImage(logo, new Rectangle(0, 0, pixels, pixels), 0, 0, logo.Width, logo.Height,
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
            int pixels = Forms.SystemInformation.SmallIconSize.Width;
            using var idle = Tint(logo, pixels, 0, 0, 0);
            using var available = Tint(logo, pixels, .91f, .5f, -1.12f);
            using var installed = Tint(logo, pixels, -.34f, .94f, -.3f);
            using var error = Tint(logo, pixels, .89f, .07f, -.86f);
            using var dispatcher = new Forms.Control();
            dispatcher.CreateControl();
            using var menu = new Forms.ContextMenu();
            using var icon = new Forms.NotifyIcon { ContextMenu = menu, Icon = idle, Text = "EnchantressII" };
            string channel = Channel(home);
            using var visible = new EventWaitHandle(false, EventResetMode.ManualReset, channel + "_Visible");
            bool closing = false;

            void Refresh()
            {
                var (state, text) = Read(Path.Combine(home, "tray-state.txt"));
                icon.Icon = state == "available" ? available : state == "installed" ? installed :
                    state == "error" ? error : idle;
                icon.Text = Tooltip(string.IsNullOrWhiteSpace(text) ? "Модпак" : text);
            }

            void Launch(string argument)
            {
                if (closing) return;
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

            void Open()
            {
                if (!closing && !Send(channel + "_Activate")) Launch("--updates");
            }

            void Close(bool userExit)
            {
                if (closing) return;
                closing = true;
                visible.Reset();
                icon.Visible = false;
                if (userExit) Send(channel + "_Exit");
                // Let the native popup finish dispatching its click before the
                // message loop and the menu's window handles are torn down.
                Post(Forms.Application.ExitThread);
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
            menu.MenuItems.Add("Открыть", (s, e) => Open());
            menu.MenuItems.Add("Проверить сейчас", (s, e) => Launch("--check-now"));
            var cancel = menu.MenuItems.Add("Отменить ожидание", (s, e) => {
                if (!closing && IsSet(channel + "_Waiting")) Send(channel + "_Cancel");
            });
            cancel.Visible = false;
            menu.Popup += (s, e) => cancel.Visible = IsSet(channel + "_Waiting");
            menu.MenuItems.Add("-");
            menu.MenuItems.Add("Выход", (s, e) => Close(true));
            icon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
            icon.Visible = true;
            visible.Set();
            var registration = ThreadPool.RegisterWaitForSingleObject(stop,
                (s, t) => Post(() => Close(false)), null, Timeout.Infinite, true);
            try
            {
                OnReady(dispatcher, icon);
                Forms.Application.Run();
            }
            finally
            {
                registration.Unregister(null);
                visible.Reset();
                icon.Visible = false;
                patch?.Dispose();
            }
        }

        static partial void OnReady(Forms.Control dispatcher, Forms.NotifyIcon icon);
    }
}
