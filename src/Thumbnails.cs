using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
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
        static readonly SemaphoreSlim PosterSlots = new SemaphoreSlim(2);
        // A click must not wait for every poster on a newly opened tab.
        static readonly SemaphoreSlim MovieSlot = new SemaphoreSlim(1);
        static readonly Lazy<string> Repository = new Lazy<string>(() => Catalog.BuiltIn().repo);

        internal static Task<BitmapImage> Load(Catalog catalog, Item item, bool demo, CancellationToken token, string cache = null)
            => Read<BitmapImage>(catalog, item, demo, token, false, cache, Decode);

        internal static Task<byte[]> Movie(Catalog catalog, Item item, bool demo, CancellationToken token, string cache = null)
            => Read(catalog, item, demo, token, true, cache, bytes => Gif.Valid(bytes) ? bytes : null);

        static byte[] Verified(Stream source, string hash, int limit, CancellationToken token)
        {
            using (var data = new MemoryStream())
            {
                var buffer = new byte[65536];
                int n;
                while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (data.Length + n > limit) return null;
                    data.Write(buffer, 0, n);
                }
                if (hash != null)
                {
                    using (var sha = SHA256.Create())
                    {
                        data.Position = 0;
                        var actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                        if (!String.Equals(actual, hash, StringComparison.OrdinalIgnoreCase)) return null;
                    }
                }
                return data.ToArray();
            }
        }

        static void Save(string file, byte[] bytes)
        {
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                try
                {
                    File.WriteAllBytes(tmp, bytes);
                    if (File.Exists(file)) File.Replace(tmp, file, null);
                    else File.Move(tmp, file);
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        const int MovieLimit = 12 * 1024 * 1024;
        static async Task<T> Read<T>(Catalog catalog, Item item, bool demo, CancellationToken token, bool movie,
            string cache, Func<byte[],T> decode) where T : class
        {
            string tag = item.Release, key = item.key, repo = catalog.repo;
            string hash = movie ? item.gifSha256 : item.pngSha256;
            if (repo != Repository.Value || item.Restricted ||
                (hash != null && !Regex.IsMatch(hash, @"\A[0-9a-f]{64}\z")) ||
                !Regex.IsMatch(tag ?? "", @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                !Regex.IsMatch(key ?? "", @"\A[A-Za-z0-9_][A-Za-z0-9_-]{0,99}\z")) return null;
            var path = "previews/" + (movie || item.camo ? "" : "mods/") + key + (movie ? ".gif" : ".png");
            int limit = movie ? MovieLimit : Limit;
            try
            {
                var slots = movie ? MovieSlot : PosterSlots;
                await slots.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() => {
                        token.ThrowIfCancellationRequested();
                        T ReadFrom(Stream input, string save = null)
                        {
                            var bytes = Verified(input, hash, limit, token);
                            if (bytes == null) return null;
                            var value = decode(bytes);
                            token.ThrowIfCancellationRequested();
                            if (value != null && save != null) Save(save, bytes);
                            return value;
                        }
                        if (demo)
                        {
                            var root = AppDomain.CurrentDomain.BaseDirectory;
                            var file = Path.Combine(root, tag, path);
                            if (!File.Exists(file) && tag == catalog.tag) file = Path.Combine(root, path);
                            if (!File.Exists(file) && tag == catalog.tag && new DirectoryInfo(root).Name == "out")
                                file = Path.Combine(root, "..", path);
                            if (!File.Exists(file)) return null;
                            using (var input = File.OpenRead(file))
                                return input.Length <= limit ? ReadFrom(input) : null;
                        }
                        var cached = cache == null || hash == null ? null :
                            Path.Combine(cache, hash + (movie ? ".gif" : ".png"));
                        if (cached != null && File.Exists(cached))
                        {
                            try
                            {
                                using (var input = File.Open(cached, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                                {
                                    var hit = input.Length <= limit ? ReadFrom(input) : null;
                                    if (hit != null) return hit;
                                }
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                        }
                        // The content hash also invalidates stale CDN responses after a same-tag refresh.
                        var uri = new Uri("https://raw.githubusercontent.com/" + repo + "/main/" + path +
                            (hash == null ? "" : "?sha256=" + hash));
                        var request = (HttpWebRequest)WebRequest.Create(uri);
                        request.AllowAutoRedirect = false;
                        request.Timeout = request.ReadWriteTimeout = movie ? 30000 : TimeoutMs;
                        request.UserAgent = "EnchantressII-Modpack";
                        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            deadline.CancelAfter(request.Timeout);
                            using (deadline.Token.Register(request.Abort))
                            using (var response = (HttpWebResponse)request.GetResponse())
                            {
                                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit) return null;
                                using (var stream = response.GetResponseStream()) return ReadFrom(stream, cached);
                            }
                        }
                    }, token).ConfigureAwait(false);
                }
                finally { slots.Release(); }
            }
            catch (WebException ex) { ex.Response?.Close(); return null; }
            catch (Exception) { return null; }
        }

        static uint Number(byte[] bytes, int offset) =>
            ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
            ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

        static BitmapImage Decode(byte[] bytes)
        {
            using (var data = new MemoryStream(bytes, false))
            {
                // Inspect the PNG signature, IHDR and IEND before asking WPF to allocate pixels.
                int end = (int)data.Length;
                if (end < 45 || Number(bytes, 0) != 0x89504E47 || Number(bytes, 4) != 0x0D0A1A0A ||
                    Number(bytes, 8) != 13 || Number(bytes, 12) != 0x49484452 ||
                    Number(bytes, end - 12) != 0 || Number(bytes, end - 8) != 0x49454E44 ||
                    Number(bytes, end - 4) != 0xAE426082) return null;
                uint width = Number(bytes, 16), height = Number(bytes, 20);
                if (width == 0 || width > 1024 || height == 0 || height > 1024) return null;

                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.StreamSource = data;
                image.EndInit();
                if (image.PixelWidth != width || image.PixelHeight != height) return null;
                image.Freeze();
                return image;
            }
        }
    }
}
