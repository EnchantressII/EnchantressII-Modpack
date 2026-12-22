using System;
using System.IO;
using System.Web.Script.Serialization;

namespace Pack
{
    // These options never grant permission to install packages. Only auto.json does that.
    internal sealed class DesktopOptions
    {
        public bool notify, tray, offered, promptLater;
        public string skipSettingsFor;
        [ScriptIgnore] public bool Enabled => notify || tray;
        static string Settings(string folder) => Path.Combine(folder, "desktop.json");

        internal static DesktopOptions Read(string folder)
        {
            string path = Settings(folder);
            if (!File.Exists(path)) return new DesktopOptions();
            if (new FileInfo(path).Length > 4096) throw new InvalidDataException("Проверьте настройки уведомлений.");
            return new JavaScriptSerializer().Deserialize<DesktopOptions>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Проверьте настройки уведомлений.");
        }

        internal static void Write(string file, string text)
        {
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(temp, text);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Save(string folder)
        {
            Directory.CreateDirectory(folder);
            Write(Settings(folder), new JavaScriptSerializer().Serialize(this));
        }

        internal void Apply(string folder, string tag, bool demo)
        {
            var old = Read(folder);
            bool automatic = File.Exists(Path.Combine(folder, "auto.json"));
            Save(folder);
            if (demo) return;
            try { UpdateTask.Configure(folder, tag, this, automatic); }
            catch
            {
                old.Save(folder);
                try { UpdateTask.Configure(folder, tag, old, automatic); }
                catch (Exception) { /* Report the initial registration failure. */ }
                throw;
            }
        }

        internal static void Watch(string home, string root, bool tray)
        {
            var path = Path.Combine(home, "watch-client.txt");
            if (!tray || root == null) File.Delete(path);
            else if (!File.Exists(path) || File.ReadAllText(path) != root) Write(path, root);
        }

        internal static string FindClient(string home)
        {
            var saved = Path.Combine(home, "client.txt");
            if (File.Exists(saved))
            {
                if (new FileInfo(saved).Length > 4096) return null;
                var root = File.ReadAllText(saved).Trim();
                if (root.Length >= 3 && root[1] == ':' && root[2] == '\\' && char.IsLetter(root[0]) &&
                    Directory.Exists(root)) return root;
                return null;
            }
            var standard = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Games", "World_of_Tanks_EU");
            return File.Exists(Path.Combine(standard, "win64", "WorldOfTanks.exe")) &&
                   File.Exists(Path.Combine(standard, "version.xml")) ? standard : null;
        }
    }
}
