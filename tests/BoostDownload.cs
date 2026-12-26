using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Pack
{
    public static class CheckBoostDownload
    {
        static void Check(bool success, string scenario)
        {
            if (!success) throw new InvalidOperationException(scenario);
        }

        static void Reject<T>(Action request) where T : Exception
        {
            try { request(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        public static void Run(string root)
        {
            const string first = "EnchantressII_BoostFPS_1.0.0.exe";
            const string second = "EnchantressII_FrameLimit_1.0.0.exe";
            const string tag = "boost-tools-1.0.0";
            var mirror = Path.Combine(root, "mirror");
            var cache = Path.Combine(root, "cache");
            Check(!Directory.Exists(mirror) && !Directory.Exists(cache), "Expected an empty test fixture");
            var release = Directory.CreateDirectory(Path.Combine(mirror, tag)).FullName;
            // Only inert bytes under a temporary Feed.local mirror, no PE files.
            var bytes = new byte[1024 * 1024 + 7];
            bytes[bytes.Length - 1] = 17;
            var wrong = new byte[bytes.Length];
            string sha;
            using (var hash = SHA256.Create())
                sha = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            var feed = new Feed(new Catalog { repo = "local/fixture", tag = "v9.9.9" }, cache, local: mirror);
            long size = bytes.Length;
            var none = CancellationToken.None;
            string dest = feed.BoostPath(first, sha);
            Check(dest == Path.Combine(cache, "boost", sha, first), "Unexpected destination");
            Check(!feed.BoostCached(first, sha, size) && !Directory.Exists(cache), "Preview created a file");

            foreach (var file in new[] { null, "", "../" + first, first + ".txt", second.ToLowerInvariant(),
                                         first + ":test", "EnchantressII_BoostFPS_1.0.1.exe" })
                Reject<InvalidDataException>(() => feed.FetchBoost(file, tag, sha, size, none, null));
            foreach (var other in new[] { null, "v1.2.9", "v1.2.10", "boost-tools-1.0.0/", "latest", "v9.9.9" })
                Reject<InvalidDataException>(() => feed.FetchBoost(first, other, sha, size, none, null));
            foreach (var bad in new[] { null, "", "../", sha + "\n", new string('z', 64) })
                Reject<InvalidDataException>(() => feed.BoostPath(first, bad));
            Reject<InvalidDataException>(() => feed.FetchBoost(first, tag, sha, 0, none, null));
            Reject<OperationCanceledException>(() => feed.FetchBoost(first, tag, sha, size, new CancellationToken(true), null));
            Check(!Directory.Exists(cache), "Invalid input caused side effects");

            var source = Path.Combine(release, first);
            File.WriteAllBytes(source, bytes);
            void Clean() => Check(!Directory.EnumerateFiles(cache, "*.part", SearchOption.AllDirectories).Any(),
                                  "Leftover unverified download");
            using (var cts = new CancellationTokenSource())
                Reject<OperationCanceledException>(() =>
                    feed.FetchBoost(first, tag, sha, size, cts.Token, _ => cts.Cancel()));
            Clean();
            foreach (var badSize in new[] { size - 1, size + 1 })
                Reject<InvalidDataException>(() => feed.FetchBoost(first, tag, sha, badSize, none, null));
            File.WriteAllBytes(source, wrong);
            Reject<InvalidDataException>(() => feed.FetchBoost(first, tag, sha, size, none, null));
            Check(!File.Exists(dest), "Unverified bytes published");
            Clean();

            File.WriteAllBytes(source, bytes);
            var progress = new List<long>();
            Check(feed.FetchBoost(first, tag, sha.ToUpperInvariant(), size, none, progress.Add) == dest,
                  "Uppercase digest produced a second cache");
            Check(progress.SequenceEqual(new long[] { 1024 * 1024, size }), "Wrong byte counts");
            File.Delete(source);
            progress.Clear();
            Check(feed.FetchBoost(first, tag, sha, size, none, progress.Add) == dest &&
                  progress.SequenceEqual(new[] { size }), "Verified cache should work offline");
            Check(feed.BoostCached(first, sha, size) && !feed.BoostCached(first, sha, size + 1) &&
                  !feed.BoostCached(second, sha, size), "Cache scope or length");
            Reject<InvalidDataException>(() => feed.FetchBoost(first, "latest", sha, size, none, null));
            File.WriteAllBytes(dest, wrong);
            Check(!feed.BoostCached(first, sha, size), "Same-size tampering not detected");
            File.WriteAllBytes(source, bytes);
            Check(feed.FetchBoost(first, tag, sha, size, none, null) == dest &&
                  File.ReadAllBytes(dest).SequenceEqual(bytes), "Wrong bytes after cache repair");
            File.WriteAllBytes(Path.Combine(release, second), bytes);
            Check(feed.FetchBoost(second, tag, sha, size, none, null) == feed.BoostPath(second, sha) &&
                  feed.BoostCached(second, sha, size), "Second allowed download");
            Clean();
        }
    }
}
