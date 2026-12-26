using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        const string BoostStop = @"Local\EnchantressII_BoostFPS_Stop";
        const string BoostApplied = @"Local\EnchantressII_BoostFPS_Applied";
        readonly DispatcherTimer boostPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly Func<bool> boostCpuProbe = CompatibleBoostCpu;
        bool? boostSupported;
        int boostReturnPage = Mods;
        Process boostProcess;
        bool boostChecking, boostBusy, boostStopped, boostPending, boostVisible;
        int boostCheckNo;
        sealed class Devices
        {
            public string target, processor, adapter;
            public bool cpu, restore, cachedCpu, cachedGpu;
            public int limit = -1;
        }
        Devices devices;
        string BoostTarget => clientRoot == null ? null : Path.Combine(clientRoot, "win64", "WorldOfTanks.exe");
        Button BoostButton(bool cpu) => Find<Button>(cpu ? "BoostCpuAction" : "BoostGpuAction");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string description;
            public uint flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string key;
        }
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string name, uint index, ref DisplayDevice device, uint flags);
        static bool CompatibleBoostCpu()
        {
            using (var self = Process.GetCurrentProcess()) return EnskLocal.Layout.Choose(self.Handle) != 0;
        }

        bool CheckBoostCpu()
        {
            try { return boostCpuProbe(); }
            catch (Exception) { return false; }
        }

        Devices InspectDevices(string path)
        {
            var d = new Devices { cpu = CheckBoostCpu(), processor = "Процессор не определён", adapter = "Видеокарта не определена" };
            if (!d.cpu) return d;
            try
            {
                string name = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                    "ProcessorNameString", null) as string;
                if (!String.IsNullOrWhiteSpace(name)) d.processor = name.Trim().Replace(" 16-Core Processor", "");
            } catch (Exception) { }
            try
            {
                var gpu = new DisplayDevice { cb = Marshal.SizeOf(typeof(DisplayDevice)) };
                for (uint i = 0; i < 32 && EnumDisplayDevices(null, i, ref gpu, 0); ++i)
                    if ((gpu.flags & 4) != 0) { d.adapter = gpu.description; break; }
            } catch (Exception) { }
            if (path == null) return d;
            try { d.target = FrameLimitCheck.ValidateClient(path); }
            catch (Exception) { return d; }
            d.limit = FrameLimitCheck.Read(path);
            d.restore = d.limit == 0 && FrameLimitCheck.CanRestore(path);
            return d;
        }

        void InitBoost()
        {
            // Handle an attempted selection before the shared navigation handler runs.
            tabs[Boost].Checked += (s,e) => {
                if (boostSupported == true) return;
                e.Handled = true;
                tabs[Boost].IsChecked = false;
                tabs[page].IsChecked = true;
            };
            // The game path is resolved separately and can change during startup.
            // Do not query the driver or touch the download cache on the first render.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => {
                if (disposed || exitRequested) return;
                SetBoostSupport(await Task.Run(CheckBoostCpu));
            }));
            Text("BoostCpuFile").Text = BoostCatalog.Cpu.Caption;
            Text("BoostGpuFile").Text = BoostCatalog.Gpu.Caption;
            Find<Button>("BoostDetect").Click += (s,e) => CheckBoost(true);
            BoostButton(true).Click += async (s,e) => await RunBoost(true);
            BoostButton(false).Click += async (s,e) => await RunBoost(false);
            boostPoll.Tick += (s,e) => ObserveBoost();
        }
        void SetBoostSupport(bool supported)
        {
            if (disposed || exitRequested) return;
            boostSupported = supported;
            var tab = tabs[Boost];
            bool hadFocus = tab.IsKeyboardFocusWithin || Find<ScrollViewer>("BoostView").IsKeyboardFocusWithin;
            tab.IsEnabled = supported;
            tab.Visibility = Show(supported);
            if (supported) return;
            devices = null;
            StopBoost();
            if (page != Boost) return;
            var back = tabs[boostReturnPage];
            if (back.Visibility != Visibility.Visible || !back.IsEnabled) back = tabs[Mods];
            back.IsChecked = true;
            if (hadFocus && window.IsActive) back.Focus();
        }
        void UpdateBoost()
        {
            if (page != Boost) boostReturnPage = page;
            var active = page == Boost && boostSupported == true;
            Find<ScrollViewer>("BoostView").Visibility = Show(active);
            Find<ScrollViewer>("Scroll").Visibility = Show(!active);
            Find<Border>("PackageActions").Visibility = Show(!active || applying || waiting || Downloading);
            if (active && !boostVisible)
            {
                boostVisible = true;
                CheckBoost(false);
            }
            else if (!active) boostVisible = false;
            else if (devices == null && !boostChecking) CheckBoost(false);
            else DisplayBoost();
            choose.IsEnabled &= !boostBusy;
        }
        async void CheckBoost(bool clear)
        {
            if (disposed || exitRequested || boostBusy || boostSupported != true) return;
            if (clear) BoostMessage("");
            int token = ++boostCheckNo;
            string path = BoostTarget;
            boostChecking = true;
            DisplayBoost();
            Devices snapshot;
            try
            {
                var scan = Task.Run(() => {
                    var data = InspectDevices(path);
                    if (!data.cpu) return data;
                    data.cachedCpu = BoostCatalog.Cpu.IsCached(feed);
                    data.cachedGpu = BoostCatalog.Gpu.IsCached(feed);
                    return data;
                });
                if (await Task.WhenAny(scan, Task.Delay(15000)) != scan)
                {
                    if (token == boostCheckNo && !disposed)
                        BoostMessage("Проверка заняла слишком много времени. Повторите её.", true);
                    snapshot = new Devices { processor = "Не удалось проверить оборудование" };
                }
                else snapshot = await scan;
            }
            catch (Exception) { snapshot = new Devices { processor = "Не удалось проверить оборудование" }; }
            if (disposed || exitRequested || token != boostCheckNo) return;
            boostChecking = false;
            if (!snapshot.cpu) { SetBoostSupport(false); return; }
            devices = snapshot;
            DisplayBoost();
        }

        void BoostMessage(string message, bool error = false)
        {
            if (disposed) return;
            var block = Text("BoostFeedback");
            block.Text = message;
            block.Visibility = Show(!string.IsNullOrEmpty(message));
            block.Foreground = error ? Paint("#FFA2AC") : cyan;
        }
        void DisplayBoost()
        {
            if (disposed || page != Boost || boostSupported != true) return;
            var d = devices;
            var header = Text("BoostDevice");
            header.Text = d == null ? "Определяю оборудование…" : d.processor +
                (String.IsNullOrWhiteSpace(d.adapter) ? "" : "   ·   " + d.adapter);
            header.ToolTip = header.Text;
            Find<Button>("BoostDetect").IsEnabled = !boostBusy && !boostChecking;
            bool available = d?.cpu == true && !boostBusy && !boostChecking && !waiting && !applying && !exitRequested;
            bool watching = boostProcess != null;
            bool live = watching && !boostProcess.HasExited && BoostAppliedNow();
            bool targetOk = d?.target != null && String.Equals(d.target, BoostTarget, StringComparison.OrdinalIgnoreCase);
            string missing = clientRoot == null ? "Выберите папку World of Tanks EU вверху окна." :
                "Не удалось подтвердить клиент EU. Проверьте путь к игре.";
            string cpuInfo = watching ? (live ? "Профиль применён к текущей игре. При отключении исходный выбор ядер восстановится." :
                "Запустите World of Tanks EU через Game Center. Модпак можно свернуть в трей.") :
                d?.cpu != true ? "Нужны две группы по 8 ядер с кэшем L3 на 96 и 32 МиБ и все 32 доступных потока." :
                !targetOk ? missing : "Для игры доступны 8 ядер и 16 потоков.\nКэш L3 группы — 96 МиБ из 128 МиБ.";
            string cpuStatus = watching ? (boostStopped ? "Отключение…" : live ? "Включён" : "Ожидание игры") :
                d?.cpu != true ? "Недоступно" : targetOk ? "Совместимо" : "Нужна игра";
            SetBoostCard(true, cpuStatus, cpuInfo, watching ? "Отключить буст" :
                d?.cpu != true ? "Не поддерживается" : d.cachedCpu ? "Включить буст" : "Скачать и включить буст",
                !boostBusy && !boostStopped && (watching || (available && d?.cpu == true && targetOk)), watching || (d?.cpu == true && targetOk));
            int cap = d?.limit ?? -1;
            bool restore = d?.restore == true;
            string gpuInfo = !targetOk ? missing : restore ? "Лимит снят этой программой. Можно вернуть сохранённое значение." :
                cap == 0 ? "В профиле World of Tanks ограничение уже отключено. Загрузка программы не нужна." :
                cap == -2 ? "Действует общий лимит NVIDIA. Программа меняет только отдельную настройку игры." :
                cap < 0 ? "Не найден совместимый профиль World of Tanks в драйвере NVIDIA." :
                "Сейчас для World of Tanks установлен предел " + cap + " FPS. Для изменения закройте игру.";
            SetBoostCard(false, !targetOk ? "Нужна игра" : cap == 0 ? "Без лимита" :
                cap < 0 ? "Недоступно" : "Лимит " + cap + " FPS", gpuInfo,
                restore ? "Вернуть прежний лимит" : cap == 0 ? "Лимит уже выключен" :
                cap < 0 ? "Недоступно" : d.cachedGpu ? "Снять лимит FPS" : "Скачать и снять лимит",
                available && targetOk && (cap > 0 || restore), targetOk && cap >= 0);
        }
        void SetBoostCard(bool cpu, string statusText, string info, string action, bool enabled, bool good)
        {
            string key = cpu ? "BoostCpu" : "BoostGpu";
            bool scan = boostChecking && devices == null;
            var state = Text(key + "Status");
            state.Text = scan ? "Проверка…" : statusText;
            state.Foreground = good ? mint : sub;
            Text(key + "Info").Text = scan ? "Проверяю совместимость с игрой и оборудованием…" : info;
            var button = BoostButton(cpu);
            button.Content = scan ? "Проверка…" : action;
            button.IsEnabled = enabled;
            button.Background = enabled ? (Brush)window.Resources["Primary"] : Paint("#292C3C");
            button.BorderBrush = enabled ? Paint("#9176FF") : Paint("#44475A");
        }

        static bool BoostAppliedNow()
        {
            try
            {
                using (var handle = EventWaitHandle.OpenExisting(BoostApplied))
                    return handle.WaitOne(0);
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        static Process StartBoostFile(Feed feed, BoostCatalog.Entry tool, string path, string arguments)
        {
            if (!String.Equals(path,feed.BoostPath(tool.File,tool.Hash),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Путь к программе изменился.");
            // Hold a read-only handle through verification and process creation.
            using (var guard = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (!tool.IsCached(feed)) throw new InvalidDataException("Проверка программы не пройдена.");
                return Process.Start(new ProcessStartInfo(path,arguments) {
                    CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path),
                    WindowStyle = ProcessWindowStyle.Hidden
                }) ?? throw new IOException("Windows не запустила программу.");
            }
        }
        async Task RunBoost(bool cpu)
        {
            if (boostBusy || disposed || exitRequested || boostSupported != true || page != Boost) return;
            if (cpu && boostProcess != null) { StopBoost(); return; }
            var d = devices;
            string path = BoostTarget;
            if (boostChecking || d?.cpu != true || d.target == null || path == null || applying || waiting ||
                !String.Equals(path,d.target,StringComparison.OrdinalIgnoreCase) || path.Contains("\"") ||
                (!cpu && d.limit <= 0 && !d.restore)) return;
            var tool = cpu ? BoostCatalog.Cpu : BoostCatalog.Gpu;
            if (!cpu && !demo)
            {
                if (Installer.ClientRunning(clientRoot)) { BoostMessage("Сначала закройте игру.",true); return; }
                var prompt = (d.restore ? "Вернуть сохранённый предел кадров" : "Снять ограничение " + d.limit + " FPS") +
                    " в профиле NVIDIA «World of Tanks»?\n\nИзменение затронет все копии игры и сохранится после выхода из модпака." +
                    (d.restore ? "" : " Нагрузка на видеокарту и энергопотребление могут вырасти. Вернуть прежний лимит можно на этой вкладке.");
                if (MessageBox.Show(window,prompt,"Лимит FPS",MessageBoxButton.YesNo,MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;
            }
            boostBusy = true;
            choose.IsEnabled = false;
            DisplayBoost();
            bool loaded = false;
            try
            {
                BoostMessage(tool.IsCached(feed) ? "Проверяю программу…" : "Загружаю программу с GitHub…");
                var token = lifetime.Token;
                string file = await Task.Run(() => feed.FetchBoost(tool.File,BoostCatalog.Tag,tool.Hash,tool.Bytes,token,null));
                token.ThrowIfCancellationRequested();
                loaded = true;
                if (disposed || exitRequested || d != devices || path != BoostTarget || applying || waiting) return;
                if (FrameLimitCheck.ValidateClient(path) != path)
                    throw new InvalidDataException("Указанный клиент изменился.");
                if (demo) { BoostMessage("Проверка пройдена. В режиме предпросмотра программы не запускаются."); return; }
                if (cpu)
                {
                    if (Mutex.TryOpenExisting(@"Local\EnchantressII_BoostFPS", out var other))
                    {
                        other.Dispose();
                        BoostMessage("BoostFPS уже открыт. Закройте его перед включением из модпака.", true);
                        return;
                    }
                    using (var self = Process.GetCurrentProcess())
                        boostProcess = StartBoostFile(feed,tool,file,"--watch \"" + path + "\" --owner " + self.Id);
                    boostStopped = false;
                    boostPending = true;
                    boostPoll.Start();
                    BoostMessage("Подключаю профиль процессора…");
                }
                else
                {
                    bool unchanged = await Task.Run(() => FrameLimitCheck.Read(path) == d.limit &&
                        FrameLimitCheck.CanRestore(path) == d.restore);
                    token.ThrowIfCancellationRequested();
                    if (!unchanged || Installer.ClientRunning(clientRoot) || path != BoostTarget || applying || waiting)
                    { BoostMessage("Состояние клиента или профиля изменилось. Повторите проверку.", true); return; }
                    using (var child=StartBoostFile(feed,tool,file,(d.restore ? "--restore \"" : "--disable \"")+path+"\""))
                    {
                        BoostMessage("Проверяю изменение лимита…");
                        var completion = Task.Run(() => { child.WaitForExit(); return child.ExitCode; });
                        if (await Task.WhenAny(completion, Task.Delay(30000)) != completion)
                            BoostMessage("Ожидаю завершения программы NVIDIA. Изменение ещё не подтверждено.");
                        int code = await completion;
                        if (!disposed)
                        {
                            int actual = await Task.Run(() => FrameLimitCheck.Read(path));
                            bool ok = code == 0 && (d.restore ? actual > 0 : actual == 0);
                            BoostMessage(ok ? (d.restore ? "Исходный лимит восстановлен." : "Лимит для игры выключен.") :
                                code == 3 ? "Откройте модпак без прав администратора." :
                                code == 5 ? "Сначала закройте игру." :
                                code == 9 ? "Не удалось проверить резервную копию лимита." :
                                code == 12 ? "Лимит восстановлен, но резервная копия осталась." :
                                "Не удалось подтвердить изменение лимита. Код программы " + code + ".", !ok);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (PathTooLongException)
            {
                BoostMessage("Слишком длинный путь к локальному кэшу программы.",true);
            }
            catch (Exception e)
            {
                BoostMessage(loaded ? "Не удалось запустить программу. " + e.Message :
                    "Программа не загружена. Проверьте подключение и наличие файла в выпуске " + BoostCatalog.Tag +
                    " на GitHub. Непроверенные файлы не запускаются.",true);
            }
            finally
            {
                boostBusy = false;
                if (exitRequested && !disposed) window.Close();
                else if (!disposed)
                {
                    choose.IsEnabled = !changingOptions && !checking && !waiting && !applying;
                    CheckBoost(false);
                }
            }
        }
        void ObserveBoost()
        {
            var child = boostProcess;
            if (child == null) { boostPoll.Stop(); return; }
            if (child.HasExited)
            {
                int code = child.ExitCode;
                bool stopped = boostStopped;
                child.Dispose(); boostProcess = null;
                boostPoll.Stop();
                boostStopped = boostPending = false;
                BoostMessage(code == 0 && stopped ? "Профиль процессора отключён." :
                    code == 3 ? "Программа уже открыта. Закройте её перед включением из модпака." :
                    code == 8 ? "Выбор ядер игры уже ограничен другой программой." :
                    code == 9 ? "Выбор ядер изменила другая программа. Её настройка сохранена." :
                    code == 11 ? "Возврат ядер не подтверждён. Полностью закройте игру." :
                    "Программа завершилась. Код " + code + ".", code != 0);
                if (!disposed) CheckBoost(false);
                return;
            }
            if (boostPending) { boostPending = false; BoostMessage(""); }
            if (boostStopped) SignalBoostStop();
            else if (InBackground) return;
            DisplayBoost();
        }
        void SignalBoostStop()
        {
            if (boostProcess == null || boostPending || boostProcess.HasExited) return;
            try
            {
                using (var stop = EventWaitHandle.OpenExisting(BoostStop))
                    if (!boostProcess.HasExited) stop.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (UnauthorizedAccessException) { }
        }
        void StopBoost()
        {
            if (boostProcess == null) return;
            boostStopped = true;
            SignalBoostStop();
            DisplayBoost();
        }
        void ChangeBoostTarget()
        {
            ++boostCheckNo; devices = null; boostChecking = false;
            StopBoost();
            BoostMessage("");
        }
        void DisposeBoost()
        {
            ++boostCheckNo;
            boostPoll.Stop();
            // --owner already watches this process. Do not send a global
            // stop request while a newly started child may still be waiting for its mutex.
            if (!boostPending) SignalBoostStop();
            boostProcess?.Dispose(); boostProcess = null;
        }
    }
}
