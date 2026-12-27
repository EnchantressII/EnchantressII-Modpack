using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Pack
{
    // Full uninstall only. Never read a client or executable path from a profile.
    internal static class UninstallCache
    {
        const string Part = @"\.[0-9a-f]{32}\.part";
        const string Digest = @"[0-9a-f]{64}";
        static readonly Regex State = new Regex(
            @"\A(?:(?:auto\.json|desktop\.json|background\.json|discovery\.json|worker-version\.txt|" +
            @"watch-client\.txt|tray-state\.txt|last-check\.txt|remind-later)(?:" + Part + @")?|" +
            @"auto\.json\.[0-9a-f]{32}\.bak|client\.txt|update\.lock|background\.lock|discovery\.json\.lock)\z");
        static readonly Regex Packages = new Regex(@"\A" + Digest + @"\.pkg(?:" + Part + @"(?:\.zip)?)?\z");
        static readonly Regex Catalogs = new Regex(@"\A" + Digest + @"\.dat(?:" + Part + @")?\z");
        static readonly Regex Media = new Regex(@"\A" + Digest + @"\.(?:gif|png)(?:" + Part + @")?\z");
        static readonly Regex BoostPart = new Regex(@"\A[0-9a-f]{32}\.part\z");

        internal static void Clear(string home)
        {
            if (string.IsNullOrWhiteSpace(home)) return;
            home = home.Replace('/', '\\').TrimEnd('\\');
            if (!Regex.IsMatch(home, @"\A[A-Za-z]:\\[^:]+\z")) return;
            var parents = new Stack<SafeFileHandle>();
            try
            {
                if (!string.Equals(Path.GetFullPath(home), home, StringComparison.OrdinalIgnoreCase)) return;
                // Open each component from the drive down before looking inside it.
                // Keep all ancestors open without delete sharing until the last removal.
                var chain = new Stack<string>();
                for (var dir = new DirectoryInfo(home); dir != null; dir = dir.Parent) chain.Push(dir.FullName);
                foreach (string path in chain)
                {
                    var handle = Open(path, directory: true, remove: false);
                    parents.Push(handle);
                    if (!Regular(handle, path, true)) return;
                }

                Files(home, State);
                Remove(Path.Combine(home, "notice-logo.png"), OurLogo);
                Folder(home, "worker", Releases);
                Folder(home, "installer", Releases);
                Folder(home, "cache", cache => {
                    Files(cache, Packages);
                    Folder(cache, "catalog", folder => Files(folder, Catalogs));
                    Folder(cache, "previews", folder => Files(folder, Media));
                    Folder(cache, "boost", boost => {
                        foreach (var tool in new[] { BoostCatalog.Cpu, BoostCatalog.Gpu })
                            Folder(boost, tool.Hash, folder => {
                                Files(folder, BoostPart);
                                Remove(Path.Combine(folder, tool.File), file => {
                                    if (file.Length != tool.Bytes) return false;
                                    using var sha = SHA256.Create();
                                    var digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                                    return string.Equals(digest, tool.Hash, StringComparison.OrdinalIgnoreCase);
                                });
                            });
                    });
                });
            }
            catch (Exception ex) when (Unavailable(ex)) { }
            finally { while (parents.Count != 0) parents.Pop().Dispose(); }
        }

        static bool OurLogo(FileStream file)
        {
            using var brand = typeof(UninstallCache).Assembly.GetManifestResourceStream("brand.png");
            if (brand == null || brand.Length != file.Length) return false;
            using var sha = SHA256.Create();
            return sha.ComputeHash(file).SequenceEqual(sha.ComputeHash(brand));
        }

        static void Releases(string parent)
        {
            foreach (var path in Directory.GetDirectories(parent))
            {
                string tag = Path.GetFileName(path);
                if (!tag.StartsWith("v", StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1), out var version) ||
                    version.Build < 0 || version.Revision >= 0 || tag != "v" + version) continue;
                // Actual installers are removed separately, after publisher/version checks.
                var partial = new Regex(@"\AEnchantressII_" + Regex.Escape(tag) + @"\.exe" + Part + @"\z");
                Folder(parent, tag, folder => Files(folder, partial));
            }
        }

        static void Files(string path, Regex allowed)
        {
            foreach (var file in Directory.GetFiles(path))
                if (allowed.IsMatch(Path.GetFileName(file))) Remove(file);
        }

        static void Folder(string parent, string name, Action<string> visit)
        {
            string path = Path.Combine(parent, name);
            using var handle = Open(path, directory: true, remove: true);
            if (!Regular(handle, path, true)) return;
            try
            {
                visit(path);
                if (!Directory.EnumerateFileSystemEntries(path).Any()) Mark(handle);
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }

        static void Remove(string path, Func<FileStream, bool> verify = null)
        {
            using var handle = Open(path, directory: false, remove: true);
            if (!Regular(handle, path, false)) return;
            try
            {
                using var file = new FileStream(handle, FileAccess.Read);
                if ((verify == null || verify(file)) && Regular(handle, path, false)) Mark(handle);
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }

        static bool Unavailable(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException;

        // Validate and delete the same object. A junction, hard link, renamed path or
        // locked file is left alone. There is no recursive or path-based fallback.
        static SafeFileHandle Open(string path, bool directory, bool remove)
        {
            const uint read = 0x80000000, attributes = 0x80, delete = 0x10000;
            const uint openReparsePoint = 0x200000, backupSemantics = 0x2000000;
            return CreateFile(path, (directory ? attributes : read) | (remove ? delete : 0),
                FileShare.Read, IntPtr.Zero, FileMode.Open, openReparsePoint | (directory ? backupSemantics : 0), IntPtr.Zero);
        }

        static bool Regular(SafeFileHandle handle, string path, bool directory)
        {
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) ||
                (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                ((info.Attributes & FileAttributes.Directory) != 0) != directory ||
                (!directory && info.Links != 1)) return false;
            var name = new StringBuilder(path.Length + 5);
            uint size = GetFinalPathNameByHandle(handle, name, name.Capacity, 0);
            return size > 0 && size < name.Capacity &&
                string.Equals(name.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase);
        }

        static void Mark(SafeFileHandle handle)
        {
            int remove = 1;
            SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref remove, sizeof(int));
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
    }
}
