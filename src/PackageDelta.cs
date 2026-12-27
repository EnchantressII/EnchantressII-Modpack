using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pack
{
    internal sealed class PackageDelta
    {
        public string from, fromSha256, file, tag, sha256;
        public long fromSize, size;

        internal bool Valid(Item item, Version release) =>
            Regex.IsMatch(item.file ?? "", @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod\z") &&
            file == item.file + ".delta" && size > 0 && size < item.DownloadSize &&
            fromSize > 0 && fromSize < 2147483648L &&
            Regex.IsMatch(fromSha256 ?? "", @"\A[0-9a-f]{64}\z") &&
            Regex.IsMatch(sha256 ?? "", @"\A[0-9a-f]{64}\z") &&
            Regex.IsMatch(from ?? "", @"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") &&
            Version.TryParse(from, out var previous) && Version.TryParse(item.version, out var current) &&
            previous < current &&
            Regex.IsMatch(tag ?? "", @"\Av[0-9]{1,10}\.[0-9]{1,10}\.[0-9]{1,10}\z") &&
            Version.TryParse(tag.Substring(1), out var origin) && "v" + origin.ToString(3) == tag &&
            origin <= release && origin >= new Version(item.PackageRelease.Substring(1));

        internal bool Applies(Item item, Installer.Removal source) =>
            !item.Restricted && source != null && !source.Item.Restricted &&
            string.Equals(item.id, source.Item.id, StringComparison.OrdinalIgnoreCase) &&
            source.Version == from && source.SingleSize == fromSize;
    }

    internal sealed partial class Feed
    {
        bool TryDelta(Item item, Installer.Removal source, string temp, CancellationToken token, Action<long> progress)
        {
            var delta = item.delta;
            try
            {
                // Keep the installed file open read-only from verification to the last copy.
                using var original = source.OpenSingle();
                if (original.Length != delta.fromSize) return false;
                var buffer = new byte[128 * 1024];
                using (var hash = SHA256.Create())
                {
                    int n;
                    while ((n = original.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        hash.TransformBlock(buffer, 0, n, null, 0);
                    }
                    hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    if (Hash(hash.Hash) != delta.fromSha256) return false;
                }
                using var patch = new FileStream(temp + ".delta", FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, buffer.Length, FileOptions.DeleteOnClose);
                Download(item, token, stream =>
                    CopyVerified(stream, patch, delta.size, delta.sha256, token, progress), delta);
                progress(delta.size);
                token.ThrowIfCancellationRequested();
                patch.Position = 0;
                using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length);
                using var data = new GZipStream(patch, CompressionMode.Decompress);
                using var reader = new BinaryReader(data);
                using var result = SHA256.Create();
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "EIIdiff1") return false;
                // Signed little-endian lengths. Copy from an absolute offset when positive,
                // read inline bytes when negative. Zero terminates the bounded instruction list.
                for (int step = 0; step <= 131072; step++)
                {
                    token.ThrowIfCancellationRequested();
                    int value = reader.ReadInt32();
                    if (value == 0)
                    {
                        result.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                        return output.Position == item.size && data.ReadByte() == -1 && Hash(result.Hash) == item.sha256;
                    }
                    long left = Math.Abs((long)value);
                    if (left > item.size - output.Position) return false;
                    Stream input = data;
                    if (value > 0)
                    {
                        long offset = reader.ReadUInt32();
                        if (offset > original.Length - left) return false;
                        original.Position = offset;
                        input = original;
                    }
                    while (left > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                        if (n == 0) return false;
                        result.TransformBlock(buffer, 0, n, null, 0);
                        output.Write(buffer, 0, n);
                        left -= n;
                    }
                }
                return false;
            }
            catch (WebException ex)
            {
                ex.Response?.Close();
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is InvalidDataException || ex is InvalidOperationException || ex is CryptographicException)
            {
                return false;
            }
        }
    }
}
