using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        string installerTag;
        bool updatingProgram;
        bool CanUpdateProgram => installerTag != null && !disposed && !waiting && !checking &&
            !changingOptions && !applying && !ExplicitSelection;

        void ShowInstallerUpdate()
        {
            bool show = page == Updates && installerTag != null;
            Find<Border>("InstallerBanner").Visibility = Show(show);
            if (!show) return;
            Text("InstallerVersion").Text = catalog.InstallerTag.Substring(1) + "   →";
            Text("InstallerLatest").Text = installerTag.Substring(1);
            var button = Find<Button>("UpdateInstaller");
            button.IsEnabled = CanUpdateProgram;
            button.ToolTip = !ExplicitSelection ? null : "Сначала установите выбранные моды или сбросьте выбор.";
        }

        async void UpdateProgram()
        {
            if (!CanUpdateProgram || demo) return;
            var tag = installerTag;
            var destination = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                Feed.InstallerName(tag));
            string question = "Скачать с GitHub и открыть установщик " + tag.Substring(1) +
                "?\n\n" + destination + "\n\nТекущая версия закроется. Её файл останется на месте.";
            if (MessageBox.Show(window, question, "Обновление установщика", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes ||
                !CanUpdateProgram || tag != installerTag) return;
            bool opened = false;
            applying = updatingProgram = true;
            Update();
            try
            {
                string checksum = null;
                var source = await Task.Run(() => feed.FetchInstaller(tag, Path.Combine(AutoUpdate.Home, "installer"),
                    lifetime.Token, out checksum));
                // Let the new executable migrate only the final, confirmed settings.
                while (savingOptions != null) await savingOptions.Task;
                lifetime.Token.ThrowIfCancellationRequested();
                window.IsEnabled = false;
                await Task.Run(() => {
                    lifetime.Token.ThrowIfCancellationRequested();
                    Feed.OpenInstallerCopy(source, destination, tag, checksum, path => {
                        lifetime.Token.ThrowIfCancellationRequested();
                        using (var process = Process.Start(new ProcessStartInfo(path) {
                            UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)
                        }))
                            if (process == null) throw new IOException("Откройте новую версию вручную.");
                    });
                });
                opened = true;
            }
            catch (Exception ex) { notice = "Не удалось обновить установщик. " + ex.Message; }
            finally
            {
                applying = updatingProgram = false;
                window.IsEnabled = true;
                if (opened || exitRequested) RequestExit();
                else { Update(); Error(notice); }
            }
        }
    }
}
