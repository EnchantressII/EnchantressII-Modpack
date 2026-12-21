using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using System.Drawing.Imaging;

namespace Pack
{
    internal static class Gif
    {
        // Decode one frame at a time, and only while this thumbnail is hovered.
        public static void Attach(Border tile, string resource)
        {
            var still = tile.Background;
            tile.ToolTip = "Предпросмотр анимации";
            tile.Child = new Border {
                CornerRadius = new CornerRadius(13), Margin = new Thickness(8), Width = 26, Height = 26,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(Color.FromArgb(210, 14, 17, 24)),
                Child = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L9,5 0,10 Z"), Fill = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2,0,0,0) }
            };
            var timer = new DispatcherTimer();
            Stream source = null;
            Drawing.Image gif = null;
            int index = 0, count = 0;
            byte[] delays = null;
            void Stop()
            {
                timer.Stop();
                tile.Background = still;
                gif?.Dispose();
                gif = null;
                source?.Dispose();
                source = null;
            }
            void Advance()
            {
                if (gif == null) return;
                gif.SelectActiveFrame(FrameDimension.Time, index);
                using (var frame = new Drawing.Bitmap(192, 120, Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = Drawing.Graphics.FromImage(frame))
                    {
                        double zoom = Math.Max(192d / gif.Width, 120d / gif.Height);
                        int w = (int)Math.Ceiling(gif.Width * zoom), h = (int)Math.Ceiling(gif.Height * zoom);
                        g.DrawImage(gif, (192-w)/2, (120-h)/2, w, h);
                    }
                    var data = frame.LockBits(new Drawing.Rectangle(0,0,192,120), ImageLockMode.ReadOnly, frame.PixelFormat);
                    try {
                        var bitmap = BitmapSource.Create(192,120,96,96,PixelFormats.Pbgra32,null,data.Scan0,data.Stride * 120,data.Stride);
                        bitmap.Freeze();
                        tile.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                    } finally { frame.UnlockBits(data); }
                }
                timer.Interval = TimeSpan.FromMilliseconds(Math.Max(25, BitConverter.ToInt32(delays, 4 * index) * 10));
                index = (index + 1) % count;
            }
            timer.Tick += (s,e) => Advance();
            tile.MouseEnter += (s,e) => {
                Stop();
                source = Catalog.Resource(resource);
                gif = Drawing.Image.FromStream(source);
                count = gif.GetFrameCount(FrameDimension.Time);
                delays = gif.GetPropertyItem(0x5100).Value;
                index = 0;
                Advance();
                timer.Start();
            };
            tile.MouseLeave += (s,e) => Stop();
            tile.Unloaded += (s,e) => Stop();
        }
    }
}
