using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        Popup PickColor(Button anchor, string label, string current, Action<string> accept)
        {
            var owner = Window.GetWindow(anchor);
            if (owner == null || !owner.IsVisible || !anchor.IsEnabled) return null;
            string Normalize(string raw) => Regex.IsMatch(raw,@"\A#?[a-fA-F0-9]{6}\z")
                ? "#"+raw.TrimStart('#').ToUpperInvariant() : null;
            current=Normalize(current ?? "");
            if (current==null) return null;
            var palette = new[] {
                "#FFBDC2", "#FFD3A6", "#FFF4B0", "#BBF0BD", "#AAEFFF", "#B6CDFF", "#D7C2FF", "#FFBBE8",
                "#FF535F", "#FF912B", "#FFDD4D", "#4CFF64", "#43D6EC", "#598BFF", "#AA78FF", "#F270CE",
                "#C22444", "#C45B20", "#B98B14", "#12965F", "#008BA3", "#3453BF", "#7252ED", "#BE3899",
                "#FFFFFF", "#E6E9F0", "#C5C9D6", "#969CB0", "#686F87", "#424458", "#222634", "#000000"
            };
            if (Array.IndexOf(palette,current)<0) palette[30]=current;
            var style = (Style)window.FindResource(typeof(Button));
            var grid = new UniformGrid { Columns=8, Rows=4, Width=256, Height=128 };
            var rings = new Border[palette.Length];
            for (int i=0; i<palette.Length; i++)
            {
                var brush = (SolidColorBrush)Paint(palette[i]);
                var ring = rings[i] = new Border {
                    Width=28, Height=28, CornerRadius=new CornerRadius(14), BorderThickness=new Thickness(1.5),
                    Child=new Border { Width=21, Height=21, CornerRadius=new CornerRadius(11),
                        Background=brush, BorderThickness=new Thickness(1), BorderBrush=Paint("#30FFFFFF") }
                };
                string hint = Shade(brush.Color)+"  "+palette[i];
                var chip = new Button { Style=style, Content=ring, Tag=palette[i], ToolTip=hint,
                    Background=Brushes.Transparent, BorderBrush=Brushes.Transparent, Padding=new Thickness(0) };
                AutomationProperties.SetName(chip,hint);
                grid.Children.Add(chip);
            }

            var input = new TextBox {
                Background=Brushes.Transparent, BorderThickness=new Thickness(0), Foreground=Brushes.White,
                CaretBrush=Brushes.White, CharacterCasing=CharacterCasing.Upper, MaxLength=32, FontSize=15,
                FontFamily=new FontFamily("Consolas"), VerticalContentAlignment=VerticalAlignment.Center
            };
            AutomationProperties.SetName(input,"Цвет HEX");
            var sample = new Border { Width=18, Height=18, CornerRadius=new CornerRadius(9),
                BorderThickness=new Thickness(1), BorderBrush=Paint("#50FFFFFF"), Margin=new Thickness(0,0,7,0) };
            var hex = new DockPanel();
            hex.Children.Add(sample);
            hex.Children.Add(input);
            var field = new Border { Child=hex, Background=Paint("#10111A"), BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(6), Padding=new Thickness(10,0,5,0) };
            var apply = new Button { Style=style, Content="Применить", Tag="Primary", Width=106,
                Background=Paint("#7252ED"), BorderBrush=Paint("#896DFF"), Foreground=Brushes.White,
                Padding=new Thickness(0), Margin=new Thickness(8,0,0,0) };
            var row = new DockPanel { Height=34, Margin=new Thickness(2,10,2,2) };
            DockPanel.SetDock(apply,Dock.Right);
            row.Children.Add(apply);
            row.Children.Add(field);
            var body = new StackPanel();
            var title=Label(label,14,Brushes.White,true);
            title.Margin=new Thickness(4,1,4,9);
            title.MaxWidth=248;
            body.Children.Add(title);
            body.Children.Add(grid);
            body.Children.Add(row);
            KeyboardNavigation.SetTabNavigation(body,KeyboardNavigationMode.Cycle);
            var popup = new Popup {
                PlacementTarget=anchor, Placement=PlacementMode.Bottom, VerticalOffset=5,
                HorizontalOffset=(anchor.ActualWidth-282)/2, AllowsTransparency=true, StaysOpen=false,
                Child=new Border { Background=Paint("#191B26"), BorderBrush=Paint("#424458"),
                    BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(11),
                    Padding=new Thickness(12), Child=body }
            };

            string value = null;
            void Refresh(object sender, TextChangedEventArgs e)
            {
                value=Normalize(input.Text.Trim());
                apply.IsEnabled=value!=null;
                field.BorderBrush=value==null ? warning : Paint("#575575");
                sample.Background=value==null ? Brushes.Transparent : Paint(value);
                for (int i=0; i<rings.Length; i++)
                    rings[i].BorderBrush=palette[i]==value ? Brushes.White : Brushes.Transparent;
            }
            void Commit()
            {
                if (!popup.IsOpen || value==null || !owner.IsVisible || !anchor.IsEnabled) return;
                popup.IsOpen=false;
                anchor.Focus();
                accept(value);
            }
            void Click(object sender, RoutedEventArgs e)
            {
                if (e.Source == apply) Commit();
                else if (e.Source is Button chip && chip.Tag is string hexValue) input.Text=hexValue;
                e.Handled=true;
            }
            void KeyDown(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { popup.IsOpen=false; anchor.Focus(); }
                else if (e.Key == Key.Enter)
                {
                    if (e.Source is Button chip && chip != apply) input.Text=(string)chip.Tag;
                    Commit();
                }
                else return;
                e.Handled=true;
            }
            void Cancel(object sender, EventArgs e) => popup.IsOpen=false;
            void Opened(object sender, EventArgs e) { input.Focus(); input.SelectAll(); }
            void Closed(object sender, EventArgs e)
            {
                owner.Deactivated-=Cancel;
                owner.LocationChanged-=Cancel;
                owner.Closed-=Cancel;
                anchor.Unloaded-=Cancel;
                body.RemoveHandler(Button.ClickEvent,new RoutedEventHandler(Click));
                body.PreviewKeyDown-=KeyDown;
                input.TextChanged-=Refresh;
                popup.Opened-=Opened;
                popup.Closed-=Closed;
            }
            owner.Deactivated+=Cancel;
            owner.LocationChanged+=Cancel;
            owner.Closed+=Cancel;
            anchor.Unloaded+=Cancel;
            body.AddHandler(Button.ClickEvent,new RoutedEventHandler(Click));
            body.PreviewKeyDown+=KeyDown;
            input.TextChanged+=Refresh;
            input.Text=current;
            popup.Opened+=Opened;
            popup.Closed+=Closed;
            popup.IsOpen=true;
            return popup;
        }
    }
}
