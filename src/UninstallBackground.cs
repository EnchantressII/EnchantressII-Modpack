using System;
using System.IO;
using System.Security.Principal;
using System.Threading;

namespace Pack
{
    // Called only for a full uninstall, never when removing individual versions.
    internal static class UninstallBackground
    {
#if ISOLATED_TESTS
        internal static Action<string> TestStopTray, TestRemoveNotice;
#endif
        const string Busy = "Идёт фоновая проверка модпака. Дождитесь её завершения и повторите удаление.";
        const string TrayBusy = "Откройте меню значка модпака в трее и выберите «Выход».";
        const string UnknownTask = "Задача в планировщике не соответствует модпаку. Удаление остановлено.";
        const int Absent = -1, Queued = 2, Running = 4;

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static bool CurrentUser(string account)
        {
            if (Same(account, UpdateTask.User)) return true;
            // Task Scheduler can return a local or domain account name instead of its SID.
            if (string.IsNullOrWhiteSpace(account) || account.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
                return false;
            try { return Same(new NTAccount(account).Translate(typeof(SecurityIdentifier)).Value, UpdateTask.User); }
            catch (IdentityNotMappedException) { return false; }
            catch (ArgumentException) { return false; }
        }

        static void CheckPath(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("В папке модпака обнаружена ссылка. Удаление остановлено.");
            }
            // Also support stale registrations whose worker was already removed.
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        internal static bool MatchesWorker(string home, string path, bool tray)
        {
            string workers = Path.Combine(home, "worker");
            if (string.IsNullOrEmpty(path) || !path.StartsWith(workers + @"\", StringComparison.OrdinalIgnoreCase))
                return false;
            string tag = Path.GetFileName(Path.GetDirectoryName(path));
            if (string.IsNullOrEmpty(tag) || tag[0] != 'v' || !Version.TryParse(tag.Substring(1), out var version) ||
                version.Build < 0 || version.Revision >= 0 || tag != "v" + version) return false;
            if (tray && version < new Version(1, 2, 1)) return false;
            bool legacy = tag == "v0.2.0" || tag == "v1.0.0" || tag == "v1.0.1" || tag == "v1.0.2";
            string directory = Path.Combine(workers, tag);
            if (!Same(path, Path.Combine(directory, legacy ? "EnchantressII.exe" : Feed.InstallerName(tag)))) return false;
            CheckPath(workers);
            CheckPath(directory);
            CheckPath(path);
            return true;
        }

        // A missing task is normal on a manual installation or a second uninstall attempt.
        static int State(object root, string home, bool tray)
        {
            string name = tray ? UpdateTask.TrayName : UpdateTask.Name;
            dynamic task;
            try { task = ((dynamic)root).GetTask(name); }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002)) { return Absent; }
            dynamic definition = task.Definition;
            dynamic actions = definition.Actions;
            if ((string)task.Name != name || !CurrentUser((string)definition.Principal.UserId) || (int)actions.Count != 1)
                throw new InvalidOperationException(UnknownTask);
            dynamic action = actions.Item(1);
            if ((int)action.Type != 0 || (string)action.Arguments != (tray ? "--tray" : "--auto-update") ||
                !MatchesWorker(home, (string)action.Path, tray))
                throw new InvalidOperationException(UnknownTask);
            int state = (int)task.State;
            if (state < 1 || state > Running) throw new InvalidOperationException(UnknownTask);
            if (!tray && (state == Queued || state == Running)) throw new InvalidOperationException(Busy);
            return state;
        }

        static FileStream LockBackground(string home)
        {
            if (!Directory.Exists(home)) return null;
            string file = Path.Combine(home, "background.lock");
            CheckPath(file);
            try
            {
                if (File.Exists(file)) return File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096,
                    FileOptions.DeleteOnClose);
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32 || (ex.HResult & 0xffff) == 33)
            {
                throw new InvalidOperationException(Busy, ex);
            }
        }

        internal static void Remove(string home)
        {
#if ISOLATED_TESTS
            if (UpdateTask.TestScheduler == null || !Same(home, Path.GetFullPath(home)) ||
                Same(home.TrimEnd('\\'), AutoUpdate.Home))
                throw new InvalidOperationException("Use an isolated scheduler and profile.");
            object root = UpdateTask.TestScheduler().GetFolder(@"\");
#else
            if (!Same(home, AutoUpdate.Home)) throw new InvalidOperationException("Проверьте папку профиля модпака.");
            object root = UpdateTask.Scheduler().GetFolder(@"\");
#endif
            for (var dir = new DirectoryInfo(home); dir != null; dir = dir.Parent) CheckPath(dir.FullName);
            using var guard = LockBackground(home);
            // Check both registrations before the first change. Never stop an active update.
            bool checkRegistered = State(root, home, false) != Absent;
            int tray = State(root, home, true);
#if ISOLATED_TESTS
            TestStopTray?.Invoke(home);
#else
            ResidentTray.Stop(home);
            if (ResidentTray.IsRunning(home)) throw new InvalidOperationException(TrayBusy);
#endif
            if (tray != Absent)
            {
                tray = State(root, home, true);
                for (int i = 0; i < 30 && (tray == Queued || tray == Running); ++i)
                {
                    Thread.Sleep(50);
                    tray = State(root, home, true);
                }
                if (tray == Queued || tray == Running) throw new InvalidOperationException(TrayBusy);
            }
            if (checkRegistered && State(root, home, false) != Absent) UpdateTask.Delete(root, UpdateTask.Name);
            if (tray != Absent) UpdateTask.Delete(root, UpdateTask.TrayName);
#if ISOLATED_TESTS
            TestRemoveNotice?.Invoke(home);
#else
            UpdateNotice.Remove(home);
#endif
        }
    }
}
