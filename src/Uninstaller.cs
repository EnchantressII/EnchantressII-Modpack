using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Entry = Pack.UninstallFiles.Entry;

namespace Pack
{
    // A standalone program. No silent mode, user-supplied profile or command-line deletion.
    internal sealed class Uninstaller
    {
        readonly string home;
        readonly HashSet<string> folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<CheckBox,Entry> choices = new Dictionary<CheckBox,Entry>();
        readonly Window window;
        readonly Item[] catalog=Catalog.BuiltIn().items;
        string gameRoot;
        Installer.OldPackage[] packages=Array.Empty<Installer.OldPackage>();
        bool busy;
        bool Full => Get<RadioButton>("Full").IsChecked == true;
        T Get<T>(string name) where T: FrameworkElement => (T)window.FindName(name);
        static bool Same(string a,string b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static bool Under(string path,string folder) => path.StartsWith(folder + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);

        [STAThread]
        static void Main()
        {
            try
            {
                var app=new Application();
                string home=AutoUpdate.Home;
                var tool=new Uninstaller(home, StandardFolders());
                try { tool.gameRoot=new AutoUpdate(home,Catalog.BuiltIn(),null,false).Root; }
                catch (Exception) { /* Can still choose a game folder manually. */ }
                if (string.IsNullOrEmpty(tool.gameRoot)) tool.gameRoot=DesktopOptions.FindClient(home);
                tool.window.ContentRendered += async (s,e) => await tool.Scan();
                app.Run(tool.window);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Удаление EnchantressII",MessageBoxButton.OK,MessageBoxImage.Error); }
        }

        static IEnumerable<string> StandardFolders()
        {
            string downloads=Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "{374DE290-123F-4565-9164-39C4925E467B}", null) as string;
            yield return downloads ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            yield return InstalledApp.Source(AutoUpdate.Home);
            yield return AppDomain.CurrentDomain.BaseDirectory;
        }

        internal Uninstaller(string profile,IEnumerable<string> roots)
        {
            home=profile;
            foreach (var dir in roots.Where(p => !string.IsNullOrWhiteSpace(p))) folders.Add(dir);
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Uninstall.xaml"))
                window=(Window)XamlReader.Load(stream);
            window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height-12);
            window.Width=Math.Min(window.Width,SystemParameters.WorkArea.Width-12);
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png"))
            {
                var icon=new BitmapImage();
                icon.BeginInit();
                icon.CacheOption=BitmapCacheOption.OnLoad;
                icon.StreamSource=stream;
                icon.EndInit();
                window.Icon=Get<Image>("Logo").Source=icon;
            }
            window.Closing += (s,e) => e.Cancel=busy;
            foreach (var name in new[]{"Close","Cancel"}) Get<Button>(name).Click += (s,e) => window.Close();
            Get<Button>("Folder").Click += async (s,e) => {
                using var dialog=new System.Windows.Forms.FolderBrowserDialog { Description="Папка с установщиками EnchantressII",ShowNewFolderButton=false };
                if (dialog.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
                folders.Add(dialog.SelectedPath);
                await Scan();
            };
            Get<Button>("Refresh").Click += async (s,e) => await Scan();
            Get<Button>("ChooseGame").Click += async (s,e) => {
                using var dialog=new System.Windows.Forms.FolderBrowserDialog { Description="Папка World of Tanks EU",ShowNewFolderButton=false };
                if (dialog.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
                gameRoot=dialog.SelectedPath;
                await Scan();
            };
            Get<Button>("Delete").Click += async (s,e) => await Confirm();
            Get<RadioButton>("Old").Checked += (s,e) => Display(choices.Values.ToList());
            Get<RadioButton>("Full").Checked += async (s,e) => {
                Display(choices.Values.ToList());
                if (gameRoot!=null) await Scan();
            };
            Get<CheckBox>("All").Click += (s,e) => {
                foreach (var box in choices.Keys.Where(b=>b.IsEnabled)) box.IsChecked=Get<CheckBox>("All").IsChecked==true;
                Update();
            };
            Display(new List<Entry>());
        }

        internal static HashSet<string> Protected(string home,IList<Entry> found)
        {
            var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Version newest=found.Select(f=>f.Version).OrderByDescending(v=>v).FirstOrDefault();
            var marker=Path.Combine(home,"worker-version.txt");
            var worker=Path.Combine(home,"worker");
            string active=null;
            if (File.Exists(marker) && (File.GetAttributes(marker) & FileAttributes.ReparsePoint)==0 &&
                new FileInfo(marker).Length<=80)
                active=File.ReadAllText(marker).Trim();
            foreach (var entry in found)
            {
                if (entry.Version==newest || (Under(entry.Path,worker) &&
                    (string.IsNullOrEmpty(active) || Same(Path.GetFileName(Path.GetDirectoryName(entry.Path)),active))))
                    keep.Add(entry.Path);
            }
            return keep;
        }

        internal void Display(List<Entry> found)
        {
            var list=Get<StackPanel>("Rows");
            list.Children.Clear();
            choices.Clear();
            var keep=Protected(home,found);
            bool full=Full;
            Get<TextBlock>("Explanation").Text=full
                ? "Удалятся установщики, все версии модов EnchantressII и их резервные копии, фоновые задачи и кэш. Закройте игру и выберите «Выход» в трее."
                : "Отметьте ненужные установщики. Последняя версия и активная фоновая копия сохранятся. Если файла нет в списке, добавьте его папку.";
            Get<Button>("Delete").Content=full ? "Удалить модпак" : "Удалить выбранное";
            Get<DockPanel>("GameRow").Visibility=full ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("GameFolder").Text=gameRoot ?? "Выберите папку игры, чтобы удалить моды";
            Get<TextBlock>("GameFolder").ToolTip=gameRoot;
            var scope=Get<TextBlock>("Scope");
            scope.Foreground=new SolidColorBrush(full ? Color.FromRgb(255,172,144) : Color.FromRgb(156,219,198));
            scope.Text=!full ? "Установленные моды, их старые версии и резервные копии сохранятся." :
                gameRoot==null ? "Игра не найдена. Без выбора папки моды останутся на диске." :
                $"К удалению файлов модов — {packages.Length}. Из них резервных копий — {packages.Count(p=>p.Backup)}.";
            Get<CheckBox>("All").Visibility=full ? Visibility.Collapsed : Visibility.Visible;
            foreach (var entry in found)
            {
                bool allowed=!keep.Contains(entry.Path);
                string location=Under(entry.Path,Path.Combine(home,"worker")) ? "Фоновая копия" :
                    Under(entry.Path,Path.Combine(home,"installer")) ? "В кэше" : "Установщик";
                var content=new StackPanel();
                var title=new TextBlock { Foreground=Brushes.White, FontWeight=FontWeights.SemiBold,
                    Text="v"+entry.Version+"   ·   "+location+(allowed || full ? "" : "   ·   Сохранится") };
                content.Children.Add(title);
                content.Children.Add(new TextBlock { Text=entry.Path, TextWrapping=TextWrapping.Wrap,FontSize=12,
                    Margin=new Thickness(0,3,0,0), Foreground=new SolidColorBrush(Color.FromRgb(178,181,206)) });
                var box=new CheckBox { Content=content,IsEnabled=!full && allowed,IsChecked=full || allowed,
                    Opacity=allowed || full ? 1 : .65,Cursor=Cursors.Hand,VerticalContentAlignment=VerticalAlignment.Center,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(9,0,0,0),Margin=new Thickness(10,8,12,8) };
                choices.Add(box,entry);
                box.Click += (s,e)=>Update();
                list.Children.Add(new Border { Child=box,BorderBrush=new SolidColorBrush(Color.FromRgb(46,48,66)),
                    BorderThickness=new Thickness(0,0,0,1) });
            }
            var empty=Get<TextBlock>("Empty");
            empty.Text="Установщики не найдены";
            empty.Visibility=choices.Count>0 ? Visibility.Collapsed : Visibility.Visible;
            Get<ScrollViewer>("Scroll").ScrollToHome();
            Update();
        }

        List<Entry> Selected() => choices.Where(p=>p.Key.IsChecked==true).Select(p=>p.Value).ToList();

        void Update()
        {
            int count=Selected().Count;
            var all=Get<CheckBox>("All");
            int enabled=choices.Keys.Count(b=>b.IsEnabled);
            all.IsEnabled=enabled>0;
            all.IsChecked=count==0 ? false : enabled==count ? true : (bool?)null;
            Get<TextBlock>("Summary").Text="Выбрано "+count+" из "+choices.Count;
            Get<Button>("Delete").IsEnabled=count>0 || (Full && (Directory.Exists(home) || packages.Length>0));
        }

        void Working(bool value)
        {
            busy=value;
            ((Grid)window.Content).IsEnabled=!busy;
            window.Cursor=busy ? Cursors.Wait : Cursors.Arrow;
        }

        async Task Scan()
        {
            if (busy) return;
            Working(true);
            try
            {
                Get<TextBlock>("Summary").Text="Ищу установщики…";
                var entries=await Task.Run(()=>UninstallFiles.Find(home,folders));
                if (Full && gameRoot!=null)
                {
                    Get<TextBlock>("Summary").Text="Проверяю моды и резервные копии…";
                    packages=await Task.Run(()=>Installer.FindForUninstall(gameRoot,catalog));
                }
                Display(entries);
            }
            catch (Exception ex) { Get<TextBlock>("Summary").Text=ex.Message; Get<Button>("Delete").IsEnabled=false; }
            finally { Working(false); }
        }

        static void RequireClosed(string home,IEnumerable<Entry> entries,bool full)
        {
            var versions=entries.Select(e=>e.Version).Distinct().ToList();
            if (full) versions.Add(Assembly.GetExecutingAssembly().GetName().Version);
            if (versions.Any(v=>ResidentTray.HasWindow(home,v)))
                throw new InvalidOperationException("Сначала завершите установку и выберите «Выход» в меню значка модпака в трее.");
            if (!full) return;
            foreach (var tool in new[]{BoostCatalog.Cpu,BoostCatalog.Gpu})
            {
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(tool.File)))
                    using (p) if (!p.HasExited) throw new InvalidOperationException("Сначала завершите работу буста.");
            }
        }

