using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Pack
{
    internal static class Discovery
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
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
        public static int Main()
        {
            try
            {
                string here = AppDomain.CurrentDomain.BaseDirectory;
                Check(File.Exists(Path.Combine(here, "isolated-test")), "Run tests/discovery.py in a disposable directory");
                var original = Catalog.BuiltIn();
                var latest = Path.Combine(here, original.tag, "catalog.json");
                var next = Path.Combine(here, "next.json");
                var mods = Path.Combine(here, "sandbox", "Client", "mods", original.game);
                var cache = Path.Combine(here, "sandbox", "cache");
                Check(!Directory.EnumerateFileSystemEntries(mods).Any() && !Directory.Exists(cache),
                      "Expected an empty, isolated client");
                Catalog Read(string path)
                {
                    using (var stream = File.OpenRead(path)) return Catalog.Read(stream);
                }
                var future = Read(latest);
                var added = future.items.Where(i => !original.items.Any(b => b.id == i.id)).ToArray();
                Check(added.Length == 3 && original.tag != future.tag, "Expected three new IDs in a future release");
                var addon = added.Single(i => i.key == "EnchantressII_TestAddon");
                var camo = added.Single(i => i.key == "TestCamo");
                var obj = added.Single(i => i.key == "EnchantressII_TestObject");
                var updated = Read(next).items.Single(i => i.id == camo.id);
                Check(!typeof(Discovery).Assembly.GetManifestResourceNames().Contains(camo.preview),
                      "The test needs a camouflage without a built-in preview");

                var app = new Application();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var ui = new MainWindow(true);
                var window = ui.window;
                T Get<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                var list = Get<Grid>("List");
                var search = Get<TextBox>("Search");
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
                    search.Clear();
                    Get<RadioButton>(name).IsChecked = true;
                    Pump();
                }
                void Inventory(params Item[] expected)
                {
                    var files = Directory.EnumerateFiles(mods, "*.wotmod", SearchOption.AllDirectories)
                        .Select(f => Path.GetFileName(f)).OrderBy(n => n);
                    Check(files.SequenceEqual(expected.Select(i => i.file).OrderBy(n => n)), "Unexpected installed packages");
                }
                void Page(string tab, string counter, Item item, int count)
                {
                    Tab(tab);
                    var files = list.Children.OfType<Border>().Select(b => (string)b.Tag).ToArray();
                    Check(files.Length == count && files.Distinct().Count() == count &&
                          Get<TextBlock>(counter).Text == count.ToString(), "Wrong count or duplicates on " + tab);
                    Check(new[] { addon, camo, updated, obj }.Count(i => files.Contains(i.file)) == 1 && files.Contains(item.file),
                          "New package on wrong tab: " + item.key);
                    foreach (var query in new[] { item.title, item.key.ToLowerInvariant() })
                    {
                        search.Text = query;
                        Check(list.Children.Count == 1 && (string)((Border)list.Children[0]).Tag == item.file,
                              "Search failed for " + query);
                    }
                }
                void CheckPages(Item style)
                {
                    Page("Mods", "ModCount", addon, original.items.Count(i => !i.camo && !i.IsObject) + 1);
                    Page("Camo", "CamoCount", style, original.items.Count(i => i.camo) + 1);
                    Page("Objects", "ObjectCount", obj, original.items.Count(i => i.IsObject) + 1);
                }
                void Pick(string tab, Item item)
                {
                    Tab(tab);
                    var row = list.Children.OfType<Border>().Single(b => (string)b.Tag == item.file);
                    var box = ((DockPanel)row.Child).Children.OfType<CheckBox>().Single();
                    Check(box.IsEnabled && box.IsChecked == false, "New package must be opt-in: " + item.key);
                    box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(box.IsChecked == true, "Selection failed: " + item.key);
                }
                void Install(bool update)
                {
                    Wait(() => apply.IsEnabled, "Package download timed out");
                    Check(ui.ReadyToInstall, "Download failed: " + Get<TextBlock>("Status").Text);
                    Check(Get<TextBlock>("ApplyLabel").Text == (update ? "Обновить" : "Установить"),
                          "Wrong action for selection");
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Wait(() => window.IsEnabled && !apply.IsEnabled, "Installation did not complete");
                }

                Sync(true);
                CheckPages(camo);
                Sync();
                CheckPages(camo);
                Tab("Updates");
                Check(list.Children.Count == 0 && !apply.IsEnabled, "Uninstalled items offered as updates");
                Check(!Directory.Exists(cache) || !Directory.EnumerateFiles(cache, "*.pkg").Any(),
                      "Discovery fetched an unselected package");
                Inventory();
                Pick("Mods", addon);
                Install(false);
                Inventory(addon);
                Check(!File.Exists(Path.Combine(cache, camo.sha256 + ".pkg")) &&
                      !File.Exists(Path.Combine(cache, obj.sha256 + ".pkg")), "Unselected downloads");
                Pick("Camo", camo);
                Pick("Objects", obj);
                Install(false);
                Inventory(addon, camo, obj);
                Console.WriteLine("OK  Three new IDs in WPF, localized search, missing preview and selective installation");

                File.Copy(next, latest, true);
                Sync(true);
                Sync();
                Tab("Camo");
                var newCard = list.Children.OfType<Border>().Single(b => (string)b.Tag == updated.file);
                var preview = ((DockPanel)newCard.Child).Children.OfType<Border>().Single();
                Wait(() => preview.Background is System.Windows.Media.ImageBrush brush && brush.Opacity == 1,
                      "New PNG was not loaded from the release");
                Tab("Updates");
                Check(list.Children.Count == 1 && (string)((Border)list.Children[0]).Tag == updated.file,
                      "Expected one update for the new camouflage ID");
                Inventory(addon, camo, obj);
                Pick("Updates", updated);
                Install(true);
                Inventory(addon, updated, obj);
                Sync();
                Check(list.Children.Count == 0 && !apply.IsEnabled, "Installed upgrade still offered");
                CheckPages(updated);
                window.Close();
                Console.WriteLine("OK  Same application recognized the new version without duplicate cards");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
