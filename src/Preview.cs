using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        readonly Dictionary<string, byte[]> media = new Dictionary<string, byte[]>();
        readonly Queue<string> order = new Queue<string>();
        int mediaBytes;
        Gif movie;
        CancellationTokenSource previewRequest;
        Border overlay;
        Button play, restart;
        Image previewImage;
        IInputElement previousFocus;
        string previewFile;

        // Viewing a public card does not change the selection or the confirmed queue.
        bool CanViewCards => !exitRequested && !updatingProgram && (!applying || Downloading);
        bool CardsReadOnly => checking || applying || waiting || exitRequested;

        void InitPreview()
        {
            overlay = Find<Border>("PreviewOverlay");
            previewImage = Find<Image>("PreviewImage");
            play = Find<Button>("PreviewPlay");
            restart = Find<Button>("PreviewRestart");
            play.Click += (s,e) => {
                movie?.Toggle();
                play.Content = movie?.Playing == true ? "Пауза" : "Продолжить";
            };
            restart.Click += (s,e) => {
                try { movie?.Restart(); play.Content = "Пауза"; }
                catch { MediaError(); }
            };
            Find<Button>("PreviewClose").Click += (s,e) => ClosePreview();
            list.IsEnabledChanged += (s,e) => {
                // A deferred install can reach the write phase while a movie is playing.
                if (!list.IsEnabled && previewRequest != null) ClosePreview();
            };
            window.PreviewKeyDown += (s,e) => {
                if (e.Key != Key.Escape || overlay.Visibility != Visibility.Visible) return;
                e.Handled = true;
                ClosePreview();
            };
        }

        void ClosePreview()
        {
            var old = previewRequest;
            previewRequest = null;
            old?.Cancel();
            old?.Dispose();
            movie?.Dispose();
            movie = null;
            previewImage.Source = null;
            Text("PreviewTitle").Text = Text("PreviewCaption").Text = "";
            overlay.Visibility = Visibility.Collapsed;
            if (previousFocus != null && window.IsActive && list.IsEnabled)
            {
                // A catalog refresh can rebuild all the cards behind the preview.
                if (previousFocus is Button button && button.Name == "CardPreview" && !list.IsAncestorOf(button))
                {
                    var row = list.Children.OfType<Border>().FirstOrDefault(b => (string)b.Tag == previewFile);
                    previousFocus = row == null ? null : LogicalTreeHelper.FindLogicalNode(row, "CardPreview") as Button;
                }
                if (previousFocus is UIElement target && target.IsEnabled && target.IsVisible) Keyboard.Focus(target);
                else tabs[page].Focus();
            }
            previousFocus = null;
            previewFile = null;
        }

        void MediaError()
        {
            movie?.Dispose();
            movie = null;
            Text("PreviewStatus").Text = "Предпросмотр недоступен. Попробуйте позже.";
            play.Visibility = restart.Visibility = Visibility.Collapsed;
        }

        async void OpenPreview(Item item, string notification = null)
        {
            if (disposed || !CanViewCards || (item.Restricted && CardsReadOnly) ||
                overlay.Visibility == Visibility.Visible) return;
            var request = previewRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var key = item.MediaKey(true);
            previousFocus = Keyboard.FocusedElement;
            previewFile = item.file;
            Text("PreviewTitle").Text = notification == null ? item.title : notification + " «" + item.title + "»";
            Text("PreviewCaption").Text = (item.camo || item.IsObject || notification != null ? "" : "Пример работы   ·   ") + item.description;
            Text("PreviewStatus").Text = "Загружаю предпросмотр…";
            play.Visibility = restart.Visibility = Visibility.Collapsed;
            overlay.Visibility = Visibility.Visible;
            Find<Button>("PreviewClose").Focus();
            try
            {
                byte[] bytes;
                if (item.Restricted)
                {
                    bytes = item.BonusPreview;
                    if (!Gif.Valid(bytes)) { MediaError(); return; }
                }
                else if (!media.TryGetValue(key, out bytes))
                {
                    bytes = await Thumbnails.Movie(catalog, item, demo, request.Token, mediaFolder);
                    if (disposed || previewRequest != request) return;
                    if (bytes == null) { MediaError(); return; }
                    while (order.Count > 0 && mediaBytes + bytes.Length > 40 * 1024 * 1024)
                    {
                        var first = order.Dequeue();
                        mediaBytes -= media[first].Length;
                        media.Remove(first);
                    }
                    media[key] = bytes;
                    order.Enqueue(key);
                    mediaBytes += bytes.Length;
                }
                movie = new Gif(previewImage, bytes, MediaError);
                if (InBackground) PauseVisuals();
                Text("PreviewStatus").Text = "";
                play.Content = "Пауза";
                play.Visibility = restart.Visibility = Visibility.Visible;
            }
            catch { if (!disposed && previewRequest == request) MediaError(); }
        }

        Button Preview(Item item, bool art)
        {
            var tile = new Border {
                CornerRadius = new CornerRadius(6), Background = Paint("#24283B"),
                Width = item.Restricted ? 125 : art ? 158 : 86, Height = item.Restricted ? 70 : art ? 99 : 50, VerticalAlignment = VerticalAlignment.Center
            };
            if (item.Restricted)
            {
                if (Gif.Valid(item.BonusPreview))
                {
                    try
                    {
                        using (var stream = new MemoryStream(item.BonusPreview, false))
                        {
                            var photo = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                            tile.Background = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
                        }
                    }
                    catch (Exception) { /* Keep the play icon if the poster cannot be decoded. */ }
                }
            }
            else if (art || (!item.camo && !item.IsObject)) PaintPreview(tile, item);
            var control = new Button {
                Padding = new Thickness(0), Content = tile, ToolTip = "Предпросмотр",
                Margin = new Thickness(6,5,12,5), Cursor = Cursors.Hand, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(control, "Предпросмотр • " + item.title);
            var glyph = new System.Windows.Shapes.Path {
                Data = Geometry.Parse("M0,0 L11,7 0,14 Z"), Fill = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3,0,0,0)
            };
            var playIcon = new Border {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17),
                Background = Paint("#D016172A"), BorderThickness = new Thickness(1), BorderBrush = Paint("#AAAC9BFA"),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Child = glyph
            };
            tile.Child = playIcon;
            control.MouseEnter += (s,e) => { playIcon.Background = Paint("#EE6745E5"); playIcon.BorderBrush = cyan; };
            control.MouseLeave += (s,e) => { playIcon.Background = Paint("#D016172A"); playIcon.BorderBrush = Paint("#AAAC9BFA"); };
            control.Click += (s,e) => { e.Handled = true; OpenPreview(item); };
            return control;
        }
    }
}
