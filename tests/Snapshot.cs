using System;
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
    internal static class Snapshot
    {
        static void Check(bool success, string error)
        {
            if (!success) throw new Exception(error);
        }

        static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                var app = new Application();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                Uri opened = null;
                var ui = new MainWindow(true, uri => opened = uri);
                var w = ui.window;
                var clan = (System.Windows.Documents.Hyperlink)w.FindName("Clan");
                Check(opened == null && clan != null, "Unexpected navigation at startup");
                clan.DoClick();
                Check(opened?.AbsoluteUri == "https://eu.wargaming.net/clans/wot/500185545/", "GF1R3 link");
                Console.WriteLine("OK  Nickname opens the GF1R3 profile (test handler, no browser)");
                var root = (FrameworkElement)w.Content;
                T Get<T>(string name) where T : FrameworkElement => (T)w.FindName(name);
                var list = Get<Grid>("List");
                var search = Get<TextBox>("Search");
                var all = Get<CheckBox>("All");
                var autoUpdate = Get<CheckBox>("AutoUpdate");
                var news = Get<RadioButton>("News");
                Check(news.IsChecked == true && ((StackPanel)news.Parent).Children[0] == news, "News must be first and active");
                var catalog = Catalog.BuiltIn();
                void Answer(Window dialog, string answer, bool locked, string image = null)
                {
                    var panel = (DockPanel)dialog.Content;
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
                    void Wait(Func<bool> done, string operation)
                    {
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(12)) { Thread.Sleep(10); Pump(); }
                        Check(done(), operation);
                    }
                    void Reopen()
                    {
                        Check(ui.Closed, "Previous window still open");
                        ui = new MainWindow(true, uri => opened = uri);
                        w = ui.window;
                        list = Get<Grid>("List");
                        all = Get<CheckBox>("All");
                        search = Get<TextBox>("Search");
                        autoUpdate = Get<CheckBox>("AutoUpdate");
                        apply = Get<Button>("Apply");
                    }
                    void OpenUpdates()
                    {
                        Get<RadioButton>("Updates").IsChecked = true;
                        Wait(() => Get<Button>("Check").IsEnabled, "Update check has not finished");
                    }
                    void SelectUpdate()
                    {
                        OpenUpdates();
                        Check(list.Children.Count == 1, "Expected exactly one update");
                        var card = (Border)list.Children[0];
                        Check((string)card.Tag == item.file, "Expected TankMan update");
                        ((CheckBox)((DockPanel)card.Child).Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Wait(() => apply.IsEnabled && ui.ReadyToInstall, "Package not ready");
                    }
                    void Unchanged()
                    {
                        Check(File.ReadAllBytes(original).SequenceEqual(before) &&
                              Directory.GetFiles(folderForMods, "*.wotmod").Length == 1 &&
                              !Directory.Exists(Path.Combine(client, "EnchantressII_Backups")), "Unexpected client changes");
                    }
                    void CheckWaiting()
                    {
                        Check(!ui.Closed && w.IsEnabled && apply.IsEnabled && ui.ReadyToInstall &&
                              Get<TextBlock>("ApplyLabel").Text == "Отменить" &&
                              Get<TextBlock>("Status").Text.Contains("закрытия игры") && !list.IsEnabled &&
                              !Get<Button>("Check").IsEnabled && !all.IsEnabled, "Expected waiting state");
                    }
                    WaitTray SubmitAndWait()
                    {
                        gameOpen = true;
                        apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Wait(() => w.IsEnabled && ui.HiddenToTray && ui.Tray?.Visible == true, "Missing tray icon");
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
                        Check(!tray.Visible && !ui.HiddenToTray && !ui.Closed && list.IsEnabled && w.IsEnabled &&
                              ui.ReadyToInstall == keepSelection && apply.IsEnabled == keepSelection &&
                              Get<TextBlock>("ApplyLabel").Text != "Отменить", "Cancellation lost state or resumed");
                        Unchanged();
                    }
                    SelectUpdate();
                    int asked = 0;
                    InstallDialog.TestDialog = dialog => { asked++; Answer(dialog, "Отмена", false); };
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(asked == 1 && ui.ReadyToInstall && w.IsEnabled && list.IsEnabled && !ui.HiddenToTray &&
                          ui.Tray?.Visible != true && File.Exists(original),
                          "Dialog cancellation lost selection");
                    InstallDialog.TestDialog = dialog => {
                        asked++;
                        Answer(dialog, asked == 2 ? "Установить сейчас" : "После закрытия игры", asked == 3);
                    };
                    WaitTray fallback;
                    using (var held = File.Open(original, FileMode.Open, FileAccess.Read, FileShare.Read))
                        fallback = SubmitAndWait();
                    Check(asked == 3, "Missing fallback choice after locked file");
                    InstallDialog.TestDialog = dialog => Answer(dialog, "После закрытия игры", false);
                    Restore(fallback);
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    CheckCancelled(fallback, true);
                    var cancelled = SubmitAndWait();
                    // A delayed callback from the previous tray icon must not affect a new wait.
                    fallback.TestExit();
                    Check(cancelled.Visible && ui.HiddenToTray && !ui.Closed, "Stale tray exit cancelled a new wait");
                    cancelled.TestCancel();
                    CheckCancelled(cancelled, true);
                    var reset = SubmitAndWait();
                    Restore(reset);
                    Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    CheckCancelled(reset, false);
                    SelectUpdate();
                    var exited = SubmitAndWait();
                    exited.TestExit();
                    gameOpen = false;
                    ui.ResumeAfterExit();
                    Pump();
                    Check(ui.Closed && !exited.Visible, "Tray exit did not close the installer");
                    Unchanged();
                    Console.WriteLine("OK  Tray restore, cancel, reset and exit without installation");

                    Reopen();
                    SelectUpdate();
                    var failed = SubmitAndWait();
                    var xml = Path.Combine(client, "version.xml");
                    var savedXml = File.ReadAllBytes(xml);
                    try
                    {
                        File.WriteAllText(xml, "<version.xml><version>v.2.4.2.3</version><meta><realm>EU</realm></meta></version.xml>");
                        gameOpen = false;
                        ui.ResumeAfterExit();
                        Wait(() => !ui.HiddenToTray && !failed.Visible && w.IsEnabled, "Failed update left the UI hidden");
                        var status = Get<TextBlock>("Status");
                        Check(!ui.Closed && list.IsEnabled && status.Visibility == Visibility.Visible &&
                              (status.Text.Contains(catalog.game) || status.Text.IndexOf("верси", StringComparison.OrdinalIgnoreCase) >= 0),
                              "No client version warning after tray wait");
                        Unchanged();
                    }
                    finally { File.WriteAllBytes(xml, savedXml); }
                    w.Close();
                    Console.WriteLine("OK  Changed client version restored the window with an error and no installation");

                    Reopen();
                    SelectUpdate();
                    var timed = SubmitAndWait();
                    bool windowClosed = false;
                    w.Closed += (s, e) => windowClosed = true;
                    gameOpen = false;
                    Wait(() => windowClosed && ui.Closed, "Timed tray installation did not close the window");
                    Check(!timed.Visible && ui.Tray?.Visible != true && !File.Exists(original) &&
                          File.Exists(Path.Combine(folderForMods, item.file)), "Tray icon or update left behind");
                    Console.WriteLine("OK  Timed resume installed the update, removed tray icon and closed the window");

                    Reopen();
                    OpenUpdates();
                    Check(list.Children.Count == 0 && !apply.IsEnabled, "Update still offered after restart");
                    Get<RadioButton>("Mods").IsChecked = true;
                    foreach (string key in new[] { "Rancorous", "PenetrationMarker", "Reticle" })
                    {
                        var mod = catalog.items.Single(i => i.key == "EnchantressII_" + key);
                        Check(!mod.camo && !mod.IsObject, "Expected mod " + key);
                        search.Text = key;
                        Check(list.Children.Count == 1, "Search by mod name " + key);
                        var entry = (Border)list.Children[0];
                        Check((string)entry.Tag == mod.file, "Unexpected mod " + key);
                        var pick = (CheckBox)((DockPanel)entry.Child).Children[0];
                        Check(pick.IsEnabled && pick.IsChecked == false, "Expected selectable mod " + key);
                        pick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Check(pick.IsChecked == true, "Selection failed " + key);
                    }
                    search.Clear();
                    Wait(() => apply.IsEnabled && ui.ReadyToInstall, "Downloads not ready");
                    gameOpen = true;
                    int livePrompts = 0;
                    InstallDialog.TestDialog = dialog => { livePrompts++; Answer(dialog, "Установить сейчас", false); };
                    apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Wait(() => w.IsEnabled, "Immediate installation did not finish");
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
                    w.Close();
                    Installer.TestClientRunning = null;
                    Console.WriteLine("OK  Update selected and installed in WPF");
                    return 0;
                }
                var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "screens");
                Directory.CreateDirectory(folder);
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
                Save("news",1120,620);
                Get<RadioButton>("Camo").IsChecked = true;
                Save("camouflage");
                var n = list.Children.Count;
                Check(n == catalog.items.Count(i => i.camo) &&
                      list.Children.OfType<Border>().All(b => (string)b.Tag != doom.file), "Camo isolation");
                all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(all.IsChecked == true, "Select all");
                all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(all.IsChecked == false, "Clear all");
                Pump();
                foreach (var key in new [] { "PartyPopper", "Lightning" }) {
                    search.Text = key;
                    Check(list.Children.Count == 1, "Search " + key);
                    var tile = (Border)((DockPanel)((Border)list.Children[0]).Child).Children[1];
                    var previous = tile.Background;
                    tile.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                    Check(tile.Background != previous, "GIF start " + key);
                    Save(key, 940, 620);
                    tile.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                    Check(tile.Background == previous, "GIF stop " + key);
                }
                search.Clear();
                var first = (CheckBox)((DockPanel)((Border)list.Children[0]).Child).Children[0];
                first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                for (int j=0; j<1500 && !Get<Button>("Apply").IsEnabled; j++) { Thread.Sleep(10); Pump(); }
                Check(first.IsChecked == true && all.IsChecked == null && Get<Button>("Apply").IsEnabled &&
                    ui.ReadyToInstall, "Single selection");
                Save("selected");
                Get<RadioButton>("Mods").IsChecked = true;
                var mods = catalog.items.Where(i => !i.camo && !i.IsObject).Select(i => i.file);
                Check(list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(f => f)
                      .SequenceEqual(mods.OrderBy(f => f)), "Mods list contains unrelated items");
                Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                search.Text = "DOOM";
                Check(list.Children.Count == 0, "DOOM leaked into mod search");
                Get<RadioButton>("Objects").IsChecked = true;
                Check(search.Text == "" && list.Children.OfType<Border>().Select(b => (string)b.Tag).OrderBy(n => n)
                      .SequenceEqual(objects.Select(i => i.file).OrderBy(n => n)), "Invalid 3D objects list");
                Save("objects", 1120, 620);
                search.Text = "TankMan";
                Check(list.Children.Count == 0, "Camouflage leaked into object search");
                search.Text = "doom";
                Check(list.Children.Count == 1 && (string)((Border)list.Children[0]).Tag == doom.file,
                      "Object search failed");
                search.Clear();
                Check(all.IsEnabled && all.IsChecked == false, "Objects selection should start empty");
                all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(all.IsChecked == true && ((CheckBox)((DockPanel)((Border)list.Children[0]).Child).Children[0]).IsChecked == true,
                      "Select all objects failed");
                Get<RadioButton>("Mods").IsChecked = true;
                Check(all.IsChecked == false, "Object selection affected mods");
                Get<RadioButton>("Objects").IsChecked = true;
                Check(all.IsChecked == true, "Object selection lost after changing tabs");
                all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(all.IsChecked == false && !Get<Button>("Apply").IsEnabled, "Clear objects failed");
                Console.WriteLine("OK  Separate DOOM tab, search, select all and clear");
                Get<RadioButton>("Mods").IsChecked = true;
                SaveList("mods-full", mods.Count());
                Save("mods");
                var additions = new [] {"Rancorous", "PenetrationMarker", "Reticle"};
                var cards = list.Children.OfType<Border>().Where(b =>
                    additions.Any(k => ((string)b.Tag).StartsWith("EnchantressII_" + k + "_"))).ToArray();
                Check(cards.Length == additions.Length, "New mods missing from the list");
                foreach (var card in cards)
                    ((CheckBox)((DockPanel)card.Child).Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                for (int j=0; j<800 && !Get<Button>("Apply").IsEnabled; j++) { Thread.Sleep(10); Pump(); }
                Get<ScrollViewer>("Scroll").ScrollToVerticalOffset(cards[0].TranslatePoint(new Point(), list).Y);
                Pump();
                Save("additions");
                Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Get<RadioButton>("Updates").IsChecked = true;
                for (int j=0; j<200 && !Get<Button>("Check").IsEnabled; j++) { Thread.Sleep(10); Pump(); }
                Check(autoUpdate.Visibility == Visibility.Visible && autoUpdate.IsChecked == false,
                      "Automatic updates not offered as opt-in on Updates");
                Save("updates-idle");
                var pending = list.Children.OfType<Border>().Where(b =>
                    additions.Any(k => ((string)b.Tag).StartsWith("EnchantressII_" + k + "_"))).ToArray();
                foreach (var card in pending)
                    ((CheckBox)((DockPanel)card.Child).Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                for (int j=0; j<800 && pending.Length > 0 && !ui.ReadyToInstall; j++) { Thread.Sleep(10); Pump(); }
                Check(pending.Length == 0 || (ui.ReadyToInstall && Get<TextBlock>("ApplyLabel").Text == "Обновить"), "Update selection");
                SaveList("updates", int.Parse(Get<TextBlock>("UpdateCount").Text), 840);
                Console.WriteLine("OK  Native UI, checkboxes, search, GIF hover, local download and tabs");
                w.Close();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
