using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace Pack
{
    // Install only on explicit opt-in. Windows handles both buttons even after
    // the short-lived check has exited. No executable ever receives a URI.
    internal static class UpdateNotice
    {
        const string Title = "Wot Modpack by EnchantressII";
        const string Classes = @"Software\Classes\";
        const string Owner = "EnchantressII.NoticeHome";
        const string Command = @"shell\open\command";
        const string Tag = "modpack";
        const string Group = "updates";
#if ISOLATED_TESTS
        // Never allow an automated test to use a real registration or profile.
        static readonly string Id = Guid.NewGuid().ToString("N");
        internal static readonly string Home = Path.Combine(Path.GetTempPath(), "ModpackToast-" + Id);
        internal static readonly string AppId = "EnchantressII.Modpack.Test." + Id;
        static readonly string Scheme = "enchantressii-test-" + Id;
        static readonly string Activator = Guid.NewGuid().ToString("B");
#else
        static readonly string Home = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "EnchantressII", "Modpack");
        const string AppId = "EnchantressII.Modpack";
        const string Scheme = "enchantressii-modpack";
        // A stub CLSID keeps the notification in Action Center. All activations
        // use protocol handlers, so no COM server or Start menu link is needed.
        const string Activator = "{e8cd03ee-9941-4028-ab5f-39889a17b2a4}";
#endif
        internal static readonly string Open = Scheme + "-updates";
        internal static readonly string Later = Scheme + "-later";
        internal static readonly string Application = @"AppUserModelId\" + AppId;
        static readonly string[] Keys = { Open, Later, Application };
        static readonly string Icon = Path.Combine(Home, "notice-logo.png");

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

        static void RefreshShell() => SHChangeNotify(0x08000000, 0x2000, IntPtr.Zero, IntPtr.Zero);
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static bool Ours(RegistryKey key, string name)
        {
            if (!Same(key?.GetValue(Owner) as string, Home)) return false;
            if (name == Application) return Same(key.GetValue("CustomActivator") as string, Activator);
            using var command = key.OpenSubKey(Command);
            return Same(command?.GetValue("") as string, Action(key.GetValue("Worker") as string, name));
        }

        static bool ValidWorker(string worker) =>
            !string.IsNullOrEmpty(worker) && worker.IndexOfAny(new[] { '%', '"' }) < 0 &&
            worker.StartsWith(Home + @"\", StringComparison.OrdinalIgnoreCase) &&
            Same(Path.GetFullPath(worker), worker) && worker.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(worker);

        static string Action(string worker, string key) =>
            "\"" + worker + "\" " + (key == Open ? "--updates" : "--remind-later");

        static bool Registered()
        {
            using var app = Registry.CurrentUser.OpenSubKey(Classes + Application);
            if (!Ours(app, Application)) return false;
            string worker = app.GetValue("Worker") as string;
            if (!ValidWorker(worker)) return false;
            foreach (var name in new[] { Open, Later })
            {
                using var protocol = Registry.CurrentUser.OpenSubKey(Classes + name);
                if (!Ours(protocol, name) || (string)protocol.GetValue("URL Protocol") != "" ||
                    !Same(protocol.GetValue("Worker") as string, worker)) return false;
            }
            return true;
        }

        public static void Install(string home, string worker)
        {
            if (!Same(Home, home) || !ValidWorker(worker))
                throw new InvalidOperationException("Проверьте папку установщика для уведомлений.");
            // Preflight all three keys, including machine-wide associations.
            foreach (var name in Keys)
            {
                using var local = Registry.CurrentUser.OpenSubKey(Classes + name);
                using var merged = Registry.ClassesRoot.OpenSubKey(name);
                if ((local != null || merged != null) && !Ours(local, name))
                    throw new InvalidOperationException("Регистрация уведомлений уже занята другим приложением.");
            }
            try
            {
                foreach (var name in Keys)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(Classes + name);
                    key.SetValue(Owner, Home);
                    key.SetValue("Worker", worker);
                    if (name == Application)
                    {
                        key.SetValue("DisplayName", Title);
                        key.SetValue("CustomActivator", Activator);
                        if (!File.Exists(Icon))
                        {
                            using var logo = Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png");
                            if (logo != null)
                            {
                                using var output = File.Open(Icon, FileMode.CreateNew, FileAccess.Write);
                                logo.CopyTo(output);
                                key.SetValue("IconUri", Icon);
                            }
                        }
                    }
                    else
                    {
                        key.SetValue("", "URL:" + Title);
                        key.SetValue("URL Protocol", "");
                        // Deliberately omit %1, %* and any other data from the caller.
                        using var command = key.CreateSubKey(Command);
                        command.SetValue("", Action(worker, name));
                    }
                }
                RefreshShell();
            }
            catch { Remove(home); throw; }
        }

        public static void Remove(string home)
        {
            if (!Same(Home, home)) return;
            bool changed = false;
            foreach (var name in Keys)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Classes + name))
                {
                    if (!Ours(key, name)) continue;
                    if (name == Application)
                    {
                        try { Clear(); }
                        catch (Exception) { /* Notification service may be unavailable. */ }
                        if (Same(key.GetValue("IconUri") as string, Icon)) File.Delete(Icon);
                    }
                }
                Registry.CurrentUser.DeleteSubKeyTree(Classes + name, false);
                changed = true;
            }
            if (changed) RefreshShell();
        }

        internal static string Content(string message)
        {
            // The first text element is a short heading. Windows allows up
            // to three lines of detail in the body below it.
            var lines = message.Replace("\r\n", "\n").Split(new[] { '\n' }, 2);
            string body = lines.Length == 1 ? "" : "<text>" + SecurityElement.Escape(lines[1]) + "</text>";
            return "<toast activationType=\"protocol\" launch=\"" + Open + "://run\">" +
                "<visual><binding template=\"ToastGeneric\"><text>" + SecurityElement.Escape(lines[0]) +
                "</text>" + body + "</binding></visual><actions>" +
                "<action content=\"Открыть\" activationType=\"protocol\" arguments=\"" + Open + "://run\"/>" +
                "<action content=\"Напомнить позже\" activationType=\"protocol\" arguments=\"" + Later + "://run\"/>" +
                "</actions><audio silent=\"true\"/></toast>";
        }

        public static bool Show(string home, string message)
        {
            if (!Same(Home, home) || string.IsNullOrWhiteSpace(message)) return false;
            // Leave the tray indicator and Updates tab available if the OS
            // disables notifications. Do not circumvent policy with a popup.
            try { return Registered() && Send(message); }
            catch (Exception) { return false; }
        }

        // Keep WinRT type resolution inside the try blocks on unsupported systems.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Clear() => ToastNotificationManager.History.Remove(Tag, Group, AppId);

        // A newly registered Win32 app has no notification database entry until
        // its first Show. Only ERROR_NOT_FOUND means "not initialized". Let
        // Windows enforce user and group policy on the single native submission.
        internal static NotificationSetting? Setting(ToastNotifier notifier)
        {
            try { return notifier.Setting; }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool Send(string message)
        {
            var notifier = ToastNotificationManager.CreateToastNotifier(AppId);
            var setting = Setting(notifier);
            if (setting.HasValue && setting != NotificationSetting.Enabled) return false;
            var document = new Windows.Data.Xml.Dom.XmlDocument();
            document.LoadXml(Content(message));
            notifier.Show(new ToastNotification(document) {
                Tag = Tag, Group = Group, ExpirationTime = DateTimeOffset.UtcNow.AddDays(1)
            });
            return setting.HasValue || Setting(notifier) == NotificationSetting.Enabled;
        }
    }
}
