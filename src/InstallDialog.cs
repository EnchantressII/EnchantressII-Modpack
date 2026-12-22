using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Pack
{
    internal enum InstallChoice { Cancel, Now, AfterExit }

    internal static class InstallDialog
    {
#if ISOLATED_TESTS
        internal static Action<Window> TestDialog;
#endif
        internal const string DeleteWarning = "После проверки обновления старые версии будут удалены. Откат к ним будет недоступен.";
        internal static InstallChoice Ask(Window owner, int count, string target, string warnings, bool locked = false, bool deleteOld = false)
        {
            Brush Paint(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            var choice = InstallChoice.Cancel;
            var area = SystemParameters.WorkArea;
            var dialog = new Window {
                Owner = owner.IsLoaded ? owner : null, Icon = owner.Icon, ShowInTaskbar = false,
                Title = "Установка • Enchantress II", ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Width = Math.Min(608, area.Width - 24), SizeToContent = SizeToContent.Height,
                MaxHeight = Math.Min(520, area.Height - 16), UseLayoutRounding = true,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 14,
                Background = Paint("#14151C"), Foreground = Paint("#E9EAF1")
            };
            TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
            if (owner.TryFindResource(typeof(ScrollBar)) is Style scrollStyle)
                dialog.Resources[typeof(ScrollBar)] = scrollStyle;

            var layout = new DockPanel();
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var footer = new Border {
                Background = Paint("#101118"), BorderBrush = Paint("#30323D"), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(8, 8, 18, 14), Child = actions
            };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            Button Action(string label, InstallChoice answer)
            {
                bool primary = answer == InstallChoice.AfterExit;
                var button = new Button {
                    Content = label, Style = owner.TryFindResource(typeof(Button)) as Style,
                    IsDefault = primary, IsCancel = answer == InstallChoice.Cancel,
                    IsEnabled = !locked || answer != InstallChoice.Now,
                    Margin = new Thickness(8, 6, 0, 0), Padding = new Thickness(13, 10, 13, 10)
                };
                if (primary)
                {
                    button.Tag = "Primary";
                    button.Background = Paint("#6B4DFF");
                    button.BorderBrush = Paint("#9A83FF");
                    button.Foreground = Brushes.White;
                }
                button.Click += (s, e) => {
                    if (!button.IsEnabled) return;
                    choice = answer;
                    if (dialog.IsVisible) dialog.DialogResult = answer != InstallChoice.Cancel;
                };
                actions.Children.Add(button);
                return button;
            }
            Action("Отмена", InstallChoice.Cancel);
            Action("Установить сейчас", InstallChoice.Now);
            var after = Action("После закрытия игры", InstallChoice.AfterExit);

            var body = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            void Line(string text, string color, double space, double size = 14, bool bold = false)
            {
                body.Children.Add(new TextBlock {
                    Text = text, Foreground = Paint(color), FontSize = size, TextWrapping = TextWrapping.Wrap,
                    FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, space, 0, 0)
                });
            }
            Line("World of Tanks открыт", "#F4F4FA", 0, 22, true);
            Line("Выбрано пакетов — " + count, "#B4A3FF", 12, 14, true);
            Line(target, "#A5A9BE", 3);
            Line(locked
                ? "Игра могла занять файлы модов. Дождитесь её закрытия или отмените установку."
                : "Установленные сейчас моды заработают после перезапуска игры.",
                locked ? "#FFBE78" : "#E9EAF1", 15);
            Line("Установщик дождётся выхода из игры в трее, установит моды и закроется.", "#E9EAF1", 8);
            if (deleteOld) Line(DeleteWarning, "#FF7884", 14, 14, true);
            if (!string.IsNullOrWhiteSpace(warnings)) Line(warnings.Trim(), "#FFBE78", 14);
            layout.Children.Add(new ScrollViewer {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            dialog.Content = layout;
            dialog.ContentRendered += (s, e) => after.Focus();
#if ISOLATED_TESTS
            if (TestDialog != null)
            {
                TestDialog(dialog);
                return choice;
            }
#endif
            dialog.ShowDialog();
            return choice;
        }
    }
}
