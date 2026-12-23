using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Pack
{
    internal static partial class ResidentTray
    {
        [DllImport("user32.dll")] static extern bool IsValidDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int metric, uint dpi);

        internal static void CheckDpi(Forms.NotifyIcon icon)
        {
            var perMonitorV2 = new IntPtr(-4);
            try { if (!IsValidDpiAwarenessContext(perMonitorV2)) return; }
            catch (EntryPointNotFoundException) { return; } // Windows before PMv2.

            var owner = typeof(Forms.NotifyIcon).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Select(field => field.GetValue(icon)).OfType<Forms.NativeWindow>().Single();
            if (icon.ContextMenu == null || owner.Handle == IntPtr.Zero ||
                !AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(owner.Handle), perMonitorV2))
                throw new InvalidOperationException("Tray menu needs a PerMonitorV2 owner window");

            const int smallIconWidth = 49;
            int width = GetSystemMetricsForDpi(smallIconWidth, GetDpiForSystem());
            if (icon.Icon.Size != new Size(width, width))
                throw new InvalidOperationException($"Expected {width}px tray icon, got {icon.Icon.Size}");
        }

        internal static void CheckIconSizes()
        {
            using var stream = typeof(ResidentTray).Assembly.GetManifestResourceStream("brand.png");
            using var logo = Image.FromStream(stream);
            foreach (int size in new[] { 16, 20, 24, 28, 32, 40, 48 })
            {
                using var icon = Tint(logo, size, 0, 0, 0);
                using var bitmap = icon.ToBitmap();
                if (bitmap.Size != new Size(size, size))
                    throw new InvalidOperationException($"Expected {size}px raster, got {bitmap.Size}");
            }
        }
    }
}
