using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        const int SC_MAXIMIZE = 0xF030;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int GetWindowStyle(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        static extern int SetWindowStyle(IntPtr hwnd, int index, int style);

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        static extern IntPtr GetSystemMenu(IntPtr hwnd, bool revert);

        [DllImport("user32.dll")]
        static extern bool DeleteMenu(IntPtr menu, int command, int flags);

        void InitTitleBar()
        {
            const double edge = 6;
            WindowChrome.SetWindowChrome(window, new WindowChrome {
                CaptionHeight = Find<Border>("TitleBar").Height - edge,
                ResizeBorderThickness = new Thickness(edge),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });

            // WindowStyle=None removes the native caption. Keep the resize
            // border and refresh the cached Win32 frame before the first show.
            window.SourceInitialized += (s, e) => {
                const int GWL_STYLE = -16, WS_MAXIMIZEBOX = 0x10000;
                const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4,
                    SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
                var source = (HwndSource)PresentationSource.FromVisual(window);
                var hwnd = source.Handle;
                SetWindowStyle(hwnd, GWL_STYLE, GetWindowStyle(hwnd, GWL_STYLE) & ~WS_MAXIMIZEBOX);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                DeleteMenu(GetSystemMenu(hwnd, false), SC_MAXIMIZE, 0);
                source.AddHook(FilterMaximize);
            };

            Text("TitleVersion").Text = catalog.InstallerTag;
            Find<Button>("MinimizeWindow").Click += (s, e) => SystemCommands.MinimizeWindow(window);
            Find<Button>("CloseWindow").Click += (s, e) => SystemCommands.CloseWindow(window);
        }

        static IntPtr FilterMaximize(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SYSCOMMAND = 0x112;
            const int WM_NCLBUTTONDBLCLK = 0xA3, HTCAPTION = 2;
            if ((message == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_MAXIMIZE) ||
                (message == WM_NCLBUTTONDBLCLK && wParam.ToInt64() == HTCAPTION))
                handled = true;
            return IntPtr.Zero;
        }
    }
}
