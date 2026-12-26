// Read-only member of the modpack. No DRS mutation functions or disk writes.
// Public structures and function IDs: https://github.com/NVIDIA/nvapi
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Pack {
    internal static class FrameLimitCheck {
        internal const string GameProfile = "World of Tanks";
        internal const string SnapshotVersion = "EnchantressII.FrameLimit.1";
        internal const uint FpsId = 0x10835002; // FRL_FPS_ID
        internal const int SettingSize = 12320, ValueOffset = 8220;
        internal const int MaxFps = 1023;
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        internal static int Read(string fullPath) {
            try { return Inspect(ValidateClient(fullPath)).Fps; }
            catch(Exception) { return -1; }
        }

        internal static bool CanRestore(string fullPath) {
            try {
                string path = ValidateClient(fullPath);
                if(!File.Exists(SnapshotPath)) return false;
                State current = Inspect(path);
                return current.Local && current.Fps == 0 && Previous(path, current.Apps) > 0;
            } catch(Exception) { return false; }
        }

        internal static void Plain(string path) {
            for(string p = path; !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
                if((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Ссылки в пути не поддерживаются.");
        }

        internal static string ValidateClient(string path) {
            if(String.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' ||
               path[2] != '\\' || path.IndexOf(':', 2) != -1 || !Names.Equals(Path.GetFullPath(path), path) ||
               !Names.Equals(Path.GetFileName(path), "WorldOfTanks.exe") ||
               !Names.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "win64"))
                throw new InvalidDataException();
            var drive = new DriveInfo(Path.GetPathRoot(path));
            if(drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
                throw new InvalidDataException();
            Plain(path);
            // Read only the DOS header and the AMD64 PE signature. Never load the client.
            using(var file = File.OpenRead(path))
            using(var binary = new BinaryReader(file)) {
                if(file.Length < 96 || binary.ReadUInt16() != 0x5A4D) throw new InvalidDataException();
                file.Position = 60;
                int offset = binary.ReadInt32();
                if(offset < 64 || offset > file.Length - 26) throw new InvalidDataException();
                file.Position = offset;
                if(binary.ReadUInt32() != 0x4550 || binary.ReadUInt16() != 0x8664) throw new InvalidDataException();
                file.Position = offset + 22;
                if((binary.ReadUInt16() & 0x2002) != 2 || binary.ReadUInt16() != 0x20B)
                    throw new InvalidDataException();
            }
            string version = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)), "version.xml");
            Plain(version);
            var xml = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
                                                   MaxCharactersInDocument = 131072 };
            using(var src = File.OpenRead(version))
            using(var reader = XmlReader.Create(src, settings)) xml.Load(reader);
            var realms = xml.SelectNodes("/version.xml/meta/realm");
            if(realms.Count != 1 || realms[0].SelectSingleNode("*") != null ||
               !Names.Equals(realms[0].InnerText.Trim(), "EU")) throw new InvalidDataException();
            var versions = xml.SelectNodes("/version.xml/version");
            if(versions.Count != 1 || versions[0].SelectSingleNode("*") != null ||
               !Regex.IsMatch(versions[0].InnerText.Trim(), @"\A(?:v\.)?[0-9]+(?:\.[0-9]+){3}(?:[ \t]+#[0-9]+)?\z"))
                throw new InvalidDataException();
            return path;
        }

        internal static string SnapshotPath {
            get {
                var app = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if(String.IsNullOrEmpty(app) || app.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException();
                return Path.Combine(app, "EnchantressII", "FrameLimit", "WoTEU.v1.dat");
            }
        }

        // Tiny, user-bound record. Only the standalone utility can create or remove it.
        internal static int ParsePrevious(string text, string target, int apps) {
            string[] parts = text.Split('\n');
            int fps;
            if(parts.Length != 5 || parts[0] != SnapshotVersion || !Names.Equals(parts[1], target) ||
               parts[2] != GameProfile || parts[3] != apps.ToString(CultureInfo.InvariantCulture) ||
               !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out fps) ||
               fps <= 0 || fps > MaxFps) throw new InvalidDataException();
            return fps;
        }

        internal static int Previous(string target, int apps) {
            string file = SnapshotPath;
            Plain(file);
            using(var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if(stream.Length <= 0 || stream.Length > 16384) throw new InvalidDataException();
                byte[] blob = new BinaryReader(stream).ReadBytes((int)stream.Length);
                var plain = ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
                return ParsePrevious(new UTF8Encoding(false, true).GetString(plain), target, apps);
            }
        }

        internal sealed class State {
            internal readonly int Fps, Apps;
            internal readonly bool Local;
            internal State(int fps, bool local, int apps) { Fps = fps; Local = local; Apps = apps; }
        }

        // A missing value means the default (off). A default or inherited zero is
        // never accepted as proof that the utility's own explicit override remains.
        internal static State Decode(int status, byte[] setting, int apps) {
            if(status == -160) return new State(0, false, apps); // NVAPI_SETTING_NOT_FOUND
            Check(status);
            if(BitConverter.ToUInt32(setting, 4100) != FpsId || BitConverter.ToInt32(setting, 4104) != 0)
                throw new InvalidDataException();
            int origin = BitConverter.ToInt32(setting, 4108);
            int predefined = BitConverter.ToInt32(setting, 4112);
            int value = BitConverter.ToInt32(setting, ValueOffset);
            if(value < 0 || value > MaxFps || origin < 0 || origin > 3) throw new InvalidDataException();
            if(origin == 0 && predefined == 0) return new State(value, true, apps);
            if(value == 0) return new State(0, false, apps);
            return new State(origin == 1 || origin == 2 ? -2 : -1, false, apps);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr lib, string name);
        [DllImport("kernel32.dll")]
        static extern bool FreeLibrary(IntPtr lib);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Query(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Api();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Create(out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Single(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Global(IntPtr h, out IntPtr profile);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate int Find(IntPtr h, [MarshalAs(UnmanagedType.LPWStr)] string path, out IntPtr profile,
                          [In, Out] byte[] application);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int ProfileInfo(IntPtr h, IntPtr profile, [In, Out] byte[] info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Get(IntPtr h, IntPtr profile, uint id, [In, Out] byte[] setting);

        static T Function<T>(IntPtr p) where T:class {
            if(p == IntPtr.Zero) throw new EntryPointNotFoundException();
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        static void Check(int result) {
            if(result != 0) throw new InvalidOperationException("NVAPI " + result);
        }

        static byte[] Block(int length, int version) {
            byte[] data = new byte[length];
            BitConverter.GetBytes(length | (version << 16)).CopyTo(data, 0);
            return data;
        }

        static string Text(byte[] data, int index) {
            string text = Encoding.Unicode.GetString(data, index, 4096);
            int end = text.IndexOf('\0');
            if(end < 0) throw new InvalidDataException();
            return text.Substring(0, end);
        }

        internal static State Inspect(string path) {
            using(var drs = new Reader(path)) return drs.Current();
        }

        internal sealed class Reader : IDisposable {
            IntPtr library;
            internal readonly IntPtr Handle, Profile;
            readonly IntPtr global;
            readonly Single destroy;
            readonly Api unload;
            readonly Get get;
            readonly int apps;
            bool initialized;

            internal Reader(string path) {
                if(IntPtr.Size != 8) throw new PlatformNotSupportedException();
                library = LoadLibraryEx("nvapi64.dll", IntPtr.Zero, 0x800); // SYSTEM32 only
                if(library == IntPtr.Zero) throw new DllNotFoundException();
                try {
                    var q = Function<Query>(GetProcAddress(library, "nvapi_QueryInterface"));
                    unload = Function<Api>(q(0xD22BDD7E));
                    destroy = Function<Single>(q(0xDAD9CFF8));
                    get = Function<Get>(q(0x73BF8338));
                    Check(Function<Api>(q(0x0150E828))());
                    initialized = true;
                    Check(Function<Create>(q(0x0694D52E))(out Handle));
                    Check(Function<Single>(q(0x375DBD6B))(Handle));
                    byte[] application = Block(20492, 4); // NVDRS_APPLICATION_V4
                    Check(Function<Find>(q(0xEEE566B2))(Handle, path, out Profile, application));
                    IntPtr baseProfile;
                    Check(Function<Global>(q(0x617BFF9F))(Handle, out global));
                    Check(Function<Global>(q(0xDA8466A0))(Handle, out baseProfile));
                    byte[] info = Block(4116, 1); // NVDRS_PROFILE_V1
                    Check(Function<ProfileInfo>(q(0x61CD6FD6))(Handle, Profile, info));
                    apps = BitConverter.ToInt32(info, 4108);
                    if(Profile == IntPtr.Zero || Profile == global || Profile == baseProfile || apps < 1 ||
                       !Names.Equals(Text(info, 4), GameProfile) ||
                       !Names.Equals(Path.GetFileName(Text(application, 8)), "WorldOfTanks.exe"))
                        throw new InvalidDataException();
                } catch { Dispose(); throw; }
            }

            internal State Current() {
                byte[] setting = Block(SettingSize, 1); // NVDRS_SETTING_V1
                int result = get(Handle, Profile, FpsId, setting);
                if(result != -160) return Decode(result, setting, apps);
                // Some drivers omit a profile-specific entry. A positive value found
                // only in the current global profile never authorizes a local edit.
                setting = Block(SettingSize, 1);
                State inherited = Decode(get(Handle, global, FpsId, setting), setting, apps);
                return new State(inherited.Fps == 0 ? 0 : -2, false, apps);
            }

            public void Dispose() {
                if(library == IntPtr.Zero) return;
                try { if(Handle != IntPtr.Zero) destroy(Handle); }
                finally {
                    try { if(initialized) unload(); }
                    finally { FreeLibrary(library); library = IntPtr.Zero; }
                }
            }
        }
    }
}
