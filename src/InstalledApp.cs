using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Pack
{
    // The standalone uninstaller is installed per user on an interactive launch only.
    internal static class InstalledApp
    {
        internal const string Title = "Wot Modpack by EnchantressII";
        internal const string Tool = "EnchantressII_Uninstall.exe";
#if ISOLATED_TESTS
        internal static readonly string Key = @"Software\EnchantressII-Test-" + Guid.NewGuid().ToString("N");
#else
        internal const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EnchantressII.Modpack";
#endif
        internal static string Target(string home) => Path.Combine(home, Tool);
        static bool Same(string a, string b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static string Quoted(string path) => "\"" + path + "\"";

        internal static void CheckHome(string home)
        {
#if ISOLATED_TESTS
            if (Same(home,AutoUpdate.Home) || !Path.GetFullPath(home).StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Not a temporary profile.");
#else
            if (!Same(home,AutoUpdate.Home)) throw new InvalidOperationException("Неизвестная папка модпака.");
#endif
            for (var dir=new DirectoryInfo(home);dir!=null;dir=dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Папка модпака содержит ссылку.");
        }

        static bool Own(RegistryKey key,string home) => key != null &&
            Same(key.GetValue("InstallLocation") as string,home) &&
            Same(key.GetValue("UninstallString") as string,Quoted(Target(home))) &&
            key.GetValue("DisplayName") as string == Title;

        internal static string Source(string home)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return Own(key,home) ? key.GetValue("InstallSource") as string : null;
        }

        internal static bool IsTool(string path)
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0) return false;
            var info=FileVersionInfo.GetVersionInfo(path);
            return info.OriginalFilename==Tool && info.ProductName=="EnchantressII Uninstaller";
        }

        internal static void Register(string home)
        {
            CheckHome(home);
            var app=Assembly.GetExecutingAssembly();
            var folder=Path.GetDirectoryName(app.Location);
            if (folder.StartsWith(home + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return;
            var version=app.GetName().Version;
            using (var prior=Registry.CurrentUser.OpenSubKey(Key))
            {
                if (prior!=null && (!Own(prior,home) ||
                    (Version.TryParse(prior.GetValue("DisplayVersion") as string,out var old) && old>version))) return;
            }
            Directory.CreateDirectory(home);
            var path=Target(home);
            using var source=app.GetManifestResourceStream(Tool) ?? throw new InvalidDataException(Tool);
            using var sha=SHA256.Create();
            byte[] expected=sha.ComputeHash(source);
            bool replace=File.Exists(path);
            bool write=true;
            if (replace)
            {
                if (!IsTool(path)) throw new IOException("Неизвестный файл на месте деинсталлятора.");
                using var input=File.OpenRead(path);
                write=!sha.ComputeHash(input).SequenceEqual(expected);
            }
            if (write)
            {
                string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
                try
                {
                    source.Position=0;
                    using (var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        source.CopyTo(output);
                    if (replace) File.Replace(temp,path,null);
                    else File.Move(temp,path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            using var locked=File.OpenRead(path);
            if (!sha.ComputeHash(locked).SequenceEqual(expected) || !IsTool(path))
                throw new InvalidDataException("Проверка деинсталлятора не пройдена.");
            using var key=Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue("DisplayName",Title);
            key.SetValue("Publisher","EnchantressII");
            key.SetValue("DisplayVersion",version.ToString(3));
            key.SetValue("InstallLocation",home);
            key.SetValue("InstallSource",folder);
            key.SetValue("DisplayIcon",Quoted(path)+",0");
            key.SetValue("UninstallString",Quoted(path));
            key.SetValue("NoModify",1,RegistryValueKind.DWord);
            key.SetValue("NoRepair",1,RegistryValueKind.DWord);
        }

        internal static void Unregister(string home)
        {
            CheckHome(home);
            using (var key=Registry.CurrentUser.OpenSubKey(Key))
                if (!Own(key,home)) return;
            Registry.CurrentUser.DeleteSubKey(Key,false);
        }
    }
}
