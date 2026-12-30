using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    // The transport can change without changing the installed package or its cache key.
    internal sealed class PackageArchive
    {
        public string file, sha256, tag;
        public long size;

        internal void Validate(Item item, Version release)
        {
            if (item.size <= 20_000_000L || item.size >= 2147483648L ||
                !Regex.IsMatch(item.file ?? "", @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod\z") ||
                file != item.file + ".zip" || size <= 0 || size >= 2147483648L ||
                size > item.size + 2_000_000L || !Regex.IsMatch(sha256 ?? "", @"\A[0-9a-f]{64}\z") ||
                !Regex.IsMatch(tag ?? "", @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                !Version.TryParse(tag.Substring(1), out var source) || "v" + source.ToString(3) != tag ||
                source > release || source < new Version(item.PackageRelease.Substring(1)))
                throw new InvalidDataException("Проверьте данные архива для " + item.id);
        }
    }

    internal sealed class Item
    {
        public string id, key, title, description, group, file, version, sha256, preview, packageTag;
        public string gifSha256, pngSha256;
        internal string MediaKey(bool movie) => key + "/" + ((movie ? gifSha256 : pngSha256) ?? Release);
        public bool camo;
        public long size;
        public PackageArchive archive;
        public PackageDelta delta;
        [ScriptIgnore] public long DownloadSize => archive?.size ?? size;
        [ScriptIgnore] public string DownloadFile => archive?.file ?? file;
        [ScriptIgnore] public string DownloadRelease => archive?.tag ?? PackageRelease;
        [ScriptIgnore] public string Release;
        // Package origins stay pinned independently of presentation changes.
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

        internal const int MaxBytes = 512 * 1024;
        public static Catalog Read(Stream stream) => Read(stream, out _);

        internal static Catalog Read(Stream stream, out byte[] body)
        {
            using (var buffer = new MemoryStream())
            {
                var chunk = new byte[16384];
                int n;
                while ((n = stream.Read(chunk, 0, chunk.Length)) > 0) {
                    if (buffer.Length + n > MaxBytes) throw new InvalidDataException("Каталог слишком большой.");
                    buffer.Write(chunk, 0, n);
                }
                var json = new JavaScriptSerializer { RecursionLimit = 12 };
                body = buffer.ToArray();
                var result = json.Deserialize<Catalog>(Encoding.UTF8.GetString(body));
                if (result?.items == null || result.schema != 1 || result.items.Length == 0 ||
                    !Regex.IsMatch(result.tag ?? "", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                    !Version.TryParse(result.tag.Substring(1), out var releaseVersion) ||
                    !Regex.IsMatch(result.game ?? "", @"\A[0-9]+(?:\.[0-9]+){3}\z"))
                    throw new InvalidDataException("Формат каталога не поддерживается.");
                foreach (var item in result.items) {
                    if (string.IsNullOrEmpty(item?.id)) throw new InvalidDataException("Нет ID пакета.");
                    if (!MediaHash(item.gifSha256) || !MediaHash(item.pngSha256))
                        throw new InvalidDataException("Некорректная контрольная сумма предпросмотра.");
                    if (item.packageTag != null &&
                        (!Regex.IsMatch(item.packageTag, @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                         !Version.TryParse(item.packageTag.Substring(1), out var source) ||
                         source > releaseVersion || "v" + source.ToString(3) != item.packageTag))
                        throw new InvalidDataException("Некорректная версия источника пакета " + item.id);
                    item.Release = result.tag;
                    item.archive?.Validate(item, releaseVersion);
                    // This is an optional transport. A stale descriptor must not block a full update.
                    if (item.delta != null && !item.delta.Valid(item, releaseVersion)) item.delta = null;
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
            @"battlechatfocus|maneuvers|ман[её]вры|localcamouflage|примеркастилей|sealglow|solotraining",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The build tools check raw archive paths. Here the identity already has separators removed.
        internal sealed class Exclusion
        {
            public int length;
            public string first, last, sha256;

            internal bool Matches(string identity, SHA256 hash)
            {
                for (int i = 0; i <= identity.Length - length; i++)
                {
                    if (identity[i] != first[0] || identity[i + length - 1] != last[0]) continue;
                    byte[] bytes = Encoding.UTF8.GetBytes(identity.Substring(i, length));
                    string digest = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
                    if (string.Equals(digest, sha256, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
        }

        static Exclusion[] ReadExclusions()
        {
            using var reader = new StreamReader(Resource("exclusions.json"));
            return new JavaScriptSerializer().Deserialize<Exclusion[]>(reader.ReadToEnd());
        }

        static readonly Exclusion[] Exclusions = ReadExclusions();

        static bool MediaHash(string value) => value == null || Regex.IsMatch(value, @"\A[0-9a-f]{64}\z");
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
            string identity = Regex.Replace(row.id + " " + row.key + " " + row.title, @"[\W_]", "").ToLowerInvariant();
            if (Excluded.IsMatch(identity)) return false;
            using (var hash = SHA256.Create())
                if (Exclusions.Any(rule => rule.Matches(identity, hash))) return false;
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
                    // The owner can extend the current release without replacing the installer.
                    // Apply the same eligibility and integrity checks at either release version.
                    if (!Discoverable(row)) continue;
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
                if (!Caption(row.description, 360)) row.description = old.description;
                row.gifSha256 = row.gifSha256 ?? old.gifSha256;
                row.pngSha256 = row.pngSha256 ?? old.pngSha256;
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

        static HttpWebResponse Response(HttpWebRequest request)
        {
            try { return (HttpWebResponse)request.GetResponse(); }
            // .NET Framework can expose 304 as a protocol error with a usable response.
            catch (WebException ex) when (ex.Response is HttpWebResponse reply &&
                                          reply.StatusCode == HttpStatusCode.NotModified)
            {
                return reply;
            }
        }

        void Request(string path, CancellationToken token, Action<Stream> receive) =>
            Request(path, token, receive, null, out _);

        // False means the server explicitly confirmed the supplied validator.
        bool Request(string path, CancellationToken token, Action<Stream> receive, string validator, out string etag)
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
                if (path == LatestPath)
                {
                    request.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.BypassCache);
                    if (validator != null) request.Headers[HttpRequestHeader.IfNoneMatch] = validator;
                }
                if (origin.IsLoopback) request.Proxy = null;
                request.AllowAutoRedirect = false;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 45000;
                using (token.Register(request.Abort))
                using (var response = Response(request))
                {
                    token.ThrowIfCancellationRequested();
                    etag = response.Headers[HttpResponseHeader.ETag];
                    if (response.StatusCode == HttpStatusCode.NotModified)
                    {
                        if (validator == null) throw new InvalidDataException("Нет проверенной копии каталога.");
                        if (etag == null || CatalogCache.SameTag(validator, etag))
                            return false;
                        // A conflicting 304 cannot validate this copy. Retry once without conditions.
                        validator = null;
                        uri = new Uri(releaseBase + path);
                        step = -1;
                        continue;
                    }
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 &&
                        response.Headers["Location"] != null)
                    {
                        uri = new Uri(uri, response.Headers["Location"]);
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Сервер не отдал файл.");
                    using (var stream = response.GetResponseStream()) receive(stream);
                    return true;
                }
            }
            throw new IOException("Слишком много перенаправлений.");
        }

        const string LatestPath = "latest/download/catalog.json";

        // Store one protected record, never separate validators and bodies. The stable
        // origin (including a loopback mirror's port and prefix) binds the record to
        // its feed. Redirect URLs and their short-lived credentials are never saved.
        sealed class CatalogCache
        {
            const DataProtectionScope Scope = DataProtectionScope.CurrentUser;
            readonly string file;
            readonly byte[] entropy;

            public CatalogCache(string folder, string source)
            {
                using (var sha = SHA256.Create()) entropy = sha.ComputeHash(Encoding.UTF8.GetBytes(source));
                file = Path.Combine(folder, "catalog", Hash(entropy) + ".dat");
            }

            static bool Valid(string tag) => tag != null && tag.Length <= 256 &&
                Regex.IsMatch(tag, @"\A(?:W/)?""[\x21\x23-\x7e]*""\z");

            // If-None-Match uses weak comparison, but the opaque values remain case-sensitive.
            public static bool SameTag(string sent, string received)
            {
                string Opaque(string tag) => tag.StartsWith("W/", StringComparison.Ordinal) ? tag.Substring(2) : tag;
                return Valid(received) && Opaque(received) == Opaque(sent);
            }

            static bool Unavailable(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
                ex is CryptographicException || ex is InvalidDataException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is System.Security.SecurityException;

            public Catalog Read(Catalog baseline, out string tag)
            {
                tag = null;
                try
                {
                    if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return null;
                    byte[] encrypted;
                    using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    using (var reader = new BinaryReader(stream))
                    {
                        if (stream.Length == 0 || stream.Length > Catalog.MaxBytes + 16384) return null;
                        encrypted = reader.ReadBytes((int)stream.Length);
                    }
                    var record = ProtectedData.Unprotect(encrypted, entropy, Scope);
                    int split = Array.IndexOf(record, (byte)'\n');
                    if (split < 2 || split > 256) return null;
                    var etag = Encoding.ASCII.GetString(record, 0, split);
                    if (!Valid(etag)) return null;
                    using (var stream = new MemoryStream(record, split + 1, record.Length - split - 1, false))
                    {
                        var result = Catalog.Read(stream);
                        if (result.repo != baseline.repo || new Version(result.tag.Substring(1)) <
                            new Version(baseline.tag.Substring(1))) return null;
                        tag = etag;
                        return result;
                    }
                }
                catch (Exception ex) when (Unavailable(ex)) { return null; }
            }

            public void Write(string tag, byte[] body)
            {
                try
                {
                    if (!Valid(tag))
                    {
                        if (File.Exists(file)) File.Delete(file);
                        return;
                    }
                    var prefix = Encoding.ASCII.GetBytes(tag + "\n");
                    var record = new byte[prefix.Length + body.Length];
                    Buffer.BlockCopy(prefix, 0, record, 0, prefix.Length);
                    Buffer.BlockCopy(body, 0, record, prefix.Length, body.Length);
                    var bytes = ProtectedData.Protect(record, entropy, Scope);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    var tmp = file + "." + Guid.NewGuid().ToString("N") + ".part";
                    try
                    {
                        using (var stream = File.Open(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            stream.Write(bytes, 0, bytes.Length);
                        if (File.Exists(file)) File.Replace(tmp, file, null);
                        else File.Move(tmp, file);
                    }
                    finally { if (File.Exists(tmp)) File.Delete(tmp); }
                }
                catch (Exception ex) when (Unavailable(ex)) { /* Caching is optional. */ }
            }
        }

        // Use the last verified display fields at startup, even offline. Never
        // grant an offline record authority to change package selection or URLs.
        internal void RestorePresentation()
        {
            if (local != null) return;
            var prior = new CatalogCache(cache, releaseBase + LatestPath).Read(catalog, out _);
            if (prior == null || prior.game != catalog.game) return;
            try
            {
                var rows = catalog.Resolve(prior, catalog.game).ToDictionary(i => i.id);
                foreach (var item in catalog.items)
                    if (rows.TryGetValue(item.id, out var saved))
                    {
                        item.description = saved.description;
                        item.gifSha256 = saved.gifSha256;
                        item.pngSha256 = saved.pngSha256;
                    }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException ||
                ex is OverflowException || ex is FormatException) { }
        }

        internal Catalog Latest(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (local != null) {
                using (var stream = File.OpenRead(Path.Combine(local, catalog.tag, "catalog.json")))
                    return Catalog.Read(stream);
            }
            var store = new CatalogCache(cache, releaseBase + LatestPath);
            var result = store.Read(catalog, out var validator);
            byte[] body = null;
            bool received = Request(LatestPath, token, s => result = Catalog.Read(s, out body),
                                    validator, out var etag);
            token.ThrowIfCancellationRequested();
            if (received && result.repo == catalog.repo) store.Write(etag, body);
            return result;
        }

        public List<Item> Check(CancellationToken token) => catalog.Updates(Latest(token));
        public List<Item> Sync(string game, CancellationToken token) => catalog.Resolve(Latest(token), game);

        static string Hash(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        // Verify the exact bytes before moving a download into the cache.
        internal static void Save(Stream src, string dest, Item item, CancellationToken token, Action<long> progress)
        {
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                CopyVerified(src, output, item.size, item.sha256, token, progress);
        }

        static void CopyVerified(Stream src, Stream output, long size, string digest,
                                 CancellationToken token, Action<long> progress)
        {
            using (var hash = SHA256.Create())
            {
                var bytes = new byte[128 * 1024];
                int n;
                long last = 0;
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Position + n > size) throw new InvalidDataException("Превышен размер файла.");
                    hash.TransformBlock(bytes, 0, n, null, 0);
                    output.Write(bytes, 0, n);
                    if (progress != null && output.Position - last >= 1024 * 1024 && output.Position < size)
                        progress(last = output.Position);
                }
                token.ThrowIfCancellationRequested();
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (output.Position != size || Hash(hash.Hash) != digest)
                    throw new InvalidDataException("Размер или SHA-256 не совпадает. Повторите загрузку.");
            }
        }

        void Download(Item item, CancellationToken token, Action<Stream> receive, PackageDelta delta = null)
        {
            string name = delta?.file ?? item.DownloadFile;
            if (local != null) {
                using (var input = File.OpenRead(Path.Combine(local, item.Release, name))) receive(input);
            } else Request("download/" + (delta?.tag ?? item.DownloadRelease) + "/" + name, token, receive);
        }

        void Unpack(Item item, string temp, CancellationToken token, Action<long> progress)
        {
            // Hold one exclusive handle from download through extraction. Windows also
            // removes the ZIP if the process exits during either step.
            using (var zip = new FileStream(temp + ".zip", FileMode.CreateNew, FileAccess.ReadWrite,
                                             FileShare.None, 128 * 1024, FileOptions.DeleteOnClose))
            {
                Download(item, token, stream =>
                    CopyVerified(stream, zip, item.archive.size, item.archive.sha256, token, progress));
                progress(item.DownloadSize);
                token.ThrowIfCancellationRequested();
                // Staging emits one ordinary ZIP entry and no comment. Bound the central
                // directory before ZipArchive allocates entry objects for untrusted data.
                if (zip.Length < 22) throw new InvalidDataException("Архив повреждён.");
                zip.Seek(-22, SeekOrigin.End);
                using (var reader = new BinaryReader(zip, Encoding.UTF8, true))
                {
                    if (reader.ReadUInt32() != 0x06054b50 || reader.ReadUInt32() != 0 ||
                        reader.ReadUInt16() != 1 || reader.ReadUInt16() != 1)
                        throw new InvalidDataException("В архиве должен быть один мод.");
                    long directorySize = reader.ReadUInt32();
                    if (directorySize < 46 || directorySize > 4096 ||
                        reader.ReadUInt32() + directorySize != zip.Length - 22 || reader.ReadUInt16() != 0)
                        throw new InvalidDataException("Неверная структура архива.");
                }
                zip.Position = 0;
                using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, true))
                {
                    if (archive.Entries.Count != 1 || archive.Entries[0].FullName != item.file ||
                        archive.Entries[0].Length != item.size)
                        throw new InvalidDataException("Содержимое архива не соответствует выбранному моду.");
                    // Never use an archive member name as a filesystem path. Save enforces
                    // the original byte limit and SHA-256 independently of ZIP metadata.
                    using (var input = archive.Entries[0].Open())
                        Save(input, temp, item, token, null);
                }
            }
        }

        public string Fetch(Item item, CancellationToken token, Action<long> progress,
                            Installer.Removal source = null, Action fallback = null)
        {
            if (item.Restricted || Catalog.Retired(item.id)) throw new InvalidDataException("Пакет недоступен в открытом каталоге.");
            bool patch = item.delta?.Applies(item, source) == true;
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
                    if (valid) { progress(patch ? item.delta.size : item.DownloadSize); return dest; }
                    File.Delete(dest);
                }
                temp = dest + "." + Guid.NewGuid().ToString("N") + ".part";
                if (patch && !TryDelta(item, source, temp, token, progress))
                {
                    token.ThrowIfCancellationRequested();
                    if (File.Exists(temp)) File.Delete(temp);
                    patch = false;
                    fallback?.Invoke();
                }
                if (!patch)
                {
                    if (item.archive != null) Unpack(item, temp, token, progress);
                    else Download(item, token, stream => Save(stream, temp, item, token, progress));
                }
                token.ThrowIfCancellationRequested();
                // The interactive installer and the background check can finish the same download.
                try { File.Move(temp, dest); }
                catch (IOException) when (File.Exists(dest))
                {
                    using (var stream = File.OpenRead(dest))
                    using (var hash = SHA256.Create())
                        if (stream.Length != item.size || Hash(hash.ComputeHash(stream)) != item.sha256) throw;
                }
                if (!patch && item.archive == null) progress(item.size);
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
