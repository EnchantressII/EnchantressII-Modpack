using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pack
{
    internal sealed partial class Feed
    {
        internal SemaphoreSlim PreviewTestSlots => slots;
    }

    // This partial is compiled into Snapshot.exe only.
    internal sealed partial class MainWindow
    {
        internal void HoldDownloads(Action inspect)
        {
            int held = 0;
            while (feed.PreviewTestSlots.Wait(0)) held++;
            if (held == 0) throw new InvalidOperationException("No free download slots");
            try { inspect(); }
            finally { feed.PreviewTestSlots.Release(held); }
        }

        internal bool PreviewRequested(Item item) =>
            previewRequest != null || media.ContainsKey(item.MediaKey(true));

        internal bool DeferredChoice(Item item, bool discard) =>
            waiting && deleteAfterExit == discard && ChangeCount == 1 &&
            selected.TryGetValue(item.id, out var job) && job.item.sha256 == item.sha256 &&
            job.item.version == item.version && job.item.file == item.file;

        // The isolated update fixture contains only a camouflage. Also render a configurable
        // mod on Updates without installing another package or changing the test inventory.
        internal Border TestUpdateCard(Item item)
        {
            if (page != Updates || installed.ContainsKey(item.id) || refresh.ContainsKey(item.id))
                throw new InvalidOperationException("Unexpected update fixture for " + item.key);
            installed.Add(item.id, "1.0.0");
            try
            {
                if (!HasUpdate(item)) throw new InvalidOperationException("Expected a newer " + item.key);
                var card = Card(item);
                refresh[item.id]();
                return card;
            }
            finally
            {
                refresh.Remove(item.id);
                installed.Remove(item.id);
            }
        }
    }

    internal static class Snapshot
    {
        const int WideWidth = 1269, WideHeight = 861;

        static void Check(bool success, string error)
        {
            if (!success) throw new Exception(error);
        }

        static CheckBox CardCheckBox(Border card)
        {
            return LogicalTreeHelper.FindLogicalNode(card, "CardCheck") as CheckBox
                ?? throw new InvalidOperationException("Missing CardCheck for " + card.Tag);
        }

        static Button CardPreview(Border card) => (Button)LogicalTreeHelper.FindLogicalNode(card,"CardPreview");

        // Use the layout boxes only to crop. Find the visible shape in the rendered pixels,
        // excluding line padding, the switch track and the description below the title.
        static double InkCenter(BitmapSource image, FrameworkElement root, FrameworkElement element,
                                Brush brush, int tolerance, out double centroid)
        {
            double scale = image.DpiY / 96;
            var origin = element.TranslatePoint(new Point(), root);
            int left = (int)Math.Floor(origin.X * scale), top = (int)Math.Floor(origin.Y * scale);
            int width = (int)Math.Ceiling((origin.X + element.ActualWidth) * scale) - left;
            int height = (int)Math.Ceiling((origin.Y + element.ActualHeight) * scale) - top;
            Check(left >= 0 && top >= 0 && left + width <= image.PixelWidth && top + height <= image.PixelHeight,
                  "Statistics card outside the raster: " + element.Name);
            var color = ((SolidColorBrush)brush).Color;
            var pixels = new byte[width * height * 4];
            image.CopyPixels(new Int32Rect(left, top, width, height), pixels, width * 4, 0);
            int first = height, last = -1, total = 0;
            double sum = 0;
            for (int y = 0; y < height; y++)
            {
                int count = 0;
                for (int x = 0; x < width; x++)
                {
                    int i = 4 * (y * width + x);
                    if (Math.Abs(pixels[i] - color.B) <= tolerance &&
                        Math.Abs(pixels[i + 1] - color.G) <= tolerance &&
                        Math.Abs(pixels[i + 2] - color.R) <= tolerance) count++;
                }
                if (count < 2) continue;
                first = Math.Min(first, y);
                last = y;
                total += count;
                sum += count * (y + 0.5);
            }
            Check(total > 100 && last - first >= 12, "Insufficient Statistics pixels: " + element.Name);
            centroid = top + sum / total;
            return top + (first + last + 1) / 2.0;
        }

        static void CheckUpdateCard(Border card)
        {
            Check(LogicalTreeHelper.FindLogicalNode(card, "CardGear") == null &&
                  CardCheckBox(card).Visibility == Visibility.Visible && CardPreview(card)?.Visibility == Visibility.Visible,
                  "Updates must keep selection and preview without a settings button: " + card.Tag);
        }

        static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        static void Wait(Func<bool> done, string operation)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && clock.Elapsed < TimeSpan.FromSeconds(12)) { Thread.Sleep(10); Pump(); }
            Check(done(), operation);
        }

        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        static string[] CachedPackages()
        {
            var cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sandbox", "cache");
            return Directory.Exists(cache) ? Directory.GetFiles(cache, "*.pkg").OrderBy(p => p).ToArray() : Array.Empty<string>();
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                var app = new Application();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var catalog = Catalog.BuiltIn();
                var hereRoot = AppDomain.CurrentDomain.BaseDirectory;
                var snapshot = Path.Combine(hereRoot, "sandbox", "installed-" + catalog.game + ".json");
                Dictionary<string, string> inventory = null;
                if (args.Length == 2 && args[0] == "--inventory")
                {
                    string target = Installer.ValidateRoot(args[1], catalog.game);
                    inventory = Installer.Scan(target, catalog.items);
                    var json = new System.Web.Script.Serialization.JavaScriptSerializer();
                    File.WriteAllText(snapshot, json.Serialize(inventory));
                }
                else if (args.Length == 0 && File.Exists(snapshot))
                    inventory = new System.Web.Script.Serialization.JavaScriptSerializer()
                        .Deserialize<Dictionary<string, string>>(File.ReadAllText(snapshot));
                Uri opened = null;
                int clockReads = 0;
                DateTime Now() { Interlocked.Increment(ref clockReads); return DateTime.UtcNow; }
                var ui = new MainWindow(true, uri => opened = uri, Now);
                var w = ui.window;
                var clan = (System.Windows.Documents.Hyperlink)w.FindName("Clan");
                var heading = (TextBlock)w.FindName("BrandTitle");
                var caption = ((System.Windows.Documents.Run)heading.Inlines.FirstInline).Text +
                              ((System.Windows.Documents.Run)clan.Inlines.FirstInline).Text;
                Check(heading.Inlines.LastInline == clan && caption == "Wot Modpack by EnchantressII" &&
                      w.Title.Contains(caption + "_v"),
                      "Unexpected modpack name or window version");
                Check(opened == null && clan != null, "Unexpected navigation at startup");
                clan.DoClick();
                Check(opened?.AbsoluteUri == "https://eu.wargaming.net/clans/wot/500185545/", "GF1R3 link");
                opened = null;
                Click((Button)w.FindName("BrandLink"));
                Check(opened?.AbsoluteUri == clan.NavigateUri.AbsoluteUri, "Brand and nickname links differ");
                Console.WriteLine("OK  Nickname and brand open the GF1R3 profile (test handler, no browser)");
                var root = (FrameworkElement)w.Content;
                T Get<T>(string name) where T : FrameworkElement => (T)w.FindName(name);
                var list = Get<Grid>("List");
                Check(w.FindName("Search") == null && w.FindName("Hint") == null, "Search controls still present");
                Border Card(Item item) => list.Children.OfType<Border>().Single(b => (string)b.Tag == item.file);
                bool HasModPoster(Item item)
                {
                    if (item.Restricted || item.camo || item.IsObject) return false;
                    // Demo media can be staged per release, beside the exe, or in the source tree.
                    string path = Path.Combine("previews", "mods", item.key + ".png");
                    if (File.Exists(Path.Combine(hereRoot, item.Release, path))) return true;
                    if (item.Release != catalog.tag) return false;
                    return File.Exists(Path.Combine(hereRoot, path)) ||
                           new DirectoryInfo(hereRoot).Name == "out" && File.Exists(Path.Combine(hereRoot, "..", path));
                }
                void WaitForPoster(Item item, Button preview)
                {
                    var tile = (Border)preview.Content;
                    Wait(() => tile.Background is ImageBrush brush && brush.ImageSource is BitmapImage &&
                               brush.ImageSource != w.Icon, "Missing mod poster before selection " + item.key);
                    Check(!ui.PreviewRequested(item) && !ui.Downloading, "Poster triggered a GIF or package download " + item.key);
                }
                var all = Get<CheckBox>("All");
                Check(Get<Image>("Crest").Effect is System.Windows.Media.Effects.BlurEffect blur && blur.Radius > 0 &&
                      Get<Grid>("Panel").Effect == null, "Blur must be confined to the background crest");
                var autoUpdate = Get<CheckBox>("AutoUpdate");
                Check((string)Get<CheckBox>("StartTray").Content == "Автозапуск", "Unexpected startup label");
                var news = Get<RadioButton>("News");
                bool hasNews = Get<TextBlock>("NewsCount").Text != "0";
                Check(news.Visibility == (hasNews ? Visibility.Visible : Visibility.Collapsed) &&
                      Get<RadioButton>(hasNews ? "News" : "Mods").IsChecked == true &&
                      ((StackPanel)news.Parent).Children[0] == news, "Unexpected initial tab or News visibility");
                var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "screens");
                if (inventory != null)
                {
                    Directory.CreateDirectory(folder);
                    var expected = catalog.items.Where(i => inventory.TryGetValue(i.id, out var local) &&
                        new Version(local) < new Version(i.version)).Select(i => i.file).OrderBy(f => f).ToArray();
                    var before = CachedPackages();
                    Get<RadioButton>("Updates").IsChecked = true;
                    Wait(() => Get<Button>("Check").IsEnabled, "Update scan did not finish");
                    foreach (var card in list.Children.OfType<Border>()) CheckUpdateCard(card);
                    var actual = list.Children.OfType<Border>().Select(b => (string)b.Tag).ToArray();
                    Check(actual.OrderBy(f => f).SequenceEqual(expected) &&
                          Get<TextBlock>("UpdateCount").Text == expected.Length.ToString(), "Missing or unexpected update");
                    var styleFiles = catalog.items.Where(i => i.camo).Select(i => i.file).ToArray();
                    var groups = actual.Select(f => styleFiles.Contains(f)).ToArray();
                    Check(groups.SequenceEqual(groups.OrderBy(x => x)), "Styles must come last");
                    SaveList("updates-installed", expected.Length, 840);
                    if (expected.Length > 1)
                    {
                        Click(Get<Button>("Reset"));
                        Click(all);
                        Check(Get<TextBlock>("Summary").Text == "Выбрано " + expected.Length,
                              "Update selection includes other packages");
                    }
                    Get<RadioButton>("Mods").IsChecked = true;
                    Save("mods-installed", WideWidth, WideHeight);
                    Get<RadioButton>("Camo").IsChecked = true;
                    Save("camouflage-installed", WideWidth, WideHeight);
                    Check(!ui.Downloading && before.SequenceEqual(CachedPackages()), "Inventory check fetched a package");
                    Console.WriteLine("OK  " + inventory.Count + " recognized, " + expected.Length + " available updates");
                    ui.RequestExit();
                    return 0;
                }
                void CheckPreset()
                {
                    var settings = catalog.items.Single(i => i.key == "Enchantress_Settings");
                    Get<RadioButton>("Mods").IsChecked = true;
                    var entry = Card(settings);
                    var choice = CardCheckBox(entry);
                    Check(choice.IsEnabled && choice.IsChecked == true && ui.ReadyToInstall && !ui.Downloading &&
                          Get<TextBlock>("Summary").Text == "Выбрано 1", "Expected only Settings selected by default");
                    if (!args.Contains("--update-test"))
                    {
                        Directory.CreateDirectory(folder);
                        SaveList("mods-full", catalog.items.Count(i => !i.camo && !i.IsObject));
                        Save("mods");
                        Save("mods-1269", WideWidth, WideHeight);
                    }
                    Click(Get<Button>("Reset"));
                    Check(!ui.ReadyToInstall && choice.IsChecked == false && !Get<Button>("Apply").IsEnabled,
                          "Reset did not clear the default Settings choice");
                    if (Get<RadioButton>("News").Visibility == Visibility.Visible)
                        Get<RadioButton>("News").IsChecked = true;
                }
                CheckPreset();
                void Answer(Window dialog, string answer, bool locked, string image = null)
                {
                    var panel = (DockPanel)dialog.Content;
                    var explanation = (StackPanel)((ScrollViewer)panel.Children[1]).Content;
                    Check(explanation.Children.OfType<TextBlock>().Any(x => x.Text == InstallDialog.DeleteWarning)
                          == (Get<CheckBox>("DeleteOldVersions").IsChecked == true), "Wrong deletion warning");
                    double width = dialog.Width - 16;
                    panel.Measure(new Size(width, dialog.MaxHeight - 42));
                    panel.Arrange(new Rect(0,0,width,panel.DesiredSize.Height));
                    panel.UpdateLayout();
                    var buttons = ((WrapPanel)((Border)panel.Children[0]).Child).Children.OfType<Button>().ToArray();
                    Button Pick(string text) => buttons.Single(b => (string)b.Content == text);
                    Check(buttons.Length == 3 && Pick("Отмена").IsCancel && Pick("После закрытия игры").IsDefault &&
                          Pick("Установить сейчас").IsEnabled == !locked && Pick(answer).IsEnabled, "Dialog choices");
                    if (image != null)
                    {
                        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(panel.ActualHeight),
                                                           96, 96, PixelFormats.Pbgra32);
                        panel.Background = dialog.Background;
                        panel.UpdateLayout();
                        bitmap.Render(panel);
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(bitmap));
                        using (var stream = File.Create(image)) png.Save(stream);
                    }
                    Pick(answer).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    dialog.Close();
                }
                var objects = catalog.items.Where(i => i.IsObject).ToArray();
                var doom = objects.Single(i => i.key == "__EnchantressII_DOOM_Collection");
                Check(doom.key == "__EnchantressII_DOOM_Collection" && !doom.camo, "Wrong 3D object");
                Check(Get<TextBlock>("ObjectCount").Text == objects.Length.ToString() &&
                      Get<TextBlock>("ModCount").Text == catalog.items.Count(i => !i.camo && !i.IsObject).ToString(),
                      "Wrong object or mod count");
                if (args.Contains("--update-test"))
                {
                    // This mode runs from a disposable copy prepared by verify.py.
                    string here = AppDomain.CurrentDomain.BaseDirectory;
                    Check(File.Exists(Path.Combine(here, "isolated-test")), "Expected a temporary test directory");
                    double expectedWidth = Math.Max(960, Math.Min(SystemParameters.WorkArea.Width - 12,
                        1136 + 200 / VisualTreeHelper.GetDpi(w).DpiScaleX));
                    Check(w.MinWidth == 960 && Math.Abs(Math.Max(w.MinWidth, w.Width) - expectedWidth) <= 1,
                          $"Unexpected startup width {w.Width:F1}, expected {expectedWidth:F1} DIP");
                    void CheckCardPositions(string tab)
                    {
                        Layout(WideWidth, WideHeight);
                        var entries = list.Children.OfType<Border>().ToArray();
                        Check(Get<RadioButton>(tab).IsChecked == true && entries.Length > 0, "Empty layout test: " + tab);
                        TextBlock Title(Border card) => (TextBlock)LogicalTreeHelper.FindLogicalNode(card, "CardTitle");
                        void CheckPosition(Border card)
                        {
                            var title = Title(card);
                            var box = CardCheckBox(card);
                            var knob = (Border)box.Template.FindName("Thumb", box);
                            double top = title.TranslatePoint(new Point(), card).Y;
                            double expectedTop = card.BorderThickness.Top + (tab == "Updates" ? 26 : 11);
                            double center = knob.TranslatePoint(new Point(0, knob.ActualHeight / 2), card).Y;
                            // Segoe UI's visible letters sit slightly below the middle of the line box.
                            double firstLine = top + Math.Min(title.ActualHeight, 24) / 2 + 2;
                            Check(title.ActualHeight >= 20 && Math.Abs(top - expectedTop) <= 2,
                                  $"{tab} {card.Tag}: title starts at {top:F1}, expected {expectedTop:F1} DIP");
                            Check(knob.ActualHeight > 0 && Math.Abs(center - firstLine) <= 2,
                                  $"{tab} {card.Tag}: switch at {center:F1}, first line at {firstLine:F1} DIP");
                            if (tab != "Updates")
                            {
                                var size = (TextBlock)LogicalTreeHelper.FindLogicalNode(card, "CardStatus");
                                double label = size.TranslatePoint(new Point(0, size.ActualHeight/2), card).Y;
                                double gearLevel = card.ActualHeight - card.BorderThickness.Bottom - 21;
                                Check(Math.Abs(label - gearLevel) <= 2, $"Misaligned size on {card.Tag}: {label} vs {gearLevel}");
                            }
                        }
                        foreach (var card in entries) CheckPosition(card);
                        // Force a real word wrap without depending on the current catalog's longest name.
                        var sample = Title(entries[0]);
                        string originalText = sample.Text;
                        double originalWidth = sample.MaxWidth;
                        try
                        {
                            sample.Text = "Настройка индикатора пробития";
                            sample.MaxWidth = 165;
                            Layout(WideWidth, WideHeight);
                            Check(sample.ActualHeight >= 40, "Title did not wrap: " + tab);
                            CheckPosition(entries[0]);
                        }
                        finally
                        {
                            sample.Text = originalText;
                            sample.MaxWidth = originalWidth;
                            Layout(WideWidth, WideHeight);
                        }
                        Console.WriteLine("OK  " + tab + " title inset and first-line switch alignment");
                    }
                    void CheckStatisticsPixels()
                    {
                        var viewer = Get<ScrollViewer>("Scroll");
                        var card = Card(catalog.items.Single(i => i.key == "EnchantressII_Statistics"));
                        var title = (TextBlock)LogicalTreeHelper.FindLogicalNode(card, "CardTitle");
                        var box = CardCheckBox(card);
                        var knob = (Border)box.Template.FindName("Thumb", box);
                        double largest = 0;
                        foreach (int width in new[] { 960, 1136, WideWidth })
                        {
                            Layout(width, WideHeight);
                            viewer.ScrollToVerticalOffset(Math.Max(0, card.TranslatePoint(new Point(), list).Y - 8));
                            Layout(width, WideHeight);
                            Check(title.ActualHeight < 30, "Expected a single-line Statistics title");
                            var image = new RenderTargetBitmap((int)Math.Ceiling(width * 1.5),
                                (int)Math.Ceiling(WideHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                            image.Render(root);
                            double circle = InkCenter(image, root, knob, knob.Background, 28, out _);
                            double letters = InkCenter(image, root, title, title.Foreground, 75, out var centroid);
                            double delta = circle - letters;
                            Console.WriteLine(FormattableString.Invariant(
                                $"Statistics 144 DPI {width} DIP: knob={circle:F1} text={letters:F1} delta={delta:+0.0;-0.0;0.0} px, ink centroid delta={circle - centroid:+0.00;-0.00;0.00} px"));
                            largest = Math.Max(largest, Math.Abs(delta));
                        }
                        viewer.ScrollToHome();
                        Layout(WideWidth, WideHeight);
                        Check(largest <= 1.5, "Statistics knob and visible title differ by more than 1.5 px at 150%");
                    }
                    void CheckScrollbar()
                    {
                        var viewer = Get<ScrollViewer>("Scroll");
                        viewer.ScrollToHome();
                        Layout(WideWidth, WideHeight);
                        var bar = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
                        Check(viewer.ScrollableHeight > 0 && bar?.Visibility == Visibility.Visible && bar.ActualWidth >= 16,
                              "Expected a usable vertical scrollbar on the catalog");
                        var track = (Track)bar.Template.FindName("PART_Track", bar);
                        var thumb = track.Thumb;
                        Check(track.Orientation == Orientation.Vertical && track.IsDirectionReversed &&
                              thumb.IsHitTestVisible && thumb.ActualHeight > 0 && thumb.ActualWidth >= 16 &&
                              VisualTreeHelper.GetChild(thumb, 0) is Panel surface && surface.Background != null &&
                              Math.Abs(surface.ActualWidth - thumb.ActualWidth) <= 1 &&
                              Math.Abs(thumb.ActualWidth - track.ActualWidth) <= 1,
                              "Scroll thumb does not fill the track's hit area");
                        var handle = (Border)thumb.Template.FindName("Handle", thumb);
                        Check(handle != null && Math.Abs(handle.ActualWidth - 8) <= 0.5 && handle.Opacity == 1 &&
                              handle.Background is SolidColorBrush fill && fill.Color.A == 255 && fill.Opacity == 1,
                              "Missing visible scroll handle");
                        foreach (var state in new[] { UIElement.IsMouseOverProperty, Thumb.IsDraggingProperty })
                            Check(thumb.Template.Triggers.OfType<Trigger>().Any(t => t.Property == state && Equals(t.Value, true) &&
                                  t.Setters.OfType<Setter>().Any(s => s.TargetName == handle.Name &&
                                      s.Property == FrameworkElement.WidthProperty && Equals(s.Value, 12d))),
                                  "Thumb does not expand on " + state.Name);
                        void Page(RepeatButton button, int direction)
                        {
                            double before = viewer.VerticalOffset;
                            double y = thumb.TranslatePoint(new Point(), track).Y;
                            var command = button?.Command as RoutedCommand;
                            var target = button?.CommandTarget ?? button;
                            Check(command != null && button.IsHitTestVisible && button.ActualHeight > 0 &&
                                  command.CanExecute(button.CommandParameter, target), "Missing active page button");
                            command.Execute(button.CommandParameter, target);
                            Layout(WideWidth, WideHeight);
                            Check((viewer.VerticalOffset - before) * direction > 0 &&
                                  (thumb.TranslatePoint(new Point(), track).Y - y) * direction > 0,
                                  "Page command did not move both the list and the thumb");
                        }
                        Page(track.IncreaseRepeatButton, 1);
                        Page(track.DecreaseRepeatButton, -1);
                        viewer.ScrollToHome();
                        Layout(WideWidth, WideHeight);
                        Console.WriteLine("OK  Full-width scrollbar thumb and both page commands");
                    }
                    // Closing one test window must not shut down the dispatcher used by the next one.
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    var item = catalog.items.Single(i => i.key == "TankMan");
                    var client = Path.Combine(here, "sandbox", "Client");
                    var folderForMods = Path.Combine(client, "mods", catalog.game);
                    var original = Directory.GetFiles(folderForMods, "*.wotmod").Single();
                    var before = File.ReadAllBytes(original);
                    bool gameOpen = true;
                    Installer.TestClientRunning = path => {
                        Check(string.Equals(Path.GetFullPath(path), client, StringComparison.OrdinalIgnoreCase),
                              "Unexpected path in client check");
                        return gameOpen;
                    };
                    var apply = Get<Button>("Apply");
                    void Reopen()
                    {
                        Check(ui.Closed, "Previous window still open");
                        ui = new MainWindow(true, uri => opened = uri, Now);
                        w = ui.window;
                        root = (FrameworkElement)w.Content;
                        list = Get<Grid>("List");
                        all = Get<CheckBox>("All");
                        autoUpdate = Get<CheckBox>("AutoUpdate");
                        apply = Get<Button>("Apply");
                        CheckPreset();
                    }
                    void OpenUpdates()
                    {
                        Get<RadioButton>("Updates").IsChecked = true;
                        Wait(() => Get<Button>("Check").IsEnabled, "Update check has not finished");
                        foreach (var card in list.Children.OfType<Border>()) CheckUpdateCard(card);
                    }
                    void SelectUpdate()
                    {
                        OpenUpdates();
                        var deletion = Get<CheckBox>("DeleteOldVersions");
                        Check(deletion.Visibility == Visibility.Collapsed && deletion.IsChecked == false,
                              "Delete option active without upgrades");
                        Check(list.Children.Count == 1 && Get<StackPanel>("CheckStatus").Visibility == Visibility.Collapsed,
                              "Expected one pending update without an all-clear status");
                        var card = (Border)list.Children[0];
                        Check((string)card.Tag == item.file, "Expected TankMan update");
                        var cache = CachedPackages();
                        Click(CardCheckBox(card));
                        Pump();
                        Check(deletion.Visibility == Visibility.Visible && deletion.IsEnabled && deletion.IsChecked == false,
                              "Missing opt-in deletion on upgrade");
                        deletion.IsChecked = true;
                        Get<RadioButton>("Mods").IsChecked = true;
                        Check(list.Children.Count == catalog.items.Count(i => !i.camo && !i.IsObject),
                              "Incomplete Mods tab during update selection");
                        Check(deletion.Visibility == Visibility.Visible && deletion.IsChecked == true, "Deletion lost across tabs");
                        OpenUpdates();
                        Check(deletion.IsChecked == true, "Deletion lost during same-target scan");
                        Check(apply.IsEnabled && ui.ReadyToInstall && !ui.Downloading && cache.SequenceEqual(CachedPackages()),
                              "Update selection must not download packages");
                    }
                    void Unchanged()
                    {
                        Check(File.ReadAllBytes(original).SequenceEqual(before) &&
                              Directory.GetFiles(folderForMods, "*.wotmod").Length == 1 &&
                              !Directory.Exists(Path.Combine(client, "EnchantressII_Backups")), "Unexpected client changes");
                    }
                    void CheckReadOnlyCard(Item entry, bool selected)
                    {
                        var card = Card(entry);
                        var title = (TextBlock)LogicalTreeHelper.FindLogicalNode(card, "CardTitle");
                        var pick = CardCheckBox(card);
                        Check(!all.IsEnabled && !pick.IsEnabled && pick.IsChecked == selected &&
                              CardPreview(card).IsEnabled && title.IsEnabled &&
                              (Get<RadioButton>("Updates").IsChecked == true || title.ToolTip is ToolTip),
                              "Expected read-only selection with public preview and version " + entry.key);
                    }
                    void CheckWaiting()
                    {
                        Check(!Get<CheckBox>("DeleteOldVersions").IsEnabled, "Deletion option available while waiting");
                        Check(ui.Waiting && !ui.Closed && w.IsEnabled && apply.IsEnabled && ui.ReadyToInstall &&
                              Get<TextBlock>("ApplyLabel").Text == "Отменить" &&
                              Get<TextBlock>("Status").Text.Contains("закрытия игры") &&
                              Get<Button>("Check").IsEnabled && !all.IsEnabled, "Expected waiting state with catalog check enabled");
                        CheckReadOnlyCard(item, true);
                    }
                    void BeginDeferredCheck()
                    {
                        var button = Get<Button>("Check");
                        Check(ui.Waiting && button.IsEnabled, "Manual check disabled during the wait");
                        Click(button);
                        Check(!button.IsEnabled && ui.Waiting && apply.IsEnabled && !ui.Downloading,
                              "Checking the catalog should block a repeat check but allow cancelling the wait");
                        CheckReadOnlyCard(item, true);
                    }
                    void DuringDiscovery(Action action)
                    {
                        using (File.Open(Path.Combine(here, "sandbox", "discovery.json.lock"),
                                         FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        {
                            int previous = clockReads;
                            BeginDeferredCheck();
                            // Discovery timestamps the result after closing the catalog stream.
                            Wait(() => clockReads > previous, "Catalog read did not reach discovery");
                            Check(!Get<Button>("Check").IsEnabled, "Expected pending discovery write");
                            action();
                        }
                    }
                    string newerCatalog = Path.Combine(here, "newer-update.json");
                    Item newer;
                    using (var stream = File.OpenRead(newerCatalog))
                        newer = Catalog.Read(stream).items.Single(i => i.id == item.id);
                    Check(new Version(newer.version) > new Version(item.version) && newer.sha256 != item.sha256,
                          "Expected a newer, distinct update package");
                    void CheckNewerOffered()
                    {
                        OpenUpdates();
                        Check(list.Children.Count == 1 && (string)((Border)list.Children[0]).Tag == newer.file,
                              "Lost the newer version after a stale catalog response");
                        var pick = CardCheckBox(Card(newer));
                        Check(pick.IsEnabled && pick.IsChecked == false && !ui.ReadyToInstall && !apply.IsEnabled,
                              "The replacement version must require a fresh selection");
                    }
                    void RefreshWhileWaiting(bool discard, bool testNews)
                    {
                        string mirror = Path.Combine(here, catalog.tag, "catalog.json");
                        string addition = Path.Combine(here, "with-news.json");
                        var initial = File.ReadAllBytes(mirror);
                        var cache = CachedPackages();
                        var newsTab = Get<RadioButton>("News");
                        string priorCount = Get<TextBlock>("NewsCount").Text;
                        void Refresh()
                        {
                            BeginDeferredCheck();
                            Wait(() => Get<Button>("Check").IsEnabled, "Cannot retry a deferred catalog check");
                            CheckWaiting();
                            Check(ui.DeferredChoice(item, discard) && Get<CheckBox>("DeleteOldVersions").IsChecked == discard &&
                                  CardCheckBox(Card(item)).IsChecked == true && cache.SequenceEqual(CachedPackages()) &&
                                  !ui.Downloading, "Refresh changed the pending package, deletion policy or cache");
                            Unchanged();
                        }
                        void CheckNews()
                        {
                            File.WriteAllText(mirror, "{");
                            Refresh();
                            Check(Get<TextBlock>("NewsCount").Text == priorCount, "Broken catalog changed News");
                            File.Copy(addition, mirror, true);
                            Refresh();
                            Check(newsTab.Visibility == Visibility.Visible && newsTab.IsEnabled &&
                                  int.Parse(Get<TextBlock>("NewsCount").Text) == int.Parse(priorCount) + 1,
                                  "New public mod not discovered while waiting");
                            newsTab.IsChecked = true;
                            CheckCardPositions("News");
                            Item extra;
                            using (var stream = File.OpenRead(addition))
                                extra = Catalog.Read(stream).items.Single(i => i.key == "EnchantressII_TestAddon");
                            var choice = CardCheckBox(Card(extra));
                            Check(choice.IsChecked == false && !choice.IsEnabled && !ui.PreviewRequested(extra) &&
                                  ui.DeferredChoice(item, discard), "News changed the confirmed installation");
                            CheckReadOnlyCard(extra, false);
                            Click(choice);
                            Click(CardPreview(Card(extra)));
                            Check(Get<Border>("PreviewOverlay").Visibility == Visibility.Visible &&
                                  ui.DeferredChoice(item, discard), "Preview changed the pending selection");
                            Click(Get<Button>("PreviewClose"));
                            Get<RadioButton>("Camo").IsChecked = true;
                            CheckReadOnlyCard(item, true);
                            var upgrade = (Button)LogicalTreeHelper.FindLogicalNode(Card(item), "CardUpgrade");
                            Check(!upgrade.IsEnabled, "Upgrade button active during wait");
                            Click(upgrade);
                            Check(ui.DeferredChoice(item, discard), "Disabled update changed the confirmed queue");
                            OpenUpdates();
                            CheckWaiting();
                            Check(cache.SequenceEqual(CachedPackages()), "News triggered a package download");
                            Console.WriteLine("OK  Manual catalog check during wait, failure, retry and unselected news");
                        }
                        try
                        {
                            if (testNews) CheckNews();
                            File.Copy(newerCatalog, mirror, true);
                            Refresh();
                            // A stale mirror must not erase the replacement discovered above.
                            File.WriteAllBytes(mirror, initial);
                            Refresh();
                        }
                        finally { File.WriteAllBytes(mirror, initial); }
                    }
                    void SubmitAndWait()
                    {
                        gameOpen = true;
                        apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Wait(() => ui.Waiting && !ui.Downloading && w.IsEnabled, "Deferred install did not start");
                        Pump();
                        Check(!ui.Closed && !ui.HiddenToTray && ui.Tray?.Visible != true,
                              "Choosing After Exit closed or hid the installer");
                        CheckWaiting();
                        Unchanged();
                    }
                    WaitTray SubmitAndHide()
                    {
                        SubmitAndWait();
                        ui.HideToTray();
                        Wait(() => ui.HiddenToTray && ui.Tray?.Visible == true, "Missing tray icon");
                        var tray = ui.Tray;
                        ui.ResumeAfterExit();
                        Check(tray.Visible && ui.HiddenToTray && !w.IsVisible, "Left tray with client running");
                        CheckWaiting();
                        Unchanged();
                        return tray;
                    }
                    void Restore(WaitTray tray)
                    {
                        tray.TestRestore();
                        Pump();
                        Check(!ui.HiddenToTray && !tray.Visible, "Restore did not remove tray icon");
                        CheckWaiting();
                    }
                    void CheckCancelled(WaitTray tray, bool keepSelection)
                    {
                        gameOpen = false;
                        ui.ResumeAfterExit();
                        Pump();
                        Check(Get<CheckBox>("DeleteOldVersions").IsChecked == false, "Deletion still active after cancellation");
                        Check(!tray.Visible && !ui.HiddenToTray && !ui.Closed && list.IsEnabled && w.IsEnabled &&
                              ui.ReadyToInstall == keepSelection && apply.IsEnabled == keepSelection &&
                              Get<TextBlock>("ApplyLabel").Text != "Отменить", "Cancellation lost state or resumed");
                        Unchanged();
                    }
                    var configurable = catalog.items.Single(i => i.key == "EnchantressII_GunHighlight");
                    Get<RadioButton>("Mods").IsChecked = true;
                    Check(LogicalTreeHelper.FindLogicalNode(Card(configurable), "CardGear") is Button,
                          "Configurable mod missing settings on Mods");
                    Directory.CreateDirectory(folder);
                    CheckCardPositions("Mods");
                    CheckStatisticsPixels();
                    CheckScrollbar();
                    Save("mods-1269", WideWidth, WideHeight);
                    Get<RadioButton>("Camo").IsChecked = true;
                    CheckCardPositions("Camo");
                    Save("camouflage-1269", WideWidth, WideHeight);
                    Get<RadioButton>("Objects").IsChecked = true;
                    CheckCardPositions("Objects");
                    OpenUpdates();
                    CheckCardPositions("Updates");
                    CheckUpdateCard(ui.TestUpdateCard(configurable));
                    using (File.Open(Path.Combine(here, "sandbox", "discovery.json.lock"),
                                     FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        Click(Get<Button>("Check"));
                        Get<RadioButton>("Mods").IsChecked = true;
                        CheckReadOnlyCard(configurable, false);
                        Click(CardPreview(Card(configurable)));
                    }
                    Wait(() => Get<Button>("Check").IsEnabled, "Catalog check blocked by a preview");
                    Check(Get<Border>("PreviewOverlay").Visibility == Visibility.Visible,
                          "Catalog refresh dismissed a public preview");
                    Click(Get<Button>("PreviewClose"));
                    SelectUpdate();
                    Check(CachedPackages().Length == 0, "Default or update selection fetched a package");
                    int asked = 0;
                    InstallDialog.TestDialog = dialog => { asked++; Answer(dialog, "Отмена", false); };
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(asked == 1 && ui.ReadyToInstall && w.IsEnabled && list.IsEnabled && !ui.HiddenToTray &&
                          ui.Tray?.Visible != true && !ui.Downloading && CachedPackages().Length == 0 && File.Exists(original),
                          "Dialog cancellation lost selection");
                    Check(Get<CheckBox>("DeleteOldVersions").IsChecked == false, "Dismissed warning left deletion selected");
                    Get<CheckBox>("DeleteOldVersions").IsChecked = true;
                    InstallDialog.TestDialog = dialog => {
                        asked++;
                        Answer(dialog, asked == 2 ? "Установить сейчас" : "После закрытия игры", asked == 3);
                    };
                    WaitTray fallback;
                    using (var held = File.Open(original, FileMode.Open, FileAccess.Read, FileShare.Read))
                        fallback = SubmitAndHide();
                    Check(asked == 3, "Missing fallback choice after locked file");
                    Check(Get<CheckBox>("DeleteOldVersions").IsChecked == true, "Lost opt-in after file lock");
                    InstallDialog.TestDialog = dialog => Answer(dialog, "После закрытия игры", false);
                    Restore(fallback);
                    // Hold a real catalog read open past cancellation. Its late completion
                    // must not change this selection or the next wait.
                    DuringDiscovery(() => {
                        Click(apply);
                        Check(!ui.Waiting && Get<Button>("Check").IsEnabled, "Cancel during check left a pending wait");
                    });
                    CheckCancelled(fallback, true);
                    var cancelled = SubmitAndHide();
                    // A delayed callback from the previous tray icon must not affect a new wait.
                    fallback.TestExit();
                    Check(cancelled.Visible && ui.HiddenToTray && !ui.Closed, "Stale tray exit cancelled a new wait");
                    cancelled.TestCancel();
                    CheckCancelled(cancelled, true);
                    var reset = SubmitAndHide();
                    Restore(reset);
                    Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    CheckCancelled(reset, false);
                    SelectUpdate();
                    var exited = SubmitAndHide();
                    exited.TestExit();
                    gameOpen = false;
                    ui.ResumeAfterExit();
                    Pump();
                    Check(ui.Closed && !exited.Visible, "Tray exit did not close the installer");
                    Unchanged();
                    Console.WriteLine("OK  Tray restore, cancel, reset and exit without installation");

                    Reopen();
                    SelectUpdate();
                    var failed = SubmitAndHide();
                    var cacheBeforePatch = CachedPackages();
                    var xml = Path.Combine(client, "version.xml");
                    var savedXml = File.ReadAllBytes(xml);
                    try
                    {
                        File.WriteAllText(xml, "<version.xml><version>v.2.4.2.3</version><meta><realm>EU</realm></meta></version.xml>");
                        gameOpen = false;
                        ui.ResumeAfterExit();
                        Wait(() => !ui.Downloading && !ui.HiddenToTray && !failed.Visible && w.IsEnabled,
                             "Failed update left the UI hidden");
                        var status = Get<TextBlock>("Status");
                        Check(!ui.Closed && list.IsEnabled && status.Visibility == Visibility.Visible &&
                              (status.Text.Contains(catalog.game) || status.Text.IndexOf("верси", StringComparison.OrdinalIgnoreCase) >= 0),
                              "No client version warning after tray wait");
                        Check(CachedPackages().SequenceEqual(cacheBeforePatch), "Downloaded for a different game version");
                        Unchanged();
                    }
                    finally { File.WriteAllBytes(xml, savedXml); }
                    ui.RequestExit();
                    Console.WriteLine("OK  Changed client version restored the window with an error and no installation");

                    // A second updater finishes while the user is still in the game. With an empty
                    // cache and no source, any attempt to fetch the same update again would fail.
                    Reopen();
                    SelectUpdate();
                    var alreadyInstalled = SubmitAndHide();
                    var source = Path.Combine(here, catalog.tag, item.file);
                    var latest = Path.Combine(folderForMods, item.file);
                    var parked = Path.Combine(here, "old-package");
                    var cacheDir = Path.Combine(here, "sandbox", "cache");
                    var parkedCache = Path.Combine(here, "parked-cache");
                    if (Directory.Exists(cacheDir)) Directory.Move(cacheDir, parkedCache);
                    File.Move(original, parked);
                    File.Move(source, latest);
                    try
                    {
                        var stamp = File.GetLastWriteTimeUtc(latest);
                        gameOpen = false;
                        ui.ResumeAfterExit();
                        Wait(() => !ui.Waiting && !ui.Downloading && list.IsEnabled, "Already updated client still waiting");
                        Check(!ui.Closed && ui.HiddenToTray && alreadyInstalled.Visible && !Directory.Exists(cacheDir) &&
                              File.GetLastWriteTimeUtc(latest) == stamp, "Downloaded or rewrote an up-to-date package");
                        alreadyInstalled.TestRestore();
                        Pump();
                        Check(!ui.Closed && !ui.HiddenToTray && !alreadyInstalled.Visible && !ui.ReadyToInstall,
                              "Could not restore a completed wait");
                        ui.RequestExit();
                    }
                    finally
                    {
                        File.Move(latest, source);
                        File.Move(parked, original);
                        if (Directory.Exists(parkedCache) && !Directory.Exists(cacheDir)) Directory.Move(parkedCache, cacheDir);
                    }
                    Unchanged();
                    Console.WriteLine("OK  Update completed during tray wait, no repeat download or write");

                    Reopen();
                    SelectUpdate();
                    SubmitAndWait();
                    RefreshWhileWaiting(true, testNews: false);
                    Click(apply);
                    Wait(() => !ui.Waiting && list.IsEnabled, "Could not cancel after a version change");
                    CheckNewerOffered();
                    Click(Get<Button>("Check"));
                    CheckNewerOffered();
                    Unchanged();
                    ui.RequestExit();
                    Console.WriteLine("OK  Cancelled wait revealed newer update without installing or selecting it");

                    Reopen();
                    SelectUpdate();
                    SubmitAndWait();
                    string liveCatalog = Path.Combine(here, catalog.tag, "catalog.json");
                    var initialCatalog = File.ReadAllBytes(liveCatalog);
                    try
                    {
                        File.Copy(Path.Combine(here, "withdrawn.json"), liveCatalog, true);
                        void ExitGame() { gameOpen = false; ui.ResumeAfterExit(); }
                        if (args.Contains("--delete-old")) DuringDiscovery(ExitGame);
                        else
                        {
                            BeginDeferredCheck();
                            OpenUpdates();
                            CheckWaiting();
                            ExitGame();
                        }
                        Check(!ui.Waiting && !ui.Downloading && !ui.ReadyToInstall &&
                              Get<TextBlock>("Status").Text.Contains("снят с публикации"),
                              "Withdrawn update must stop the pending installation");
                        Unchanged();
                    }
                    finally { File.WriteAllBytes(liveCatalog, initialCatalog); }
                    ui.RequestExit();
                    Console.WriteLine("OK  Withdrawn update stopped before installation");

                    Reopen();
                    SelectUpdate();
                    bool discard = args.Contains("--delete-old");
                    Get<CheckBox>("DeleteOldVersions").IsChecked = discard;
                    Directory.CreateDirectory(folder);
                    Save("delete-old-versions", 960, 560);
                    var option = Get<CheckBox>("DeleteOldVersions");
                    var square = (Border)option.Template.FindName("Box", option);
                    Check(option.ActualWidth + option.Margin.Left + option.Margin.Right >= option.DesiredSize.Width - 1 &&
                          option.TranslatePoint(new Point(option.ActualWidth, 0), root).X <
                          Get<Button>("Reset").TranslatePoint(new Point(), root).X, "Clipped delete checkbox");
                    Check(option.Foreground.ToString() == "#FFFF7884" && square.BorderBrush.ToString() == "#FFFF6C79" &&
                          square.Background.ToString() == (discard ? "#FFFF6C79" : "#FF25151D"), "Wrong checkbox color");
                    SubmitAndWait();
                    Check(option.IsChecked == discard, "Lost backup policy while waiting");
                    RefreshWhileWaiting(discard, testNews: true);
                    if (discard)
                    {
                        try
                        {
                            File.Copy(newerCatalog, liveCatalog, true);
                            using (var worker = new Mutex(false, @"Local\EnchantressII_Modpack_Install"))
                            {
                                Check(worker.WaitOne(0), "Another installer is already running");
                                try
                                {
                                    DuringDiscovery(() => {
                                        gameOpen = false;
                                        ui.ResumeAfterExit();
                                        Check(!ui.Waiting, "Game exit blocked by catalog request");
                                    });
                                    Wait(() => !w.IsEnabled, "Deferred queue did not reach the installation phase");
                                    Thread.Sleep(150);
                                    Pump();
                                    Check(!w.IsEnabled && !File.Exists(latest), "Overlapping update lost the queue or wrote a file");
                                }
                                finally { worker.ReleaseMutex(); }
                            }
                        }
                        finally { File.WriteAllBytes(liveCatalog, initialCatalog); }
                    }
                    else gameOpen = false;
                    Wait(() => !ui.Waiting && !ui.Downloading && w.IsEnabled && list.IsEnabled &&
                         File.Exists(Path.Combine(folderForMods, item.file)), "Timed installation did not finish");
                    Pump();
                    Check(!ui.Closed && !ui.HiddenToTray && ui.Tray?.Visible != true &&
                          !ui.ReadyToInstall && !File.Exists(original), "Deferred install closed or hid the window");
                    Check(!File.Exists(Path.Combine(folderForMods, newer.file)) &&
                          File.ReadAllBytes(latest).SequenceEqual(File.ReadAllBytes(source)),
                          "Deferred installation did not use the confirmed package");
                    CheckNewerOffered();
                    ui.RequestExit();
                    Console.WriteLine("OK  Timed resume installed only the confirmed package and offered its replacement");

                    Reopen();
                    OpenUpdates();
                    Check(list.Children.Count == 0 && !apply.IsEnabled, "Update still offered after restart");
                    var result = Get<StackPanel>("CheckStatus");
                    Check(Get<DockPanel>("UpdateOptions").IsAncestorOf(result) && result.Visibility == Visibility.Visible &&
                          Get<System.Windows.Shapes.Path>("CheckOk").Visibility == Visibility.Visible &&
                          Get<TextBlock>("CheckResult").Text == "Все моды обновлены" &&
                          Get<Border>("EmptyPanel").Visibility == Visibility.Collapsed, "Expected inline success by Check");
                    Get<RadioButton>("Mods").IsChecked = true;
                    Check(result.Visibility == Visibility.Collapsed, "Update status leaked onto another tab");
                    var installedCache = CachedPackages();
                    foreach (string key in new[] { "Rancorous", "PenetrationMarker", "Reticle" })
                    {
                        var mod = catalog.items.Single(i => i.key == "EnchantressII_" + key);
                        Check(!mod.camo && !mod.IsObject, "Expected mod " + key);
                        var entry = Card(mod);
                        var pick = CardCheckBox(entry);
                        var preview = CardPreview(entry);
                        Check(pick.IsEnabled && pick.IsChecked == false, "Expected selectable mod " + key);
                        if (key == "Rancorous") WaitForPoster(mod, preview);
                        pick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Check(pick.IsChecked == true, "Selection failed " + key);
                        if (key == "Rancorous")
                        {
                            var overlay = Get<Border>("PreviewOverlay");
                            Check(!ui.PreviewRequested(mod) && !ui.Downloading && overlay.Visibility == Visibility.Collapsed &&
                                  installedCache.SequenceEqual(CachedPackages()), "Selecting a mod fetched more than its poster");
                            // This isolated client has a poster but no GIF. A failed preview must keep the selection.
                            Click(preview);
                            Wait(() => Get<TextBlock>("PreviewStatus").Text.Contains("недоступен"), "Missing GIF did not fail cleanly");
                            Check(overlay.Visibility == Visibility.Visible && Get<Image>("PreviewImage").Source == null,
                                  "Missing GIF left a stale image");
                            Click(Get<Button>("PreviewClose"));
                            Check(pick.IsChecked == true && overlay.Visibility == Visibility.Collapsed, "Lost choice after failed preview");
                        }
                    }
                    Pump();
                    Check(apply.IsEnabled && ui.ReadyToInstall && !ui.Downloading &&
                          installedCache.SequenceEqual(CachedPackages()), "Selecting mods fetched packages");
                    gameOpen = true;
                    int livePrompts = 0;
                    InstallDialog.TestDialog = dialog => { livePrompts++; Answer(dialog, "Установить сейчас", false); };
                    ui.HoldDownloads(() => {
                        Click(apply);
                        Wait(() => ui.Downloading, "Expected active package downloads");
                        var entry = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
                        CheckReadOnlyCard(entry, true);
                        Click(CardCheckBox(Card(entry)));
                        Click(CardPreview(Card(entry)));
                        Check(Get<Border>("PreviewOverlay").Visibility == Visibility.Visible && apply.IsEnabled &&
                              ui.Downloading && CardCheckBox(Card(entry)).IsChecked == true,
                              "Preview or disabled switch disturbed an active download");
                    });
                    Wait(() => !ui.Downloading && w.IsEnabled, "Immediate installation did not finish");
                    Check(Get<Border>("PreviewOverlay").Visibility == Visibility.Collapsed &&
                          Get<Image>("PreviewImage").Source == null, "Preview obscured installation result");
                    Console.WriteLine("OK  Public previews during checks, waiting and downloads with locked selection");
                    Check(livePrompts == 1 && !ui.HiddenToTray && !ui.Closed && ui.Tray?.Visible != true &&
                          Get<TextBlock>("Status").Text.Contains("Перезапустите игру"),
                          "Immediate choice did not lead to restart notice");
                    gameOpen = false;
                    InstallDialog.TestDialog = null;
                    Console.WriteLine("OK  Open game dialog, cancel, busy-file fallback, immediate install and restart notice");
                    Check(w.IsEnabled && !apply.IsEnabled, "Mod selection did not finish installing");
                    Console.WriteLine("OK  Selected Rancorous, PenetrationMarker and Reticle individually in WPF");
                    Get<RadioButton>("Updates").IsChecked = true;
                    Pump();
                    Check(autoUpdate.Visibility == Visibility.Visible && autoUpdate.IsChecked == false,
                          "Automatic updates must be opt-in");
                    foreach (bool enabled in new[] { true, false })
                    {
                        Check(autoUpdate.IsEnabled, "Automatic updates unavailable after installation");
                        autoUpdate.IsChecked = enabled;
                        autoUpdate.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Pump();
                        Get<RadioButton>("Mods").IsChecked = true;
                        Get<RadioButton>("Updates").IsChecked = true;
                        Pump();
                        Check(autoUpdate.IsChecked == enabled, "Automatic update option lost after changing tabs");
                    }
                    Console.WriteLine("OK  Automatic update enabled and disabled in isolated preview");
                    ui.RequestExit();
                    // Start with an empty in-memory cache and an already installed mod.
                    Reopen();
                    Get<RadioButton>("Mods").IsChecked = true;
                    var installedMod = catalog.items.Single(i => i.key == "EnchantressII_Rancorous");
                    var installedCard = Card(installedMod);
                    WaitForPoster(installedMod, CardPreview(installedCard));
                    Check(CardCheckBox(installedCard).IsChecked == true && !ui.ReadyToInstall,
                          "Expected installed mod without a pending selection");
                    Console.WriteLine("OK  Installed mod poster visible before interaction after restart");
                    ui.RequestExit();
                    Installer.TestClientRunning = null;
                    Console.WriteLine("OK  Update selected and installed in WPF");
                    return 0;
                }
                InstallDialog.TestDialog = dialog => Answer(dialog, "После закрытия игры", false,
                    Path.Combine(folder, "install-choice.png"));
                Check(InstallDialog.Ask(w, 3, @"C:\Games\World_of_Tanks_EU\mods\" + catalog.game, "") ==
                      InstallChoice.AfterExit, "Default choice not delivered");
                InstallDialog.TestDialog = null;
                void Layout(int width, int height)
                {
                    root.Measure(new Size(width, height));
                    root.Arrange(new Rect(0,0,width,height));
                    root.UpdateLayout();
                    Pump();
                    root.UpdateLayout();
                }
                void Save(string key, int width = 1120, int height = 820)
                {
                    Layout(width, height);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var output = new PngBitmapEncoder();
                    output.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(folder, key + ".png"))) output.Save(file);
                }
                void SaveList(string key, int count, int minHeight = 0)
                {
                    var viewer = Get<ScrollViewer>("Scroll");
                    viewer.ScrollToHome();
                    Layout(1120, 2600);
                    int height = Math.Max(minHeight, (int)Math.Ceiling(2600 - viewer.ViewportHeight + list.ActualHeight + 4));
                    Save(key, 1120, height);
                    var entries = list.Children.OfType<Border>().ToArray();
                    Check(entries.Length == count && entries.Select(b => (string)b.Tag).Distinct().Count() == count,
                          "Unexpected unique card count in " + key);
                    Check(viewer.ScrollableHeight < 0.1 && entries.All(b =>
                        b.TranslatePoint(new Point(), viewer).Y >= -1 &&
                        b.TranslatePoint(new Point(0, b.ActualHeight), viewer).Y <= viewer.ActualHeight + 1),
                        "Clipped cards in " + key);
                }
                void CheckPreviews(string tab, Item[] items)
                {
                    Get<RadioButton>(tab).IsChecked = true;
                    var overlay = Get<Border>("PreviewOverlay");
                    var previewImage = Get<Image>("PreviewImage");
                    var status = Get<TextBlock>("PreviewStatus");
                    var play = Get<Button>("PreviewPlay");
                    var restart = Get<Button>("PreviewRestart");
                    var close = Get<Button>("PreviewClose");
                    foreach (var item in items)
                    {
                        var entry = Card(item);
                        var box = CardCheckBox(entry);
                        var selected = box.IsChecked;
                        var preview = CardPreview(entry);
                        var poster = (Border)preview.Content;
                        if (HasModPoster(item)) WaitForPoster(item, preview);
                        preview.UpdateLayout();
                        var playIcon = (Border)poster.Child;
                        var center = playIcon.TranslatePoint(new Point(playIcon.ActualWidth / 2, playIcon.ActualHeight / 2), poster);
                        Check(playIcon.ActualWidth > 0 && Math.Abs(center.X - poster.ActualWidth / 2) <= 1 &&
                              Math.Abs(center.Y - poster.ActualHeight / 2) <= 1, "Off-center preview button " + item.key);
                        var previous = poster.Background;
                        Check(!item.camo || previous is ImageBrush, "Missing camo poster " + item.key);
                        preview.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                        Pump();
                        Check(overlay.Visibility == Visibility.Collapsed && previewImage.Source == null &&
                              !ui.PreviewRequested(item) && poster.Background == previous, "GIF on hover " + item.key);
                        preview.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                        Click(preview);
                        Check(overlay.Visibility == Visibility.Visible && Get<TextBlock>("PreviewTitle").Text == item.title &&
                              box.IsChecked == selected, "Preview changed selection or opened wrong item " + item.key);
                        Wait(() => previewImage.Source != null || status.Text.Contains("недоступен"), "Preview timeout " + item.key);
                        var frame = previewImage.Source;
                        Check(frame != null && play.Visibility == Visibility.Visible && status.Text == "",
                              "Could not load preview " + item.key + " " + status.Text);
                        Wait(() => previewImage.Source != frame, "Frozen GIF " + item.key);
                        Check(previewImage.Source != null && box.IsChecked == selected && !ui.Downloading,
                              "Playback failed or triggered an installation " + item.key);
                        string shot = item.key == "EnchantressII_Statistics" ? "preview-statistics" :
                                      item.key == "Plamen" ? "preview-camo" : item == doom ? "preview-doom" : null;
                        if (shot != null)
                        {
                            Save(shot, 1280, 900);
                            Click(play);
                            var paused = previewImage.Source;
                            Thread.Sleep(150);
                            Pump();
                            Check((string)play.Content == "Продолжить" && previewImage.Source == paused,
                                  "Pause failed for " + item.key);
                            Click(play);
                            Wait(() => previewImage.Source != paused, "Resume failed for " + item.key);
                            Click(restart);
                            Check((string)play.Content == "Пауза" && previewImage.Source != null,
                                  "Restart failed for " + item.key);
                        }
                        Click(close);
                        Pump();
                        Check(overlay.Visibility == Visibility.Collapsed && previewImage.Source == null &&
                              box.IsChecked == selected && !ui.ReadyToInstall, "Preview cleanup failed " + item.key);
                    }
                    Console.WriteLine("OK  " + tab + " • " + items.Length + " previews opened by button and played");
                }
                var previousCache = CachedPackages();
                Save("news",1120,620);
                var fire = Get<System.Windows.Shapes.Rectangle>("BrandFire");
                var mask = (BitmapSource)((ImageBrush)fire.OpacityMask).ImageSource;
                var bytes = new byte[mask.PixelWidth * mask.PixelHeight * 4];
                mask.CopyPixels(bytes,mask.PixelWidth * 4,0);
                byte Alpha(int x,int y) => bytes[4*(y*mask.PixelWidth+x)+3];
                Check(fire.Opacity==0 && Alpha(40,42)>240 && Alpha(67,63)>240 &&
                      Alpha(1,63)==0 && Alpha(53,53)==0 && Alpha(80,90)==0 && Alpha(96,70)==0,
                      "Logo mask must cover only the violet letter");
                var nickname = ((LinearGradientBrush)clan.Foreground).GradientStops;
                var idle = nickname[0].Color;
                void Hover(MainWindow.BrandTarget target, bool smooth=false) =>
                    MainWindow.SetBrandHover(fire,clan,idle,target,smooth);
                Check(idle==Color.FromRgb(0x8B,0x6D,0xFF) && nickname.All(s=>s.Color==idle),"Wrong resting colour");
                Hover(MainWindow.BrandTarget.Logo);
                Check(fire.Opacity==1 && nickname.All(s=>s.Color==idle),"Logo hover changed nickname");
                Save("brand-hover",1120,620);
                Hover(MainWindow.BrandTarget.None,true);
                Hover(MainWindow.BrandTarget.Nickname,true);
                Check(fire.Opacity==0,"Logo still lit while crossing to nickname");
                Wait(()=>nickname.All(s=>s.Color.R>s.Color.G && s.Color.G>s.Color.B),"Nickname did not turn orange");
                Save("nickname-hover",1120,620);
                Hover(MainWindow.BrandTarget.Logo,true);
                Check(nickname.All(s=>s.Color==idle),"Nickname still lit while crossing to logo");
                Hover(MainWindow.BrandTarget.None);
                Check(fire.Opacity==0 && nickname.All(s=>s.Color==idle),"Deactivation left a hover colour");
                Hover(MainWindow.BrandTarget.Logo);
                Hover(MainWindow.BrandTarget.None,true);
                Wait(()=>fire.Opacity==0 && nickname.All(s=>s.Color==idle),"Pointer left but brand did not reset");
                Console.WriteLine("OK  Independent logo and nickname hover, intact gear, interrupted transitions and reset");
                CheckPreviews("Mods", catalog.items.Where(i => !i.camo && !i.IsObject).ToArray());
                CheckPreviews("Objects", objects);
                CheckPreviews("Camo", catalog.items.Where(i => i.camo).ToArray());
                Check(previousCache.SequenceEqual(CachedPackages()), "Preview downloaded a mod package");
                Get<RadioButton>("Camo").IsChecked = true;
                SaveList("styles-full", catalog.items.Count(i => i.camo));
                Save("camouflage");
                Save("camouflage-1269", WideWidth, WideHeight);
                void CheckTab(IEnumerable<Item> items)
                {
                    var actual = list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(f => f);
                    Check(actual.SequenceEqual(items.Select(i => i.file).OrderBy(f => f)),
                          "Tab contains missing, duplicate or unrelated packages");
                }
                void ToggleAll(bool expected)
                {
                    Click(all);
                    var boxes = list.Children.OfType<Border>().Select(CardCheckBox)
                        .Where(box => box.IsEnabled).ToArray();
                    Check(boxes.Length > 0 && all.IsChecked == expected && boxes.All(box => box.IsChecked == expected),
                          "Select or clear all missed a card");
                }
                CheckTab(catalog.items.Where(i => i.camo));
                all.ApplyTemplate();
                var marks = (System.Windows.Shapes.Path)all.Template.FindName("Marks", all);
                var emptyMarks = marks.Data.ToString();
                ToggleAll(true);
                var fullMarks = marks.Data.ToString();
                ToggleAll(false);
                Check(fullMarks != emptyMarks && marks.Data.ToString() == emptyMarks, "Select-all icon did not reset");
                Pump();
                var first = CardCheckBox((Border)list.Children[0]);
                first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(marks.Data.ToString() != fullMarks && marks.Data.ToString() != emptyMarks, "Missing partial selection icon");
                Check(first.IsChecked == true && all.IsChecked == null && Get<Button>("Apply").IsEnabled &&
                    ui.ReadyToInstall && !ui.Downloading, "Single selection");
                Save("selected");
                Get<RadioButton>("Mods").IsChecked = true;
                CheckTab(catalog.items.Where(i => !i.camo && !i.IsObject));
                Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Get<RadioButton>("Objects").IsChecked = true;
                CheckTab(objects);
                Save("objects", 1120, 620);
                foreach (var item in objects)
                {
                    var card=Card(item);
                    var title=(TextBlock)LogicalTreeHelper.FindLogicalNode(card,"CardTitle");
                    Check(Math.Abs(title.TranslatePoint(new Point(),card).X-61)<1.5 &&
                          CardPreview(card).ActualWidth>0, "Unexpected icon gap or missing 3D preview");
                }
                var camera = objects.Single(i => i.key == "__EnchantressII_Update_Camera");
                Check(Card(camera) != Card(doom), "Expected separate Update Camera and DOOM cards");
                Check(all.IsEnabled && all.IsChecked == false, "Objects selection should start empty");
                ToggleAll(true);
                Get<RadioButton>("Mods").IsChecked = true;
                Check(all.IsChecked == false, "Object selection affected mods");
                Get<RadioButton>("Objects").IsChecked = true;
                Check(all.IsChecked == true, "Object selection lost after changing tabs");
                ToggleAll(false);
                Check(all.IsChecked == false && !Get<Button>("Apply").IsEnabled, "Clear objects failed");
                Console.WriteLine("OK  Complete tabs, separate DOOM and Update Camera cards, select all and clear");
                Get<RadioButton>("Mods").IsChecked = true;
                var additions = new [] {"Rancorous", "PenetrationMarker", "Reticle"};
                var cards = list.Children.OfType<Border>().Where(b =>
                    additions.Any(k => ((string)b.Tag).StartsWith("EnchantressII_" + k + "_"))).ToArray();
                Check(cards.Length == additions.Length, "New mods missing from the list");
                foreach (var card in cards)
                    Click(CardCheckBox(card));
                Check(ui.ReadyToInstall && !ui.Downloading, "Mod selection not ready");
                Get<ScrollViewer>("Scroll").ScrollToVerticalOffset(cards[0].TranslatePoint(new Point(), list).Y);
                Pump();
                Save("additions");
                Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Get<RadioButton>("Updates").IsChecked = true;
                for (int j=0; j<200 && !Get<Button>("Check").IsEnabled; j++) { Thread.Sleep(10); Pump(); }
                foreach (var card in list.Children.OfType<Border>()) CheckUpdateCard(card);
                Check(autoUpdate.Visibility == Visibility.Visible && autoUpdate.IsChecked == false,
                      "Automatic updates not offered as opt-in on Updates");
                Save("updates-idle");
                var clean = Get<Button>("CleanOld");
                Layout(960, 560);
                Check(clean.Visibility == Visibility.Visible && clean.IsEnabled &&
                      clean.TranslatePoint(new Point(clean.ActualWidth, 0), root).X <
                      Get<Button>("Apply").TranslatePoint(new Point(), root).X, "Cleanup button overlaps Apply");
                var fixture = catalog.items.First(i => i.key == "EnchantressII_EquipmentTransfer");
                var oldFolder = Path.Combine(hereRoot, "sandbox", "Client", "mods", "2.3.0.0");
                var saveFolder = Path.Combine(hereRoot, "sandbox", "Client", "EnchantressII_Backups", "20261223-001122-123456abcdef");
                var paths = new[] { oldFolder, saveFolder }.Select(d => Path.Combine(d, fixture.file)).ToArray();
                var package = Path.Combine(hereRoot, catalog.tag, fixture.file);
                if (File.Exists(package) && paths.All(f => !File.Exists(f)))
                {
                    bool inspected = false;
                    try
                    {
                        foreach (var f in paths) { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.Copy(package, f); }
                        MainWindow.TestCleanup = (dialog, patches, backups, remove) => {
                            Check(patches.IsChecked == true && backups.IsChecked == false && remove.IsEnabled, "Backup opt-in");
                            var panel = (FrameworkElement)dialog.Content;
                            panel.Measure(new Size(680,460));
                            panel.Arrange(new Rect(0,0,680,460));
                            panel.UpdateLayout();
                            var bmp = new RenderTargetBitmap(680,460,96,96,PixelFormats.Pbgra32);
                            bmp.Render(panel);
                            var png = new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(bmp));
                            using (var file = File.Create(Path.Combine(folder,"cleanup.png"))) png.Save(file);
                            patches.IsChecked = false;
                            patches.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            Check(!remove.IsEnabled, "Empty cleanup choice");
                            backups.IsChecked = true;
                            backups.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            inspected = remove.IsEnabled;
                            return false;
                        };
                        Click(clean);
                        Wait(() => w.IsEnabled && clean.IsEnabled, "Cleanup dialog still open");
                        Check(inspected && paths.All(File.Exists), "Canceled cleanup deleted files");
                        Console.WriteLine("OK  Cleanup UI at 960px, backup opt-in and cancel");
                    }
                    finally
                    {
                        MainWindow.TestCleanup = null;
                        foreach (var f in paths) if (File.Exists(f)) File.Delete(f);
                    }
                }
                var pending = list.Children.OfType<Border>().Where(b =>
                    additions.Any(k => ((string)b.Tag).StartsWith("EnchantressII_" + k + "_"))).ToArray();
                foreach (var card in pending)
                    Click(CardCheckBox(card));
                Check(pending.Length == 0 || (ui.ReadyToInstall && Get<TextBlock>("ApplyLabel").Text == "Обновить"), "Update selection");
                SaveList("updates", int.Parse(Get<TextBlock>("UpdateCount").Text), 840);
                var styles = catalog.items.Where(i => i.camo).Select(i => i.file).ToArray();
                var updateTypes = list.Children.OfType<Border>().Select(b => styles.Contains((string)b.Tag)).ToArray();
                Check(updateTypes.SequenceEqual(updateTypes.OrderBy(s => s)), "Updates should group styles at the bottom");
                Check(!ui.Downloading && previousCache.SequenceEqual(CachedPackages()), "Selection fetched a package");
                Console.WriteLine("OK  Native UI, Settings preset, previews, selection without downloads and tabs");
                ui.RequestExit();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
