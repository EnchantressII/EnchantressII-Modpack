using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using Forms = System.Windows.Forms;

namespace Pack
{
    // Let the real download queue wait for cancellation even on an instant local mirror.
    internal sealed partial class Feed
    {
        internal SemaphoreSlim TestSlots => slots;
    }

    // Exercise WPF and the actual NotifyIcon in a disposable demo profile.
    // No OS startup task or real game is involved.
    internal sealed partial class MainWindow
    {
        static async Task Until(Func<bool> done, string message)
        {
            var elapsed = Stopwatch.StartNew();
            while (!done())
            {
                if (elapsed.ElapsedMilliseconds > 12000) throw new TimeoutException(message);
                await Task.Delay(20);
            }
        }

        internal static void InvokeMenu(Forms.NotifyIcon icon, string text)
        {
            var command = icon.ContextMenu.MenuItems.Cast<Forms.MenuItem>()
                .Single(i => i.Text == text && i.Visible && i.Enabled);
            command.PerformClick();
        }

        const BindingFlags IconFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        readonly List<Forms.NotifyIcon> testIcons = new List<Forms.NotifyIcon>();

        async Task<Forms.NotifyIcon> CloseToTray()
        {
            window.Close();
            await Until(() => HiddenToTray && !window.IsVisible && Tray?.Visible == true, "Close to tray");
            var field = typeof(WaitTray).GetFields(IconFlags).Single(f => f.FieldType == typeof(Forms.NotifyIcon));
            var icon = (Forms.NotifyIcon)field.GetValue(Tray);
            if (Closed || !icon.Visible || testIcons.Any(i => i.Visible))
                throw new InvalidOperationException("Expected exactly one visible tray icon");
            ResidentTray.CheckDpi(icon);
            testIcons.Add(icon);
            return icon;
        }

        async Task ExitDuringDownload()
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            reset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var item = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
            Select(item, true);
            var slots = feed.TestSlots;
            int held = 0;
            while (slots.Wait(0)) held++;
            if (held == 0) throw new InvalidOperationException("No download slots available");
            try
            {
                Apply(confirmed: true);
                if (!applying || !Downloading || Text("ApplyLabel").Text != "Отменить")
                    throw new InvalidOperationException("Expected an active download");
                var token = transfer.Token;
                var icon = await CloseToTray();
                if (token.IsCancellationRequested)
                    throw new InvalidOperationException("Closing to tray canceled the download");
                InvokeMenu(icon, "Выход");
                await Until(() => Closed, "One Exit click did not finish canceling the download");
                var cache = Path.Combine(desktopHome, "cache");
                if (!token.IsCancellationRequested || Downloading || applying || HiddenToTray || icon.Visible ||
                    File.Exists(Path.Combine(target, item.file)) ||
                    (Directory.Exists(cache) && Directory.EnumerateFiles(cache)
                        .Any(path => path.EndsWith(".part") || path.EndsWith(".pkg"))))
                    throw new InvalidOperationException("Exit left a transfer, tray icon or package behind");
            }
            finally
            {
                transfer?.Cancel();
                slots.Release(held);
            }
        }

