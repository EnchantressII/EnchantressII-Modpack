using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        DesktopOptions desktop = new DesktopOptions();
        string desktopHome;
        CheckBox alerts, startTray;
        [Flags]
        enum Option { None = 0, Alerts = 1, Tray = 2, Automatic = 4, CompleteOptIn = 8 }
        HashSet<string> unrecognizedAtOptIn;
        Option pendingOptions;
        TaskCompletionSource<bool> savingOptions;
        bool changingOptions => savingOptions != null || pendingOptions != Option.None || migratingOptions;
        bool migratingOptions;
#if ISOLATED_TESTS
        internal Func<Task> BeforeDesktopWrite;
#endif

        void InitDesktop(string home)
        {
            desktopHome = home;
            alerts = Find<CheckBox>("UpdateAlerts");
            startTray = Find<CheckBox>("StartTray");
            try { desktop = DesktopOptions.Read(home); }
            catch (Exception ex) { notice = "Проверьте фоновые настройки. " + ex.Message; }
            alerts.IsChecked = desktop.notify;
            startTray.IsChecked = desktop.tray;
            alerts.Click += (s,e) => SaveOptions(Option.Alerts);
            startTray.Click += (s,e) => SaveOptions(Option.Tray);
            automatic.Click += (s,e) => SaveOptions(Option.Automatic);
        }

        // Keep the requested values on screen while the scheduler is busy. A later
        // click on the same option supersedes any queued write, not the in-flight one.
        async void SaveOptions(Option change = Option.None)
        {
            if (disposed) return;
            pendingOptions |= change;
            if (initializing || savingOptions != null || pendingOptions == Option.None) return;
            var completion = savingOptions = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var error = Text("OptionsError");
            error.Visibility = Visibility.Collapsed;
            try
            {
                Update();
                while (pendingOptions != Option.None)
                {
                    var write = pendingOptions & (Option.Alerts | Option.Tray);
                    if (write == Option.None) write = (pendingOptions & Option.Automatic) != 0 ? Option.Automatic : Option.CompleteOptIn;
                    pendingOptions &= ~write;
                    try
                    {
                        if (write == Option.Automatic)
                        {
                            bool enable = automatic.IsChecked == true;
                            if (enable != (autoRoot != null)) await ChangeAutomatic(enable);
                        }
                        else if (write == Option.CompleteOptIn)
                        {
                            var ids = unrecognizedAtOptIn;
                            if (ids == null || !Watching || clientRoot == null) continue;
                            var additions = available.Values.Where(i => ids.Contains(i.id)).ToArray();
                            if (additions.Length == 0) continue;
                            var root = clientRoot;
                            await Task.Run(() => updater.Record(root, additions, completingOptIn: true));
                            ids.ExceptWith(additions.Select(i => i.id));
                            profileTime = updater.Modified;
                        }
                        else await ChangeDesktop(write);
                    }
                    catch (Exception ex)
                    {
                        try { desktop = DesktopOptions.Read(desktopHome); } catch (Exception) { }
                        try { autoRoot = updater.Root; } catch (Exception) { }
                        error.Text = "Не удалось сохранить настройку. Повторите попытку.";
                        error.ToolTip = ex.Message;
                        error.Visibility = Visibility.Visible;
                    }
                }
            }
            finally
            {
                alerts.IsChecked = desktop.notify;
                startTray.IsChecked = desktop.tray;
                automatic.IsChecked = autoRoot != null;
                savingOptions = null;
                completion.SetResult(true);
                if (exitRequested) window.Close();
                else if (!disposed) { SyncTray(); Update(); }
            }
        }

        void CompleteOptIn()
        {
            if (unrecognizedAtOptIn?.Count > 0 && Watching && available.Keys.Any(unrecognizedAtOptIn.Contains))
                SaveOptions(Option.CompleteOptIn);
        }

        async Task ChangeDesktop(Option write)
        {
            var options = DesktopOptions.Read(desktopHome);
            if ((write & Option.Alerts) != 0)
            {
                options.notify = alerts.IsChecked == true;
                options.offered = true;
                options.promptLater = false;
            }
            if ((write & Option.Tray) != 0) options.tray = startTray.IsChecked == true;
#if ISOLATED_TESTS
            if (BeforeDesktopWrite != null) await BeforeDesktopWrite();
#endif
            if (demo) options.Apply(desktopHome, catalog.InstallerTag, true);
            else await Task.Run(() => options.Apply(desktopHome, catalog.InstallerTag, false));
            desktop = options;
            DesktopOptions.Watch(desktopHome, autoRoot ?? clientRoot, desktop.tray);
            if (desktop.tray) RefreshTray();
        }

        void OfferNotifications(bool deferred)
        {
            // Never interrupt a deferred installation with a modal prompt.
            if (demo || desktop.offered || desktop.notify) return;
            try
            {
                desktop = DesktopOptions.Read(desktopHome);
                if (desktop.offered || desktop.notify) return;
                desktop.promptLater = deferred;
                desktop.offered = !deferred;
                desktop.Save(desktopHome);
                if (deferred) return;
                if (MessageBox.Show(window, "Сообщать о новых модах и обновлениях?\n\n" +
                    "Windows проверит каталог через 2 минуты после входа и далее каждые 2 часа. " +
                    "Автоматическая установка и автозапуск включаются отдельно.",
                    "Уведомления EnchantressII", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) == MessageBoxResult.Yes)
                {
                    alerts.IsChecked = true;
                    SaveOptions(Option.Alerts);
                }
            }
            catch (Exception) { notice = "Уведомления можно настроить в разделе «Обновления»."; }
        }

        void RefreshTray(int installedCount = 0)
        {
            if (!desktop.tray || (autoRoot != null && !Watching)) return;
            try
            {
                var updates = available.Values.Count(HasUpdate);
                int added = recent.Count(id => !installed.ContainsKey(id));
                string summary = installerTag != null ? "Доступен установщик " + installerTag.Substring(1) :
                    updates > 0 ? "Обновлений модов — " + updates : added > 0 ? "Новинок — " + added : null;
                if (summary != null) BackgroundCheck.SetTray(desktopHome, "available", summary);
                else if (installedCount > 0) BackgroundCheck.SetTray(desktopHome, "installed", "Обновлено пакетов — " + installedCount);
                else if (checkedFeed) BackgroundCheck.SetTray(desktopHome, "idle", "Все пакеты актуальны");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal void OpenUpdates() => tabs[Updates].IsChecked = true;
    }
}
