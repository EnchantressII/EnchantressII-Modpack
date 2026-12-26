using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pack
{
    internal static class Discovery
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        static CheckBox CardCheckBox(Border card)
        {
            return LogicalTreeHelper.FindLogicalNode(card, "CardCheck") as CheckBox
                ?? throw new InvalidOperationException("Missing CardCheck for " + card.Tag);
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
            var clock = Stopwatch.StartNew();
            do
            {
                Pump();
                if (done()) return;
                Thread.Sleep(10);
            } while (clock.Elapsed < TimeSpan.FromSeconds(10));
            throw new TimeoutException(operation);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string here = AppDomain.CurrentDomain.BaseDirectory;
                Check(File.Exists(Path.Combine(here, "isolated-test")), "Run tests/discovery.py in a disposable directory");
                var original = Catalog.BuiltIn();
                if (args.SequenceEqual(new[] { "--installer-tag" }))
                {
                    Console.WriteLine(original.InstallerTag);
                    return 0;
                }
                var latest = Path.Combine(here, original.tag, "catalog.json");
                var next = Path.Combine(here, "next.json");
                var mods = Path.Combine(here, "sandbox", "Client", "mods", original.game);
                var cache = Path.Combine(here, "sandbox", "cache");
                bool restart = args.SequenceEqual(new[] { "--restart" });
                bool current = args.SequenceEqual(new[] { "--current-news" });
                var clockPath = Path.Combine(here, "first-utc.txt");
                if (!restart)
                {
                    Check((args.Length == 0 || current) && !Directory.EnumerateFileSystemEntries(mods).Any() && !Directory.Exists(cache),
                          "Expected an empty, isolated client");
                    File.WriteAllText(clockPath, (DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond).ToString());
                }
                var firstSeen = new DateTime(long.Parse(File.ReadAllText(clockPath)) * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                var now = restart ? firstSeen.AddMinutes(1439) : firstSeen;
                Catalog Read(string path)
                {
                    using (var stream = File.OpenRead(path)) return Catalog.Read(stream);
                }
                var future = Read(latest);

                var app = new Application();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var ui = new MainWindow(true, null, () => now);
                var window = ui.window;
                T Get<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                var list = Get<Grid>("List");
                Check(window.FindName("Search") == null && window.FindName("Hint") == null, "Search controls still present");
                var apply = Get<Button>("Apply");
                void Sync(bool background = false)
                {
                    var task = ui.CheckForUpdates(background);
                    Wait(() => task.IsCompleted, "Timed out checking the local feed");
                    task.GetAwaiter().GetResult();
                    Check(Get<Button>("Check").IsEnabled, "Update check has not finished");
                }
                void Tab(string name)
                {
                    Get<RadioButton>(name).IsChecked = true;
                    Pump();
                    if (name == "Updates")
                        foreach (var card in list.Children.OfType<Border>())
                            Check(LogicalTreeHelper.FindLogicalNode(card, "CardGear") == null,
                                  "Settings button on Updates: " + card.Tag);
                }
                void Save(string name)
                {
                    const int width = 1120, height = 650;
                    var root = (FrameworkElement)window.Content;
                    root.Measure(new Size(width, height));
                    root.Arrange(new Rect(0, 0, width, height));
                    root.UpdateLayout();
                    Pump();
                    root.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var output = new PngBitmapEncoder();
                    output.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(here, name + ".png"))) output.Save(file);
                }
                void News(params Item[] expected)
                {
                    if (now < firstSeen.AddDays(1))
                        expected = expected.Concat(original.items.Where(i => original.newIds.Contains(i.id))).ToArray();
                    var news = Get<RadioButton>("News");
                    if (expected.Length == 0)
                    {
                        Check(news.Visibility == Visibility.Collapsed && news.IsChecked != true &&
                              Get<TextBlock>("NewsCount").Text == "0", "Empty News tab must be hidden");
                        Check(Get<RadioButton>("Mods").IsChecked == true && list.Children.Count > 0,
                              "Expected Mods instead of an empty News page");
                        return;
                    }
                    Check(news.Visibility == Visibility.Visible, "News tab missing for new packages");
                    Tab("News");
                    var styles = expected.Where(i => i.camo).Select(i => i.file).ToArray();
                    Check(list.Children.OfType<Border>().Skip(expected.Length - styles.Length)
                              .All(b => styles.Contains((string)b.Tag)), "New styles should follow other new packages");
                    var files = list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(n => n).ToArray();
                    var count = Get<TextBlock>("NewsCount").Text;
                    Check(files.SequenceEqual(expected.Select(i => i.file).OrderBy(n => n)),
                          "Wrong news at " + (now - firstSeen) + ": " + string.Join(", ", files));
                    Check(count == expected.Length.ToString(),
                          "Wrong news count at " + (now - firstSeen) + ": " + count);
                    Check(list.ColumnDefinitions.Count == 2, "News needs two catalog columns");
                    int cell = 0;
                    foreach (var card in list.Children.OfType<Border>())
                    {
                        var item = expected.Single(i => i.file == (string)card.Tag);
                        int span = item.IsObject ? 2 : 1;
                        if (item.IsObject && cell % 2 != 0) cell++;
                        Check(Grid.GetRow(card) == cell / 2 && Grid.GetColumn(card) == cell % 2 &&
                              Grid.GetColumnSpan(card) == span, "Wrong News card placement: " + item.key);
                        cell += span;
                        var title = LogicalTreeHelper.FindLogicalNode(card, "CardTitle") as TextBlock;
                        var status = LogicalTreeHelper.FindLogicalNode(card, "CardStatus") as TextBlock;
                        var preview = LogicalTreeHelper.FindLogicalNode(card, "CardPreview") as Button;
                        Check(card.Child is Grid && title != null && status != null && title.Parent == status.Parent &&
                              preview?.Content is Border && preview.Visibility == Visibility.Visible &&
                              CardCheckBox(card).Visibility == Visibility.Visible,
                              "News must use the catalog title, status and preview: " + item.key);
                    }
                }
                void PreviewLoaded(Item item)
                {
                    var row = list.Children.OfType<Border>().Single(b => (string)b.Tag == item.file);
                    var preview = (Button)LogicalTreeHelper.FindLogicalNode(row,"CardPreview");
                    Wait(() => preview.Content is Border tile && tile.Background is ImageBrush brush &&
                             brush.Opacity == 1 && brush.ImageSource != window.Icon,
                         "New PNG was not loaded from the release");
                }
                void Inventory(params Item[] expected)
                {
                    var files = Directory.EnumerateFiles(mods, "*.wotmod", SearchOption.AllDirectories)
                        .Select(f => Path.GetFileName(f)).OrderBy(n => n);
                    Check(files.SequenceEqual(expected.Select(i => i.file).OrderBy(n => n)), "Unexpected installed packages");
                }
                void Page(string tab, string counter, Item item)
                {
                    Tab(tab);
                    var expected = original.items.Where(i => i.camo == item.camo && i.IsObject == item.IsObject)
                        .Select(i => i.file).Concat(new[] { item.file }).OrderBy(f => f).ToArray();
                    var actual = list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(f => f);
                    Check(actual.SequenceEqual(expected) && Get<TextBlock>(counter).Text == expected.Length.ToString(),
                          "Missing, duplicate or misplaced package on " + tab);
                }
                CheckBox Choice(string tab, Item item)
                {
                    Tab(tab);
                    var row = list.Children.OfType<Border>().Single(b => (string)b.Tag == item.file);
                    return CardCheckBox(row);
                }
                void Pick(string tab, Item item)
                {
                    var box = Choice(tab, item);
                    Check(box.IsEnabled && box.IsChecked == false, "New package must be opt-in: " + item.key);
                    box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(box.IsChecked == true, "Selection failed: " + item.key);
                    Pump();
                    Check(!ui.Downloading && !File.Exists(Path.Combine(cache, item.sha256 + ".pkg")),
                          "Selection started a package download: " + item.key);
                }
                void Install(bool update)
                {
                    Check(apply.IsEnabled && ui.ReadyToInstall && !ui.Downloading, "Selection not ready");
                    Check(Get<TextBlock>("ApplyLabel").Text == (update ? "Обновить" : "Установить"),
                          "Wrong action for selection");
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Wait(() => !ui.Downloading && window.IsEnabled && !apply.IsEnabled, "Installation did not complete");
                }

                Check(Get<RadioButton>(original.newIds.Length > 0 ? "News" : "Mods").IsChecked == true,
                      "Wrong initial tab for the built-in catalog");
                News();
                if (!restart) Save("news-first");
                Console.WriteLine("OK  Built-in additions before sync: " + string.Join(", ", original.newIds));
                var settings = original.items.Single(i => i.key == "Enchantress_Settings");
                var preset = Choice("Mods", settings);
                Check(preset.IsChecked == true && preset.IsEnabled && ui.ReadyToInstall && !ui.Downloading &&
                      Get<TextBlock>("Summary").Text == "Выбрано 1" &&
                      !File.Exists(Path.Combine(cache, settings.sha256 + ".pkg")), "Invalid default Settings selection");
                Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(!ui.ReadyToInstall && preset.IsChecked == false && !apply.IsEnabled, "Reset kept Settings");
                if (current)
                {
                    Check(original.InstallerTag == future.tag, "Expected an unchanged installer version");
                    var fresh = original.Resolve(future, original.game).Where(i => future.newIds.Contains(i.id)).ToArray();
                    var remote = fresh.Where(i => i.Discovered).ToArray();
                    Check(fresh.Length > 0 && fresh.Length == future.newIds.Length &&
                          fresh.Length == original.newIds.Length + remote.Length, "Invalid same-tag additions");
                    Sync(true);
                    News(remote);
                    Check(Get<Border>("InstallerBanner").Visibility == Visibility.Collapsed, "Unexpected installer update");
                    foreach (var item in fresh)
                    {
                        Pick("News", item);
                        PreviewLoaded(item);
                        Check(Thumbnails.Movie(original, item, true, CancellationToken.None).GetAwaiter().GetResult() != null,
                              "Invalid animation for " + item.key);
                    }
                    Save(remote.Length > 0 ? "news-remote" : "news-current");
                    Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    for (int i = 0; i < fresh.Length; i++)
                    {
                        Pick("News", fresh[i]);
                        Check(Choice("Mods", fresh[i]).IsChecked == true, "Selection missing from Mods");
                        Install(false);
                        Inventory(fresh.Take(i + 1).ToArray());
                        Sync();
                        Tab("Updates");
                        Check(Get<Border>("InstallerBanner").Visibility == Visibility.Collapsed &&
                              Get<TextBlock>("UpdateCount").Text == "0" && list.Children.Count == 0,
                              "Unexpected program or package update");
                    }
                    // This test feed contains just two simulated package updates at the same installer tag.
                    File.Copy(next, latest, true);
                    Sync();
                    Tab("Updates");
                    var names = Read(next).items.Where(i => future.newIds.Contains(i.id)).Select(i => i.file);
                    Check(Get<Border>("InstallerBanner").Visibility == Visibility.Collapsed &&
                          Get<TextBlock>("UpdateCount").Text == fresh.Length.ToString() &&
                          list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(n => n).SequenceEqual(names.OrderBy(n => n)),
                          "Expected only mod updates");
                    ui.RequestExit();
                    Console.WriteLine($"OK  {remote.Length} discovered, {fresh.Length} installed independently, " +
                                      "detected only mod updates at " + original.InstallerTag);
                    return 0;
                }
                var added = future.items.Where(i => !original.items.Any(b => b.id == i.id)).ToArray();
                Check(added.Length == 3 && original.tag != future.tag, "Expected three new IDs in a future release");
                var addon = added.Single(i => i.key == "EnchantressII_TestAddon");
                var camo = added.Single(i => i.key == "TestCamo");
                var obj = added.Single(i => i.key == "EnchantressII_TestObject");
                var updated = Read(next).items.Single(i => i.id == camo.id);
                Check(!typeof(Discovery).Assembly.GetManifestResourceNames().Contains(camo.preview),
                      "The test needs a camouflage without a built-in preview");
                void CheckPages(Item style)
                {
                    Page("Mods", "ModCount", addon);
                    Page("Camo", "CamoCount", style);
                    Page("Objects", "ObjectCount", obj);
                }
                Sync(true);
                Check(Get<RadioButton>("News").Visibility == Visibility.Visible &&
                      Get<RadioButton>("Mods").IsChecked == true, "Background additions changed the active tab");
                Tab("Updates");
                var button = Get<Button>("UpdateInstaller");
                Check(Get<Border>("InstallerBanner").Visibility == Visibility.Visible &&
                      Get<TextBlock>("InstallerVersion").Text.StartsWith(original.InstallerTag.Substring(1) + " ") &&
                      Get<TextBlock>("InstallerLatest").Text == future.tag.Substring(1) &&
                      Get<TextBlock>("UpdateCount").Text == "1" && button.IsEnabled &&
                      Get<Border>("EmptyPanel").Visibility == Visibility.Collapsed,
                      "New installer not detected on the background check");
                Check(!Directory.EnumerateFiles(here, "EnchantressII*.exe", SearchOption.AllDirectories).Any(),
                      "Program downloaded without consent");
                if (!restart) Save("installer-update");
                Console.WriteLine("OK  Background installer notice " + original.InstallerTag + " -> " + future.tag);
                News(addon, camo, obj);
                CheckPages(camo);
                if (!restart)
                {
                    File.Copy(Path.Combine(here, "illustrated.json"), latest, true);
                    Sync();
                    CheckPages(camo);
                    Tab("Updates");
                    Check(list.Children.Count == 0 && !apply.IsEnabled, "Uninstalled items offered as updates");
                    Check(!Directory.Exists(cache) || !Directory.EnumerateFiles(cache, "*.pkg").Any(),
                          "Discovery fetched an unselected package");
                    Inventory();
                    News(addon, camo, obj);
                    PreviewLoaded(camo);
                    Save("news-demo");
                    Pick("News", addon);
                    Tab("Updates");
                    Check(!button.IsEnabled, "Installer update available during active selection");
                    Check(Choice("Mods", addon).IsChecked == true, "News selection missing from Mods");
                    Install(false);
                    Inventory(addon);
                    News(addon, camo, obj);
                    Check(!File.Exists(Path.Combine(cache, camo.sha256 + ".pkg")) &&
                          !File.Exists(Path.Combine(cache, obj.sha256 + ".pkg")), "Unselected downloads");
                    Pick("Camo", camo);
                    Check(Choice("News", camo).IsChecked == true, "Camo selection missing from News");
                    Pick("News", obj);
                    Check(Choice("Objects", obj).IsChecked == true, "News selection missing from Objects");
                    Install(false);
                    Inventory(addon, camo, obj);
                    News(addon, camo, obj);
                    Tab("Camo");
                    now = firstSeen.AddHours(24);
                    ui.RefreshNewItems();
                    Pump();
                    Check(Get<RadioButton>("News").Visibility == Visibility.Collapsed &&
                          Get<RadioButton>("Camo").IsChecked == true, "Expiration changed an unrelated tab");
                    ui.RequestExit();
                    Console.WriteLine("OK  Three new IDs, complete tabs, remote preview and shared opt-in selection");
                    return 0;
                }

                // Reopen the very same sandbox in a new process at 23h59, then change one version.
                Inventory(addon, camo, obj);
                Sync();
                News(addon, camo, obj);
                File.Copy(next, latest, true);
                Sync(true);
                Sync();
                News(addon, updated, obj);
                Tab("Camo");
                PreviewLoaded(updated);
                Tab("Updates");
                Check(Get<TextBlock>("UpdateCount").Text == "2" && button.IsEnabled,
                      "Missing installer or mod update in total count");
                Check(list.Children.Count == 1 && (string)((Border)list.Children[0]).Tag == updated.file,
                      "Expected one update for the new camouflage ID");
                Inventory(addon, camo, obj);
                Pick("Updates", updated);
                Install(true);
                Inventory(addon, updated, obj);
                Sync();
                Check(list.Children.Count == 0 && !apply.IsEnabled, "Installed upgrade still offered");
                News(addon, updated, obj);
                now = firstSeen.AddHours(24);
                ui.RefreshNewItems();
                Pump();
                News();
                Check(list.Children.OfType<Border>().Any(b => (string)b.Tag == addon.file),
                      "Expired addition missing from Mods");
                Save("news-empty");
                Sync();
                News();
                CheckPages(updated);
                Inventory(addon, updated, obj);
                ui.RequestExit();
                Console.WriteLine("OK  Restart at 23h59, upgrade without duplicates, news expired at 24h only");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
