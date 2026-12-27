using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace Pack
{
    internal static partial class Installer
    {
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        const int XmlLimit = 128 * 1024;

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        // Check each component before opening a file or descending into a directory.
        static void PlainPath(string path)
        {
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent)) PlainPath(parent);
            Require((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0,
                    "Обнаружена ссылка или точка подключения в пути " + path);
        }

        static XmlDocument ReadXml(Stream source)
        {
            var xml = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(source, new XmlReaderSettings {
                XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = XmlLimit
            })) xml.Load(reader);
            return xml;
        }

        public static string GameVersion(string root)
        {
            Require(!string.IsNullOrWhiteSpace(root), "Выберите папку World of Tanks.");
            var file = Path.Combine(Path.GetFullPath(root), "version.xml");
            Require(File.Exists(file), "В папке игры не найден version.xml.");
            PlainPath(file);
            XmlDocument xml;
            using (var input = File.OpenRead(file)) xml = ReadXml(input);
            var realms = xml.SelectNodes("/version.xml/meta/realm");
            Require(realms.Count == 1 && realms[0].SelectSingleNode("*") == null &&
                    Names.Equals(realms[0].InnerText.Trim(), "EU"), "Нужен клиент World of Tanks EU.");
            var versions = xml.SelectNodes("/version.xml/version");
            Require(versions.Count == 1 && versions[0].SelectSingleNode("*") == null,
                    "В version.xml не удалось однозначно определить версию игры.");
            var match = Regex.Match(versions[0].InnerText.Trim(),
                @"\A(?:v\.)?([0-9]+(?:\.[0-9]+){3})(?:[ \t]+#[0-9]+)?\z");
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number))
                throw new InvalidOperationException("Неизвестный формат версии игры в version.xml.");
            return number.ToString(4);
        }

        static string TargetPath(string root, string game)
        {
            // Only a canonical four-part version from the local EU client can become a path component.
            Require(GameVersion(root) == game,
                    "Для этой сборки нужен клиент World of Tanks EU " + game + ".");
            return Path.Combine(Path.GetFullPath(root), "mods", game);
        }

        public static string ValidateRoot(string root, string game)
        {
            var target = TargetPath(root, game);
            Require(Directory.Exists(target), "Не найдена папка модов " + target);
            PlainPath(target);
            return target;
        }

        // A newly patched client may not have its version directory yet. Browsing stays read-only.
        public static string DetectTarget(string root, string game)
        {
            var target = TargetPath(root, game);
            var mods = Path.GetDirectoryName(target);
            Require(Directory.Exists(mods), "Не найдена папка модов " + mods);
            PlainPath(mods);
            Require(!File.Exists(target), "Путь к папке модов занят файлом.");
            if (Directory.Exists(target)) PlainPath(target);
            return target;
        }

        public static string EnsureTarget(string root, string game) => PrepareTarget(root, game, false);
        public static string EnsureTargetNow(string root, string game) => PrepareTarget(root, game, true);

        static string PrepareTarget(string root, string game, bool immediate)
        {
            var target = DetectTarget(root, game);
            if (!Directory.Exists(target))
            {
                if (!immediate) CheckClosed(Path.GetFullPath(root));
                Directory.CreateDirectory(target);
            }
            return ValidateRoot(root, game);
        }

        internal sealed class Package
        {
            public string Path, Id, Version;
        }

        static Package Inspect(string path)
        {
            PlainPath(path);
            using (var input = File.OpenRead(path))
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
            {
                var meta = archive.GetEntry("meta.xml");
                if (meta == null || meta.Length > XmlLimit ||
                    archive.Entries.Count(e => Names.Equals(e.FullName, "meta.xml")) != 1)
                    return null;
                XmlDocument xml;
                using (var data = meta.Open()) xml = ReadXml(data);
                if (xml.SelectNodes("/root/id").Count != 1 || xml.SelectNodes("/root/version").Count != 1)
                    return null;
                return new Package {
                    Path = path,
                    Id = xml.SelectSingleNode("/root/id").InnerText.Trim(),
                    Version = xml.SelectSingleNode("/root/version").InnerText.Trim()
                };
            }
        }

        static IEnumerable<string> PackageFiles(string folder)
        {
            PlainPath(folder);
            foreach (var path in Directory.EnumerateFiles(folder, "*.wotmod"))
                if (Names.Equals(Path.GetExtension(path), ".wotmod")) yield return path;
            foreach (var subfolder in Directory.EnumerateDirectories(folder))
                foreach (var path in PackageFiles(subfolder)) yield return path;
        }

        // A cheap change detector for notifications only. Never authorize installation from this stamp.
        internal static string NotificationStamp(string folder)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            foreach (var path in PackageFiles(folder).OrderBy(p => p, Names))
            {
                PlainPath(path);
                var file = new FileInfo(path);
                writer.Write(path);
                writer.Write(file.Length);
                writer.Write(file.CreationTimeUtc.Ticks);
                writer.Write(file.LastWriteTimeUtc.Ticks);
            }
            writer.Flush();
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(buffer.ToArray()));
        }

        static Package ReadPackage(string path)
        {
            // Unrecognised packages are never moved. A matching filename still blocks installation.
            try { return Inspect(path); }
            catch (InvalidDataException) { return null; }
            catch (XmlException) { return null; }
        }

        internal static IEnumerable<Package> Inventory(string folder)
        {
            foreach (var path in PackageFiles(folder))
            {
                var entry = ReadPackage(path);
                if (entry != null) yield return entry;
            }
        }

        // Some archives append the version to the id. Resolve only authenticated families.
        static bool Versioned(Item item) => item.Restricted && item.id == "_" + item.key + "_" + item.version;
        static bool SameFamily(Item item, Package package) =>
            package.Id == "_" + item.key + "_" + package.Version &&
            Regex.IsMatch(package.Version, @"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z");

        static bool BelongsTo(Item item, Package package) =>
            Names.Equals(package.Id, item.id) || (Versioned(item) && SameFamily(item, package));

        // A removal refers to the actual files shown to the user, including nested
        // duplicates. Never expand a stale selection to a newly installed version.
        internal sealed class Removal
        {
            public Item Item { get; }
            public string Version { get; }
            public int Count => files.Count;
            internal string SinglePath => Count == 1 ? files.Keys.Single() : null;
            internal long SingleSize => Count == 1 ? files.Values.Single().size : -1;

            internal FileStream OpenSingle()
            {
                var path = SinglePath;
                PlainPath(path);
                return File.OpenRead(path);
            }

            readonly (string id, string key, bool restricted) identity;
            readonly Dictionary<string, (string id, string version, long size, long created, long written)> files;

            static (string, string, long, long, long) Stamp(Package package)
            {
                var file = new FileInfo(package.Path);
                return (package.Id, package.Version, file.Length, file.CreationTimeUtc.Ticks, file.LastWriteTimeUtc.Ticks);
            }

            internal Removal(Item item, string version, IEnumerable<Package> copies)
            {
                Item = item;
                Version = version;
                identity = (item.id, item.key, item.Restricted);
                files = copies.ToDictionary(p => p.Path, Stamp, Names);
            }

            public bool SameAs(Removal other) => other != null && identity.Equals(other.identity) &&
                Version == other.Version && Count == other.Count &&
                files.All(f => other.files.TryGetValue(f.Key, out var stamp) && stamp.Equals(f.Value));

            internal bool Matches(Package package) => identity.Equals((Item.id, Item.key, Item.Restricted)) &&
                files.TryGetValue(package.Path, out var stamp) && stamp.Equals(Stamp(package));

            // Read-only public preview. Always reopen the selected package and its
            // dependency. Any added or modified package may be a renamed duplicate.
            // Private editors and every write use a fresh, complete inventory.
            internal static IEnumerable<Package> EditorInventory(string target, Removal selected,
                IEnumerable<Removal> inventory, string sharedId)
            {
                if (selected.Item.Restricted || selected.Count != 1) throw new InvalidDataException();
                var previous = new Dictionary<string,Removal>(Names);
                foreach (var other in inventory)
                    if (other.Count == 1 && !Names.Equals(other.Item.id,selected.Item.id) && !Names.Equals(other.Item.id,sharedId))
                        previous[other.SinglePath] = other;
                foreach (var path in PackageFiles(target))
                {
                    if (previous.TryGetValue(path, out var other))
                    {
                        PlainPath(path);
                        var stamp = other.files[path];
                        var file = new FileInfo(path);
                        if (file.Length == stamp.size && file.CreationTimeUtc.Ticks == stamp.created &&
                            file.LastWriteTimeUtc.Ticks == stamp.written) continue;
                    }
                    var entry = ReadPackage(path);
                    if (entry != null) yield return entry;
                }
            }
        }

        public static Dictionary<string, string> Scan(string target, IEnumerable<Item> known, ISet<string> duplicates = null,
                                                       IDictionary<string, Removal> removable = null) =>
            Scan(Inventory(Path.GetFullPath(target)), known, duplicates, removable);

        internal static Dictionary<string, string> Scan(IEnumerable<Package> packages, IEnumerable<Item> known,
            ISet<string> duplicates, IDictionary<string, Removal> removable)
        {
            var items = known.ToArray();
            var ids = new HashSet<string>(items.Select(i => i.id), Names);
            var families = items.Where(Versioned).ToArray();
            var result = new Dictionary<string, string>(Names);
            var matches = removable == null ? null : new List<Package>();
            foreach (var p in packages)
            {
                var id = families.FirstOrDefault(i => SameFamily(i, p))?.id ?? p.Id;
                if (!ids.Contains(id) || !Version.TryParse(p.Version, out var version)) continue;
                matches?.Add(p);
                if (result.ContainsKey(id)) duplicates?.Add(id);
                if (!result.TryGetValue(id, out var prev) || version > new Version(prev))
                    result[id] = p.Version;
            }
            if (removable != null)
            {
                removable.Clear();
                foreach (var item in items)
                    if (!Catalog.Retired(item.id) && result.TryGetValue(item.id, out var version))
                        removable[item.id] = new Removal(item, version, matches.Where(p => BelongsTo(item, p)));
            }
            return result;
        }

        internal sealed class ClientRunningException : InvalidOperationException
        {
            public ClientRunningException() : base("Дождитесь закрытия World of Tanks.") { }
        }

