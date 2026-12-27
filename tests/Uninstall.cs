#if !ISOLATED_TESTS
#error This program may run only with an isolated registry key and task scheduler
#endif
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Pack
{
    internal static class UninstallTests
    {
        static void Check(bool state, string error)
        {
            if (!state) throw new Exception(error);
        }

        static void Refuse(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException) { return; }
            throw new Exception("Unsafe removal accepted");
        }

        static void Save(Window w,string file)
        {
            var root=(FrameworkElement)w.Content;
            root.Measure(new Size(724,625));
            root.Arrange(new Rect(0,0,724,625));
            root.UpdateLayout();
            var bmp=new RenderTargetBitmap(724,625,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var output=File.Create(file);
            png.Save(output);
        }

        [STAThread]
        static int Main(string[] args)
        {
            var app=new Application();
            var work=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"eii-test-uninstall-"+Guid.NewGuid().ToString("N"))).FullName;
            string home=Directory.CreateDirectory(Path.Combine(work,"Modpack")).FullName;
            string folder=Directory.CreateDirectory(Path.Combine(work,"Downloads")).FullName;
            var previousCheck=Installer.TestClientRunning;
            try
            {
                CheckUninstallBackground.Run();
                CheckUninstallMods.Run();
                var scheduler=new CheckUninstallBackground.Scheduler();
                UpdateTask.TestScheduler=()=>scheduler;
                InstalledApp.Register(home);
                var tool=InstalledApp.Target(home);
                Check(InstalledApp.IsTool(tool) && InstalledApp.Source(home)!=null,"Tool registration failed");
                var stamp=File.GetLastWriteTimeUtc(tool);
                InstalledApp.Register(home);
                Check(File.GetLastWriteTimeUtc(tool)==stamp,"Tool needlessly rewritten");
                var output=AppDomain.CurrentDomain.BaseDirectory;
                var catalog=Catalog.BuiltIn();
                var tag=catalog.InstallerTag;
                string latest=Path.Combine(output,tag,Feed.InstallerName(tag));
                if (tag!=catalog.tag && !File.Exists(latest))
                    latest=Path.Combine(output,"local-only",tag,Feed.InstallerName(tag));
                File.Copy(latest,Path.Combine(folder,Path.GetFileName(latest)));
                var old=Path.Combine(output,"v1.3.2","EnchantressII_v1.3.2.exe");
                string worker=Directory.CreateDirectory(Path.Combine(home,"worker","v1.3.2")).FullName;
                File.Copy(old,Path.Combine(worker,Path.GetFileName(old)));
                File.WriteAllText(Path.Combine(home,"worker-version.txt"),"v1.3.2");
                File.Copy(old,Path.Combine(folder,Path.GetFileName(old)));
                string cache=Directory.CreateDirectory(Path.Combine(home,"installer","v1.3.2")).FullName;
                File.Copy(old,Path.Combine(cache,"EnchantressII.exe"));
                foreach (string v in new[]{"1.1.1","1.2.0","1.2.9","1.3.0","1.3.1","1.3.4"})
                {
                    if ("v"+v==tag) continue;
                    string name="EnchantressII_v"+v+".exe";
                    string source=Path.Combine(output,"v"+v,name);
                    if (File.Exists(source)) File.Copy(source,Path.Combine(folder,name));
                }
                string foreign=Path.Combine(folder,"EnchantressII_v8.8.8.exe");
                File.Copy(tool,foreign);
                string wrongName=Path.Combine(folder,"EnchantressII_v7.7.7.exe");
                File.Copy(old,wrongName);
                string mod=Path.Combine(folder,"example.wotmod");
                File.WriteAllText(mod,"Do not touch");
                var files=UninstallFiles.Find(home,new[]{folder,folder});
                Check(files.Count>=4 && files.All(f=>f.Path!=wrongName && f.Path!=foreign),"Inventory error: "+files.Count);
                var dialog=new Uninstaller(home,new[]{folder});
                dialog.Display(files);
                var window=dialog.TestWindow;
                var rows=(StackPanel)window.FindName("Rows");
                Check(rows.Children.Count==files.Count,"Missing rows");
                var keep=Uninstaller.Protected(home,files);
                var selected=files.Where(f=>!keep.Contains(f.Path)).ToList();
                Check(keep.Count==2 && keep.Contains(Path.Combine(worker,Path.GetFileName(old))) &&
                    keep.Contains(Path.Combine(folder,Path.GetFileName(latest))),"Active worker or latest version at risk");
                Check(rows.Children.OfType<Border>().Select(b=>(CheckBox)b.Child).Count(b=>b.IsChecked==true)==selected.Count,
                    "Unexpected default selection");
                if (args.Length==1) Save(window,Path.Combine(args[0],"uninstall-old.png"));
                ((RadioButton)window.FindName("Full")).IsChecked=true;
                Check(rows.Children.OfType<Border>().Select(b=>(CheckBox)b.Child).All(b=>b.IsChecked==true && !b.IsEnabled),
                    "Full uninstall did not list all versions");
                if (args.Length==1) Save(window,Path.Combine(args[0],"uninstall-full.png"));
                Refuse(()=>Uninstaller.Remove(home,files,files,false));
                Refuse(()=>Uninstaller.Remove(home,files,selected,true));
                var replaced=selected.Last();
                File.WriteAllText(replaced.Path,"Replacement file");
                Refuse(()=>Uninstaller.Remove(home,files,selected,false));
                Check(files.All(f=>File.Exists(f.Path)),"Changed selection modified the disk");
                File.Delete(replaced.Path);
                File.Copy(old,Path.Combine(folder,"EnchantressII_v1.3.2 (2).exe"));
                files=UninstallFiles.Find(home,new[]{folder});
                selected=files.Where(f=>!keep.Contains(f.Path)).ToList();

                // Reuse the same non-empty game plan across both modes, just as when switching
                // from full removal back to removing only old installers in the dialog.
                var game=Directory.CreateDirectory(Path.Combine(work,"Client")).FullName;
                File.WriteAllText(Path.Combine(game,"version.xml"),"<version.xml><version>2.4.2.2</version><meta><realm>EU</realm></meta></version.xml>");
                var known=catalog.items;
                var item=known.First(i=>!i.camo && !i.IsObject);
                var bytes=File.ReadAllBytes(Path.Combine(output,catalog.tag,item.file));
                string CopyPackage(string parent,string name)
                {
                    var path=Path.Combine(Directory.CreateDirectory(Path.Combine(game,parent,name)).FullName,item.file);
                    File.WriteAllBytes(path,bytes);
                    return path;
                }
                var packages=new[] {
                    CopyPackage("mods","2.4.2.2"),
                    CopyPackage("mods","2.4.2.1"),
                    CopyPackage("EnchantressII_Backups","20261223-001122-123456abcdef")
                };
                var plan=Installer.FindForUninstall(game,known);
                Check(plan.Length==packages.Length && packages.All(p=>plan.Any(row=>row.File==p && row.Backup==(p==packages[2]))),
                    "Expected the current mod, previous patch and backup in the uninstall plan");
                bool Intact() => packages.All(p=>File.Exists(p) && File.ReadAllBytes(p).SequenceEqual(bytes)) &&
                    Directory.GetFiles(game,"*.wotmod",SearchOption.AllDirectories).Length==packages.Length;
                bool running=true;
                int checks=0;
                Installer.TestClientRunning=path=>{
                    Check(string.Equals(Path.GetFullPath(path),game,StringComparison.OrdinalIgnoreCase),"Unexpected client path");
                    checks++;
                    return running;
                };
                Uninstaller.Remove(home,files,selected,false,game,known,plan);
                Check(selected.Count>0 && selected.All(f=>!File.Exists(f.Path)) &&
                    keep.All(File.Exists) && File.Exists(tool) && InstalledApp.Source(home)!=null,"Old-only removal");
                Check(Intact(),"Old-only removal changed game packages or backups with the client running");
                Console.WriteLine("OK  Standalone UI, per-user registration, version selection, active worker, replacement protection");
                string pkg=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"cache")).FullName,new string('d',64)+".pkg");
                string unknown=Path.Combine(Path.GetDirectoryName(pkg),"personal.pkg");
                string grant=Path.Combine(home,"promo.dat");
                string state=Path.Combine(home,"desktop.json");
                foreach (var path in new[]{pkg,unknown,grant,state}) File.WriteAllText(path,"sample");
                files=UninstallFiles.Find(home,new[]{folder});
                checks=0;
                Refuse(()=>Uninstaller.Remove(home,files,files,true,game,known,plan));
                Check(checks>0 && File.Exists(tool) && Intact() && files.All(f=>File.Exists(f.Path)),
                    "Full removal must wait for the game to close without changing files");
                running=false;
                Uninstaller.Remove(home,files,files,true,game,known,plan);
                Check(packages.All(p=>!File.Exists(p)),"Full uninstall left a game package or backup");
                Check(files.All(f=>!File.Exists(f.Path)) && !File.Exists(tool) && !File.Exists(pkg) && !File.Exists(state)
                    && InstalledApp.Source(home)==null,"Incomplete uninstall: "+string.Join(", ",Directory.GetFiles(home,"*",SearchOption.AllDirectories).Select(Path.GetFileName)));
                Check(new[]{mod,unknown,grant,foreign,wrongName}.All(File.Exists),"Foreign files removed");
                Console.WriteLine("OK  Full removal, cache, test registry, unrelated EXEs, game and activation data preserved");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                Installer.TestClientRunning=previousCheck;
                Registry.CurrentUser.DeleteSubKey(InstalledApp.Key,false);
                Directory.Delete(work,true);
            }
        }
    }
}
