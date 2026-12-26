// Only pinned names, hashes and lengths. Executables are separate release assets.
namespace Pack
{
    internal static class BoostCatalog
    {
        internal const string Tag = "boost-tools-1.0.0";
        internal sealed class Entry
        {
            internal readonly string File, Hash;
            internal readonly long Bytes;
            internal Entry(string file, string sha, long size)
            {
                File = file; Hash = sha; Bytes = size;
            }
            internal string Caption => File.Replace("_1.0.0.exe","") + "   ·   1.0.0   ·   " +
                ((Bytes+1023)/1024).ToString() + " КБ";
            internal bool IsCached(Feed feed) => feed.BoostCached(File, Hash, Bytes);
        }
        internal static readonly Entry Cpu = new Entry("EnchantressII_BoostFPS_1.0.0.exe", "bfed2f38d44fb0c4a95760b5b8b7d25e4611b31224510cee09a059c0d38c09ec", 29184);
        internal static readonly Entry Gpu = new Entry("EnchantressII_FrameLimit_1.0.0.exe", "92b80552c0ccf4f89e2edaca96fca428a560a3be7cb80a5904140b1c1226718e", 18432);
    }
}