#if ISOLATED_TESTS
        internal static Func<string, bool> TestClientRunning;
        internal static Func<int> TestClientId;
#endif

        internal static bool ClientRunning(string root) => ClientRunning(root, out _);

        internal static bool ClientRunning(string root, out int processId)
        {
            processId = 0;
#if ISOLATED_TESTS
            if (TestClientRunning != null)
            {
                processId = TestClientId?.Invoke() ?? 0;
                return TestClientRunning(root);
            }
#endif
            var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var name in new[] { "WorldOfTanks", "WorldOfTanks64", "WorldOfTanks32" })
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (var process in processes)
                    {
                        processId = process.Id;
                        string path;
                        try { path = process.MainModule?.FileName; }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception ||
                                                   ex is InvalidOperationException || ex is NotSupportedException)
                        {
                            // An inaccessible process may be the target client. Defer until a later check.
                            return true;
                        }
                        if (string.IsNullOrEmpty(path) || Path.GetFullPath(path).StartsWith(prefix,
                            StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                finally { foreach (var process in processes) process.Dispose(); }
            }
            return false;
        }

        internal static void CheckClosed(string root)
        {
            if (ClientRunning(root)) throw new ClientRunningException();
        }

        static bool Matches(string path, Item item)
        {
            using (var stream = File.OpenRead(path)) return Matches(stream,item);
        }

        static bool Matches(Stream stream, Item item)
        {
            using (var hash = SHA256.Create())
                return stream.Length == item.size &&
                    Names.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""), item.sha256);
        }

        public static string Apply(string target, Dictionary<Item, string> selected) => Apply(target, selected, false);

        public static string Apply(string target, Dictionary<Item, string> selected, bool deleteOldVersions) =>
            Apply(target, selected, deleteOldVersions, null);

        public static string Apply(string target, Dictionary<Item, string> selected, bool deleteOldVersions,
                                   IEnumerable<Removal> removals, Action commit = null, bool deferred = false) =>
            WithLock(target, selected, false, deleteOldVersions, removals, commit, deferred);

        // Only a one-time choice in the interactive installer can request a live installation.
        // Never persist this option in a profile or pass it to the background worker.
        public static string ApplyNow(string target, Dictionary<Item, string> selected) => ApplyNow(target, selected, false);

        public static string ApplyNow(string target, Dictionary<Item, string> selected, bool deleteOldVersions) =>
            ApplyNow(target, selected, deleteOldVersions, null);

        public static string ApplyNow(string target, Dictionary<Item, string> selected, bool deleteOldVersions,
                                      IEnumerable<Removal> removals, Action commit = null) =>
            WithLock(target, selected, true, deleteOldVersions, removals, commit);

        static string WithLock(string target, Dictionary<Item, string> selected, bool immediate, bool deleteOldVersions,
                               IEnumerable<Removal> removals, Action commit, bool deferred = false)
        {
            var requests = removals?.ToArray() ?? Array.Empty<Removal>();
            if (selected.Count == 0 && requests.Length == 0) return "";
            // An automatic update and a confirmed queue can wake on the same game exit.
            // Only the queue waits briefly. ApplyExclusive then rechecks the game and files.
            return WithInstallLock(() => ApplyExclusive(new DirectoryInfo(target), selected, immediate,
                deleteOldVersions, requests, commit), deferred ? 5000 : 0);
        }

        internal static T WithInstallLock<T>(Func<T> action, int timeoutMs = 0)
        {
            using (var mutex = new Mutex(false, @"Local\EnchantressII_Modpack_Install"))
            {
                try { Require(mutex.WaitOne(timeoutMs), "Уже выполняется другая установка модов."); }
                catch (AbandonedMutexException) { /* Acquired after a previous installer exited. */ }
                try { return action(); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal const string LegacyChatId = "enchantressii.battlechatfocus";
        internal const string LegacyStyleId = "enchantressii.local_camouflage";
        static bool OriginalChat(Package entry) =>
            Names.Equals(entry.Id, LegacyChatId) && entry.Version == "1.0.0" &&
            Names.Equals(Path.GetFileName(entry.Path), "EnchantressII_BattleChatFocus_1.0.0.wotmod") &&
            Matches(entry.Path, new Item { size = 4472,
                sha256 = "479ea5f20e0be26a80bfc5c87ea5fab4cb276624ab1d7fd0a2f0987723d1f174" });

        static bool OriginalStylePreview(Package entry) =>
            entry.Id == LegacyStyleId && entry.Version == "1.3.9" &&
            Path.GetFileName(entry.Path) == "__EnchantressII_LocalCamouflage_1.3.9.wotmod" &&
            Matches(entry.Path, new Item { size = 52359,
                sha256 = "0a00c17bb72c6e1fe82fd076c20b5c4d678340f24cf008278f051ecd71a63bdc" });

        static byte[] Digest(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create()) return hash.ComputeHash(stream);
        }

        // The installation has committed. Only discard the exact copies moved in this run.
        // If a file changed or is in use, keep it. Never roll back after a deletion.
        static void DiscardOldCopies(string backup, Dictionary<string, byte[]> copies)
        {
            foreach (var copy in copies)
            {
                try
                {
                    PlainPath(copy.Key);
                    if (!Digest(copy.Key).SequenceEqual(copy.Value)) continue;
                    File.Delete(copy.Key);
                    // Non-recursive. Stop at our own transaction folder or any nonempty directory.
                    var parent = Path.GetDirectoryName(copy.Key);
                    while (parent.StartsWith(backup + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        PlainPath(parent);
                        if (Directory.EnumerateFileSystemEntries(parent).Any()) break;
                        Directory.Delete(parent);
                        parent = Path.GetDirectoryName(parent);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { }
            }
            try
            {
                PlainPath(backup);
                if (!Directory.EnumerateFileSystemEntries(backup).Any()) Directory.Delete(backup);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { }
        }

        static string ApplyExclusive(DirectoryInfo folder, Dictionary<Item, string> selected, bool immediate,
                                     bool deleteOldVersions, Removal[] removals, Action commit)
        {
            Require(Names.Equals(folder.Parent?.Name, "mods"), "Некорректная папка модов.");
            string root = folder.Parent.Parent.FullName;
            string target = ValidateRoot(root, folder.Name);
            if (!immediate) CheckClosed(root);
            var installed = Inventory(target).ToList();
            if (selected.Keys.Any(i => i.key == "Reaper" || i.key == "Vozdayanie"))
                Require(!installed.Any(p => Names.Equals(p.Id, "enchantressii.camouflage.sealglow")),
                    "Архивный SealGlow конфликтует с «Жнецом» и «Воздаянием». Перенесите SealGlow за пределы папки mods.");
            var remove = new List<Package>();
            var obsolete = new HashSet<Package>();
            var install = new List<Item>();
            var names = new HashSet<string>(Names);
            var ids = new HashSet<string>(Names);
            foreach (var item in selected.Keys)
            {
                Require(!Catalog.Retired(item.id), "Пакет исключён из модпака.");
                Require(!string.IsNullOrWhiteSpace(item.id) && ids.Add(item.id) && names.Add(item.file) &&
                        Regex.IsMatch(item.file, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod\z"),
                        "Некорректное имя или дубликат пакета " + item.file);
                var next = new Version(item.version);
                var old = installed.Where(p => BelongsTo(item, p)).ToList();
                foreach (var p in old)
                {
                    Require(Version.TryParse(p.Version, out var previous),
                            "Не удалось определить версию " + p.Path);
                    Require(previous <= next, "Уже установлена более новая версия " + p.Path);
                    if (deleteOldVersions && previous < next) obsolete.Add(p);
                }
                var dest = Path.Combine(target, item.file);
                Require(!Directory.Exists(dest) && (!File.Exists(dest) || old.Any(p => Names.Equals(dest, p.Path))),
                        "Имя занято другим пакетом. Проверьте " + dest);
                if (old.Count == 1 && Names.Equals(old[0].Path, dest) && Matches(dest, item)) continue;
                remove.AddRange(old);
                install.Add(item);
            }
            if (install.Count == 0 && removals.Length == 0) return "";
            var manual = new Dictionary<Package, Removal>();
            Package[] CheckRemoval(Removal request, List<Package> inventory)
            {
                var current = inventory.Where(p => BelongsTo(request.Item, p)).ToArray();
                Require(current.Length > 0 && request.Count == current.Length && current.All(request.Matches),
                        "Состав модов изменился. Проверьте выбор перед удалением.");
                return current;
            }
            foreach (var request in removals)
            {
                var item = request?.Item;
                Require(!string.IsNullOrWhiteSpace(item?.id) && !Catalog.Retired(item.id) && ids.Add(item.id),
                        "Некорректный выбор для удаления.");
                foreach (var package in CheckRemoval(request, installed))
                {
                    Require(!remove.Contains(package) && !selected.Keys.Any(i => BelongsTo(i, package)),
                            "Нельзя одновременно установить и удалить один мод.");
                    // This is a deliberate uninstall, never a disposable outdated version.
                    manual.Add(package, request);
                    remove.Add(package);
                }
            }
            // Only archive the byte-identical retired package with a replacement that fixes focus.
            if (install.Any(i => (i.key == "Enchantress_Settings" && new Version(i.version) >= new Version("2.0.2")) ||
                                 (i.key == "EnchantressII_Statistics" && new Version(i.version) >= new Version("2.5.15"))))
                remove.AddRange(installed.Where(OriginalChat));
            // From v1.1.0 the styles own the carousel. Preserve custom copies and previous client folders.
            if (install.Any(i => i.camo && i.Release?.StartsWith("v", StringComparison.Ordinal) == true &&
                                 Version.TryParse(i.Release.Substring(1), out var tag) && tag >= new Version(1, 1, 0)))
                remove.AddRange(installed.Where(p => Names.Equals(Path.GetDirectoryName(p.Path), target) &&
                                                     OriginalStylePreview(p)));
            void CheckInUse()
            {
                // Ask the OS for exclusive read access without changing the file.
                foreach (var old in remove)
                    using (File.Open(old.Path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            }
            if (immediate) CheckInUse();

            var backups = Path.Combine(root, "EnchantressII_Backups");
            Directory.CreateDirectory(backups);
            PlainPath(backups);
            var backup = Path.Combine(backups, DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N").Substring(0, 12));
            var incoming = backup + ".pending";
            Require(!Directory.Exists(backup) && !Directory.Exists(incoming),
                    "Папка резервной копии уже существует. Повторите установку.");
            Directory.CreateDirectory(incoming);
            PlainPath(incoming);
            var created = new List<string>();
            var discard = new Dictionary<string, byte[]>(Names);
            var undo = new Stack<Action>();
            try
            {
                // Stage on the target volume. Verify the copied bytes before touching existing mods.
                foreach (var item in install)
                {
                    string source = Path.GetFullPath(selected[item]);
                    string path = Path.Combine(incoming, item.file);
                    PlainPath(source);
                    using (var src = File.OpenRead(source))
                    using (var dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created.Add(path);
                        src.CopyTo(dst);
                    }
                    Require(Matches(path, item), "Не совпадает размер или SHA-256 файла " + item.file);
                    var staged = Inspect(path);
                    Require(staged != null && staged.Id == item.id && staged.Version == item.version,
                            "Данные meta.xml расходятся с каталогом для " + item.file);
                }
                ValidateRoot(root, folder.Name);
                if (!immediate) CheckClosed(root);
                else CheckInUse();
                if (removals.Length != 0 && install.Count != 0)
                {
                    var refreshed = Inventory(target).ToList();
                    foreach (var request in removals) CheckRemoval(request, refreshed);
                }
                foreach (var old in remove)
                {
                    var current = Inspect(old.Path);
                    Require(current != null && current.Id == old.Id && current.Version == old.Version &&
                            (!Names.Equals(old.Id, LegacyChatId) || OriginalChat(current)) &&
                            (!Names.Equals(old.Id, LegacyStyleId) || OriginalStylePreview(current)),
                            "Состав модов изменился во время установки. Проверьте " + old.Path);
                    var saved = Path.Combine(backup, old.Path.Substring(target.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(saved));
                    PlainPath(Path.GetDirectoryName(saved));
                    if (obsolete.Contains(old)) discard.Add(saved, Digest(old.Path));
                    if (!immediate) CheckClosed(root);
                    if (manual.TryGetValue(old, out var request))
                        Require(request.Matches(current), "Файл изменился перед удалением. Проверьте " + old.Path);
                    File.Move(old.Path, saved);
                    undo.Push(() => File.Move(saved, old.Path));
                }
                foreach (var item in install)
                {
                    var src = Path.Combine(incoming, item.file);
                    var dest = Path.Combine(target, item.file);
                    if (!immediate) CheckClosed(root);
                    File.Move(src, dest);
                    undo.Push(() => File.Move(dest, src));
                }
                if (discard.Count != 0)
                    foreach (var item in install)
                    {
                        var dest = Path.Combine(target, item.file);
                        PlainPath(dest);
                        Require(Matches(dest, item), "Не удалось проверить установленный файл " + item.file);
                    }
                if (removals.Length != 0)
                    Require(!Inventory(target).Any(p => removals.Any(r => BelongsTo(r.Item, p))),
                            "Во время удаления появилась другая копия мода. Проверьте список.");
                if (!immediate) CheckClosed(root);
                ValidateRoot(root, folder.Name);
                commit?.Invoke();
            }
            catch (Exception failure)
            {
                var errors = new List<Exception> { failure };
                while (undo.Count > 0)
                {
                    try { undo.Pop()(); }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (errors.Count > 1)
                    throw new AggregateException("Не удалось полностью отменить установку. Проверьте " + backup, errors);
                throw;
            }
            finally
            {
                // Do not remove unknown files, even in our private staging directory.
                try
                {
                    PlainPath(incoming);
                    foreach (var path in created) File.Delete(path);
                    Directory.Delete(incoming);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (discard.Count != 0) DiscardOldCopies(backup, discard);
            return Directory.Exists(backup) ? backup : "";
        }
    }
}
