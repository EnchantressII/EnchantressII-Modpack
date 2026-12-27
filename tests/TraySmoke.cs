using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Pack
{
    // Let the real download queue wait for cancellation even on an instant local mirror.
    internal sealed partial class Feed
    {
        internal SemaphoreSlim TestSlots => slots;
    }

    internal static partial class ResidentTray
    {
        internal static bool TestCancelWaiting(string home) =>
            IsSet(Channel(home) + "_Waiting") && Send(Channel(home) + "_Cancel");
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

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr CaptionMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int ReadStyle(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        static extern uint GetMenuState(IntPtr menu, uint command, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        struct NativeBounds { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeBounds rect);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region, out NativeBounds rect);
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region, int x, int y);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        static void CheckRoundedFrame(IntPtr hwnd)
        {
            var region = CreateRectRgn(0, 0, 0, 0);
            if (region == IntPtr.Zero) throw new InvalidOperationException("Cannot allocate a window region");
            try
            {
                const int complexRegion = 3;
                if (GetWindowRgn(hwnd, region) != complexRegion || GetRgnBox(region, out var box) == 0 ||
                    !GetWindowRect(hwnd, out var frame))
                    throw new InvalidOperationException("Missing rounded native window region");

                // Both rectangles are native pixels. Allow for the exclusive right/bottom GDI bounds.
                if (box.Left != 0 || box.Top != 0 || Math.Abs(box.Right - (frame.Right - frame.Left)) > 1 ||
                    Math.Abs(box.Bottom - (frame.Bottom - frame.Top)) > 1)
                    throw new InvalidOperationException("Window region did not follow the frame size");
                int right = box.Right - 1, bottom = box.Bottom - 1;
                bool Inside(int x, int y) => PtInRegion(region, x, y);
                if (Inside(0, 0) || Inside(right, 0) || Inside(0, bottom) || Inside(right, bottom) ||
                    !Inside(right / 2, 0) || !Inside(right / 2, bottom) ||
                    !Inside(0, bottom / 2) || !Inside(right, bottom / 2))
                    throw new InvalidOperationException($"Expected four clipped corners and intact edges at {box.Right}x{box.Bottom}");
            }
            finally { DeleteObject(region); }
        }

        void CheckNativeFrame()
        {
            var handle = new WindowInteropHelper(window).Handle;
            const int nativeCaption = 0xC00000, maximizeBox = 0x10000, minimizeBox = 0x20000, frame = 0x40000;
            int style = ReadStyle(handle, -16);
            if (window.WindowStyle != WindowStyle.None ||
                (style & (nativeCaption | maximizeBox | minimizeBox | frame)) != (minimizeBox | frame))
                throw new InvalidOperationException($"Unexpected native frame {style:X} in {window.WindowState}");
        }

        void CheckTitleBar()
        {
            window.UpdateLayout();
            CheckNativeFrame();
            var handle = new WindowInteropHelper(window).Handle;
            var header = Find<Border>("TitleBar");
            if (window.WindowState != WindowState.Normal || window.FindName("MaximizeWindow") != null)
                throw new InvalidOperationException("Unexpected window state or maximize button");
            CheckRoundedFrame(handle);
            var menu = GetSystemMenu(handle, false);
            if (menu == IntPtr.Zero || GetMenuState(menu, SC_MAXIMIZE, 0) != uint.MaxValue)
                throw new InvalidOperationException("Unexpected system maximize menu item");
            if (header.PointToScreen(new Point()) != window.PointToScreen(new Point()))
                throw new InvalidOperationException("Unexpected top inset after restore");

            IntPtr ExpectHit(string name, int expected)
            {
                var element = Find<FrameworkElement>(name);
                var p = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                var xy = new IntPtr(((int)p.Y << 16) | ((int)p.X & 0xffff));
                var hit = CaptionMessage(handle, 0x84, IntPtr.Zero, xy).ToInt32();
                if (!element.IsVisible || hit != expected)
                    throw new InvalidOperationException($"{name} hit {hit}, expected {expected}");
                return xy;
            }
            const int client = 1, caption = 2;
            var titlePoint = ExpectHit("TitleVersion", caption);
            ExpectHit("BrandLink", client);
            ExpectHit("MinimizeWindow", client);
            ExpectHit("CloseWindow", client);
            var size = window.RenderSize;
            CaptionMessage(handle, 0xA3, (IntPtr)caption, titlePoint); // WM_NCLBUTTONDBLCLK
            CaptionMessage(handle, 0x112, (IntPtr)0xF030, IntPtr.Zero); // SC_MAXIMIZE
            if (window.WindowState != WindowState.Normal || window.RenderSize != size)
                throw new InvalidOperationException("Caption or system command maximized the window");
        }

        void ClickCaption(string name) =>
            Find<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        void CheckPreviewFocus()
        {
            var preview = list.Children.OfType<Border>()
                .Select(card => LogicalTreeHelper.FindLogicalNode(card, "CardPreview") as Button)
                .First(b => b?.IsVisible == true && b.IsEnabled);
            var close = Find<Button>("PreviewClose");
            var logo = Find<Button>("BrandLink");
            var fire = Find<System.Windows.Shapes.Rectangle>("BrandFire");
            var clan = (Hyperlink)window.FindName("Clan");
            // Mouse clicks also set IsKeyboardFocused. Only keyboard navigation should draw an adorner.
            void CheckTriggers(TriggerCollection triggers, string name)
            {
                bool Focus(DependencyProperty p) => p == UIElement.IsKeyboardFocusedProperty ||
                    p == UIElement.IsKeyboardFocusWithinProperty || p == UIElement.IsFocusedProperty;
                if (triggers.OfType<Trigger>().Any(t => Focus(t.Property)) ||
                    triggers.OfType<MultiTrigger>().Any(t => t.Conditions.Cast<Condition>().Any(c => Focus(c.Property))))
                    throw new InvalidOperationException("Focus changes the appearance of " + name);
            }
            foreach (var button in new[] { preview, close, logo })
            {
                if (!button.Focusable || !button.IsTabStop || button.FocusVisualStyle != window.FindResource("CardKeyboardFocus"))
                    throw new InvalidOperationException("Missing keyboard-only focus on " + button.Name);
                CheckTriggers(button.Template.Triggers, button.Name);
                CheckTriggers(button.Style.Triggers, button.Name);
            }
            CheckTriggers(clan.Style.Triggers, "Clan");
            void CheckBrand()
            {
                // Inspect the destination colors even while a pointer-leave animation is finishing.
                if (!logo.IsMouseOver && ((double)fire.GetAnimationBaseValue(UIElement.OpacityProperty) != 0 ||
                    Find<Image>("Brand").Source != window.Icon))
                    throw new InvalidOperationException("Logo recolored without hover");
                if (!clan.IsMouseOver && (!(clan.Foreground is LinearGradientBrush brush) ||
                    brush.GradientStops.Count < 2 || brush.GradientStops.Any(stop =>
                        (Color)stop.GetAnimationBaseValue(GradientStop.ColorProperty) != Color.FromRgb(0x8B,0x6D,0xFF))))
                    throw new InvalidOperationException("Nickname recolored without hover");
            }
            // This window is normally shown without activation. Never take focus from another app.
            bool ownsFocus = window.IsActive && window.IsKeyboardFocusWithin;
            if (ownsFocus)
            {
                if (!logo.Focus()) throw new InvalidOperationException("Cannot focus logo");
                CheckBrand();
                if (!clan.Focus()) throw new InvalidOperationException("Cannot focus nickname");
                CheckBrand();
                if (!preview.Focus()) throw new InvalidOperationException("Cannot focus preview");
            }
            else close.Focusable = false;
            try
            {
                preview.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (!overlay.IsVisible || (ownsFocus && (previousFocus != preview || !close.IsKeyboardFocused)))
                    throw new InvalidOperationException("Preview did not open with the expected return target");
                close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (overlay.IsVisible || (ownsFocus && !preview.IsKeyboardFocused))
                    throw new InvalidOperationException("Closing preview lost the originating button");
            }
            finally { if (!ownsFocus) close.ClearValue(UIElement.FocusableProperty); }
            var frame = (Border)preview.Template.FindName("B", preview);
            if (frame.BorderBrush is SolidColorBrush edge && edge.Color == ((SolidColorBrush)cyan).Color)
                throw new InvalidOperationException("Cyan focus border remained after preview");
            CheckBrand();
        }

        async Task<Forms.NotifyIcon> CloseToTray(bool caption = false)
        {
            if (caption) ClickCaption("CloseWindow");
            else window.Close();
            await Until(() => HiddenToTray && !window.IsVisible && Tray?.Visible == true, "Close to tray");
            if (crestClock != null) await Until(() => crestClock.IsPaused, "Pause crest in tray");
            return CurrentIcon();
        }

        Forms.NotifyIcon CurrentIcon()
        {
            if (Closed || Tray?.Visible != true) throw new InvalidOperationException("Missing local tray icon");
            var field = typeof(WaitTray).GetFields(IconFlags).Single(f => f.FieldType == typeof(Forms.NotifyIcon));
            var icon = (Forms.NotifyIcon)field.GetValue(Tray);
            if (!icon.Visible || testIcons.Any(i => i != icon && i.Visible) || windowSession?.ResidentVisible == true)
                throw new InvalidOperationException("Expected exactly one visible tray icon");
            ResidentTray.CheckDpi(icon);
            if (!testIcons.Contains(icon)) testIcons.Add(icon);
            return icon;
        }

        async Task CheckTrayHandoff()
        {
            // Opening after Exit: the saved preference is on but no resident is running.
            await Until(() => Tray?.Visible == true && !checking, "Missing tray on manual reopen");
            var fallback = CurrentIcon();
            using var worker = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--resident-test") {
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory, UseShellExecute = false, CreateNoWindow = true
            });
            try
            {
                await Until(() => worker.HasExited || windowSession.ResidentVisible, "Resident did not take over");
                if (worker.HasExited || fallback.Visible || Tray != null || !window.IsVisible || HiddenToTray)
                    throw new InvalidOperationException("Duplicate icon or lost window during tray handoff");
                HideToTray();
                if (!HiddenToTray || window.IsVisible || Tray != null || !windowSession.ResidentVisible)
                    throw new InvalidOperationException("Hiding created a second icon");
                ActivateWindow();
                if (HiddenToTray || !window.IsVisible || Tray != null || !windowSession.ResidentVisible)
                    throw new InvalidOperationException("Restoring lost the resident icon");

                // The sandbox has no game process, so suspend its exit timer until cancellation.
                var item = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
                Select(item, true);
                WaitForExit();
                EndGameWatch();
                if (!ResidentTray.TestCancelWaiting(desktopHome))
                    throw new InvalidOperationException("The resident cannot cancel the pending operation");
                await Until(() => !Waiting, "Resident cancellation did not reach the window");
                if (!ReadyToInstall || Tray != null || ResidentTray.TestCancelWaiting(desktopHome))
                    throw new InvalidOperationException("Resident cancellation lost the selection or left a stale command");

                // Repeat the wait and let the resident disappear before cancellation.
                WaitForExit();
                EndGameWatch();
                await Task.Run(() => ResidentTray.Stop(desktopHome));
                await Until(() => worker.HasExited && Tray?.Visible == true, "Visible window lost its tray after resident stopped");
                var recovered = CurrentIcon();
                if (worker.ExitCode != 0 || !Waiting || !window.IsVisible || HiddenToTray || !DesktopOptions.Read(desktopHome).tray)
                    throw new InvalidOperationException("Tray recovery changed preference, window or pending operation");
                InvokeMenu(recovered, "Отменить установку");
                if (Waiting || applying || Downloading || !ReadyToInstall || CurrentIcon() != recovered)
                    throw new InvalidOperationException("Fallback cancellation lost selection or tray icon");
                reset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            finally
            {
                if (!worker.HasExited) await Task.Run(() => ResidentTray.Stop(desktopHome));
                await Until(() => worker.HasExited, "Sandbox resident did not stop");
            }
            Console.WriteLine("OK  Manual reopen, single icon handoff, visible window recovery and pending cancellation");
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
                if (crestClock != null) await Until(() => !crestClock.IsPaused, "Resume crest after tray restore");
                if (Closed || (desktop.tray ? CurrentIcon() != icon : Tray != null || testIcons.Any(i => i.Visible)))
                    throw new InvalidOperationException("Unexpected tray icon after restore");
            }

            await CheckTrayHandoff();
            async Task SetStartup(bool enabled)
            {
                if (startTray.IsChecked != enabled)
                {
                    startTray.IsChecked = enabled;
                    startTray.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                await Until(() => desktop.tray == enabled && startTray.IsEnabled &&
                    (enabled ? Tray?.Visible == true : Tray == null && !testIcons.Any(i => i.Visible)),
                    "Visible window tray after changing startup preference");
            }
            await SetStartup(false);
            // The first window remains open so we can inspect the second after its natural close.
            await new MainWindow(true).ExitDuringDownload();
            Console.WriteLine("OK  One tray exit canceled the in-flight download without installing");

            CheckTitleBar();
            var originalWidth = window.Width;
            window.Width = window.MinWidth;
            choose.Visibility = Visibility.Visible;
            CheckTitleBar();
            ExpectAction("Choose");
            ExpectAction("PromoOpen");
            CheckPreviewFocus();
            void ExpectAction(string name)
            {
                var button = Find<Button>(name);
                if (!button.IsVisible || button.ActualWidth < button.DesiredSize.Width - button.Margin.Left - button.Margin.Right - 1 ||
                    Text("TitleVersion").Text != catalog.InstallerTag ||
                    button.TranslatePoint(new Point(), window).X <= Text("TitleVersion").TranslatePoint(
                    new Point(Text("TitleVersion").ActualWidth, 0), window).X)
                    throw new InvalidOperationException($"Version or title bar layout at {name}");
            }
            var layer = Find<Grid>("CrestLayer");
            if (layer.CacheMode == null || layer.HasAnimatedProperties != SystemParameters.ClientAreaAnimation)
                throw new InvalidOperationException("Crest cache or Windows animation preference");
            overlay.Visibility = Visibility.Visible;
            if (crestClock != null) await Until(() => crestClock.IsPaused, "Pause crest while preview covers it");
            CheckTitleBar();
            if (choose.IsVisible || overlay.TranslatePoint(new Point(), window).Y < Find<Border>("TitleBar").ActualHeight)
                throw new InvalidOperationException("Preview must leave the caption and its buttons accessible");
            overlay.Visibility = choose.Visibility = Visibility.Collapsed;
            if (crestClock != null) await Until(() => !crestClock.IsPaused, "Resume crest after preview");
            window.Width = originalWidth;
            CheckTitleBar();
            Console.WriteLine("OK  Rounded native corners, caption hit tests, preview and minimum window size");

            foreach (bool startup in new[] { false, true, false })
            {
                await SetStartup(startup);
                var existing = startup ? CurrentIcon() : null;
                bool taskbar = window.ShowInTaskbar;
                ClickCaption("MinimizeWindow");
                await Until(() => window.WindowState == WindowState.Minimized, "Minimize caption button");
                if (crestClock != null) await Until(() => crestClock.IsPaused, "Pause crest when minimized");
                CheckNativeFrame();
                if (window.WindowState != WindowState.Minimized || !window.IsVisible || HiddenToTray ||
                    window.ShowInTaskbar != taskbar || (startup ? CurrentIcon() != existing : Tray != null) || !visualsPaused)
                    throw new InvalidOperationException("Minimize should keep the window on the taskbar");
                ActivateWindow();
                await Until(() => window.WindowState == WindowState.Normal && !visualsPaused, "Restore minimized window");
                if (crestClock != null) await Until(() => !crestClock.IsPaused, "Resume crest on restore");
                CheckTitleBar();
                for (int i = 0; i < 2; i++)
                {
                    await Restore(await CloseToTray(caption: i == 0), i == 0);
                    CheckTitleBar();
                    if (Waiting || ReadyToInstall || startTray.IsChecked != startup ||
                        DesktopOptions.Read(desktopHome).tray != startup)
                        throw new InvalidOperationException("Hide changed startup or installation state");
                }
            }

            window.Width = window.MinWidth;
            CheckTitleBar();
            var resized = window.RenderSize;
            for (int i = 0; i < 2; i++)
            {
                await Restore(await CloseToTray(caption: true), i == 0);
                CheckTitleBar();
                if (window.RenderSize != resized)
                    throw new InvalidOperationException("Tray restore changed the window size");
            }
            window.Width = originalWidth;
            Console.WriteLine("OK  Maximize disabled, resized window retained after repeated tray restore");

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
        public static int Main(string[] args)
        {
            var here = AppDomain.CurrentDomain.BaseDirectory;
            if (!File.Exists(Path.Combine(here, "isolated-test"))) return 2;
            var home = Path.Combine(here, "sandbox");
            if (args.Length != 0)
                return args.Length == 1 && args[0] == "--resident-test" ? ResidentTray.Run(home) : 2;
            new DesktopOptions { tray = true }.Save(home);
            var app = new Application();
            MainWindow ui = null;
            void Post(Action<MainWindow> command) =>
                app.Dispatcher.BeginInvoke(new Action(() => { if (ui != null && !ui.Closed) command(ui); }));
            using var session = ResidentTray.WindowSession.TryOpen(home,
                () => Post(w => w.ActivateWindow()), () => Post(w => w.RequestExit()), () => Post(w => w.CancelWaiting()));
            if (session == null) return 2;
            ui = new MainWindow(true, session: session);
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
