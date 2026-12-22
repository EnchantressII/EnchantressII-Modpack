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
    internal sealed class Gif : IDisposable
    {
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Image surface;
        readonly MemoryStream data;
        readonly Action failure;
        Drawing.Image movie;
        byte[] delays;
        int index, frames;
        internal bool Playing => timer.IsEnabled;

        // Walk only GIF headers and sub-block sizes before the native decoder allocates frames.
        internal static bool Valid(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 32 || bytes.Length > 12 * 1024 * 1024) return false;
            var header = System.Text.Encoding.ASCII.GetString(bytes, 0, 6);
            if (header != "GIF87a" && header != "GIF89a") return false;
            int Word(int i) => bytes[i] + bytes[i + 1] * 256;
            int Palette(int flags) => (flags & 128) == 0 ? 0 : 6 << (flags & 7);
            int w = Word(6), h = Word(8), count = 0;
            if (w < 1 || h < 1 || w > 1280 || h > 900) return false;
            int p = 13 + Palette(bytes[10]);
            while (p < bytes.Length)
            {
                int block = bytes[p++];
                if (block == 0x3B) return count >= 2 && p == bytes.Length;
                if (block == 0x21) p++;
                else if (block == 0x2C)
                {
                    if (p + 9 > bytes.Length || ++count > 300 || (long)w * h * count > 110000000) return false;
                    int width = Word(p+4), height = Word(p+6);
                    if (width <= 0 || height <= 0 || Word(p) + width > w || Word(p+2) + height > h) return false;
                    p += 10 + Palette(bytes[p+8]);
                }
                else return false;
                while (p < bytes.Length && bytes[p] != 0) p += 1 + bytes[p];
                p++;
            }
            return false;
        }

        internal Gif(Image image, byte[] bytes, Action onError)
        {
            surface = image;
            failure = onError;
            data = new MemoryStream(bytes, false);
            try
            {
                movie = Drawing.Image.FromStream(data);
                frames = movie.GetFrameCount(FrameDimension.Time);
                delays = movie.GetPropertyItem(0x5100).Value;
                timer.Tick += Tick;
                Restart();
            }
            catch { Dispose(); throw; }
        }

        void Tick(object sender, EventArgs e)
        {
            try { Advance(); }
            catch { Dispose(); failure(); }
        }

        void Advance()
        {
            movie.SelectActiveFrame(FrameDimension.Time, index);
            int w = movie.Width, h = movie.Height;
            using (var frame = new Drawing.Bitmap(w,h,Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (var g = Drawing.Graphics.FromImage(frame))
                    g.DrawImage(movie, new Drawing.Rectangle(0,0,w,h), 0,0,w,h,Drawing.GraphicsUnit.Pixel);
                var pixels = frame.LockBits(new Drawing.Rectangle(0,0,w,h), ImageLockMode.ReadOnly, frame.PixelFormat);
                try
                {
                    var bitmap = BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels.Scan0,pixels.Stride*h,pixels.Stride);
                    bitmap.Freeze();
                    surface.Source = bitmap;
                }
                finally { frame.UnlockBits(pixels); }
            }
            int delay = delays.Length >= 4*(index+1) ? BitConverter.ToInt32(delays,index*4) : 10;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(3,Math.Min(500,delay))*10);
            index = (index+1) % frames;
        }

        internal void Toggle() { if (Playing) timer.Stop(); else timer.Start(); }
        internal void Restart() { timer.Stop(); index = 0; Advance(); timer.Start(); }
        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Tick;
            movie?.Dispose();
            movie = null;
            data.Dispose();
            surface.Source = null;
        }
    }
}
