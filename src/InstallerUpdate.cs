using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    internal sealed partial class Feed
    {
        internal static string InstallerName(string tag) => "EnchantressII_" + tag + ".exe";
        const int InstallerLimit = 64 * 1024 * 1024;
        const int ChecksumLimit = 512 * 1024;

        static Version InstallerVersion(string tag)
        {
            if (!Regex.IsMatch(tag ?? "", @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") ||
                !Version.TryParse(tag.Substring(1), out var version) || "v" + version.ToString(3) != tag)
                throw new InvalidDataException("Некорректная версия установщика.");
            return version;
        }

        // Both files come from the same specific release, even if latest changes in between.
        void CopyReleaseAsset(string tag, string file, Stream output, int limit, CancellationToken token)
        {
            void Copy(Stream input)
            {
                var buffer = new byte[128 * 1024];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + n > limit)
                        throw new InvalidDataException("Превышен допустимый размер файла " + file);
                    output.Write(buffer, 0, n);
                }
            }
            token.ThrowIfCancellationRequested();
            if (local == null) Request("download/" + tag + "/" + file, token, Copy);
            else using (var input = File.OpenRead(Path.Combine(local, tag, file))) Copy(input);
            token.ThrowIfCancellationRequested();
        }

        string InstallerChecksum(string tag, CancellationToken token)
        {
            string installerFile = InstallerName(tag);
            using (var buffer = new MemoryStream())
            {
                CopyReleaseAsset(tag, "SHA256SUMS.txt", buffer, ChecksumLimit, token);
                string checksum = null;
                using (var lines = new StringReader(Encoding.ASCII.GetString(buffer.ToArray())))
                {
                    string line;
                    while ((line = lines.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        var entry = Regex.Match(line, @"\A([a-fA-F0-9]{64}) [ *]([A-Za-z0-9_.-]+)\z");
                        if (!entry.Success) throw new InvalidDataException("Некорректный файл SHA256SUMS.txt.");
                        string name = entry.Groups[2].Value;
                        if (!string.Equals(name, installerFile, StringComparison.OrdinalIgnoreCase)) continue;
                        if (name != installerFile || checksum != null)
                            throw new InvalidDataException("Неоднозначная запись установщика в SHA256SUMS.txt.");
                        checksum = entry.Groups[1].Value.ToLowerInvariant();
                    }
                }
                return checksum ?? throw new InvalidDataException("Нет SHA-256 установщика.");
            }
        }

        static bool VerifiedInstaller(string file, string tag, string checksum, CancellationToken token)
        {
            if (!File.Exists(file)) return false;
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Нельзя использовать ссылку на установщик.");
            using (var input = File.OpenRead(file))
            using (var hash = SHA256.Create())
            {
                bool valid = input.Length > 0 && input.Length <= InstallerLimit &&
                    Hash(hash.ComputeHash(input)) == checksum &&
                    FileVersionInfo.GetVersionInfo(file).ProductVersion == tag.Substring(1);
                token.ThrowIfCancellationRequested();
                return valid;
            }
        }

        internal bool NewInstaller(string tag) => InstallerVersion(tag) > InstallerVersion(catalog.InstallerTag);

        internal string FetchInstaller(string tag, string folder, CancellationToken token)
            => FetchInstaller(tag, folder, token, out _);

        internal string FetchInstaller(string tag, string folder, CancellationToken token, out string checksum)
        {
            token.ThrowIfCancellationRequested();
            if (!NewInstaller(tag))
                throw new InvalidDataException("Нужна более новая версия установщика.");
            var directory = Path.Combine(Path.GetFullPath(folder), tag);
            var dest = Path.Combine(directory, InstallerName(tag));
            if (string.Equals(dest, typeof(Feed).Assembly.Location, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Нельзя заменить работающий установщик.");

            checksum = InstallerChecksum(tag, token);
            Directory.CreateDirectory(directory);
            for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("В пути обновления обнаружена ссылка.");
            if (VerifiedInstaller(dest, tag, checksum, token)) return dest;

            var temp = dest + "." + Guid.NewGuid().ToString("N") + ".part";
            bool created = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    CopyReleaseAsset(tag, InstallerName(tag), output, InstallerLimit, token);
                }
                if (!VerifiedInstaller(temp, tag, checksum, token))
                    throw new InvalidDataException("Версия или SHA-256 установщика не совпадает с выпуском.");
                token.ThrowIfCancellationRequested();
                try
                {
                    if (File.Exists(dest)) File.Replace(temp, dest, null);
                    else File.Move(temp, dest);
                    created = false;
                }
                catch (IOException) when (VerifiedInstaller(dest, tag, checksum, token))
                {
                    // Another instance has already saved the same verified release.
                }
                return dest;
            }
            finally { if (created) File.Delete(temp); }
        }

        // Keep the running version intact. Never overwrite another file in the user's folder.
        internal static void OpenInstallerCopy(string source, string destination, string tag,
            string checksum, Action<string> open)
        {
            var temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            bool created = false;
            try
            {
                if (!File.Exists(destination))
                {
                    using (var input = File.OpenRead(source))
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        if (input.Length > InstallerLimit) throw new InvalidDataException("Слишком большой файл.");
                        input.CopyTo(output);
                    }
                    if (!VerifiedInstaller(temp, tag, checksum, CancellationToken.None))
                        throw new InvalidDataException("Не удалось проверить копию установщика.");
                    File.Move(temp, destination);
                    created = false;
                }
                using (File.OpenRead(destination))
                {
                    if (!VerifiedInstaller(destination, tag, checksum, CancellationToken.None))
                        throw new InvalidDataException("Файл с таким именем уже существует и отличается от выпуска.");
                    open(destination);
                }
            }
            finally { if (created) File.Delete(temp); }
        }
    }
}
