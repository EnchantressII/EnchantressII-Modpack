using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Pack
{
    internal static class UninstallFiles
    {
        internal sealed class Entry
        {
            public readonly string Path;
            public readonly Version Version;
            internal readonly string Digest;
            internal readonly string Identity;

            internal Entry(string path, Version version, string digest, string identity)
            {
                Path = path;
                Version = version;
                Digest = digest;
                Identity = identity;
            }
        }

        // The first public build (v0.2.0) has no product name or usable version.
        const string OriginalDigest = "7fb43216b917c2ed8672afccc0217a3c7b3bcae5336eb75f5ecf950e2a8948ef";
        const string Triple = @"(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}";
        static readonly Regex Name = new Regex(@"\AEnchantressII(?:(?:_v|-)(?<version>" + Triple +
            @"))?(?: \([1-9][0-9]{0,3}\))?\.exe\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool Unavailable(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException ||
            ex is Win32Exception;

        static bool Local(string path) => path != null && Regex.IsMatch(path, @"\A[A-Za-z]:[\\/][^:]*\z");

        static bool RegularDirectory(string path)
        {
            if (!Local(path)) return false;
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }

        internal static List<Entry> Find(string home, IEnumerable<string> folders)
        {
            var entries = new List<Entry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Scan(string folder)
            {
                try
                {
                    if (!RegularDirectory(folder) || !seen.Add(new DirectoryInfo(folder).FullName.TrimEnd('\\'))) return;
                    foreach (var file in Directory.EnumerateFiles(folder, "EnchantressII*.exe", SearchOption.TopDirectoryOnly))
                    {
                        var entry = Inspect(file);
                        if (entry != null) entries.Add(entry);
                    }
                }
                catch (Exception ex) when (Unavailable(ex)) { }
            }
            foreach (var folder in folders ?? Array.Empty<string>()) Scan(folder);
            if (Local(home))
                foreach (var name in new[] { "worker", "installer" })
                {
                    try
                    {
                        var root = Path.Combine(home, name);
                        if (!RegularDirectory(root)) continue;
                        if (name == "installer") Scan(root);
                        foreach (var folder in Directory.EnumerateDirectories(root, "v*", SearchOption.TopDirectoryOnly))
                            // An older worker can also have saved the next version beside itself.
                            if (Regex.IsMatch(Path.GetFileName(folder), @"\Av" + Triple + @"\z")) Scan(folder);
                    }
                    catch (Exception ex) when (Unavailable(ex)) { }
                }
            return entries.OrderByDescending(e => e.Version).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static Version Identify(string path, string digest)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            bool old = digest == OriginalDigest;
            if (!Version.TryParse(old ? "0.2.0" : info.ProductVersion, out var version) ||
                version.Build < 0 || version.Revision >= 0 || (!old && version.Major == 0)) return null;
            bool legacy = version.Major == 1 && version.Minor == 0;
            string product = legacy ? "EnchantressII Modpack" : "Wot Modpack by EnchantressII";
            string original = old || legacy ? "EnchantressII.exe" : "EnchantressII_v" + version + ".exe";
            if (info.OriginalFilename != original || info.InternalName != original) return null;
            if (old)
            {
                if (!string.IsNullOrWhiteSpace(info.ProductName) || !string.IsNullOrWhiteSpace(info.FileDescription) ||
                    info.ProductVersion != "0.0.0.0" || info.FileVersion != "0.0.0.0") return null;
            }
            else if (info.ProductName != product || info.FileDescription != product ||
                info.ProductVersion != version.ToString() || info.FileVersion != version + ".0" ||
                info.FileMajorPart != version.Major || info.FileMinorPart != version.Minor ||
                info.FileBuildPart != version.Build || info.FilePrivatePart != 0) return null;
            return version;
        }

        internal static Entry Inspect(string path)
        {
            try
            {
                if (!Local(path)) return null;
                path = Path.GetFullPath(path);
                var match = Name.Match(Path.GetFileName(path));
                if (!match.Success || !RegularDirectory(Path.GetDirectoryName(path)) ||
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
                using (var file = Open(path, false))
                {
                    var identity = Identity(file, path);
                    var digest = Digest(file);
                    var version = Identify(path, digest);
                    var label = match.Groups["version"];
                    if (version == null || (label.Success && label.Value != version.ToString())) return null;
                    return new Entry(path, version, digest, identity);
                }
            }
            catch (Exception ex) when (Unavailable(ex)) { return null; }
        }

        static string Digest(FileStream file)
        {
            if (file.Length == 0 || file.Length > 64 * 1024 * 1024) throw new IOException("Недопустимый размер файла.");
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        // Read and mark for deletion through the same handle. Never fall back to File.Delete(path).
        public static void Delete(Entry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            const string changed = "Файл изменился. Обновите список версий.";
            var current = Inspect(entry.Path);
            if (current == null || current.Version != entry.Version || current.Identity != entry.Identity ||
                current.Digest != entry.Digest) throw new IOException(changed);
            using (var file = Open(entry.Path, true))
            {
                if (Identity(file, entry.Path) != entry.Identity || Digest(file) != entry.Digest ||
                    !RegularDirectory(Path.GetDirectoryName(entry.Path)) || Identity(file, entry.Path) != entry.Identity)
                    throw new IOException(changed);
                int remove = 1;
                if (!SetFileInformationByHandle(file.SafeFileHandle, 4 /* FileDispositionInfo */, ref remove, sizeof(int)))
                    throw Error();
            }
        }

        static IOException Error()
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            return new IOException(error.Message, error);
        }

        internal static FileStream Open(string path, bool delete, bool package = false)
        {
            const uint read = 0x80000000, deleteAccess = 0x10000, openReparsePoint = 0x200000;
            var handle = CreateFile(path, delete ? read | deleteAccess : read,
                package && delete ? FileShare.Read | FileShare.Delete : FileShare.Read,
                IntPtr.Zero, FileMode.Open, openReparsePoint, IntPtr.Zero);
            try
            {
                if (handle.IsInvalid) throw Error();
                return new FileStream(handle, FileAccess.Read);
            }
            catch { handle.Dispose(); throw; }
        }

        internal static string Identity(FileStream file, string path, bool package = false)
        {
            if (!GetFileInformationByHandle(file.SafeFileHandle, out var info)) throw Error();
            var name = new StringBuilder(32768);
            var length = GetFinalPathNameByHandle(file.SafeFileHandle, name, name.Capacity, 0);
            if (length == 0 || length >= name.Capacity || (!package && info.Links != 1) ||
                (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                !string.Equals(name.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Недопустимая ссылка или путь к файлу.");
            return $"{info.Volume:X8}:{info.IndexHigh:X8}{info.IndexLow:X8}";
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HandleInfo
        {
            public FileAttributes Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
            FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder name, int capacity, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref int value, int size);

        internal static void MarkPackage(FileStream file, bool remove)
        {
            int disposition=remove ? 1 : 0;
            if (!SetFileInformationByHandle(file.SafeFileHandle,4,ref disposition,sizeof(int))) throw Error();
        }
    }
}
