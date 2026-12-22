using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        DesktopOptions desktop = new DesktopOptions();
        string desktopHome;
        CheckBox alerts, startTray;

        void InitDesktop(string home)
        {
            desktopHome = home;
            alerts = Find<CheckBox>("UpdateAlerts");
            startTray = Find<CheckBox>("StartTray");
            try
            {
                desktop = DesktopOptions.Read(home);
                if (!demo)
                {
                    UpdateTask.Migrate(home, catalog.InstallerTag, desktop, autoRoot != null);
                    if (desktop.tray) DesktopOptions.Watch(home, autoRoot ?? clientRoot, true);
                }
            }
            catch (Exception ex) { notice = "Проверьте фоновые настройки. " + ex.Message; }
            alerts.IsChecked = desktop.notify;
            startTray.IsChecked = desktop.tray;
            alerts.Click += (s,e) => ChangeDesktop(true);
            startTray.Click += (s,e) => ChangeDesktop(false);
        }

        void ChangeDesktop(bool notification)
        {
            try
            {
                var options = DesktopOptions.Read(desktopHome);
                if (notification)
                {
                    options.notify = alerts.IsChecked == true;
                    options.offered = true;
                    options.promptLater = false;
                }
                else options.tray = startTray.IsChecked == true;
                options.Apply(desktopHome, catalog.InstallerTag, demo);
                desktop = options;
                DesktopOptions.Watch(desktopHome, autoRoot ?? clientRoot, desktop.tray);
                notice = desktop.Enabled || autoRoot != null ? "Фоновая проверка каждые 2 часа." :
                    "Фоновая проверка выключена.";
                if (desktop.tray) RefreshTray();
            }
            catch (Exception ex) { notice = "Не удалось изменить настройку. " + ex.Message; }
            finally
            {
                alerts.IsChecked = desktop.notify;
                startTray.IsChecked = desktop.tray;
                Update();
            }
        }

        void OfferNotifications(bool deferred)
        {
            // A confirmed deferred installation must still exit without any dialogs.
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
                    "Автоматическая установка и значок в трее включаются отдельно.",
                    "Уведомления EnchantressII", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) == MessageBoxResult.Yes)
                {
                    alerts.IsChecked = true;
                    ChangeDesktop(true);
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
