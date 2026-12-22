using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace Pack
{
    // This build uses the production NotifyIcon, WPF lifetime and five-second clock.
    // Only the choice of "after exit" is injected. The directory is a disposable mirror.
    internal sealed partial class MainWindow
    {
        internal async Task<WaitTray> BeginTrayTest()
        {
            if (selected.Count != 1 || selected.Values.Single().item.key != "Enchantress_Settings" ||
                !selected.Values.Single().preset || Downloading || !ReadyToInstall)
                throw new InvalidOperationException("Expected Settings as the only default choice");
            reset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (selected.Count != 0 || ReadyToInstall)
                throw new InvalidOperationException("Reset did not clear the default choice");
            var item = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
            Select(item, true);
            await Task.Yield();
            var cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sandbox", "cache");
            if (!ReadyToInstall || Downloading || (Directory.Exists(cache) && Directory.EnumerateFiles(cache, "*.pkg").Any()))
                throw new InvalidOperationException("Selection must be ready without fetching packages");
            WaitForExit();
            if (window.IsVisible || !HiddenToTray || Tray?.Visible != true)
                throw new InvalidOperationException("The WPF window did not hide to the tray");
            return Tray;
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
            WaitTray icon = null;
            window.Loaded += async (s,e) => {
                try { icon = await ui.BeginTrayTest(); }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            if (app.Run(window) != 0 || !ui.Closed || ui.HiddenToTray || icon == null || icon.Visible)
                return 1;
            Console.WriteLine("OK  Native NotifyIcon, WPF hide, timer, icon disposal and application exit");
            return 0;
        }
    }
}
