using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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

        // The icon also serves as the window icon. Mask only the violet E inside
        // the frame, leaving the gear, background and outer stroke untouched.
        static ImageBrush LetterMask(BitmapSource icon)
        {
            var source = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth, height = source.PixelHeight;
            var pixels = new byte[width * height * 4];
            source.CopyPixels(pixels, width * 4, 0);
            var mask = new byte[pixels.Length];
            for (int y = height / 5; y < height * 4 / 5; y++)
            for (int x = width / 5; x < width * 4 / 5; x++)
            {
                int i = y * width + x, p = 4 * i;
                int blue = pixels[p];
                if (blue - Math.Max(pixels[p+1], pixels[p+2]) < 22) continue;
                // The glyph's blue channel rises from 32 (tile) to about 246.
                mask[p+3] = (byte)Math.Min(255, Math.Max(0, blue - 32) * 255 / 214);
            }
            var brush = new ImageBrush(BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,
                null,mask,width*4));
            brush.Freeze();
            return brush;
        }

        internal enum BrandTarget { None, Logo, Nickname }

        void InitBrandHover(BitmapSource icon, Hyperlink clan)
        {
            var logo = Find<Button>("BrandLink");
            var fire = Find<System.Windows.Shapes.Rectangle>("BrandFire");
            fire.OpacityMask = LetterMask(icon);
            var idle = ((SolidColorBrush)clan.Foreground).Color;
            clan.Foreground = new LinearGradientBrush(idle, idle, 90);

            void Refresh(bool active)
            {
                bool enabled = active && window.IsVisible && window.WindowState != WindowState.Minimized;
                var target = !enabled ? BrandTarget.None :
                    logo.IsMouseOver ? BrandTarget.Logo :
                    clan.IsMouseOver ? BrandTarget.Nickname : BrandTarget.None;
                SetBrandHover(fire, clan, idle, target, enabled && SystemParameters.ClientAreaAnimation);
            }
            void PointerChanged(object sender, EventArgs args) => Refresh(window.IsActive);
            logo.MouseEnter += PointerChanged;
            logo.MouseLeave += PointerChanged;
            clan.MouseEnter += PointerChanged;
            clan.MouseLeave += PointerChanged;
            window.Activated += PointerChanged;
            window.Deactivated += (s,e) => Refresh(false);
            window.IsVisibleChanged += (s,e) => Refresh(window.IsActive);
            window.StateChanged += PointerChanged;
        }

        // Keep the intended colour as the base value. An interrupted transition
        // starts at the displayed value and cannot hold the old colour on exit.
        internal static void SetBrandHover(System.Windows.Shapes.Rectangle fire, Hyperlink clan, Color idle,
            BrandTarget target, bool smooth)
        {
            var duration = new Duration(TimeSpan.FromMilliseconds(120));
            double from = fire.Opacity;
            // Cancel any remaining fade on the other link when crossing directly between them.
            fire.Opacity = target == BrandTarget.Logo ? 1 : 0;
            fire.BeginAnimation(UIElement.OpacityProperty, smooth && target != BrandTarget.Nickname ?
                new DoubleAnimation { From=from, Duration=duration, FillBehavior=FillBehavior.Stop } : null);
            var colors = ((LinearGradientBrush)fire.Fill).GradientStops;
            var nickname = ((LinearGradientBrush)clan.Foreground).GradientStops;
            for (int i=0; i<nickname.Count; i++)
            {
                var stop = nickname[i];
                var before = stop.Color;
                stop.Color = target == BrandTarget.Nickname ? colors[i].Color : idle;
                stop.BeginAnimation(GradientStop.ColorProperty, smooth && target != BrandTarget.Logo ?
                    new ColorAnimation { From=before, Duration=duration, FillBehavior=FillBehavior.Stop } : null);
            }
        }

        void InitTitleBar()
        {
            const double edge = 6;
            WindowChrome.SetWindowChrome(window, new WindowChrome {
                CaptionHeight = Find<Border>("TitleBar").Height - edge,
                ResizeBorderThickness = new Thickness(edge),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(8),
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
