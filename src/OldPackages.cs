using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace Pack
{
    internal static partial class Installer
    {
        internal sealed class OldPackage
        {
            public string File, Relative, Id, Version;
            public bool Backup;
            internal string Identity;
            public bool Legacy;
            public long Size, Written, Created;

            internal bool Same(OldPackage other) => File == other.File && Id == other.Id &&
                Version == other.Version && Backup == other.Backup && Size == other.Size &&
                Written == other.Written && Created == other.Created;
        }

        static IEnumerable<string> OldFiles(string folder)
        {
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) yield break;
            PlainPath(folder);
            foreach (var f in Directory.EnumerateFiles(folder, "*.wotmod"))
                if (Names.Equals(Path.GetExtension(f), ".wotmod") &&
                    (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) yield return f;
            foreach (var child in Directory.EnumerateDirectories(folder))
                foreach (var f in OldFiles(child)) yield return f;
        }

        internal static OldPackage[] FindOld(string root, string game, Item[] known)
        {
            root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            var mods = Path.GetDirectoryName(DetectTarget(root, game));
            var current = new Version(game);
            var result = new List<OldPackage>();
            void InspectFolder(string folder, bool backup)
            {
                foreach (var path in OldFiles(folder))
                {
                    Package entry;
                    try { entry = Inspect(path); }
                    catch (InvalidDataException) { continue; }
                    catch (XmlException) { continue; }
                    catch (IOException) { continue; }
                    if (entry == null || !Version.TryParse(entry.Version, out var version)) continue;
                    // Require both an authenticated catalog identity and its normal filename.
                    bool matches = known.Any(i => BelongsTo(i, entry) && version <= new Version(i.version) &&
                        i.file.EndsWith("_" + i.version + ".wotmod", StringComparison.Ordinal) &&
                        Names.Equals(Path.GetFileName(path),
                            i.file.Substring(0, i.file.Length - i.version.Length - 7) + entry.Version + ".wotmod"));
                    if (!matches) continue;
                    var info = new FileInfo(path);
                    result.Add(new OldPackage {
                        File = path, Relative = path.Substring(root.Length + 1), Backup = backup,
                        Id = entry.Id, Version = entry.Version, Size = info.Length,
                        Written = info.LastWriteTimeUtc.Ticks, Created = info.CreationTimeUtc.Ticks
                    });
                }
            }
            foreach (var folder in Directory.EnumerateDirectories(mods))
            {
                var name = Path.GetFileName(folder);
                if (Version.TryParse(name, out var v) && v.Revision >= 0 && v.ToString(4) == name && v < current)
                    InspectFolder(folder, false);
            }
            var backups = Path.Combine(root, "EnchantressII_Backups");
            if (Directory.Exists(backups) && (File.GetAttributes(backups) & FileAttributes.ReparsePoint) == 0)
            {
                PlainPath(backups);
                foreach (var folder in Directory.EnumerateDirectories(backups))
                    if (Regex.IsMatch(Path.GetFileName(folder), @"\A[0-9]{8}-[0-9]{6}-[a-f0-9]{12}\z"))
                        InspectFolder(folder, true);
            }
            return result.OrderBy(p => p.Backup).ThenBy(p => p.Relative, Names).ToArray();
        }

        internal static int DeleteOld(string root, string game, Item[] known, OldPackage[] requested)
        {
            using var mutex = new Mutex(false, @"Local\EnchantressII_Modpack_Install");
            try { Require(mutex.WaitOne(0), "Уже выполняется другая установка модов."); }
            catch (AbandonedMutexException) { }
            try
            {
                CheckClosed(root);
                var actual = FindOld(root, game, known).ToDictionary(p => p.File, Names);
                Require(requested.All(p => actual.TryGetValue(p.File, out var row) && row.Same(p)),
                        "Список изменился. Проверьте старые моды ещё раз.");
                int count = 0;
                foreach (var row in requested)
                {
                    try
                    {
                        if (GameVersion(root) != game || ClientRunning(root)) break;
                        PlainPath(row.File);
                        var info = new FileInfo(row.File);
                        if (info.Length != row.Size || info.LastWriteTimeUtc.Ticks != row.Written ||
                            info.CreationTimeUtc.Ticks != row.Created) continue;
                        File.Delete(row.File);
                        count++;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return count;
            }
            finally { mutex.ReleaseMutex(); }
        }
    }
}
