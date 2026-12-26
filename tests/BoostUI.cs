using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Linq;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        // The probe is queued at background priority. Only this test assembly can supply a fake CPU.
        MainWindow(Func<bool> probe) : this(true) { boostCpuProbe = probe; }

        static void AssertBoost(bool pass,string message)
        {
            if (!pass) throw new Exception(message);
        }
        static void Spin(Func<bool> done)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && watch.Elapsed.TotalSeconds < 15)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(10);
            }
            AssertBoost(done(),"UI timed out");
        }
        void CaptureBoost(string name,int w,int h)
        {
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(w,h));
            root.Arrange(new Rect(0,0,w,h));
            root.UpdateLayout();
            var image = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(name+".png")) encoder.Save(stream);
        }
        void AssertBoostHidden()
        {
            AssertBoost(tabs[Boost].Visibility==Visibility.Collapsed && !tabs[Boost].IsEnabled &&
                        tabs[Boost].IsChecked!=true && page!=Boost &&
                        Find<ScrollViewer>("BoostView").Visibility==Visibility.Collapsed &&
                        Find<ScrollViewer>("Scroll").Visibility==Visibility.Visible &&
                        Find<Border>("PackageActions").Visibility==Visibility.Visible, "Boost not fully hidden");
            int before=page;
            tabs[Boost].IsChecked=true;
            AssertBoost(page==before && tabs[before].IsChecked==true && tabs[Boost].IsChecked!=true,
                        "A hidden Boost tab took over navigation");
        }

        internal static void TestBoostVisibility()
        {
            foreach (Func<bool> probe in new Func<bool>[] { () => false, () => throw new UnauthorizedAccessException() })
            {
                var test=new MainWindow(probe);
                try {
                    test.AssertBoostHidden();
                    Spin(()=>test.boostSupported.HasValue);
                    test.AssertBoostHidden();
                    AssertBoost(!test.boostChecking && test.devices==null,"Device scan ran on incompatible CPU");
                    // Even a positive GPU limit cannot authorize an unavailable tab.
                    test.devices=new Devices { target=test.BoostTarget,limit=144 };
                    AssertBoost(test.RunBoost(false).IsCompleted && !test.boostBusy &&
                                test.boostProcess==null,"GPU bypassed CPU gate");
                } finally { test.RequestExit(); }
            }

            var uiThread=Thread.CurrentThread.ManagedThreadId;
            using (var started=new ManualResetEventSlim())
            using (var finish=new ManualResetEventSlim())
            {
                int checks=0;
                var test=new MainWindow(()=> {
                    if (Interlocked.Increment(ref checks)>1) return false;
                    started.Set();
                    return Thread.CurrentThread.ManagedThreadId!=uiThread && finish.Wait(TimeSpan.FromSeconds(5));
                });
                try {
                    test.AssertBoostHidden();
                    Spin(()=>started.IsSet);
                    test.tabs[Camo].IsChecked=true;
                    test.ChangeBoostTarget();
                    test.Render();
                    test.AssertBoostHidden();
                    var selection=test.selected.Keys.ToArray();
                    finish.Set();
                    Spin(()=>test.boostSupported.HasValue);
                    AssertBoost(test.tabs[Boost].Visibility==Visibility.Visible && test.tabs[Boost].IsEnabled &&
                                test.page==Camo && test.tabs[Camo].IsChecked==true && test.devices==null,
                                "CPU probe blocked startup, lost the target or changed tabs");
                    test.tabs[Boost].IsChecked=true;
                    Spin(()=>!test.boostChecking);
                    test.AssertBoostHidden();
                    AssertBoost(test.page==Camo && selection.SequenceEqual(test.selected.Keys),
                                "Failed recheck lost navigation or selection");
                } finally { finish.Set(); test.RequestExit(); }
            }
            Console.WriteLine("Boost hidden at startup, unsupported and denied, late compatible result and lost support passed");
        }

        internal void CheckBoostWindow()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string expected = Path.Combine(root,"sandbox","Client");
            AssertBoost(demo && clientRoot==expected,"Preview must be isolated");
            Spin(()=>boostSupported.HasValue);
            if (boostSupported!=true)
            {
                AssertBoostHidden();
                Console.WriteLine("Host CPU unsupported. The Boost tab is hidden.");
                return;
            }
            int chosen = selected.Count;
            tabs[Boost].IsChecked=true;
            Spin(()=>!boostChecking && devices!=null);
            AssertBoost(page==Boost && Find<ScrollViewer>("BoostView").Visibility==Visibility.Visible &&
                Find<Border>("PackageActions").Visibility==Visibility.Collapsed && all.Visibility==Visibility.Collapsed,"wrong panel");
            Console.WriteLine("CPU available "+devices.cpu+", NVIDIA cap "+devices.limit+", path ok "+(devices.target!=null));
            AssertBoost(devices.target!=null, "fixture client missing");
            var snapshot=devices;
            bool cached=snapshot.cachedCpu;
            snapshot.cachedCpu=false;
            DisplayBoost();
            CaptureBoost("Boost",1136,861);
            CaptureBoost("BoostSmall",960,560);
            snapshot.cachedCpu=cached;
            devices=new Devices { target=BoostTarget,processor="Тестовый процессор",adapter="Тестовая видеокарта",cpu=false,limit=200 };
            DisplayBoost();
            AssertBoost(!BoostButton(true).IsEnabled && !BoostButton(false).IsEnabled,"GPU without compatible CPU");
            devices.cpu=true;devices.limit=-2;DisplayBoost();
            AssertBoost(BoostButton(true).IsEnabled && !BoostButton(false).IsEnabled,"inherited GPU limit");
            devices.limit=200;
            DisplayBoost();
            AssertBoost(BoostButton(true).IsEnabled && BoostButton(false).IsEnabled,"both eligible");
            devices.limit=0;DisplayBoost();
            AssertBoost(!BoostButton(false).IsEnabled,"already unrestricted");
            devices.restore=true;DisplayBoost();
            AssertBoost(BoostButton(false).IsEnabled,"rollback");
            devices.target=null;DisplayBoost();
            AssertBoost(!BoostButton(true).IsEnabled && !BoostButton(false).IsEnabled,"unverified game");
            devices=snapshot;
            DisplayBoost();
            if(devices.cpu) {
                var task=RunBoost(true);
                Spin(()=>task.IsCompleted && !boostChecking);
                task.GetAwaiter().GetResult();
                AssertBoost(BoostCatalog.Cpu.IsCached(feed) && boostProcess==null,"preview did not verify its local copy");
            }
            if (devices.cpu && File.Exists(Path.Combine(root,"sandbox","verify-helper.flag"))) {
                BoostMessage("");
                // Optional end-to-end wait/stop test for the signed-off package in the isolated local mirror.
                AssertBoost(Path.GetFullPath(BoostTarget)==Path.Combine(expected,@"win64\WorldOfTanks.exe"),"sandbox path");
                using(var self=System.Diagnostics.Process.GetCurrentProcess()) {
                    var tool=BoostCatalog.Cpu;
                    var exe=feed.BoostPath(tool.File,tool.Hash);
                    boostProcess=StartBoostFile(feed,tool,exe,"--watch \""+BoostTarget+"\" --owner "+self.Id);
                }
                var started=DateTime.UtcNow;
                try {
                    Spin(()=>boostProcess.HasExited || DateTime.UtcNow-started>TimeSpan.FromSeconds(1));
                    AssertBoost(!boostProcess.HasExited,"watcher rejected fixture");
                    ObserveBoost();
                    AssertBoost((string)BoostButton(true).Content=="Отключить буст" &&
                        Text("BoostCpuStatus").Text=="Ожидание игры","waiting label");
                    CaptureBoost("BoostWaiting",1136,861);
                    StopBoost();
                    Spin(()=>boostProcess.HasExited);
                    AssertBoost(boostProcess.ExitCode==0,"helper exit code");
                    ObserveBoost();Spin(()=>!boostChecking);
                    AssertBoost(boostProcess==null && BoostButton(true).IsEnabled,"helper cleanup");
                    Console.WriteLine("Verified helper start / wait / stop with inert client file");
                } finally { if(boostProcess!=null)StopBoost(); }
            }
            tabs[Mods].IsChecked=true;
            AssertBoost(page==Mods && selected.Count==chosen && Find<ScrollViewer>("BoostView").Visibility==Visibility.Collapsed &&
                Find<Border>("PackageActions").Visibility==Visibility.Visible, "package selection affected");
            tabs[Updates].IsChecked=true;
            AssertBoost(page==Updates && installerTag==null,"unexpected self update");
            tabs[Camo].IsChecked=true;
            AssertBoost(page==Camo && list.Children.Count>0,"camouflage list");
            tabs[Objects].IsChecked=true;
            AssertBoost(page==Objects && list.Children.Count>0,"objects list");
            tabs[Boost].IsChecked=true;Spin(()=>!boostChecking);
            AssertBoost(selected.Count==chosen && page==Boost,"tab return");
            AssertBoost(!typeof(MainWindow).Assembly.GetManifestResourceNames().Any(x=>x.EndsWith(".exe")||x.EndsWith(".wotmod")),"embedded payload");
            Console.WriteLine("Boost preview / hardware / cached download / compatibility / navigation passed");
        }
    }

    internal static class BoostUI
    {
        [STAThread] static int Main()
        {
            try {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                MainWindow.TestBoostVisibility();
                var ui=new MainWindow(true);
                ui.CheckBoostWindow();
                ui.RequestExit();
                return 0;
            } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
