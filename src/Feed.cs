using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    internal sealed class Item
    {
        public string id, key, title, description, group, file, version, sha256, preview, packageTag;
        public bool camo;
        public long size;
        [ScriptIgnore] public string Release;
        // The catalog and previews belong to Release. Only the package may live in an older release.
        [ScriptIgnore] public string PackageRelease => packageTag ?? Release;
        [ScriptIgnore] public bool Discovered;
        internal bool Restricted;
        internal byte[] BonusPreview;
        [ScriptIgnore] public bool IsObject => group == "3D-объекты";
        public string Label => title + " " + version;
    }

    internal sealed class Catalog
    {
        public int schema;
        public string repo, tag, game;
        // A local installer patch can use the current published package catalog until its release.
        [ScriptIgnore] public string InstallerTag {
            get {
                var build = typeof(Catalog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                return build == null ? tag : "v" + build.InformationalVersion;
            }
        }
        public string[] newIds = Array.Empty<string>();
        public Item[] items;

        public static Stream Resource(string name) =>
            Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidDataException("Нет ресурса " + name);

        public static Catalog Read(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                var chunk = new byte[16384];
                int n;
                while ((n = stream.Read(chunk, 0, chunk.Length)) > 0) {
                    if (buffer.Length + n > 512 * 1024) throw new InvalidDataException("Каталог слишком большой.");
                    buffer.Write(chunk, 0, n);
                }
                var json = new JavaScriptSerializer { RecursionLimit = 12 };
                var result = json.Deserialize<Catalog>(Encoding.UTF8.GetString(buffer.ToArray()));
                if (result?.items == null || result.schema != 1 || result.items.Length == 0 ||
                    !Regex.IsMatch(result.tag ?? "", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                    !Version.TryParse(result.tag.Substring(1), out var releaseVersion) ||
                    !Regex.IsMatch(result.game ?? "", @"\A[0-9]+(?:\.[0-9]+){3}\z"))
                    throw new InvalidDataException("Формат каталога не поддерживается.");
                foreach (var item in result.items) {
                    if (string.IsNullOrEmpty(item?.id)) throw new InvalidDataException("Нет ID пакета.");
                    if (item.packageTag != null &&
                        (!Regex.IsMatch(item.packageTag, @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                         !Version.TryParse(item.packageTag.Substring(1), out var source) ||
                         source > releaseVersion || "v" + source.ToString(3) != item.packageTag))
                        throw new InvalidDataException("Некорректная версия источника пакета " + item.id);
                    item.Release = result.tag;
                }
                // A previously downloaded catalog can still advertise withdrawn packages.
                result.items = result.items.Where(i => !Retired(i.id)).ToArray();
                if (result.items.Length == 0) throw new InvalidDataException("В каталоге нет доступных модов.");
                return result;
            }
        }

        public static Catalog BuiltIn()
        {
            using (var input = Resource("catalog.json")) return Read(input);
        }

        internal static bool Retired(string id) =>
            string.Equals(id, Installer.LegacyChatId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, "enchantressii.maneuvers", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, Installer.LegacyStyleId, StringComparison.OrdinalIgnoreCase);

        // Only the owner's curated release catalog can introduce packages. Never enumerate
        // arbitrary release attachments, local work folders or URLs provided by a manifest.
        static readonly Regex Excluded = new Regex(
            @"battlechatfocus|maneuvers|ман[её]вры|localcamouflage|примеркастилей|enemytracker|cleantanks|sealglow|solotraining",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static bool Caption(string value, int limit) => !string.IsNullOrWhiteSpace(value)
            && value.Length <= limit && !value.Any(char.IsControl) && !Regex.IsMatch(value, @"[\u202A-\u202E\u2066-\u2069]");
        static bool Discoverable(Item row)
        {
            if (!Regex.IsMatch(row.id, @"\A(?:sergey\.)?(?:enchantress(?:ii)?|duppel)\.[a-zA-Z0-9][a-zA-Z0-9_.-]{0,110}\z",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) || row.id.Contains("..") ||
                !Regex.IsMatch(row.key ?? "", row.camo ? @"\A[A-Za-z][A-Za-z0-9_]{0,78}\z" :
                        @"\A(?:__)?Enchantress(?:II)?_[A-Za-z][A-Za-z0-9_]{0,78}\z") ||
                !Caption(row.title, 80) || !Caption(row.description, 360) || !Caption(row.group, 48) ||
                row.camo != (row.group == "Камуфляжи") ||
                (!row.camo && row.key.StartsWith("__EnchantressII_Camouflage_", StringComparison.OrdinalIgnoreCase)))
                return false;
            string identity = Regex.Replace(row.id + " " + row.key + " " + row.title, @"[\W_]", "");
            if (Excluded.IsMatch(identity)) return false;
            string preview = row.camo ? "previews/" + row.key + ".png" : "";
            // Public staging always writes an explicit preview field. Never accept an
            // incomplete row or inline content from a different catalog.
            return row.preview == preview;
        }

        public List<Item> Resolve(Catalog newer, string client)
        {
            if (newer.repo != repo) throw new InvalidDataException("Неизвестный источник модов.");
            if (new Version(newer.tag.Substring(1)) < new Version(tag.Substring(1)))
                throw new InvalidDataException("Каталог устарел. Повторите проверку позже.");
            if (newer.game != client || !Version.TryParse(client, out var current) ||
                current.Revision < 0 || current < new Version(game))
                throw new InvalidDataException("Пока нет сборки для WoT EU " + client + ".");
            var approved = items.ToDictionary(i => i.id);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keys = new HashSet<string>(items.Select(i => i.key), StringComparer.OrdinalIgnoreCase);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<Item>();
            foreach (var row in newer.items)
            {
                if (Retired(row.id)) continue;
                if (!seen.Add(row.id)) throw new InvalidDataException("Повторяющийся ID пакета.");
                bool known = approved.TryGetValue(row.id, out var old);
                if (!known)
                {
                    if (string.IsNullOrEmpty(row.file) || row.file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new InvalidDataException("Некорректное имя пакета в каталоге.");
                    // Only a newer public release can introduce new packages.
                    if (newer.tag == tag || !Discoverable(row)) continue;
                }
                string prefix = known ? old.file.Substring(0, old.file.Length - old.version.Length - ".wotmod".Length) :
                    (row.camo ? "__EnchantressII_Camouflage_" : "") + row.key + "_";
                if ((known && (row.camo != old.camo || row.key != old.key)) ||
                    (!known && !keys.Add(row.key)) || !files.Add(row.file) ||
                    !Regex.IsMatch(row.version ?? "", @"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") ||
                    !Version.TryParse(row.version, out var version) ||
                    (row.camo && version.Build < 0) || row.file != prefix + row.version + ".wotmod" ||
                    row.size <= 0 || row.size >= 2147483648L ||
                    !Regex.IsMatch(row.sha256 ?? "", @"\A[0-9a-f]{64}\z"))
                    throw new InvalidDataException("Некорректная запись в каталоге для " + (old?.title ?? row.title));
                if (!known)
                {
                    row.Discovered = true;
                    result.Add(row);
                    continue;
                }
                var previous = new Version(old.version);
                if (version < previous)
                    throw new InvalidDataException("В каталоге устаревшая версия — " + old.title);
                if (version == previous && (row.sha256 != old.sha256 || row.size != old.size || row.file != old.file))
                    throw new InvalidDataException("Содержимое изменено без повышения версии — " + old.title);
                row.title = old.title;
                row.preview = old.preview;
                row.description = old.description;
                row.group = old.group;
                result.Add(row);
            }
            if (result.Count == 0) throw new InvalidDataException("В каталоге нет знакомых модов.");
            return result;
        }

        public List<Item> Updates(Catalog newer) => Resolve(newer, game)
            .Where(i => i.Discovered || i.version != items.First(b => b.id == i.id).version).ToList();
    }

    internal sealed partial class Feed
    {
        readonly string releaseBase, cache, local;
        readonly Uri origin;
        readonly SemaphoreSlim slots = new SemaphoreSlim(2);
        readonly Catalog catalog;
        public Feed(Catalog catalog, string cache, string local = null, string testEndpoint = null)
        {
            this.catalog = catalog;
            this.cache = cache;
            this.local = local;
            origin = new Uri(testEndpoint ?? "https://github.com/");
            if (testEndpoint != null && !origin.IsLoopback) throw new ArgumentException("Ожидался локальный адрес.");
            releaseBase = new Uri(origin, catalog.repo + "/releases/").AbsoluteUri;
        }

        void Request(string path, CancellationToken token, Action<Stream> receive)
        {
            var uri = new Uri(releaseBase + path);
            for (int step = 0; step < 6; step++)
            {
                token.ThrowIfCancellationRequested();
                bool permitted = origin.IsLoopback ? uri.GetLeftPart(UriPartial.Authority) == origin.GetLeftPart(UriPartial.Authority) :
                    uri.Scheme == "https" && uri.IsDefaultPort && (uri.Host == "github.com" ||
                    uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com" ||
                    uri.Host == "github-releases.githubusercontent.com");
                if (!permitted || uri.UserInfo != "") throw new InvalidDataException("Неизвестный адрес загрузки.");
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent = "EnchantressII-Modpack/" + catalog.InstallerTag;
                if (origin.IsLoopback) request.Proxy = null;
                request.AllowAutoRedirect = false;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 45000;
                using (token.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 &&
                        response.Headers["Location"] != null)
                    {
                        uri = new Uri(uri, response.Headers["Location"]);
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Сервер не отдал файл.");
                    using (var stream = response.GetResponseStream()) receive(stream);
                    return;
                }
            }
            throw new IOException("Слишком много перенаправлений.");
        }

        internal Catalog Latest(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Catalog result = null;
            if (local != null) {
                using (var stream = File.OpenRead(Path.Combine(local, catalog.tag, "catalog.json")))
                    result = Catalog.Read(stream);
            } else Request("latest/download/catalog.json", token, s => result = Catalog.Read(s));
            return result;
        }

        public List<Item> Check(CancellationToken token) => catalog.Updates(Latest(token));
        public List<Item> Sync(string game, CancellationToken token) => catalog.Resolve(Latest(token), game);

        static string Hash(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        // Verify the exact bytes before moving a download into the cache.
        internal static void Save(Stream src, string dest, Item item, CancellationToken token, Action<long> progress)
        {
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var hash = SHA256.Create())
            {
                var bytes = new byte[128 * 1024];
                int n;
                long last = 0;
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + n > item.size) throw new InvalidDataException("Превышен размер файла.");
                    hash.TransformBlock(bytes, 0, n, null, 0);
                    output.Write(bytes, 0, n);
                    if (output.Length - last >= 1024 * 1024) progress(last = output.Length);
                }
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (output.Length != item.size || Hash(hash.Hash) != item.sha256)
                    throw new InvalidDataException("Размер или SHA-256 не совпадает. Повторите загрузку.");
            }
        }

        public string Fetch(Item item, CancellationToken token, Action<long> progress)
        {
            if (item.Restricted || Catalog.Retired(item.id)) throw new InvalidDataException("Пакет недоступен в открытом каталоге.");
            slots.Wait(token);
            string temp = null;
            try
            {
                Directory.CreateDirectory(cache);
                var dest = Path.Combine(cache, item.sha256 + ".pkg");
                if (File.Exists(dest))
                {
                    bool valid;
                    using (var stream = File.OpenRead(dest))
                    using (var hash = SHA256.Create())
                        valid = stream.Length == item.size && Hash(hash.ComputeHash(stream)) == item.sha256;
                    token.ThrowIfCancellationRequested();
                    if (valid) { progress(item.size); return dest; }
                    File.Delete(dest);
                }
                temp = dest + "." + Guid.NewGuid().ToString("N") + ".part";
                Action<Stream> save = s => Save(s, temp, item, token, progress);
                if (local != null) {
                    using (var stream = File.OpenRead(Path.Combine(local, item.Release, item.file))) save(stream);
                } else Request("download/" + item.PackageRelease + "/" + item.file, token, save);
                token.ThrowIfCancellationRequested();
                // The interactive installer and the background check can finish the same download.
                try { File.Move(temp, dest); }
                catch (IOException) when (File.Exists(dest))
                {
                    using (var stream = File.OpenRead(dest))
                    using (var hash = SHA256.Create())
                        if (stream.Length != item.size || Hash(hash.ComputeHash(stream)) != item.sha256) throw;
                }
                progress(item.size);
                return dest;
            }
            finally
            {
                slots.Release();
                if (temp != null && File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
