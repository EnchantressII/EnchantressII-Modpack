using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    internal sealed partial class Feed
    {
        // These are standalone tools. Their pinned metadata comes from the
        // installer, never from a catalog row or a GitHub asset listing.
        internal string BoostPath(string file, string sha256)
        {
            if ((file != "EnchantressII_BoostFPS_1.0.0.exe" &&
                 file != "EnchantressII_FrameLimit_1.0.0.exe") ||
                !Regex.IsMatch(sha256 ?? "", @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("Проверьте имя и контрольную сумму программы.");
            return Path.Combine(Path.GetFullPath(cache), "boost", sha256.ToLowerInvariant(), file);
        }

        static void CheckBoostLocation(string path)
        {
            for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("В пути программы обнаружена ссылка.");
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Нельзя использовать ссылку на программу.");
        }

        internal bool BoostCached(string file, string sha256, long size)
        {
            try
            {
                var path = BoostPath(file, sha256);
                if (size <= 0 || !File.Exists(path)) return false;
                CheckBoostLocation(path);
                using (var input = File.OpenRead(path))
                using (var hash = SHA256.Create())
                    return input.Length == size && Hash(hash.ComputeHash(input)) == sha256.ToLowerInvariant();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return false;
            }
        }

        internal string FetchBoost(string file, string tag, string sha256, long size,
                                   CancellationToken token, Action<long> progress)
        {
            if (tag != "boost-tools-1.0.0" || size <= 0)
                throw new InvalidDataException("Проверьте выпуск и размер программы.");
            var dest = BoostPath(file, sha256);
            // Same volume for atomic replacement. Keep the temporary path
            // short enough for .NET Framework even under a long user profile.
            var temp = Path.Combine(Path.GetDirectoryName(dest), Guid.NewGuid().ToString("N") + ".part");
            bool created = false;
            slots.Wait(token);
            try
            {
                if (BoostCached(file, sha256, size))
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke(size);
                    return dest;
                }

                CheckBoostLocation(dest);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    void Receive(Stream input) => CopyVerified(input, output, size, sha256.ToLowerInvariant(), token, progress);
                    if (local == null) Request("download/" + tag + "/" + file, token, Receive);
                    else using (var input = File.OpenRead(Path.Combine(local, tag, file))) Receive(input);
                }
                token.ThrowIfCancellationRequested();
                CheckBoostLocation(dest);
                try
                {
                    if (File.Exists(dest)) File.Replace(temp, dest, null);
                    else File.Move(temp, dest);
                    created = false;
                }
                catch (IOException) when (BoostCached(file, sha256, size))
                {
                    // A second installer saved an identical, verified file.
                }
                progress?.Invoke(size);
                return dest;
            }
            finally
            {
                slots.Release();
                if (created) File.Delete(temp);
            }
        }
    }
}
