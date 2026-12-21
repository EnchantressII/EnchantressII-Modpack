using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Pack
{
    internal static class Thumbnails
    {
        const int Limit = 512 * 1024;
        const int TimeoutMs = 10000;
        static readonly SemaphoreSlim Slots = new SemaphoreSlim(2);
        static readonly Lazy<string> Repository = new Lazy<string>(() => Catalog.BuiltIn().repo);

        internal static async Task<BitmapImage> Load(Catalog catalog, Item item, bool demo, CancellationToken token)
        {
            try
            {
                if (catalog == null || item == null || !item.camo) return null;
                string tag = item.Release, key = item.key, repo = catalog.repo;
                if (!Regex.IsMatch(tag ?? "", @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                    !Regex.IsMatch(key ?? "", @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")) return null;

                await Slots.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() => Read(repo, tag, key, demo, token), token).ConfigureAwait(false);
                }
                finally { Slots.Release(); }
            }
            catch (WebException ex) { ex.Response?.Close(); return null; }
            catch (Exception) { return null; } // A missing thumbnail must not prevent selection.
        }

        static BitmapImage Read(string repo, string tag, string key, bool demo, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (demo)
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, tag, "previews", key + ".png");
                if (!File.Exists(path)) return null;
                using (var file = File.OpenRead(path))
                    return file.Length <= Limit ? Decode(file, token) : null;
            }

            // Only the embedded catalog can designate the repository. Never follow a feed URL.
            if (repo != Repository.Value ||
                !Regex.IsMatch(repo ?? "", @"\A[A-Za-z0-9-]{1,39}/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z"))
                return null;
            var uri = new Uri("https://raw.githubusercontent.com/" + repo + "/" + tag + "/previews/" + key + ".png");
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = TimeoutMs;
            request.UserAgent = "EnchantressII-Modpack";
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeoutMs);
                using (deadline.Token.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > Limit) return null;
                    using (var stream = response.GetResponseStream()) return Decode(stream, deadline.Token);
                }
            }
        }

        static uint Number(byte[] bytes, int offset) =>
            ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
            ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

        static BitmapImage Decode(Stream source, CancellationToken token)
        {
            using (var data = new MemoryStream())
            {
                var buffer = new byte[16384];
                int n;
                while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (data.Length + n > Limit) return null;
                    data.Write(buffer, 0, n);
                }
                // Inspect the PNG signature, IHDR and IEND before asking WPF to allocate pixels.
                var bytes = data.GetBuffer();
                int end = (int)data.Length;
                if (end < 45 || Number(bytes, 0) != 0x89504E47 || Number(bytes, 4) != 0x0D0A1A0A ||
                    Number(bytes, 8) != 13 || Number(bytes, 12) != 0x49484452 ||
                    Number(bytes, end - 12) != 0 || Number(bytes, end - 8) != 0x49454E44 ||
                    Number(bytes, end - 4) != 0xAE426082) return null;
                uint width = Number(bytes, 16), height = Number(bytes, 20);
                if (width == 0 || width > 1024 || height == 0 || height > 1024) return null;

                token.ThrowIfCancellationRequested();
                data.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.StreamSource = data;
                image.EndInit();
                if (image.PixelWidth != width || image.PixelHeight != height) return null;
                image.Freeze();
                token.ThrowIfCancellationRequested();
                return image;
            }
        }
    }
}
