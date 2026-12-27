#if !ISOLATED_TESTS
#error RemovalUI is for isolated test builds only
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pack
{
    // removal_ui.py supplies the temporary catalog, four packages and one older fixture.
    internal static class RemovalUI
    {
        static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        static void Wait(Func<bool> done, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!done() && clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                    new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(10);
            }
            Check(done(), reason);
        }

        static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T element) yield return element;
                foreach (var descendant in Children<T>(child)) yield return descendant;
            }
        }

        static void Click(ButtonBase button)
        {
            Check(button.IsEnabled, "Disabled control: " + button.Name);
            if (button is CheckBox box) box.IsChecked = box.IsChecked != true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static void Capture(Window window, string name, int width, int height = 0)
        {
            var panel = (FrameworkElement)window.Content;
            panel.Measure(new Size(width, height == 0 ? 520 : height));
            if (height == 0) height = (int)Math.Ceiling(panel.DesiredSize.Height);
            panel.Arrange(new Rect(0, 0, width, height));
            panel.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var context = background.RenderOpen())
                context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            bitmap.Render(background);
            bitmap.Render(panel);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(name + ".png")) png.Save(stream);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string here = Path.GetFullPath(Environment.CurrentDirectory);
                Check(File.Exists("isolated-test") && StringComparer.OrdinalIgnoreCase.Equals(
                          Path.GetDirectoryName(typeof(RemovalUI).Assembly.Location), here),
                      "Run the copied test executable inside its disposable fixture");
                if (args.SequenceEqual(new[]{"--mock-client"}))
                {
                    // This process stands in for the game. It never loads any client files.
                    return SpinWait.SpinUntil(() => File.Exists("finish-mock"), 15000) ? 0 : 1;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var catalog = Catalog.BuiltIn();
                var home = Path.Combine(here, "sandbox");
                var client = Path.Combine(home, "Client");
                string target = Installer.ValidateRoot(client, catalog.game);
                var profile = Path.Combine(home, "auto.json");
                var cache = Path.Combine(home, "cache");
                var settings = catalog.items.Single(i => i.key == "Enchantress_Settings");
                var marker = catalog.items.Single(i => i.key == "EnchantressII_Marker");
                var camera = catalog.items.Single(i => i.key == "EnchantressII_InstantCameraSwitch");
                var doom = catalog.items.Single(i => i.key == "__EnchantressII_DOOM_Collection");
                var camo = catalog.items.Single(i => i.key == "TankMan");
                var running = false;
                Installer.TestClientRunning = root => {
                    Check(StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(root), client), "Unexpected client");
                    return running;
                };
                var ui = new MainWindow(true);
                T Get<T>(string name) where T : FrameworkElement => (T)ui.window.FindName(name);
                void Tab(string tab)
                {
                    Get<RadioButton>(tab).IsChecked = true;
                    Wait(() => Get<Button>("Check").IsEnabled, "Catalog check timed out");
                }
                Border Card(Item item) => Get<Grid>("List").Children.OfType<Border>().Single(b => (string)b.Tag == item.file);
                CheckBox Box(Item item) => Children<CheckBox>(Card(item)).Single();
                void Mark(Item item)
                {
                    Check(Box(item).IsChecked == true, "Missing installed check: " + item.key);
                    Click(Box(item));
                    Check(Box(item).IsChecked == false && Children<TextBlock>(Card(item)).Any(t => t.Text.Contains("К удалению")),
                          "No removal indicator for " + item.key);
                    Check(ui.ReadyToInstall && Get<TextBlock>("ApplyLabel").Text == "Применить", "Missing Apply action");
                }
                void Submit(Item removing, string answer)
                {
                    int count = 0;
                    bool named = false, answered = false;
                    InstallDialog.TestDialog = dialog => {
                        count++;
                        named = Children<TextBlock>(dialog).Any(t => t.Text.Contains(removing.title));
                        if (removing == settings && answer == "Отмена") Capture(dialog, "remove-confirm", 600);
                        var pick = Children<Button>(dialog).SingleOrDefault(b => (string)b.Content == answer);
                        answered = pick != null && pick.IsEnabled;
                        if (answered) Click(pick);
                        dialog.Close();
                    };
                    Click(Get<Button>("Apply"));
                    Check(count == 1 && named && answered, "Expected confirmation listing " + removing.title + " / " + answer);
                }
                void Profile(params Item[] active)
                {
                    var state = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(profile));
                    var versions = (Dictionary<string, object>)state["versions"];
                    var hashes = (Dictionary<string, object>)state["hashes"];
                    Check(versions.Keys.OrderBy(x => x).SequenceEqual(active.Select(x => x.id).OrderBy(x => x)) &&
                          hashes.Keys.All(versions.ContainsKey), "Wrong auto-update subscriptions");
                }
                bool Present(Item item) => File.Exists(Path.Combine(target, item.file));
                bool EmptyCache() => !Directory.Exists(cache) || !Directory.EnumerateFiles(cache, "*.pkg").Any();
                bool Idle() => !ui.Downloading && ui.window.IsEnabled && Get<Grid>("List").IsEnabled;
                bool Open() => !ui.Closed && !ui.HiddenToTray && ui.window.WindowState != WindowState.Minimized;
                void CheckWaiting(Item item)
                {
                    Check(Open() && ui.Waiting && Present(item), "Deferred removal hid the window or ran early");
                    Check(Get<Button>("Apply").IsEnabled && Get<TextBlock>("ApplyLabel").Text == "Отменить",
                          "Cannot cancel the pending removal");
                }
                Tab("Mods");
                Check(Box(settings).IsChecked == true && !ui.ReadyToInstall, "Installed preset became an operation");
                Mark(settings);
                Click(Box(camera));
                Tab("Objects");
                var objects = catalog.items.Where(i => i.IsObject).ToArray();
                Check(Box(doom).IsChecked == true && Get<CheckBox>("All").IsChecked == null,
                      "Expected a partially installed Objects tab");
                Click(Get<CheckBox>("All"));
                Check(Get<CheckBox>("All").IsChecked == true && objects.All(i => Box(i).IsChecked == true),
                      "Select all missed an object");
                Tab("Mods");
                Check(Box(settings).IsChecked == false && Box(camera).IsChecked == true && Box(marker).IsChecked == true,
                      "Selecting all objects changed the mod selection");
                Tab("Objects");
                Click(Get<CheckBox>("All"));
                Check(Get<CheckBox>("All").IsChecked == false && objects.All(i => Box(i).IsChecked == false),
                      "Clear all left an object selected");
                Tab("Camo");
                Check(Box(camo).IsChecked == true, "Clearing objects marked a camouflage for removal");
                Tab("Mods");
                Check(Box(settings).IsChecked == false && Box(camera).IsChecked == true && Box(marker).IsChecked == true &&
                      Get<TextBlock>("Summary").Text == "Выбрано 1 · К удалению 2",
                      "Clearing objects changed another tab's pending operations");
                Click(Box(camera));
                Tab("Objects");
                Click(Box(doom));
                Tab("Mods");
                Check(Get<TextBlock>("Summary").Text == "К удалению 1", "Undo did not preserve the Settings removal");
                Capture(ui.window, "remove-selection", 960, 560);
                Submit(settings, "Отмена");
                Check(Present(settings) && Present(doom) && Present(camo) && !Present(camera) && EmptyCache(),
                      "Changing selection or cancelling removal touched the installation");
                Click(Get<Button>("Reset"));
                var upgrade = Children<Button>(Card(marker)).Single(b => b.Content as string == "Обновить");
                Click(upgrade);
                Check(Box(marker).IsChecked == true && ui.ReadyToInstall, "Inline update was not selected");
                Click(upgrade);
                Check(Box(marker).IsChecked == true && !ui.ReadyToInstall, "Inline cancellation removed the package");
                Console.WriteLine("OK  Tab-scoped select and clear all, separate inline update and cancellation");
                Tab("Updates");
                Click(Get<CheckBox>("AutoUpdate"));
                Profile(settings, marker, doom, camo);
                Click(Box(marker));
                Check(ui.ReadyToInstall && Box(marker).IsChecked == true, "Failed to select update");
                Click(Box(marker));
                Check(!ui.ReadyToInstall && Box(marker).IsChecked == false, "Cancelling an update requested removal");
                Tab("Mods");
                Check(Box(marker).IsChecked == true, "Old installed package was unchecked outside Updates");
                Mark(marker);
                Tab("Updates");
                Click(Box(marker));
                Check(Get<TextBlock>("ApplyLabel").Text == "Обновить", "An update did not supersede pending removal");
                Click(Box(marker));
                Tab("Mods");
                Check(Box(marker).IsChecked == true && !ui.ReadyToInstall, "Cancelled update revived pending removal");
                Mark(settings);
                Tab("Camo");
                Tab("Mods");
                Check(Box(settings).IsChecked == false, "Pending removal lost across tabs");
                Click(Box(settings));
                Check(!ui.ReadyToInstall && Box(settings).IsChecked == true, "Rechecking did not cancel removal");
                Tab("Camo");
                Mark(camo);
                Click(Get<Button>("Reset"));
                Check(!ui.ReadyToInstall && Box(camo).IsChecked == true && Present(camo), "Reset did not restore original selection");
                Console.WriteLine("OK  Installed checkmarks, tab changes, reset, undo and update cancellation");

                Tab("Objects");
                Mark(doom);
                var before = File.ReadAllText(profile);
                Submit(doom, "Отмена");
                Check(Present(doom) && Present(camo) && Present(settings) && EmptyCache() &&
                      !Directory.Exists(Path.Combine(client, "EnchantressII_Backups")) && File.ReadAllText(profile) == before,
                      "Selection or cancelled confirmation changed files");
                if (Box(doom).IsChecked == true) Mark(doom);
                Submit(doom, "Применить");
                Wait(() => Idle() && !Present(doom), "Removal alone did not finish");
                Check(EmptyCache() && !ui.ReadyToInstall && Box(doom).IsChecked == false, "Unexpected download or stale selection");
                Profile(settings, marker, camo);
                Console.WriteLine("OK  Cancelled confirmation, pure removal without download and unsubscription");

                Tab("Camo");
                Mark(camo);
                Tab("Mods");
                Click(Box(camera));
                Check(EmptyCache() && Present(camo) && !Present(camera), "Mixed selection applied early");
                running = true;
                Submit(camo, "Применить сейчас");
                Wait(() => Idle() && Present(camera) && !Present(camo), "Mixed transaction did not finish");
                Check(!ui.HiddenToTray && !ui.ReadyToInstall && Box(camera).IsChecked == true,
                      "Installed state stale after immediate transaction");
                Profile(settings, marker, camera);
                Console.WriteLine("OK  Mixed installation and removal updated the profile");

                Mark(camera);
                Submit(camera, "После закрытия игры");
                CheckWaiting(camera);
                string path = Path.Combine(target, camera.file);
                File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-1));
                running = false;
                ui.ResumeAfterExit();
                Wait(() => ui.Closed || (!ui.Waiting && Idle()), "Stale removal did not stop");
                Check(Open(), "Changed file caused the installer to close or minimize");
                Check(Present(camera), "A file changed after confirmation was removed");
                Profile(settings, marker, camera);
                ui.RequestExit();
                Check(ui.Closed, "Explicit close failed after rejected removal");
                ui = new MainWindow(true);
                Tab("Mods");
                Mark(settings);
                running = true;
                using (var child = Process.Start(new ProcessStartInfo(typeof(RemovalUI).Assembly.Location, "--mock-client")
                    { UseShellExecute = false, WorkingDirectory = here, CreateNoWindow = true }))
                {
                    Installer.TestClientId = () => child.Id;
                    Submit(settings, "После закрытия игры");
                    CheckWaiting(settings);
                    ui.CancelWaiting();
                    Check(!ui.Waiting && Open() && Present(settings), "Cancel touched deferred removal");
                    Submit(settings, "После закрытия игры");
                    CheckWaiting(settings);
                    ui.ResumeAfterExit();
                    CheckWaiting(settings);
                    var delayedSave = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.BeforeDesktopWrite = () => delayedSave.Task;
                    Tab("Updates");
                    Click(Get<CheckBox>("UpdateAlerts"));
                    Click(Get<CheckBox>("AutoUpdate"));
                    Click(Get<CheckBox>("AutoUpdate"));
                    CheckWaiting(settings);
                    running = false;
                    File.WriteAllText("finish-mock", "exit");
                    Check(child.WaitForExit(3000) && child.ExitCode == 0, "Mock did not exit");
                    var elapsed = Stopwatch.StartNew();
                    Wait(() => !ui.Waiting, "Client exit did not resume the confirmed operation");
                    Check(elapsed.ElapsedMilliseconds < 4000, "Missed process signal and fell back to the timer");
                    Check(Present(settings) && Get<Button>("Apply").IsEnabled, "Removal raced preferences");
                    delayedSave.SetResult(true);
                    ui.BeforeDesktopWrite = null;
                    Installer.TestClientId = null;
                    Console.WriteLine("OK  Cancelled, re-armed and resumed on process exit in " + elapsed.ElapsedMilliseconds + " ms");
                }
                Wait(() => ui.Closed || (!ui.Waiting && Idle()), "Deferred removal did not finish");
                Check(Open() && !ui.ReadyToInstall, "Deferred removal closed the installer or left changes pending");
                Check(!Present(settings) && Present(camera), "Deferred removal changed the wrong package");
                Check(DesktopOptions.Read(home).notify && Get<CheckBox>("AutoUpdate").IsChecked == true,
                    "Deferred removal overwrote a preference");
                Profile(marker, camera);
                ui.RequestExit();
                Check(ui.Closed, "Explicit close failed after deferred removal");
                ui = new MainWindow(true);
                Tab("Mods");
                Check(Box(settings).IsChecked == false && !ui.ReadyToInstall, "Removed Settings preset returned on restart");
                Tab("Updates");
                Click(Get<CheckBox>("AutoUpdate"));
                Check(!File.Exists(profile), "Profile not disabled");
                Tab("Mods");
                Mark(camera);
                Submit(camera, "Применить");
                Wait(() => Idle() && !Present(camera), "Removal without auto-update did not finish");
                Check(!File.Exists(profile) && Box(marker).IsChecked == true, "Manual removal changed the profile or another mod");
                ui.RequestExit();
                Console.WriteLine("OK  Deferred removal stayed open, changed file preserved, explicit close and restart");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { Installer.TestClientRunning = null; Installer.TestClientId = null; InstallDialog.TestDialog = null; }
        }
    }
}
