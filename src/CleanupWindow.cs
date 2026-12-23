using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        async void CleanOldPackages()
        {
            if (clientRoot == null || checking || applying || waiting || confirming || changingOptions) return;
            var root = clientRoot;
            var game = clientGame;
            var known = available.Values.Concat(restricted).ToArray();
            confirming = true;
            window.IsEnabled = false;
            notice = "Ищу старые моды…";
            try
            {
                Update();
                var files = await Task.Run(() => Installer.FindOld(root, game, known));
                if (disposed || exitRequested || root != clientRoot || game != clientGame) return;
                notice = "";
                if (files.Length == 0) { notice = "Старые моды не найдены."; return; }
                window.IsEnabled = true;
                var chosen = ConfirmCleanup(files, game);
                if (chosen.Length == 0 || disposed || root != clientRoot || game != clientGame) return;
                window.IsEnabled = false;
                notice = "Удаляю выбранные файлы…";
                Update();
                var count = await Task.Run(() => Installer.DeleteOld(root, game, known, chosen));
                notice = count == chosen.Length ? "Удалено файлов — " + count + " · " + Size(chosen.Sum(f => f.Size))
                    : $"Удалено {count} из {chosen.Length}. Проверьте оставшиеся файлы.";
            }
            catch (Exception ex) {
                notice = ex is InvalidOperationException ? ex.Message : "Не удалось очистить старые моды. Проверьте доступ к папке игры.";
            }
            finally
            {
                confirming = false;
                if (!disposed) { window.IsEnabled = true; Update(); }
            }
        }

        Installer.OldPackage[] ConfirmCleanup(Installer.OldPackage[] files, string game)
        {
            var dialog = new Window {
                Title = "Удалить старые моды", Icon = window.Icon, Owner = window.IsLoaded ? window : null,
                Width = Math.Min(700, SystemParameters.WorkArea.Width - 24),
                Height = Math.Min(520, SystemParameters.WorkArea.Height - 24),
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, Background = Paint("#14151C"), Foreground = Brushes.White,
                FontFamily = window.FontFamily, FontSize = 14, UseLayoutRounding = true
            };
            var box = new DockPanel { Margin = new Thickness(22) };
            dialog.Content = box;
            var top = new StackPanel();
            DockPanel.SetDock(top, Dock.Top);
            box.Children.Add(top);
            top.Children.Add(Label("Старые моды", 22, Brushes.White, true));
            var note = Label("Файлы будут удалены безвозвратно. Папка текущей версии " + game +
                             " и сторонние моды останутся без изменений.", 14, sub);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 6, 0, 12);
            top.Children.Add(note);
            var actions = new DockPanel { Margin = new Thickness(0,16,0,0) };
            DockPanel.SetDock(actions, Dock.Bottom);
            box.Children.Add(actions);
            Button Action(string text) => new Button {
                Content = text, Style = window.TryFindResource(typeof(Button)) as Style,
                Margin = new Thickness(10,0,0,0), Padding = new Thickness(16,9,16,9)
            };
            var delete = Action("Удалить");
            delete.Background = Paint("#902F47");
            delete.Foreground = Brushes.White;
            delete.BorderBrush = Paint("#ED718B");
            var cancel = Action("Отмена");
            cancel.IsCancel = cancel.IsDefault = true;
            foreach (var b in new[] { delete, cancel }) { DockPanel.SetDock(b, Dock.Right); actions.Children.Add(b); }
            var total = Label("", 14, mint, true);
            total.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(total);
            var list = new StackPanel();
            var scroll = new ScrollViewer {
                Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Paint("#0D0E16"),
                Padding = new Thickness(12,6,12,8), Margin = new Thickness(0,10,0,0)
            };
            if (window.TryFindResource(typeof(ScrollBar)) is Style bar) scroll.Resources[typeof(ScrollBar)] = bar;
            box.Children.Add(scroll);
            CheckBox Group(bool backup, string title)
            {
                var entries = files.Where(f => f.Backup == backup).ToArray();
                var check = new CheckBox {
                    Content = title + "  ·  " + entries.Length + "  ·  " + Size(entries.Sum(f => f.Size)),
                    Style = window.TryFindResource(typeof(CheckBox)) as Style, Foreground = Brushes.White,
                    IsChecked = !backup && entries.Length > 0, Visibility = Show(entries.Length > 0),
                    Margin = new Thickness(0,3,0,5), Padding = new Thickness(8,0,0,0)
                };
                top.Children.Add(check);
                return check;
            }
            var patches = Group(false, "Предыдущие версии игры");
            var backups = Group(true, "Резервные копии установщика");
            Installer.OldPackage[] Selected() => files.Where(f => (f.Backup ? backups : patches).IsChecked == true).ToArray();
            void Refresh()
            {
                var rows = Selected();
                delete.IsEnabled = rows.Length > 0;
                total.Text = "Файлов — " + rows.Length + "  ·  " + Size(rows.Sum(f => f.Size));
                list.Children.Clear();
                if (rows.Length == 0) list.Children.Add(Label("Выберите, какие файлы удалить.", 14, sub));
                foreach (var f in rows)
                {
                    var line = Label(f.Relative, 13, Paint("#D6D6E4"));
                    line.Margin = new Thickness(0,3,0,3);
                    line.ToolTip = f.File + " · " + Size(f.Size);
                    list.Children.Add(line);
                }
                scroll.ScrollToTop();
            }
            backups.Click += (s,e) => Refresh();
            patches.Click += (s,e) => Refresh();
            delete.Click += (s,e) => dialog.DialogResult = true;
            Refresh();
#if ISOLATED_TESTS
            if (TestCleanup != null) return TestCleanup(dialog, patches, backups, delete) ? Selected() : Array.Empty<Installer.OldPackage>();
#endif
            return dialog.ShowDialog() == true ? Selected() : Array.Empty<Installer.OldPackage>();
        }
#if ISOLATED_TESTS
        internal static Func<Window, CheckBox, CheckBox, Button, bool> TestCleanup;
#endif
    }
}