        internal static void Remove(string home,IList<Entry> found,IList<Entry> selected,bool full,
            string root=null, Item[] known=null, Installer.OldPackage[] plan=null)
        {
            InstalledApp.CheckHome(home);
            if (selected.Any(e=>!found.Contains(e)) || selected.Distinct().Count()!=selected.Count ||
                (full && selected.Count!=found.Count))
                throw new InvalidOperationException("Обновите список версий.");
            var keep=Protected(home,found);
            foreach (var file in selected)
            {
                if (!full && keep.Contains(file.Path)) throw new InvalidOperationException("Версия используется.");
                var now=UninstallFiles.Inspect(file.Path);
                if (now==null || now.Digest!=file.Digest || now.Identity!=file.Identity)
                    throw new IOException("Файл изменился. Обновите список версий.\n"+file.Path);
            }
            RequireClosed(home,selected,full);
            if (full)
            {
                if (root!=null)
                    Installer.DeleteForUninstall(root,known,plan,()=>UninstallBackground.Remove(home));
                else UninstallBackground.Remove(home);
            }
            foreach (var file in selected)
            {
                try { UninstallFiles.Delete(file); }
                catch (Exception ex) { throw new IOException("Не удалось удалить файл. Закройте модпак и повторите попытку.\n"+file.Path+"\n"+ex.Message,ex); }
            }
            if (!full) return;
            UninstallCache.Clear(home);
            string tool=InstalledApp.Target(home);
            if (InstalledApp.IsTool(tool) && InstalledApp.Source(home)!=null)
            {
                if (Same(tool,Assembly.GetExecutingAssembly().Location))
                {
                    // Windows locks an executing image. Move only this running copy out of
                    // the profile, leaving it to the system's normal temporary-file cleanup.
                    File.Move(tool,Path.Combine(Path.GetTempPath(),"EnchantressII-Uninstall-"+Guid.NewGuid().ToString("N")+".tmp"));
                }
                else File.Delete(tool);
            }
            InstalledApp.Unregister(home);
            if (Directory.Exists(home) && !Directory.EnumerateFileSystemEntries(home).Any())
                Directory.Delete(home,false);
        }