        internal async Task<Forms.NotifyIcon> BeginTrayTest()
        {
            if (selected.Count != 1 || selected.Values.Single().item.key != "Enchantress_Settings" ||
                !selected.Values.Single().preset || Downloading || !ReadyToInstall)
                throw new InvalidOperationException("Expected Settings as the only default choice");
            reset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (selected.Count != 0 || ReadyToInstall)
                throw new InvalidOperationException("Reset did not clear the default choice");

            async Task Restore(Forms.NotifyIcon icon, bool leftClick)
            {
                void Click(Forms.MouseButtons button) =>
                    typeof(Forms.NotifyIcon).GetMethod("OnMouseClick", IconFlags).Invoke(icon,
                        new object[] { new Forms.MouseEventArgs(button, 1, 0, 0, 0) });
                Click(Forms.MouseButtons.Right);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (!HiddenToTray || window.IsVisible || !icon.Visible)
                    throw new InvalidOperationException("Right-click restored the window");
                if (leftClick) Click(Forms.MouseButtons.Left);
                else InvokeMenu(icon, "Открыть");
                await Until(() => !HiddenToTray && window.IsVisible && window.WindowState != WindowState.Minimized,
                    "Restore through the tray icon");
                if (Closed || Tray?.Visible == true || testIcons.Any(i => i.Visible))
                    throw new InvalidOperationException("A previous icon survived restore");
            }

            // The first window remains open so we can inspect the second after its natural close.
            await new MainWindow(true).ExitDuringDownload();
            Console.WriteLine("OK  One tray exit canceled the in-flight download without installing");

            foreach (bool startup in new[] { false, true, false })
            {
                if (startTray.IsChecked != startup)
                {
                    startTray.IsChecked = startup;
                    startTray.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Until(() => desktop.tray == startup && startTray.IsEnabled, "Demo startup preference");
                }
                bool taskbar = window.ShowInTaskbar;
                window.WindowState = WindowState.Minimized;
                await Task.Delay(60);
                if (window.WindowState != WindowState.Minimized || !window.IsVisible || HiddenToTray ||
                    window.ShowInTaskbar != taskbar || Tray != null || !visualsPaused)
                    throw new InvalidOperationException("Minimize should keep the window on the taskbar");
                ActivateWindow();
                await Until(() => window.WindowState == WindowState.Normal && !visualsPaused, "Restore minimized window");
                for (int i = 0; i < 2; i++)
                {
                    await Restore(await CloseToTray(), i == 0);
                    if (Waiting || ReadyToInstall || startTray.IsChecked != startup ||
                        DesktopOptions.Read(desktopHome).tray != startup)
                        throw new InvalidOperationException("Hide changed startup or installation state");
                }
            }

            window.WindowState = WindowState.Maximized;
            for (int i = 0; i < 2; i++)
            {
                await Restore(await CloseToTray(), i == 0);
                if (window.WindowState != WindowState.Maximized)
                    throw new InvalidOperationException("Lost maximized state after tray restore");
            }
            window.WindowState = WindowState.Normal;
            Console.WriteLine("OK  Repeated tray restore retained maximized state");

            var item = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
            Select(item, true);
            await Task.Yield();
            var cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sandbox", "cache");
            if (!ReadyToInstall || Downloading || (Directory.Exists(cache) && Directory.EnumerateFiles(cache, "*.pkg").Any()))
                throw new InvalidOperationException("Selection must be ready without fetching packages");
            WaitForExit();
            await Task.Yield();
            if (!Waiting || !window.IsVisible || HiddenToTray || Tray?.Visible == true || Closed)
                throw new InvalidOperationException("Waiting hid or closed the WPF window");
            window.WindowState = WindowState.Minimized;
            await Task.Delay(40);
            if (!Waiting || HiddenToTray || !window.IsVisible || Tray != null)
                throw new InvalidOperationException("Minimize during wait sent the window to the tray");
            var pending = await CloseToTray();
            bool CanCancel() => pending.ContextMenu.MenuItems.Cast<Forms.MenuItem>()
                .Any(command => command.Visible && command.Enabled && command.Text == "Отменить установку");
            if (!CanCancel()) throw new InvalidOperationException("Missing deferred install cancel command");
            await Until(() => !Waiting && !applying && !Downloading && File.Exists(Path.Combine(target, item.file)),
                "Deferred installation did not finish");
            if (CanCancel()) throw new InvalidOperationException("Cancel command still visible after install");
            if (Closed || window.IsVisible || !HiddenToTray || !pending.Visible)
                throw new InvalidOperationException("Deferred installation changed the user's minimized state");
            await Restore(pending, false);
            return await CloseToTray();
        }
    }

    internal static class TraySmoke
    {
        [STAThread]
        public static int Main()
        {
            var here = AppDomain.CurrentDomain.BaseDirectory;
            if (!File.Exists(Path.Combine(here, "isolated-test"))) return 2;
            var app = new Application();
            var ui = new MainWindow(true);
            var window = ui.window;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            Forms.NotifyIcon icon = null;
            var exit = new Stopwatch();
            bool started = false;
            window.ContentRendered += async (s,e) => {
                if (started) return;
                started = true;
                try {
                    icon = await ui.BeginTrayTest();
                    exit.Start();
                    MainWindow.InvokeMenu(icon, "Выход");
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            if (app.Run(window) != 0 || !ui.Closed || ui.HiddenToTray || icon == null || icon.Visible ||
                exit.ElapsedMilliseconds > 3000)
                return 1;
            Console.WriteLine($"OK  Native taskbar minimize, close to tray, single left-click, restore, deferred install and one-click exit in {exit.ElapsedMilliseconds} ms");
            return 0;
        }
    }
}
