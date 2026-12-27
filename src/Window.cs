using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Windows.Documents;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        internal readonly Window window;
        readonly Catalog catalog = Catalog.BuiltIn();
        readonly Feed feed;
        readonly AutoUpdate updater;
        readonly bool demo;
        readonly Dictionary<string, string> installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
#if DEMO || ISOLATED_TESTS
        readonly Dictionary<string, string> previewVersions;
#endif
        HashSet<string> duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Item> available = new Dictionary<string, Item>();
        readonly Dictionary<string, Choice> selected = new Dictionary<string, Choice>();
        readonly Dictionary<string, Action> refresh = new Dictionary<string, Action>();
        readonly Dictionary<string, BitmapImage> previews = new Dictionary<string, BitmapImage>();
        readonly string mediaFolder;
        readonly Dictionary<string, string> builtInArt = new Dictionary<string, string>();
        readonly Dictionary<string, Task<BitmapImage>> thumbnails = new Dictionary<string, Task<BitmapImage>>();
        readonly HashSet<string> resources = new HashSet<string>(typeof(Catalog).Assembly.GetManifestResourceNames());
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly DispatcherTimer waitForExit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        Process watchedGame;
        DispatcherTimer downloadProgress;
        readonly Grid list;
        readonly CheckBox all, automatic, deleteOldVersions;
        readonly Button apply, check, reset, choose;
        readonly TextBlock status;
        readonly RadioButton[] tabs;
        readonly Brush mint, sub, cyan;
        const int News = 0, Mods = 1, Camo = 2, Objects = 3, Updates = 4, Danger = 5, Boost = 6;
        string target, clientRoot, clientGame, feedGame, autoRoot;
        DateTime profileTime, nextPreviewCheck, nextCatalogCheck;
        bool Compatible => clientGame == null || feedGame == clientGame;
        int page = Mods;
        bool chooseInitialTab = true;
        bool checking, initializing, applying, checkedFeed, disposed, waiting, confirming, deleteAfterExit, exitRequested;
        readonly ResidentTray.WindowSession windowSession;
        int checkNumber;
        string notice = "";
        static Brush Paint(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        TextBlock Text(string name) => Find<TextBlock>(name);
        static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

        internal sealed class Choice
        {
            public Item item;
            long bytes;
            public long received
            {
                get => Interlocked.Read(ref bytes);
                set => Interlocked.Exchange(ref bytes, value);
            }
            public string path, error, failure;
            public bool preset;
            public volatile bool fullDownload;
        }

        CancellationTokenSource transfer;
        internal bool Downloading => transfer != null;
        bool ExplicitSelection => removals.Count > 0 || selected.Values.Any(job => !job.preset);

        public MainWindow(bool sandbox, Action<Uri> openLink = null, Func<DateTime> utcNow = null,
                          ResidentTray.WindowSession session = null)
        {
            windowSession = session;
            using (var stream = Catalog.Resource("Main.xaml")) window = (Window)XamlReader.Load(stream);
            window.Height = Math.Min(window.Height, SystemParameters.WorkArea.Height - 12);
            // Increase the starting width by 200 screen pixels at the current Windows scale.
            double extraWidth = 200 / VisualTreeHelper.GetDpi(window).DpiScaleX;
            window.Width = Math.Min(window.Width + extraWidth, SystemParameters.WorkArea.Width - 12);
            demo = sandbox;
            var here = AppDomain.CurrentDomain.BaseDirectory;
            var home = demo ? Path.Combine(here, "sandbox") : AutoUpdate.Home;
            feed = new Feed(catalog, Path.Combine(home, "cache"), demo ? here : null);
            mediaFolder = Path.Combine(home, "cache", "previews");
            foreach (var item in catalog.items) builtInArt[item.key] = item.pngSha256;
            feed.RestorePresentation();
            updater = new AutoUpdate(home, catalog, feed, demo);
            promoVault = new PromoVault(home);
            feedGame = catalog.game;
            foreach (var item in catalog.items) available.Add(item.id, item);
            sub = (Brush)window.Resources["Sub"];
            mint = (Brush)window.Resources["Mint"];
            cyan = (Brush)window.Resources["Cyan"];
            list = Find<Grid>("List");
            all = Find<CheckBox>("All");
            automatic = Find<CheckBox>("AutoUpdate");
            deleteOldVersions = Find<CheckBox>("DeleteOldVersions");
            status = Text("Status");
            apply = Find<Button>("Apply");
            reset = Find<Button>("Reset");
            choose = Find<Button>("Choose");
            check = Find<Button>("Check");
            tabs = new[] { Find<RadioButton>("News"), Find<RadioButton>("Mods"), Find<RadioButton>("Camo"),
                Find<RadioButton>("Objects"), Find<RadioButton>("Updates"), Find<RadioButton>("Danger"), Find<RadioButton>("Boost") };
            InitBoost();
            InitPromo();
            StartNews(home, utcNow ?? (() => DateTime.UtcNow));
            window.Title = (demo ? "Предпросмотр • " : "") + window.Title + "_" + catalog.InstallerTag;
            InitTitleBar();
            var brand = ReadImage("brand.png");
            window.Icon = Find<Image>("Brand").Source = brand;
            var clan = (Hyperlink)window.FindName("Clan");
            InitBrandHover(brand,clan);
            void VisitClan()
            {
                try {
                    if (openLink != null) openLink(clan.NavigateUri);
                    else Process.Start(new ProcessStartInfo(clan.NavigateUri.AbsoluteUri) { UseShellExecute = true });
                }
                catch (Exception) { Error("Не удалось открыть страницу клана в браузере."); }
            }
            clan.RequestNavigate += (s,e) => { e.Handled = true; VisitClan(); };
            Find<Button>("BrandLink").Click += (s,e) => VisitClan();
            InitPreview();
            InitCrest();
            choose.Visibility = Show(!demo);
            choose.ToolTip = "Выбрать папку World of Tanks EU";
            try { autoRoot = updater.Root; profileTime = updater.Modified; }
            catch (Exception ex) { notice = ex.Message; }
            if (demo) {
                apply.ToolTip = "Для проверки. Файлы игры не изменятся.";
#if DEMO || ISOLATED_TESTS
                string path = Path.Combine(home, "installed-" + catalog.game + ".json");
                if (File.Exists(path) && new FileInfo(path).Length <= 65536)
                {
                    var json = new System.Web.Script.Serialization.JavaScriptSerializer();
                    var versions = json.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                    var known = new HashSet<string>(catalog.items.Select(i => i.id), StringComparer.OrdinalIgnoreCase);
                    previewVersions = versions.Where(x => known.Contains(x.Key) && Version.TryParse(x.Value, out _))
                                              .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
                }
#endif
                SetTarget(Path.Combine(here, "sandbox", "Client"));
                RestorePromoCards();
            }
            InitDesktop(home);
            checking = initializing = !demo;
            if (demo) PresetSettings();
            bool initialSync = false;
            window.ContentRendered += async (s,e) => {
                if (initialSync) return;
                initialSync = true;
                if (!demo)
                {
                    await InitializeClient(home);
                    if (disposed) return;
                    checking = initializing = false;
                    SaveOptions();
                    if (exitRequested) { if (!changingOptions && !disposed) window.Close(); return; }
                    PresetSettings();
                    Render();
                }
                if (windowSession != null) SyncTray();
                if (desktop.promptLater && !InBackground)
                {
                    while (savingOptions != null) await savingOptions.Task;
                    if (disposed || exitRequested) return;
                    if (desktop.promptLater && !InBackground) OfferNotifications(false);
                }
                if (!demo || page != Updates) await CheckForUpdates(page != Updates);
            };
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                tabs[i].Checked += (s,e) => {
                    if (page == index) return;
                    chooseInitialTab = false;
                    page = index;
                    Render();
                    if (index == Updates && !checking && !applying && !waiting)
                    {
                        if (!checkedFeed) _ = CheckForUpdates();
                        else if (clientRoot != null) _ = RefreshInventory();
                    }
                };
            }
            all.Click += (s, e) => {
                if (!all.IsEnabled) return;
                var picks = Current().Where(CanToggle).ToArray();
                var enable = picks.Any(item => !IsChecked(item));
                notice = "";
                foreach (var item in picks) Choose(item, enable);
                Update();
            };
            Find<Button>("CleanOld").Click += (s, e) => CleanOldPackages();
            reset.Click += (s, e) => {
                StopWaiting();
                selected.Clear();
                removals.Clear();
                notice = "";
                Update();
            };
            apply.Click += (s, e) => {
                if (Downloading) transfer.Cancel();
                else if (waiting) { StopWaiting(); Update(); }
                else Apply();
            };
            waitForExit.Tick += (s,e) => ResumeAfterExit();
            window.StateChanged += (s,e) => {
                if (disposed || HiddenToTray) return;
                if (window.WindowState == WindowState.Minimized)
                {
                    downloadProgress?.Stop();
                    PauseVisuals();
                }
                else if (visualsPaused) ResumeWindow();
            };
            choose.Click += (s, e) => Browse();
            check.Click += async (s, e) => await CheckForUpdates();
            Find<Button>("UpdateInstaller").Click += (s, e) => UpdateProgram();
            var monitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            nextPreviewCheck = DateTime.UtcNow.AddMinutes(1);
            nextCatalogCheck = DateTime.UtcNow.AddHours(2);
            monitor.Tick += (s,e) => RefreshClient();
            monitor.Start();
            var trayMonitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            trayMonitor.Tick += (s,e) => CheckTray();
            if (windowSession != null) trayMonitor.Start();
            window.Closing += (s, e) => {
                if (!exitRequested && !window.Dispatcher.HasShutdownStarted)
                {
                    e.Cancel = true;
                    // Finish processing WM_CLOSE before changing WPF visibility.
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(HideToTray));
                    return;
                }
                if (applying || changingOptions || boostBusy)
                {
                    e.Cancel = true;
                    if (updatingProgram || boostBusy) lifetime.Cancel();
                    transfer?.Cancel();
                }
            };
            window.Closed += (s,e) => {
                ClosePreview();
                EndGameWatch();
                waiting = false;
                trayMonitor.Stop();
                HiddenToTray = false;
                ReleaseTray();
                monitor.Stop();
                DisposeBoost();
                newsTimer.Stop();
                crestClock?.Controller.Remove();
                disposed = true;
                lifetime.Cancel();
                LockPromo();
            };
            Render();
        }

        void PresetSettings()
        {
            var settings = available.Values.FirstOrDefault(i => i.key == "Enchantress_Settings");
            if (settings != null && Compatible && !installed.ContainsKey(settings.id) &&
                (clientRoot == null || !string.Equals(desktop.skipSettingsFor, clientRoot, StringComparison.OrdinalIgnoreCase)))
                Select(settings, true, true);
        }

        async Task InitializeClient(string home)
        {
#if !DEMO && !ISOLATED_TESTS
            try { await Task.Run(() => InstalledApp.Register(home)); }
            catch (Exception) { notice = "Не удалось зарегистрировать удаление модпака в Windows."; }
            if (disposed || exitRequested) return;
#endif
            try
            {
                var inventory = await Task.Run(() => {
                    var root = autoRoot ?? DesktopOptions.FindClient(home);
                    return root != null ? new Inventory(root) : null;
                });
                if (disposed) return;
                RestorePromoCards(inventory?.Game);
                if (inventory != null) SetTarget(inventory);
            }
            catch (Exception ex) { notice = ex.Message; }
            if (disposed) return;
            try { history = await Task.Run(() => LoadHistory(home)); }
            catch (Exception) { notice = "Не удалось прочитать историю новинок."; }
            if (disposed || (!desktop.Enabled && autoRoot == null)) return;
            migratingOptions = true;
            try {
                await Task.Run(() => {
                    UpdateTask.Migrate(home, catalog, desktop, autoRoot != null);
                    if (desktop.tray) DesktopOptions.Watch(home, autoRoot ?? clientRoot, true);
                });
            }
            catch (Exception ex) { notice = "Проверьте фоновые настройки. " + ex.Message; }
            finally { migratingOptions = false; }
        }

        sealed class Inventory
        {
            internal readonly string Game, Target;
            internal readonly Installer.Package[] Packages;
            internal Inventory(string root)
            {
                Game = Installer.GameVersion(root);
                Target = Installer.DetectTarget(root, Game);
                Packages = Directory.Exists(Target) ? Installer.Inventory(Target).ToArray() : Array.Empty<Installer.Package>();
            }
        }

        async Task<bool> RefreshInventory()
        {
            var root = clientRoot;
            checking = true;
            Update();
            try
            {
                var inventory = demo ? new Inventory(root) : await Task.Run(() => new Inventory(root));
                if (disposed || root != clientRoot) return false;
                SetTarget(inventory);
                return true;
            }
            catch (Exception ex) { notice = ex.Message; return false; }
            finally { checking = false; if (!disposed) Render(); }
        }

        // Confirmations and file changes always collect a fresh inventory.
        void SetTarget(string root) => SetTarget(new Inventory(root));

        void SetTarget(Inventory inventory)
        {
            var game = inventory.Game;
            var next = inventory.Target;
            bool sameTarget = string.Equals(target, next, StringComparison.OrdinalIgnoreCase);
            if (!sameTarget) deleteOldVersions.IsChecked = false;
            var repeated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scanned = new Dictionary<string, Installer.Removal>(StringComparer.OrdinalIgnoreCase);
            if (promoGame != null && promoGame != game) LockPromo();
            var contents = Installer.Scan(inventory.Packages, available.Values.Concat(restricted), repeated, scanned);
#if DEMO || ISOLATED_TESTS
            // An optional read-only inventory snapshot lets Preview show the user's
            // pending updates without copying any game archive into the demo.
            if (demo && previewVersions != null && game == catalog.game)
                foreach (var row in previewVersions)
                    if (!contents.TryGetValue(row.Key, out var saved) || new Version(saved) < new Version(row.Value))
                        contents[row.Key] = row.Value;
#endif
            if (!sameTarget) ChangeBoostTarget();
            clientRoot = Directory.GetParent(next).Parent.FullName;
            clientGame = game;
            if (!Compatible) checkedFeed = false;
            duplicates = repeated;
            installed.Clear();
            foreach (var row in contents) installed.Add(row.Key, row.Value);
            SetRemovalInventory(scanned, sameTarget);
            target = next;
            choose.ToolTip = next;
            Text("Location").Foreground = mint;
            foreach (var job in selected.Values.ToArray())
                if (!Compatible || !CanSelect(job.item)) Select(job.item, false);
        }

        bool Browse()
        {
            using (var dialog = new Forms.FolderBrowserDialog { Description = "Выберите папку World of Tanks EU", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return false;
                try {
                    SetTarget(dialog.SelectedPath);
                    notice = "";
                    try { File.WriteAllText(Path.Combine(AutoUpdate.Home, "client.txt"), clientRoot); }
                    catch (Exception) { notice = "Папка выбрана на этот сеанс."; }
                    if (desktop.tray) DesktopOptions.Watch(desktopHome, autoRoot ?? clientRoot, true);
                    Render();
                    if (!Compatible || !checkedFeed) _ = CheckForUpdates();
                    return true;
                }
                catch (Exception ex) { Error(ex.Message); }
                return false;
            }
        }

        bool Watching => autoRoot != null && (clientRoot == null ||
            string.Equals(clientRoot, autoRoot, StringComparison.OrdinalIgnoreCase));

        // The release worker runs independently. Refresh the open window after a patch
        // or a background installation, without resetting an active selection or scrolling.
        async void RefreshClient()
        {
            if (disposed || exitRequested) return;
            if (checking || applying || waiting || confirming || changingOptions || ExplicitSelection) return;
            try
            {
                if (DateTime.UtcNow >= nextCatalogCheck) await CheckForUpdates(true);
                if (disposed || InBackground || checking || applying || waiting || confirming ||
                    changingOptions || clientRoot == null || ExplicitSelection) return;
                if (demo && Watching && DateTime.UtcNow >= nextPreviewCheck)
                {
                    nextPreviewCheck = DateTime.UtcNow.AddHours(2);
                    applying = true;
                    window.IsEnabled = false;
                    try { await Task.Run(() => updater.Run(lifetime.Token)); }
                    finally { applying = false; window.IsEnabled = true; }
                }
                var modified = updater.Modified;
                bool changed = Installer.GameVersion(clientRoot) != clientGame;
                if (modified == profileTime && !changed) return;
                autoRoot = updater.Root;
                if (!await RefreshInventory()) return;
                profileTime = modified;
                if (!Compatible) await CheckForUpdates();
            }
            catch (Exception ex) { notice = ex.Message; Update(); }
        }

        async Task ChangeAutomatic(bool enable)
        {
            if (enable)
            {
                if (exitRequested || (clientRoot == null && !Browse())) return;
                var root = clientRoot;
                if (!demo)
                {
                    string prompt = "Обновлять установленные моды, камуфляжи и 3D-объекты в\n" + root +
                        "?\n\nПланировщик Windows будет проверять обновления каждые 2 часа, даже если окно закрыто." +
                        " После патча пакеты установятся, когда появится совместимый выпуск и игра будет закрыта.";
                    if (MessageBox.Show(window, prompt, "Автообновление", MessageBoxButton.YesNo,
                        MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes ||
                        exitRequested || root != clientRoot) return;
                }
                var items = available.Values.Concat(restricted).ToArray();
                var unknown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (demo) updater.Enable(root, items, unknown);
                else await Task.Run(() => updater.Enable(root, items, unknown));
                autoRoot = root;
                unrecognizedAtOptIn = unknown;
                CompleteOptIn();
                nextPreviewCheck = DateTime.UtcNow.AddMinutes(1);
            }
            else
            {
                if (demo) updater.Disable();
                else await Task.Run(updater.Disable);
                autoRoot = null;
                unrecognizedAtOptIn = null;
            }
            profileTime = updater.Modified;
            if (desktop.tray) DesktopOptions.Watch(desktopHome, autoRoot ?? clientRoot, true);
        }

        void Error(string message) => MessageBox.Show(window, message, "Enchantress II", MessageBoxButton.OK, MessageBoxImage.Warning);

        bool HasUpdate(Item item) =>
            installed.TryGetValue(item.id, out string current) && new Version(current) < new Version(item.version);
        bool CanSelect(Item item) => !installed.TryGetValue(item.id, out var current) || HasUpdate(item) ||
            (duplicates.Contains(item.id) && new Version(current) == new Version(item.version));
        bool InUpdates(Item item) => HasUpdate(item);

        IEnumerable<Item> Current()
        {
            if (!Compatible) yield break;
            if (page == Danger)
            {
                foreach (var item in restricted.OrderByDescending(HasUpdate).ThenBy(i => i.title))
                    yield return item;
                yield break;
            }
            foreach (var i in available.Values
                .OrderBy(x => x.camo)
                .ThenByDescending(x => recent.Contains(x.id) ? history.FirstSeen(x.id) : null)
                .ThenBy(i => i.camo ? i.title : "", StringComparer.CurrentCultureIgnoreCase))
            {
                if (page == News ? !recent.Contains(i.id) :
                    page == Updates ? !InUpdates(i) : page != (i.camo ? Camo : i.IsObject ? Objects : Mods)) continue;
                yield return i;
            }
        }

        List<Item> ResolveCatalog(Catalog latest, string game)
        {
            var next = catalog.Resolve(latest, game);
            if (clientRoot != null && Installer.GameVersion(clientRoot) != game)
                throw new InvalidDataException("Версия игры изменилась. Повторите проверку.");
            foreach (var row in next)
            {
                if ((deferredCatalog == null || !deferredCatalog.TryGetValue(row.id, out var prior)) &&
                    !available.TryGetValue(row.id, out prior)) continue;
                bool different = row.sha256 != prior.sha256 || row.file != prior.file || row.size != prior.size;
                if (row.key != prior.key || row.camo != prior.camo || row.IsObject != prior.IsObject ||
                    new Version(row.version) < new Version(prior.version) || (row.version == prior.version && different))
                    throw new InvalidDataException("Проверьте версию пакета «" + row.title + "».");
            }
            if (promoGame == game)
                foreach (var item in restricted) PromoSession.CheckConflicts(item, next);
            return next;
        }

        void ShowCatalog(IEnumerable<Item> next)
        {
            available.Clear();
            foreach (var row in next) available.Add(row.id, row);
            var activeArt = new HashSet<string>(available.Values.Select(i => i.MediaKey(false)));
            foreach (var key in thumbnails.Keys.Where(k => !activeArt.Contains(k)).ToArray())
                thumbnails.Remove(key);
        }

        CancellationTokenSource waitingCheck;
        Dictionary<string,Item> deferredCatalog;
        string waitingResult;

        // A catalog read must never replace a confirmed download, rescan the inventory
        // used to validate removals or delay the game-exit handler.
        async Task CheckWhileWaiting()
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = request.Token;
            int number = ++checkNumber;
            bool CurrentRequest() => !disposed && !exitRequested && waiting && waitingCheck == request &&
                                     number == checkNumber && !token.IsCancellationRequested;
            waitingCheck = request;
            waitingResult = "Проверяю каталог…";
            bool refreshed = false;
            Update();
            try
            {
                await Task.Yield();
                if (!CurrentRequest()) return;
                var latest = await Task.Run(() => feed.Latest(token), token);
                if (!CurrentRequest()) return;
                var next = ResolveCatalog(latest, clientGame);
                var rows = next.ToDictionary(i => i.id);
                int added = next.Count(i => !available.ContainsKey(i.id));
                // Remember withdrawals before waiting on the discovery file lock.
                // The game can exit while another process is updating that file.
                var pinned = available.Values.Where(i => selected.ContainsKey(i.id) || removals.ContainsKey(i.id)).ToArray();
                bool withdrawn = pinned.Any(i => !rows.ContainsKey(i.id));
                bool changed = withdrawn || pinned.Any(i => rows[i.id].version != i.version || rows[i.id].sha256 != i.sha256);
                deferredCatalog = changed ? rows : null;
                bool recorded = history != null;
                if (recorded)
                {
                    var now = clock();
                    try { await Task.Run(() => history.Observe(next, now), token); }
                    catch (Exception) { recorded = false; }
                    if (!CurrentRequest()) return;
                }

                // Keep showing the exact version the user approved. Reveal a later
                // replacement when this transaction completes or is cancelled.
                ShowCatalog(next);
                foreach (var item in pinned) available[item.id] = item;
                CompleteOptIn();
                installerTag = feed.NewInstaller(latest.tag) ? latest.tag : null;
                checkedFeed = refreshed = true;
                waitingResult = withdrawn ? "Пакет снят с публикации. Пересмотрите выбор." :
                    changed ? "Есть новая версия. Очередь сохранена." :
                    !recorded ? "Не удалось сохранить историю новинок." :
                    added > 0 ? "Новых пакетов — " + added + "." : "Каталог проверен.";
            }
            catch (Exception)
            {
                if (CurrentRequest())
                {
                    checkedFeed = false;
                    waitingResult = "Проверка не удалась. Повторите позже.";
                }
            }
            finally
            {
                if (waitingCheck == request)
                {
                    waitingCheck = null;
                    if (!disposed && !exitRequested)
                    {
                        if (refreshed)
                        {
                            double position = Find<ScrollViewer>("Scroll").VerticalOffset;
                            Render();
                            if (position > 0) Find<ScrollViewer>("Scroll").ScrollToVerticalOffset(position);
                            RefreshTray();
                        }
                        else Update();
                    }
                }
            }
        }

        void EndWaitingCheck()
        {
            var request = waitingCheck;
            waitingCheck = null;
            waitingResult = null;
            request?.Cancel();
        }

        void RevealDeferredCatalog()
        {
            if (deferredCatalog == null) return;
            ShowCatalog(deferredCatalog.Values);
            deferredCatalog = null;
            foreach (var job in selected.Values.Where(j => !j.item.Restricted).ToArray())
                if (!available.TryGetValue(job.item.id, out var row) || row.version != job.item.version || row.sha256 != job.item.sha256)
                    Select(job.item, false);
            foreach (var id in removals.Keys.Where(id => !available.ContainsKey(id) && !removals[id].Item.Restricted).ToArray())
                removals.Remove(id);
        }

        internal async Task CheckForUpdates(bool background = false)
        {
            if (disposed || exitRequested || checking || applying || confirming || waitingCheck != null ||
                (background && (waiting || ExplicitSelection))) return;
            if (waiting) { await CheckWhileWaiting(); return; }
            int number = ++checkNumber;
            nextCatalogCheck = DateTime.UtcNow.AddHours(2);
            if (!background)
            {
                checking = true;
                notice = "Проверяю версии…";
                Update();
            }
            bool redraw = !background;
            var previousRoot = clientRoot;
            try
            {
                var latest = await Task.Run(() => feed.Latest(lifetime.Token));
                if (disposed || number != checkNumber || previousRoot != clientRoot) return;
                var inventory = previousRoot == null ? null : await Task.Run(() => new Inventory(previousRoot));
                if (disposed || number != checkNumber || previousRoot != clientRoot) return;
                if (background && (applying || waiting || confirming || ExplicitSelection)) {
                    nextCatalogCheck = DateTime.UtcNow.AddMinutes(1);
                    return;
                }
                if (latest.repo == catalog.repo) {
                    installerTag = feed.NewInstaller(latest.tag) ? latest.tag : null;
                    redraw = true;
                }
                var game = inventory?.Game ?? latest.game;
                var next = ResolveCatalog(latest, game);
                var resolved = next.ToDictionary(i => i.id);
                if (promoGame != null && promoGame != game) LockPromo();
                feedGame = game;
                checkedFeed = true;
                redraw = true;
                int changed = 0;
                foreach (var job in selected.Values.ToArray())
                {
                    if (job.item.Restricted) continue;
                    if (resolved.TryGetValue(job.item.id, out var row) && (row.sha256 == job.item.sha256 || job.preset)) {
                        job.item = row;
                        continue;
                    }
                    changed++;
                    Select(job.item, false);
                }
                ShowCatalog(next);
                if (inventory != null) SetTarget(inventory);
                CompleteOptIn();
                if (!background) notice = "";
                if (history != null)
                {
                    var now = clock();
                    try { await Task.Run(() => history.Observe(next, now)); }
                    catch (Exception) { notice = "Не удалось сохранить время появления новинок."; }
                    if (disposed || number != checkNumber) return;
                }
                RefreshTray();
                if (changed > 0) notice = "Версии изменились. Выберите обновления заново.";
            }
            catch (Exception ex) {
                if (disposed || exitRequested || number != checkNumber) return;
                checkedFeed = false;
                if (!background || !Compatible)
                    notice = ex is InvalidDataException || ex is InvalidOperationException ? ex.Message :
                        "GitHub недоступен. Повторите проверку позже.";
                if (desktop.tray && !demo)
                {
                    try { BackgroundCheck.SetTray(desktopHome, "error", "Проверка не завершена"); }
                    catch (Exception) { }
                }
                if (!Compatible || page == Updates) redraw = true;
            }
            finally {
                if (!background) checking = false;
                // Auto-update can now ask for the first client folder during a catalog request.
                if (!background && !disposed && number == checkNumber && previousRoot != clientRoot)
                    _ = CheckForUpdates();
                if (!disposed && redraw && number == checkNumber) {
                    int previousPage = page;
                    double position = Find<ScrollViewer>("Scroll").VerticalOffset;
                    Render();
                    if (background && previousPage == page && position > 0)
                        Find<ScrollViewer>("Scroll").ScrollToVerticalOffset(position);
                }
            }
            if (!disposed && number == checkNumber && Compatible && !applying && !waiting && !confirming)
            {
                try { await UnlockPromoAsync(null, restore: true); }
                catch (Exception ex) {
                    if (!disposed && !background) { notice = PromoError(ex); Render(); }
                }
            }
        }

        void Select(Item item, bool on, bool preset = false)
        {
            if (!on) { selected.Remove(item.id); return; }
            if (!CanSelect(item) || selected.ContainsKey(item.id)) return;
            selected[item.id] = new Choice { item = item, preset = preset };
        }

        Installer.Removal DeltaSource(Item item) =>
            item.delta != null && removable.TryGetValue(item.id, out var source) && item.delta.Applies(item, source)
                ? source : null;

        long Planned(Choice job) => !job.fullDownload && DeltaSource(job.item) != null
            ? job.item.delta.size : job.item.DownloadSize;

        DispatcherTimer TrackDownloads(Choice[] jobs)
        {
            var previous = new (long bytes, bool complete, bool full)[jobs.Length];
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (s, e) => {
                if (disposed || InBackground || !Downloading) return;
                bool changed = false;
                for (int i = 0; i < jobs.Length; i++)
                {
                    var job = jobs[i];
                    // Unpacking may finish without changing the byte count.
                    var current = (job.received, job.path != null || job.error != null, job.fullDownload);
                    if (current == previous[i]) continue;
                    previous[i] = current;
                    changed = true;
                    if (refresh.TryGetValue(job.item.id, out var redraw)) redraw();
                }
                if (changed) UpdateProgress(jobs.Sum(Planned), jobs.FirstOrDefault(job => job.error != null));
            };
            if (!InBackground) timer.Start();
            return timer;
        }

        async Task<string> Download(Choice job, CancellationToken token)
        {
            try
            {
                Action<long> report = bytes => {
                    if (!token.IsCancellationRequested) job.received = bytes;
                };
                var source = DeltaSource(job.item);
                job.path = await Task.Run(() => job.item.Restricted
                    ? sessions.Single(s => s.Item == job.item).Download(job.item, token, report)
                    : feed.Fetch(job.item, token, report, source, () => {
                        job.received = 0;
                        job.fullDownload = true;
                    }), token);
                job.received = Planned(job);
                return job.path;
            }
            catch (Exception ex)
            {
                var response = (ex as WebException)?.Response as HttpWebResponse;
                if (!token.IsCancellationRequested)
                {
                    job.error = ex.Message;
                    if (job.item.Restricted && ex is PromoDeniedException) job.failure = "Доступ закрыт";
                    if (response?.StatusCode == HttpStatusCode.NotFound || response?.StatusCode == HttpStatusCode.Gone)
                    {
                        job.failure = "Файл недоступен";
                        job.error = "В выпуске " + job.item.DownloadRelease + " нет файла " + job.item.DownloadFile +
                            ". Проверьте обновления позже.";
                    }
                    else if (ex is InvalidDataException) job.failure = "Файл не прошёл проверку";
                }
                response?.Close();
                throw;
            }
        }

        internal bool Closed => disposed;
        internal bool Waiting => waiting;
        internal bool HiddenToTray { get; private set; }
        bool InBackground => HiddenToTray || window.WindowState == WindowState.Minimized;
        internal WaitTray Tray { get; private set; }
        bool startingTray;
        DateTime retryTrayAt = DateTime.UtcNow.AddSeconds(3);

        bool NeedsTray => HiddenToTray || (desktop.tray && windowSession != null && !initializing);

        internal void RequestExit()
        {
            if (disposed) return;
            exitRequested = true;
            window.Close();
        }

        void ReleaseTray()
        {
            var old = Tray;
            Tray = null;
            try { old?.Dispose(); }
            finally { windowSession?.ReleaseFallback(); }
        }

        void RestoreFromTray()
        {
            if (disposed || exitRequested || !InBackground) return;
            if (!HiddenToTray)
            {
                window.WindowState = WindowState.Normal;
                if (window.ShowActivated) window.Activate();
                return;
            }
#if !ISOLATED_TESTS
            window.WindowState = WindowState.Normal;
            window.Show();
            if (window.ShowActivated) window.Activate();
#endif
            HiddenToTray = false;
            SyncTray();
            ResumeWindow();
        }

        void ResumeWindow()
        {
            ResumeVisuals();
            if (Downloading) { downloadProgress?.Start(); Update(); }
            if (!demo) window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshClient));
        }

        internal void ActivateWindow()
        {
            if (disposed || exitRequested) return;
            if (InBackground) RestoreFromTray();
            else window.Activate();
        }

        internal void CancelWaiting()
        {
            if (disposed || !waiting || applying) return;
            StopWaiting();
            notice = "Ожидание отменено.";
            Update();
        }

        internal void HideToTray()
        {
            if (disposed || exitRequested || HiddenToTray) return;
            HiddenToTray = true;
            SyncTray();
            if (!HiddenToTray) return;
            downloadProgress?.Stop();
            PauseVisuals();
#if !ISOLATED_TESTS
            window.Hide();
#endif
        }

        // Tray recovery must also run during deferred installs and active selections.
        // Never start a task from a preview, or while the user is changing settings.
        async void CheckTray()
        {
            if (disposed || exitRequested || windowSession == null) return;
            if (!NeedsTray && Tray == null) return;
            bool resident = windowSession.ResidentStartingOrRunning;
            if ((Tray != null) != (NeedsTray && !resident)) SyncTray();
            if (resident) { retryTrayAt = DateTime.UtcNow.AddSeconds(3); return; }
            if (demo || !desktop.tray || initializing || changingOptions || startingTray ||
                DateTime.UtcNow < retryTrayAt) return;
            startingTray = true;
            retryTrayAt = DateTime.UtcNow.AddMinutes(1);
            try
            {
                await Task.Run(() => UpdateTask.EnsureTray(desktopHome, catalog.InstallerTag, lifetime.Token));
            }
            catch (Exception) { /* Keep the local icon if Task Scheduler is unavailable. */ }
            finally { startingTray = false; }
        }

        void SyncTray()
        {
            if (disposed || exitRequested) return;
            windowSession?.SetWaiting(waiting);
            try
            {
                if (!NeedsTray || windowSession?.TryOwnFallback() == false)
                {
                    ReleaseTray();
                    return;
                }
                if (Tray == null) Tray = new WaitTray(ActivateWindow, CancelWaiting, RequestExit);
                Tray.Show(ChangeCount, applying, removals.Count > 0, waiting);
            }
            catch (Exception)
            {
                ReleaseTray();
                if (HiddenToTray) RestoreFromTray();
            }
        }

        void EndGameWatch()
        {
            waitForExit.Stop();
            var old = watchedGame;
            watchedGame = null;
            old?.Dispose();
        }

        void WatchGame()
        {
            EndGameWatch();
            // Wait on a handle while the client runs. Keep the timer only for
            // inaccessible processes and files still locked after client exit.
            try
            {
                if (Installer.ClientRunning(clientRoot, out int pid) && pid > 0)
                {
                    var game = watchedGame = Process.GetProcessById(pid);
                    game.Exited += (s,e) => window.Dispatcher.BeginInvoke(new Action(() => {
                        if (!disposed && watchedGame == game) ResumeAfterExit();
                    }));
                    game.EnableRaisingEvents = true;
                    return;
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException ||
                ex is System.ComponentModel.Win32Exception || ex is NotSupportedException)
            { EndGameWatch(); }
            waitForExit.Start();
        }

        void StopWaiting()
        {
            EndGameWatch();
            EndWaitingCheck();
            waiting = false;
            deleteAfterExit = false;
            deleteOldVersions.IsChecked = false;
            if (deferredCatalog != null) { RevealDeferredCatalog(); Render(); }
            SyncTray();
            RestoreFromTray();
        }

        void WaitForExit(bool deleteOld = false)
        {
            deleteAfterExit = deleteOld;
            waiting = true;
            WatchGame();
            SyncTray();
            Update();
        }

        internal void ResumeAfterExit()
        {
            if (disposed || !waiting || applying) return;
            try
            {
                if (Installer.ClientRunning(clientRoot))
                {
                    if (watchedGame != null) WatchGame();
                    return;
                }
                EndGameWatch();
                EndWaitingCheck();
                if (deferredCatalog != null && available.Keys.Any(id =>
                    (selected.ContainsKey(id) || removals.ContainsKey(id)) && !deferredCatalog.ContainsKey(id)))
                    throw new InvalidOperationException("Пакет снят с публикации. Проверьте выбор.");
                waiting = false;
                SyncTray();
                Apply(confirmed: true, deleteOld: deleteAfterExit);
            }
            catch (Exception ex) { StopWaiting(); notice = ex.Message; Update(); }
        }

        async void Apply(bool confirmed = false, bool deleteOld = false)
        {
            if (disposed || applying || waiting || confirming || checking || ChangeCount == 0 || !Compatible) return;
            if (target == null) { Browse(); return; }
            var files = selected.Values.ToDictionary(j => j.item, j => j.path);
            var plan = removals.Values.ToArray();
            var removing = plan.Length > 0;
            string removalNames = removing ? RemovalNames(plan) : null;
            string additions = removing ? string.Join(", ", files.Keys.Select(i => i.title)) : null;
            if (!confirmed) deleteOld = deleteOldVersions.IsChecked == true && files.Keys.Any(HasUpdate);
            bool immediate = false, committed = false;
            string warnings = "";
            if (files.Keys.Any(i => i.Restricted))
                warnings += "\n\nИспользование выбранных модов может привести к блокировке аккаунта.\n" +
                    string.Join(", ", files.Keys.Where(i => i.Restricted).Select(i => i.title));
            if (files.Keys.Any(i => i.key == "Enchantress_Loot"))
                warnings += "\n\nВы выбрали автоматический сбор наград с использованием ваучеров.";
            if (files.Keys.Any(i => i.key == "EnchantressII_WotGuesser"))
                warnings += "\n\n«Угадай место» передаёт сервису рейтинга игровой ID, ник и результаты, включая обычные завершённые игры.";
            if (!confirmed)
            {
                bool open;
                try { open = Installer.ClientRunning(clientRoot); }
                catch (Exception ex) { Error(ex.Message); return; }
                confirming = true;
                try
                {
                    if (open || removing)
                    {
                        var choice = InstallDialog.Ask(window, files.Count, target, warnings, deleteOld: deleteOld,
                            remove: removalNames, additions: additions, open: open);
                        if (choice == InstallChoice.AfterExit) { WaitForExit(deleteOld); return; }
                        if (choice != InstallChoice.Now) { deleteOldVersions.IsChecked = false; return; }
                        immediate = open;
                    }
                    else if (!demo)
                    {
                        string policy = deleteOld ? InstallDialog.DeleteWarning :
                            "Прежние версии будут сохранены в EnchantressII_Backups.";
                        string message = "Установить выбранные пакеты (" + files.Count + ") в\n" + target +
                            "?\n\n" + policy + warnings;
                        if (MessageBox.Show(window, message, "Установка", MessageBoxButton.YesNo,
                            deleteOld ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No)
                            != MessageBoxResult.Yes) { deleteOldVersions.IsChecked = false; return; }
                    }
                }
                finally { confirming = false; }
            }
            // A background update can finish after selection, even while the window waits in the tray.
            // Never reuse confirmation for a different client version or a changed replacement.
            try
            {
                var before = new Dictionary<string, string>(installed, StringComparer.OrdinalIgnoreCase);
                var previousGame = clientGame;
                SetTarget(clientRoot);
                if (previousGame != clientGame || !Compatible)
                    throw new InvalidOperationException("Версия игры изменилась. Проверьте обновления.");
                if (plan.Any(r => !removals.TryGetValue(r.Item.id, out var currentRemoval) || !r.SameAs(currentRemoval)))
                    throw new InvalidOperationException("Состав модов изменился. Удаление отменено. Проверьте выбор.");
                if (selected.Keys.Any(id => (before.TryGetValue(id, out var old) ? old : null) !=
                                           (installed.TryGetValue(id, out var current) ? current : null)))
                    throw new InvalidOperationException("Состав модов изменился. Проверьте выбор.");
                if (ChangeCount == 0)
                {
                    RevealDeferredCatalog();
                    deleteAfterExit = false;
                    deleteOldVersions.IsChecked = false;
                    notice = "Выбранные пакеты уже обновлены.";
                    Render();
                    return;
                }
            }
            catch (Exception ex)
            {
                StopWaiting();
                notice = ex.Message;
                Render();
                return;
            }
            applying = true;
            SyncTray();
            transfer = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = transfer.Token;
            var jobs = selected.Values.ToArray();
            foreach (var job in jobs)
            {
                job.error = job.failure = job.path = null;
                job.received = 0;
                job.fullDownload = false;
            }
            notice = "";
            Update();
            try
            {
                try
                {
                    if (jobs.Length > 0) downloadProgress = TrackDownloads(jobs);
                    var downloads = jobs.Select(job => Download(job, token)).ToArray();
                    await Task.WhenAll(downloads);
                    // A change can start even inside a confirmation dialog while the
                    // game exits. Keep cancellation live until the profile is settled.
                    if (savingOptions != null)
                    {
                        var cancel = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        using (token.Register(() => cancel.TrySetResult(true)))
                            while (savingOptions != null && !token.IsCancellationRequested)
                                await Task.WhenAny(savingOptions.Task, cancel.Task);
                    }
                    token.ThrowIfCancellationRequested();
                    files = jobs.ToDictionary(j => j.item, j => j.path);
                }
                finally
                {
                    downloadProgress?.Stop();
                    downloadProgress = null;
                    transfer.Dispose();
                    transfer = null;
                }
                window.IsEnabled = false;
                Update();
                var root = clientRoot;
                var game = clientGame;
                var backup = await Task.Run(() => {
                    if (!immediate) Installer.CheckClosed(root);
                    if (removing)
                        return updater.ApplyChanges(root, game, files.Keys, plan.Select(r => r.Item), commit => {
                            var directory = Installer.ValidateRoot(root, game);
                            return immediate ? Installer.ApplyNow(directory, files, deleteOld, plan, commit)
                                             : Installer.Apply(directory, files, deleteOld, plan, commit, deferred: confirmed);
                        });
                    return immediate ? Installer.ApplyNow(Installer.EnsureTargetNow(root, game), files, deleteOld)
                                     : Installer.Apply(Installer.EnsureTarget(root, game), files, deleteOld, null, deferred: confirmed);
                });
                committed = true;
                foreach (var i in files.Keys) Select(i, false);
                removals.Clear();
                notice = removing ? (files.Count > 0 ? "Установлено " + files.Count + " · " : "") +
                    "Удалено " + plan.Length : "Установлено " + files.Count;
                if (backup.Length > 0) notice += removing ? ". Копии в EnchantressII_Backups." :
                    deleteOld ? ". Есть файлы в резервной копии." : ". Прежние версии сохранены.";
                else if (deleteOld) notice += ". Старые версии удалены.";
                if (immediate) notice += " Перезапустите игру.";
                status.ToolTip = backup.Length > 0 ? backup : null;
                RememberSettingsChoice(files.Keys.ToArray(), plan);
                SetTarget(clientRoot);
                try {
                    if (!removing) updater.Record(clientRoot, files.Keys);
                    profileTime = updater.Modified;
                }
                catch (Exception ex) { notice += " Не удалось сохранить выбор для автообновления. " + ex.Message; }
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                foreach (var job in jobs) { job.error = job.failure = null; job.received = 0; }
                notice = "Загрузка отменена.";
            }
            catch (Exception) when (jobs.Any(j => j.error != null))
            {
                var denied = jobs.FirstOrDefault(j => j.item.Restricted && j.failure == "Доступ закрыт");
                if (denied != null)
                {
                    foreach (var job in jobs.Where(j => j.item.Restricted && j.failure == "Доступ закрыт"))
                        RevokePromo(job.item);
                    notice = "Установка отменена. Доступ к моду «" + denied.item.title + "» отозван.";
                }
                else notice = "Установка не выполнена. Повторите загрузку.";
            }
            catch (Installer.ClientRunningException)
            {
                // Keep the confirmed selection in this window only. Closing the window cancels it.
                if (!exitRequested) WaitForExit(deleteOld);
            }
            catch (IOException ex) when (immediate && !committed &&
                ((ex.HResult & 0xffff) == 32 || (ex.HResult & 0xffff) == 33))
            {
                if (exitRequested) return;
                window.IsEnabled = true;
                if (InBackground) RestoreFromTray();
                if (InstallDialog.Ask(window, files.Count, target, warnings, locked: true, deleteOld: deleteOld,
                    remove: removalNames, additions: additions) == InstallChoice.AfterExit)
                    WaitForExit(deleteOld);
            }
            catch (Exception ex)
            {
                if (!confirmed && !InBackground && !exitRequested) Error(ex.Message);
                else {
                    notice = (committed ? "Изменения применены. " : "") + ex.Message;
                    try { SetTarget(clientRoot); } catch (Exception) { /* Keep the original error. */ }
                }
            }
            finally {
                foreach (var job in jobs.Where(j => j.item.Restricted))
                {
                    PromoSession.Discard(job.path);
                    job.path = null;
                    job.received = 0;
                }
                applying = false;
                if (!waiting) { RevealDeferredCatalog(); deleteAfterExit = false; deleteOldVersions.IsChecked = false; }
                window.IsEnabled = true;
                if (committed)
                {
                    RefreshTray(files.Count);
                    if (files.Count > 0 && !exitRequested) OfferNotifications(confirmed || InBackground);
                }
                if (exitRequested) window.Close();
                else {
                    if (!waiting && !committed) RestoreFromTray();
                    SyncTray();
                    Render();
                }
            }
        }

        static string Size(long bytes)
        {
            if (bytes >= 1000000000) return (bytes / 1e9).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " ГБ";
            if (bytes >= 1000000) return (bytes / 1e6).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " МБ";
            return Math.Ceiling(bytes / 1000d) + " КБ";
        }


        internal bool ReadyToInstall => ChangeCount > 0 && !applying && !checking && Compatible;

        void Update()
        {
            UpdatePromo();
            var active = selected.Values;
            bool replacing = active.Any(j => HasUpdate(j.item));
            deleteOldVersions.Visibility = Show(replacing);
            deleteOldVersions.IsEnabled = replacing && !checking && !waiting && !applying;
            if (!replacing) deleteOldVersions.IsChecked = false;
            var total = active.Sum(Planned);
            var broken = active.FirstOrDefault(j => j.error != null);
            bool busy = Downloading;
            bool removing = removals.Count > 0;
            var set = Current().Where(CanToggle).ToArray();
            int count = set.Count(IsChecked);
            all.IsEnabled = set.Length > 0 && !checking && !waiting && !applying;
            all.Visibility = Show(set.Length > 0);
            all.IsChecked = count == 0 ? false : count == set.Length ? true : (bool?)null;
            all.Content = all.IsChecked == true ? "Снять все" : "Выбрать все";
            all.ToolTip = page == Updates ? "Выбрать или отменить обновления в списке" :
                all.IsChecked == true && set.Any(i => installed.ContainsKey(i.id)) ?
                "Отметить установленные пакеты в списке для удаления после подтверждения" : null;
            foreach (var action in refresh.Values) action();
            int n = Compatible ? available.Values.Count(InUpdates) : 0;
            if (installerTag != null) n++;
            ShowInstallerUpdate();
            Text("UpdateCount").Text = n.ToString();
            Find<Border>("UpdateBadge").Visibility = Show(n > 0);
            check.IsEnabled = !checking && !applying && waitingCheck == null;
            choose.IsEnabled = !changingOptions && !checking && !waiting && !applying;
            alerts.IsEnabled = startTray.IsEnabled = automatic.IsEnabled = !exitRequested &&
                (!applying || busy || updatingProgram);
            if (savingOptions == null && (pendingOptions & Option.Automatic) == 0) automatic.IsChecked = autoRoot != null;
            if (autoRoot != null && !Watching)
            {
                automatic.Content = "Автообновление включено для другой папки";
                automatic.ToolTip = autoRoot + "\nСнимите галочку, чтобы остановить обновление этой папки.";
            }
            else
            {
                automatic.Content = "Обновлять моды автоматически и переносить после патча";
                automatic.ToolTip = demo ? "Только в тестовой папке. Задачи Windows не создаются." :
                    "Каждые 2 часа Windows проверяет обновления. Установка начнётся после выхода из игры.";
            }
            Text("ClientVersion").Text = clientGame == null ? "" : "WoT EU " + clientGame;
            UpdateCatalogStatus();
            list.IsEnabled = CanViewCards;
            apply.IsEnabled = !exitRequested && (busy || waiting ||
                (!changingOptions && !checking && !applying && ChangeCount > 0 && Compatible));
            Find<System.Windows.Shapes.Path>("ApplyIcon").Visibility = Show(!waiting && !busy && !removing);
            bool onlyUpdates = active.Count > 0 ? active.All(x => InUpdates(x.item)) : page == Updates;
            Text("ApplyLabel").Text = waiting || busy ? "Отменить" : broken != null ? "Повторить" : target == null ? "Папка игры" :
                removing ? "Применить" : onlyUpdates ? "Обновить" : "Установить";
            reset.Visibility = Show(ChangeCount > 0 && !applying);
            var cleanup = Find<Button>("CleanOld");
            cleanup.Visibility = Show(page == Updates && !replacing);
            cleanup.IsEnabled = clientRoot != null && !checking && !applying && !waiting && !confirming && !changingOptions;
            Text("Summary").Foreground = removing ? red : window.Foreground;
            Text("Summary").Text = removing ? (active.Count > 0 ? "Выбрано " + active.Count + " · " : "") +
                "К удалению " + removals.Count : active.Count == 0 ? "Ничего не выбрано" : "Выбрано " + active.Count;
            Text("Summary").ToolTip = removing ? RemovalNames(removals.Values) : null;
            UpdateProgress(total, broken);
            UpdateBoost();
        }

        void UpdateProgress(long total, Choice broken)
        {
            var active = selected.Values;
            var done = active.Sum(j => j.received);
            Text("Total").Text = active.Count > 0 ? Size(total) : "";
            bool busy = Downloading;
            bool removing = removals.Count > 0;
            status.Foreground = waiting ? tangerine : broken != null ? Paint("#FF9BAA") : sub;
            status.Text = waiting ? "Жду закрытия игры. " + (waitingResult ?? "Крестик скроет окно в трее.") :
                updatingProgram ? "Загрузка и проверка установщика…" :
                busy && done == total && active.Any(j => Planned(j) < j.item.DownloadSize && j.path == null) ? "Применяю патч…" :
                busy && done == total && active.Any(j => j.item.archive != null && j.path == null) ? "Распаковка…" :
                busy ? "Загрузка " + Size(done) + " из " + Size(total) :
                applying ? (removing ? "Применяю изменения…" : "Установка…") : broken == null ? notice :
                broken.failure == null ? "Не удалось загрузить «" + broken.item.title + "»." :
                "«" + broken.item.title + "». " + broken.failure + ".";
            if (broken != null) status.ToolTip = broken.error;
            else if (!notice.StartsWith("Установлено ") && !notice.StartsWith("Удалено ")) status.ToolTip = null;
            status.Visibility = Show(status.Text.Length > 0);
            var bar = Find<Border>("Progress");
            bar.Visibility = Show(busy);
            bar.RenderTransform = new ScaleTransform(total > 0 ? Math.Min(1, (double)done / total) : 0, 1);
        }

        void UpdateCatalogStatus()
        {
            bool empty = list.Children.Count == 0 && !(page == Updates && installerTag != null && Compatible);
            bool current = page == Updates && empty && !checking && waitingCheck == null && Compatible && target != null && checkedFeed;
            bool inline = current || (page == Updates && (checking || waitingCheck != null));
            Find<StackPanel>("CheckStatus").Visibility = Show(inline);
            Find<System.Windows.Shapes.Path>("CheckOk").Visibility = Show(current);
            Text("CheckResult").Text = current ? "Все моды обновлены" : "Проверяю обновления…";
            Text("CheckResult").Foreground = current ? mint : sub;

            Find<Border>("EmptyPanel").Visibility = Show(empty && !inline && page != Boost);
            Text("Empty").Text = checking ? "Проверяю обновления…" : !Compatible ? "Ожидается сборка для WoT EU " + clientGame :
                target == null ? "Укажите папку игры" : !checkedFeed ? "Проверьте обновления" : "В этом разделе пока пусто";
        }

        void Render()
        {
            list.Children.Clear();
            list.RowDefinitions.Clear();
            refresh.Clear();
            RenderNews();
            if (page == Danger)
            {
                Find<Grid>("Panel").Background = redPanel;
                apply.Background = Paint("#AC304A");
                apply.BorderBrush = redEdge;
                Text("Total").Foreground = Find<System.Windows.Shapes.Path>("BoxIcon").Stroke = red;
                Find<Border>("Progress").Background = red;
            }
            var items = Current().ToList();
            Text("ModCount").Text = available.Values.Count(i => !i.camo && !i.IsObject).ToString();
            Text("CamoCount").Text = available.Values.Count(i => i.camo).ToString();
            Text("ObjectCount").Text = available.Values.Count(i => i.IsObject).ToString();
            automatic.Visibility = Find<DockPanel>("UpdateOptions").Visibility = Show(page == Updates);
            Find<ScrollViewer>("Scroll").ScrollToHome();
            int cell = 0;
            // Share only this render's view of the vault. Open and save always read it again.
            PromoGrant[] grants=null;
            if (page != Updates && items.Any(i=>i.Restricted))
            {
                try { grants=promoVault.Read(); }
                catch (Exception) { grants=Array.Empty<PromoGrant>(); }
            }
            foreach (var item in items)
            {
                // A mixed News feed uses the same widths as the corresponding catalog tabs.
                int span = page == Updates || page == Danger || item.IsObject ? 2 : 1;
                if (span == 2 && cell % 2 != 0) cell++;
                if (cell % 2 == 0) list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var row = Card(item,grants);
                Grid.SetColumn(row, cell % 2);
                Grid.SetColumnSpan(row, span);
                Grid.SetRow(row, cell / 2);
                list.Children.Add(row);
                cell += span;
            }
            Update();
        }

        static Brush Surface(string left, string right) => new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(left), (Color)ColorConverter.ConvertFromString(right), 0);
        readonly Brush normal = Surface("#C71B1C27", "#A6151721");
        readonly Brush marked = Surface("#D41A372F", "#B616242B");
        readonly Brush hover = Surface("#D220222D", "#B11A1C27");
        readonly Brush edge = Paint("#37384A");
        readonly Brush chosenEdge = Paint("#398465");
        readonly Brush cardAccent = Paint("#66E7B8"), cardRemovalAccent = Paint("#FF687C"), cardInstalled = Paint("#91EBC8");
        readonly Brush textSoft = Paint("#B8BDD2");
        readonly Brush warning = Paint("#FFA08F");

        static TextBlock Label(string value, double size, Brush color, bool bold = false) => new TextBlock {
            Text = value, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
        };

        // Small line drawings use the same visual language as the Analyzer toolbar.
        FrameworkElement ItemIcon(Item item)
        {
            var icon = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(8),
                VerticalAlignment = VerticalAlignment.Center, Background = Paint("#322D4D"), Margin = new Thickness(0,0,16,0) };
            if (item.camo)
            {
                PaintPreview(icon, item);
                return icon;
            }
            string data;
            switch (item.key) {
                case "EnchantressII_Statistics":
                    data = "M2,21 V12 H6 V21 Z M10,21 V4 H14 V21 Z M18,21 V9 H22 V21 Z"; break;
                case "EnchantressII_Rancorous":
                    data = "M2,5 Q12,-1 22,5 L12,22 Z M12,22 V6 M5,11 Q12,7 19,11"; break;
                case "EnchantressII_GunHighlight":
                    data = "M3,20 V6 L6,2 L9,6 V20 Z M15,20 V6 L18,2 L21,6 V20 Z M3,16 H9 M15,16 H21"; break;
                case "EnchantressII_PenetrationMarker":
                    data = "M12,1 L21,5 V11 Q21,17 12,23 Q3,17 3,11 V5 Z M8,11 L11,14 16,8"; break;
                case "EnchantressII_Reticle":
                    data = "M12,3 A9,9 0 1 1 11.99,3 M12,0 V7 M12,17 V24 M0,12 H7 M17,12 H24 M11.5,12 H12.5"; break;
                default:
                    data = "M1,6 L11,1 21,6 11,11 Z M1,11 L11,16 21,11 M1,16 L11,21 21,16"; break;
            }
            icon.Child = new System.Windows.Shapes.Path {
                Data = Geometry.Parse(data), Stroke = Paint("#B4A3FF"), StrokeThickness = 1.7, Stretch = Stretch.Uniform,
                Width = 24, Height = 24, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            return icon;
        }

        void SetVersionTip(TextBlock title, string version)
        {
            // Keep the hit area on the text, not the full width of its grid cell.
            title.HorizontalAlignment = HorizontalAlignment.Left;
            title.Background = Brushes.Transparent;
            ToolTipService.SetInitialShowDelay(title, 0);
            ToolTipService.SetShowDuration(title, int.MaxValue);
            var tip = new ToolTip { Style=(Style)window.FindResource("CardVersionTip"), Content="v" + version };
            title.ToolTip = tip;
            title.ToolTipOpening += (s,e) => {
                // Measure in the same units as the title, including at fractional DPI.
                tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double free = LayoutInformation.GetLayoutSlot(title).Width - title.ActualWidth;
                bool beside = free >= tip.DesiredSize.Width + 8;
                tip.Placement = beside ? PlacementMode.Right : PlacementMode.Top;
                tip.HorizontalOffset = beside ? 8 : 0;
                tip.VerticalOffset = beside ? (title.ActualHeight - tip.DesiredSize.Height) / 2 : -3;
            };
        }

        Border Card(Item item, PromoGrant[] grants = null)
        {
            bool allowed = CanToggle(item), updateRow = page == Updates, art = item.camo && !updateRow;
            bool present = installed.TryGetValue(item.id, out var current);
            string versionText = !present ? item.version : HasUpdate(item) ? current + " → " + item.version : current;
            bool offerUpdate = present && !updateRow && CanSelect(item);
            var border = new Border {
                Tag = item.file, CornerRadius = new CornerRadius(7), Margin = new Thickness(5,0,5,10),
                BorderThickness = new Thickness(1), MinHeight = updateRow ? 79 : art ? 110 : 92
            };
            const int controlWidth = 60;
            var frame = new Grid();
            frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(controlWidth) });
            frame.ColumnDefinitions.Add(new ColumnDefinition());
            frame.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var stripe = new Border { Width=2, Margin=new Thickness(0,9,0,9), CornerRadius=new CornerRadius(1),
                HorizontalAlignment=HorizontalAlignment.Left };
            var glow = new Border { Child=stripe, CornerRadius=new CornerRadius(6,0,0,6), IsHitTestVisible=false };
            frame.Children.Add(glow);
            var box = new CheckBox { Name="CardCheck", Style=(Style)window.FindResource("CardSwitch"),
                IsEnabled=allowed, IsHitTestVisible=allowed };
            AutomationProperties.SetName(box, item.Label);
            var gear = updateRow ? null : SettingsGear(item,grants);
            bool canEdit = gear?.IsEnabled == true;
            var illustration = item.Restricted && item.BonusPreview == null ? new Button { Visibility = Visibility.Collapsed } : Preview(item, art);
            illustration.Name="CardPreview";
            Grid.SetColumn(illustration,2);
            frame.Children.Add(illustration);
            var detail = Label("", 13, cyan, true);
            detail.Name="CardStatus";
            var title = Label(item.title, 17, Paint("#F4F4FA"), true);
            title.Name="CardTitle";
            Button upgrade = null;
            // Keep the text anchored to the card top even when a taller neighbour
            // determines its height. Only the preview spans the full card height.
            var fields = new Grid {
                Margin=new Thickness(0,0,updateRow ? 0 : art ? 6 : 16,0) };
            fields.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(controlWidth) });
            fields.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            fields.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i=0; i<4; i++) fields.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            Grid.SetColumnSpan(fields,2);
            frame.Children.Add(fields);
            void InRow(FrameworkElement element, int col, int row, double top, double bottom)
            {
                Grid.SetColumn(element,col);
                Grid.SetRow(element,row);
                element.Margin=new Thickness(0,top,0,bottom);
                fields.Children.Add(element);
            }
            // Align with the visible Segoe UI glyphs, below the centre of the line box.
            double titleTop = updateRow ? 26 : 11;
            title.VerticalAlignment = box.VerticalAlignment = VerticalAlignment.Top;
            box.RenderTransform = new TranslateTransform(0, .75);
            InRow(box,0,0,titleTop,0);
            if (updateRow && !item.IsObject)
            {
                var icon = ItemIcon(item);
                Grid.SetColumn(icon,1);
                Grid.SetRowSpan(icon,4);
                icon.VerticalAlignment=VerticalAlignment.Top;
                icon.Margin=new Thickness(0,14,16,0);
                fields.Children.Add(icon);
            }
            if (updateRow)
            {
                var body = new DockPanel { VerticalAlignment=VerticalAlignment.Top };
                InRow(body,2,0,titleTop,10);
                detail.TextAlignment = TextAlignment.Right;
                detail.Margin = new Thickness(12,2,24,0);
                detail.VerticalAlignment = VerticalAlignment.Top;
                detail.Width = 108;
                detail.FontSize = 14;
                DockPanel.SetDock(detail,Dock.Right);
                body.Children.Add(detail);
                var version = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0,-2,0,0), Width = 200 };
                var from = Label(installed[item.id],15, textSoft);
                from.Width = 74;
                from.TextAlignment = TextAlignment.Right;
                version.Children.Add(from);
                var arrow = Label("→",19,sub);
                arrow.Margin = new Thickness(14,0,14,2);
                version.Children.Add(arrow);
                version.Children.Add(Label(item.version,15,mint,true));
                DockPanel.SetDock(version, Dock.Right);
                body.Children.Add(version);
                body.Children.Add(title);
            }
            else
            {
                var description = Label(item.description, 13.5, textSoft);
                // Reserve the same footer with or without a gear, including short descriptions.
                fields.RowDefinitions[1].Height = new GridLength(1,GridUnitType.Star);
                fields.RowDefinitions[3].MinHeight=36;
                description.VerticalAlignment=VerticalAlignment.Top;
                InRow(title,2,0,titleTop,0);
                InRow(description,2,1,1,0);
                if (gear!=null) InRow(gear,0,3,0,6);
                InRow(detail,2,3,0,8);
                if (offerUpdate)
                {
                    // The checkbox controls presence. An update is a separate choice.
                    upgrade = new Button {
                        Name = "CardUpgrade",
                        HorizontalAlignment = HorizontalAlignment.Left,
                        FontSize = 13, Padding = new Thickness(10,4,10,4), Foreground = mint,
                        Style = window.TryFindResource(typeof(Button)) as Style
                    };
                    upgrade.Click += (s,e) => {
                        if (CardsReadOnly || removals.ContainsKey(item.id)) return;
                        notice = "";
                        Select(item, !selected.ContainsKey(item.id));
                        Update();
                    };
                    InRow(upgrade,2,2,5,0);
                }
            }
            border.Child = frame;
            string download = DeltaSource(item) != null ? "Патч " + Size(item.delta.size) : Size(item.DownloadSize);
            string label = present && !updateRow ? "Установлено" : download;
            if (offerUpdate && HasUpdate(item)) label += "  ·  " + download;
            if (item.Restricted) label = versionText + "  ·  " + label;
            bool showNew = page != News && !present && recent.Contains(item.id);
            if (showNew) label = "Новинка  ·  " + label;
            if (duplicates.Contains(item.id) && !updateRow) label = "Есть дубликаты";
            if (item.key == "Mirium" && (item.version == "3.0.2" || item.version == "3.0.3") && !updateRow && !present) label += "  ·  Тестовая версия";
            string installLabel = "К установке · " + label;
            var installAccent = (Brush)window.FindResource("CardInstallAccent");
            refresh[item.id] = () => {
                bool on = selected.TryGetValue(item.id, out var choice);
                bool pendingInstall = on && !present;
                bool pendingUpdate = on && present;
                bool remove = present && removals.ContainsKey(item.id);
                bool installedCard = present && !updateRow && !remove && !pendingUpdate;
                bool editable = !CardsReadOnly;
                bool selectable = allowed && editable;
                border.IsEnabled = !item.Restricted || editable;
                border.Cursor = selectable ? Cursors.Hand : Cursors.Arrow;
                box.IsEnabled = selectable;
                box.Tag = remove ? "Removal" : pendingInstall ? "Install" : null;
                if (gear != null) gear.IsEnabled = canEdit && !remove && editable;
                box.IsChecked = IsChecked(item);
                glow.Visibility=Show(remove || (box.IsChecked==true && !(pendingUpdate && item.Restricted)));
                glow.Background=(Brush)window.FindResource(remove ? "CardRemovalFade" : pendingInstall ? "CardInstallFade" : "CardFade");
                stripe.Width=present && !remove ? 3 : 2;
                stripe.Background=remove ? cardRemovalAccent : pendingInstall ? installAccent : cardAccent;
                box.ToolTip = updateRow ? "Обновить установленную версию" : remove ? "Отменить удаление" :
                    present && allowed ? "Снять галочку, чтобы удалить при применении" : null;
                if (upgrade != null)
                {
                    upgrade.IsEnabled = editable;
                    upgrade.Visibility = Show(!remove);
                    upgrade.Content = on ? "Отменить обновление" : HasUpdate(item) ? "Обновить" : "Заменить дубликаты";
                }
                if (installedCard)
                {
                    border.Background = marked;
                    border.BorderBrush = chosenEdge;
                }
                else if (!remove && item.Restricted)
                {
                    border.Background = pendingUpdate ? redMarked : border.IsMouseOver && selectable ? redHover : normal;
                    border.BorderBrush = pendingUpdate ? redEdge : border.IsMouseOver && selectable ? red : edge;
                }
                else
                {
                    border.Background = pendingUpdate ? marked : border.IsMouseOver && selectable ? hover : normal;
                    border.BorderBrush = pendingUpdate ? chosenEdge : edge;
                }
                if (remove) detail.Foreground = red;
                else if (choice?.error != null) detail.Foreground = warning;
                else if (pendingInstall) detail.Foreground = installAccent;
                else if (installedCard) detail.Foreground = cardInstalled;
                else if (item.Restricted) detail.Foreground = !allowed ? sub : red;
                else detail.Foreground = on ? mint : showNew ? tangerine : cyan;
                if (remove) detail.Text = "К удалению";
                else if (!on) detail.Text = label;
                else if (choice.error != null) detail.Text = choice.failure ?? "Ошибка загрузки";
                else if (Downloading && choice.path == null)
                {
                    long expected = Planned(choice);
                    detail.Text = choice.received == expected && expected < item.DownloadSize ? "Применяю патч…" :
                        item.archive != null && choice.received == expected ? "Распаковка…" :
                        (choice.fullDownload ? "Полный файл · " : "") + (100L * choice.received / expected) + " %";
                }
                else detail.Text = pendingInstall ? installLabel : label;
                detail.Visibility = Show(detail.Text.Length > 0);
            };
            if (updateRow) border.ToolTip = item.description;
            else SetVersionTip(title, versionText);
            border.MouseEnter += (s,e) => { if (refresh.TryGetValue(item.id, out var fn)) fn(); };
            border.MouseLeave += (s,e) => { if (refresh.TryGetValue(item.id, out var fn)) fn(); };
            void Toggle()
            {
                if (!allowed || CardsReadOnly) return;
                notice = "";
                Choose(item, !IsChecked(item));
                Update();
            }
            box.Click += (s,e) => Toggle();
            border.MouseLeftButtonUp += (s,e) => {
                // A disabled button routes pointer events to its parent. Keep this area out of card selection.
                if (gear != null && new Rect(gear.RenderSize).Contains(e.GetPosition(gear))) return;
                if (!box.IsMouseOver && !illustration.IsMouseOver && upgrade?.IsMouseOver != true && !(e.OriginalSource is Button)) Toggle();
            };
            return border;
        }

        static BitmapImage ReadImage(string resource)
        {
            using (var data = Catalog.Resource(resource)) {
                var png = new BitmapImage();
                png.BeginInit();
                png.StreamSource = data;
                png.CacheOption = BitmapCacheOption.OnLoad;
                png.EndInit();
                png.Freeze();
                return png;
            }
        }

        async void PaintPreview(Border tile, Item item)
        {
            BitmapImage png = null;
            if (item.Restricted) return;
            if (item.camo && resources.Contains(item.preview))
            {
                if (!previews.TryGetValue(item.key, out png)) previews[item.key] = png = ReadImage(item.preview);
                tile.Background = new ImageBrush(png) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left };
                if (builtInArt.TryGetValue(item.key, out var original) && original == item.pngSha256) return;
            }
            else if (item.camo)
                tile.Background = new ImageBrush(window.Icon) { Stretch = Stretch.Uniform, Opacity = .52 };
            string key = item.MediaKey(false);
            if (!thumbnails.TryGetValue(key, out var task))
                thumbnails[key] = task = Thumbnails.Load(catalog, item, demo, lifetime.Token, mediaFolder);
            png = await task;
            void ShowPoster()
            {
                if (disposed || !thumbnails.TryGetValue(key, out var current) || current != task) return;
                if (png == null) { thumbnails.Remove(key); return; }
                tile.Background = new ImageBrush(png) { Stretch = Stretch.UniformToFill, AlignmentX = item.camo ? AlignmentX.Left : AlignmentX.Center };
            }
            // The first cards can be created before Application.Run sets the WPF context.
            if (tile.Dispatcher.CheckAccess()) ShowPoster();
            else await tile.Dispatcher.InvokeAsync(ShowPoster);
        }

    }

    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string mode = args.Length == 1 ? args[0] : "";
            if (mode == "--tray" || mode == "--remind-later" || mode == "--auto-update" ||
                mode == "--check-now" || mode == "--patch-check")
            {
#if !DEMO
                try
                {
                    if (mode == "--tray")
                    {
                        Environment.ExitCode = ResidentTray.Run(AutoUpdate.Home,
                            () => DesktopOptions.Read(AutoUpdate.Home).tray);
                    }
                    else if (mode == "--remind-later") BackgroundCheck.RemindLater(AutoUpdate.Home);
                    else
                    {
                        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                        Environment.ExitCode = UpdateTask.Run(mode);
                    }
                }
                catch (Exception) { Environment.ExitCode = 1; }
#endif
                return;
            }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ShowWindow(mode == "--updates");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void ShowWindow(bool updates)
        {
            try
            {
#if DEMO
                var app = new Application();
                var main = new MainWindow(true);
#else
                var dispatcher = Dispatcher.CurrentDispatcher;
                MainWindow main = null;
                void Post(Action<MainWindow> action) => dispatcher.BeginInvoke(new Action(() => {
                    if (main != null && !main.Closed) action(main);
                }));
                using var session = ResidentTray.WindowSession.TryOpen(AutoUpdate.Home,
                    () => Post(ui => ui.ActivateWindow()), () => Post(ui => ui.RequestExit()),
                    () => Post(ui => ui.CancelWaiting()));
                if (session == null) return;
                var app = new Application();
                main = new MainWindow(false, session: session);
#endif
                if (updates) main.OpenUpdates();
                app.Run(main.window);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Enchantress II", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }
}