        async Task Confirm()
        {
            if (busy) return;
            bool full=Full;
            var selected=Selected();
            var found=choices.Values.ToList();
            string prompt=full ? "Удалить модпак, все его версии, фоновые задачи и кэш?" : "Удалить выбранные старые версии?";
            if (full && gameRoot!=null)
            {
                int backups=packages.Count(p=>p.Backup), legacy=packages.Count(p=>p.Legacy);
                prompt+="\n\n"+gameRoot+"\nМоды, камуфляжи и 3D-объекты всех патчей — "+(packages.Length-backups)+
                    " файлов.\nРезервные копии — "+backups+" файлов.";
                if (legacy>0) prompt+="\nВ том числе старые камуфляжи без meta.xml — "+legacy+".";
            }
            else prompt+="\n\nМоды и их резервные копии сохранятся.";
            prompt+="\nУстановщики — "+selected.Count+" файлов.\n\nФайлы удаляются без корзины. Сторонние моды и активации сохранятся.";
            if (MessageBox.Show(window,prompt,window.Title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            Working(true);
            bool done=false;
            try
            {
                Get<TextBlock>("Summary").Text="Удаляю выбранные файлы…";
                await Task.Run(()=>Installer.WithInstallLock(()=>{Remove(home,found,selected,full,gameRoot,catalog,packages);return true;}));
                done=true;
            }
            catch (Exception ex) { MessageBox.Show(window,ex.Message,window.Title,MessageBoxButton.OK,MessageBoxImage.Warning); }
            finally { Working(false); }
            if (done && full)
            {
                MessageBox.Show(window,"Модпак удалён. Удалено файлов модов и копий — "+packages.Length+".",window.Title);
                window.Close();
                return;
            }
            await Scan();
            if (done) Get<TextBlock>("Summary").Text="Удалено файлов — "+selected.Count;
        }

#if ISOLATED_TESTS
        internal Window TestWindow => window;
#endif
    }
}
