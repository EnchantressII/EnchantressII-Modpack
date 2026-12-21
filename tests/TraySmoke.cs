using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Pack
{
    // This build uses the production NotifyIcon, WPF lifetime and five-second clock.
    // Only the choice of "after exit" is injected. The directory is a disposable mirror.
    internal sealed partial class MainWindow
    {
        internal async Task<WaitTray> BeginTrayTest()
        {
            var item = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
            Select(item, true);
            for (int i = 0; i < 200 && !ReadyToInstall; i++) await Task.Delay(25);
            if (!ReadyToInstall) throw new InvalidOperationException("Could not prepare tray fixture");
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
