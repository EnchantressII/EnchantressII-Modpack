using System;
using System.Collections.Generic;
using System.IO;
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
    internal sealed class PromoDeniedException : UnauthorizedAccessException
    {
        internal PromoDeniedException(string message) : base(message) { }
    }

    // The only redirect we follow is a fresh, credential-free GET for Apps Script output.
    internal sealed class PromoSession
    {
#if ISOLATED_TESTS
        internal static string TestEndpoint;
#endif
        internal static string Endpoint
        {
            get
            {
#if ISOLATED_TESTS
                if (TestEndpoint != null) return TestEndpoint;
#endif
                return typeof(PromoSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "PromoServer")?.Value;
            }
        }

        readonly Uri origin;
        string bearer, code, game, device;

        // Random per-installation key, independent of the saved promo grants. Keep it across logout.
        // Each short code gets a different proof. No Windows identifiers are sent.
        static string DeviceProof(string code)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "EnchantressII", "Modpack");
#if ISOLATED_TESTS
            root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sandbox");
#endif
            string path = Path.Combine(root, "bonus-device.dat");
            byte[] secret = null;
            var entropy = Encoding.UTF8.GetBytes("EnchantressII/bonus-device/v1");
            try
            {
                Directory.CreateDirectory(root);
                using (var mutex = new Mutex(false, @"Local\EnchantressII_Modpack_BonusDevice"))
                {
                    try {
                        if (!mutex.WaitOne(5000)) throw new IOException("Ключ устройства занят. Повторите попытку.");
                    }
                    catch (AbandonedMutexException) { }
                    try
                    {
                        if (!File.Exists(path))
                        {
                            secret = new byte[32];
                            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(secret);
                            var sealedKey = ProtectedData.Protect(secret, entropy, DataProtectionScope.LocalMachine);
                            var bytes = ProtectedData.Protect(sealedKey, entropy, DataProtectionScope.CurrentUser);
                            string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
                            try
                            {
                                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                                {
                                    output.Write(bytes, 0, bytes.Length);
                                    output.Flush(true);
                                }
                                File.Move(temp, path);
                            }
                            finally { if (File.Exists(temp)) File.Delete(temp); }
                            Array.Clear(secret, 0, secret.Length);
                        }
                        if (new FileInfo(path).Length > 16384) throw new CryptographicException();
                        var local = ProtectedData.Unprotect(File.ReadAllBytes(path), entropy, DataProtectionScope.CurrentUser);
                        secret = ProtectedData.Unprotect(local, entropy, DataProtectionScope.LocalMachine);
                        if (secret.Length != 32) throw new CryptographicException();
                    }
                    finally { mutex.ReleaseMutex(); }
                }
                using (var mac = new HMACSHA256(secret))
                    return BitConverter.ToString(mac.ComputeHash(Encoding.ASCII.GetBytes(code))).Replace("-", "").ToLowerInvariant();
            }
            catch (CryptographicException)
            {
                throw new IOException("Не удалось прочитать ключ устройства. Используйте исходный профиль Windows.");
            }
            finally { if (secret != null) Array.Clear(secret, 0, secret.Length); }
        }
        internal string Snapshot { get; private set; }
        internal string Code => code;
        internal Item Item { get; private set; }
        // The extra field belongs only to a live response, never to Item or the saved snapshot.
        sealed class Result
        {
            public int status;
            public string token, data;
            public Manifest catalog;
            internal string Editor;
        }
        internal bool HasEditor { get; private set; }
        internal void DisableEditor() => HasEditor = false;
        internal const int MaxEditor = ((24 * 1024 + 64 + 2) / 3) * 4;
        sealed class Manifest { public int schema; public string game; public Item[] items; }
        const int MaxPackage = 8 * 1024 * 1024;

        PromoSession()
        {
            if (string.IsNullOrEmpty(Endpoint)) throw new InvalidOperationException("Сервер промокодов не настроен.");
            origin = new Uri(Endpoint);
        }

        static Result Read(Stream stream, int limit, CancellationToken token)
        {
            using (var buffer = new MemoryStream())
            {
                var part = new byte[16384];
                int n;
                while ((n = stream.Read(part, 0, part.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (buffer.Length + n > limit) throw new InvalidDataException("Слишком большой ответ сервера.");
                    buffer.Write(part, 0, n);
                }
                var json = new JavaScriptSerializer { RecursionLimit = 8, MaxJsonLength = limit };
                var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
                // Parse the response once, including large previews. Remove the live
                // envelope before converting the manifest to a persistable snapshot.
                var response = json.DeserializeObject(text);
                string editor=null;
                if (response is Dictionary<string,object> reply &&
                    reply.TryGetValue("catalog",out var data) && data is Dictionary<string,object> manifest &&
                    manifest.TryGetValue("items",out var items) && items is System.Collections.IList rows &&
                    rows.Count==1 && rows[0] is Dictionary<string,object> entry &&
                    entry.TryGetValue("editor",out var extra))
                {
                    entry.Remove("editor");
                    if (extra is string value && value.Length >= 88 && value.Length <= MaxEditor)
                        editor=value;
                }
                var result=json.ConvertToType<Result>(response);
                if (result?.catalog?.items?.Length==1) result.Editor=editor;
                return result;
            }
        }

        internal static bool GoogleOutput(Uri uri) => uri != null && uri.IsAbsoluteUri &&
            uri.Scheme == "https" && uri.Host == "script.googleusercontent.com" && uri.IsDefaultPort &&
            uri.UserInfo == "" && uri.AbsolutePath == "/macros/echo" && uri.Fragment == "";

        Result Request(string action, CancellationToken cancel, string code = null)
        {
            var uri = origin;
            var body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {
                action, code, device, game = device == null ? null : game, token = bearer, sha256 = action == "file" ? Item.sha256 : null
            }));
            var limit = (action == "open" || action == "catalog" ? 525312 : 65536) + (action == "file" ? (int)((Item.size + 2) / 3 * 4) : 0);
            try
            {
                for (int step = 0; step < 2; step++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var request = (HttpWebRequest)WebRequest.Create(uri);
                    request.Method = step == 0 ? "POST" : "GET";
                    request.AllowAutoRedirect = false;
                    request.Timeout = action == "close" ? 3500 : 45000;
                    request.ReadWriteTimeout = request.Timeout;
                    request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                    if (uri.IsLoopback) request.Proxy = null;
                    using (cancel.Register(request.Abort))
                    {
                        if (step == 0)
                        {
                            request.ContentType = "application/json";
                            request.ContentLength = body.Length;
                            using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                        }
                        using (var response = (HttpWebResponse)request.GetResponse())
                        {
                            if (step == 0 && (response.StatusCode == HttpStatusCode.Found ||
                                response.StatusCode == HttpStatusCode.SeeOther) &&
                                Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out var output) && GoogleOutput(output))
                            {
                                uri = output;
                                continue;
                            }
                            if (response.StatusCode != HttpStatusCode.OK) break;
                            Result result;
                            using (var stream = response.GetResponseStream()) result = Read(stream, limit, cancel);
                            switch (result?.status)
                            {
                                case 200: return result;
                                case 401: case 403:
                                    throw new PromoDeniedException(action == "open"
                                        ? "Промокод неверен или больше не действует."
                                        : "Доступ отозван или версия изменилась.");
                                case 409: throw new PromoDeniedException("Бонускод уже активирован на другом устройстве.");
                                case 412: throw new IOException("Бонускод не активирован. Проверьте версию игры.");
                                case 429: throw new IOException("Слишком много попыток. Попробуйте через минуту.");
                                case 404: throw new IOException("Файл недоступен. Проверьте обновления позже.");
                                default: throw new IOException("Сервер промокодов временно недоступен.");
                            }
                        }
                    }
                }
                throw new IOException("Проверьте адрес и настройки веб-приложения Google.");
            }
            catch (WebException ex)
            {
                ex.Response?.Close();
                cancel.ThrowIfCancellationRequested();
                throw new IOException("Сервер промокодов недоступен. Попробуйте позже.");
            }
        }

        internal static PromoSession Open(string code, string game, CancellationToken token) =>
            Open(code, game, token, out _);

        static PromoSession Open(string code, string game, CancellationToken token, out string editor)
        {
            code = (code ?? "").Trim();
            bool single = Regex.IsMatch(code, @"\A[A-Za-z0-9]{8}\z");
            if (single) code = code.ToUpperInvariant();
            var session = new PromoSession { code = code, game = game };
            if (single) session.device = DeviceProof(code);
            var result = session.Request("open", token, code);
            if (!Regex.IsMatch(result.token ?? "", @"\A[a-f0-9]{64}\z"))
                throw new InvalidDataException("Сервер не подтвердил доступ.");
            session.bearer = result.token;
            session.Snapshot = new JavaScriptSerializer().Serialize(result.catalog);
            session.Item = Validate(result.catalog, game);
            editor = result.Editor;
            session.HasEditor = editor != null;
            return session;
        }

        bool SamePackage(Item current) => current.id == Item.id && current.key == Item.key &&
            current.version == Item.version && current.sha256 == Item.sha256 && current.size == Item.size;

        void Renew(CancellationToken token, out string editor)
        {
            var renewed = Open(code, game, token, out editor);
            if (!SamePackage(renewed.Item))
            {
                renewed.Close();
                throw new InvalidDataException("Версия изменилась. Проверьте обновления.");
            }
            bearer = renewed.bearer;
            device = renewed.device;
            HasEditor = renewed.HasEditor;
        }

        // Both opening and committing the dialog require a fresh grant for exactly this package.
        internal string AuthorizeEditor(CancellationToken token)
        {
            if (!HasEditor || bearer == null) throw new InvalidDataException();
            string editor;
            try
            {
                var reply = Request("catalog", token);
                if (!SamePackage(Validate(reply.catalog, game))) throw new InvalidDataException();
                editor = reply.Editor;
            }
            catch (PromoDeniedException)
            {
                // An expired session and an actual revocation both return 401.
                Renew(token, out editor);
            }
            token.ThrowIfCancellationRequested();
            if (editor == null) throw new InvalidDataException();
            return editor;
        }

        // A saved card can be viewed offline. It has no bearer and cannot authorize a download.
        internal static PromoSession Restore(string code, string key, string game, string snapshot)
        {
            if (string.IsNullOrEmpty(snapshot)) return null;
            var manifest = new JavaScriptSerializer { RecursionLimit = 8 }.Deserialize<Manifest>(snapshot);
            if (manifest?.game != game) return null;
            var item = Validate(manifest, game);
            return item.key != key ? null : new PromoSession {
                code = code, game = game, Snapshot = snapshot, Item = item
            };
        }

        internal void Close()
        {
            if (bearer == null) return;
            try { Request("close", CancellationToken.None); }
            catch (Exception) { /* Local logout is immediate. The server also expires stale sessions. */ }
        }

        internal static void CheckConflicts(Item item, IEnumerable<Item> known)
        {
            if (Catalog.Retired(item.id) || known.Any(other =>
                string.Equals(other.id, item.id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(other.key, item.key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(other.file, item.file, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(other.sha256, item.sha256, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Пакет совпадает с другим модом в каталоге.");
        }

        internal static bool Identity(Item item)
        {
            const string prefix = "EnchantressII_";
            if (!Regex.IsMatch(item?.key ?? "", @"\AEnchantressII_[A-Za-z][A-Za-z0-9_]{0,78}\z")) return false;
            string name = item.key + "_" + item.version + ".wotmod";
            if (item.file != name && item.file != "_" + name) return false;
            if (item.id == "_" + item.key + "_" + item.version) return item.file == "_" + name;
            var id = Regex.Match(item.id ?? "", @"\A(?:sergey\.)?enchantressii\.([a-z][a-z0-9_]{0,110})\z");
            return id.Success && string.Equals(id.Groups[1].Value.Replace("_", ""),
                item.key.Substring(prefix.Length).Replace("_", ""), StringComparison.OrdinalIgnoreCase);
        }

        static Item Validate(Manifest catalog, string game)
        {
            const string error = "Некорректный закрытый каталог.";
            if (catalog?.schema != 1 || catalog.items?.Length != 1) throw new InvalidDataException(error);
            if (catalog.game != game) throw new InvalidDataException("Нет закрытой сборки для WoT EU " + game + ".");
            var item = catalog.items[0];
            if (!Identity(item) ||
                !Regex.IsMatch(item.version ?? "", @"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") ||
                !Version.TryParse(item.version, out var version) || version.ToString() != item.version ||
                item.camo || item.packageTag != null || item.archive != null ||
                (item.group != null && !Catalog.Caption(item.group, 48)) ||
                item.size <= 0 || item.size > MaxPackage ||
                !Regex.IsMatch(item.sha256 ?? "", @"\A[0-9a-f]{64}\z") ||
                !Catalog.Caption(item.title, 80) || !Catalog.Caption(item.description, 360))
                throw new InvalidDataException(error);
            item.Restricted = true;
            item.group = item.group ?? "Бонусные моды";
            if (!string.IsNullOrEmpty(item.preview))
            {
                try { item.BonusPreview = Convert.FromBase64String(item.preview); }
                catch (FormatException) { throw new InvalidDataException(error); }
                item.preview = null;
            }
            return item;
        }

        internal string Download(Item item, CancellationToken token, Action<long> progress)
        {
            if (item != Item || !item.Restricted) throw new InvalidDataException("Проверьте обновления.");
            var temp = Path.Combine(Path.GetTempPath(), "EnchantressII-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                string data = null;
                if (bearer != null)
                {
                    try { data = Request("file", token).data; }
                    catch (PromoDeniedException) { /* Renew an expired session once. */ }
                }
                if (data == null)
                {
                    Renew(token, out _);
                    data = Request("file", token).data;
                }
                if (data == null || data.Length != (item.size + 2) / 3 * 4) throw new InvalidDataException("Неверный размер файла.");
                using (var stream = new MemoryStream(Convert.FromBase64String(data)))
                    Feed.Save(stream, temp, item, token, progress);
                token.ThrowIfCancellationRequested();
                return temp;
            }
            catch { Discard(temp); throw; }
        }

        internal static void Discard(string path)
        {
            if (path == null) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
