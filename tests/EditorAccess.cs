#if !ISOLATED_TESTS
#error Isolated tests only
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Model=Pack.Installer.ModSettings;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        static void AssertAccess(bool success,string context)
        {
            if (!success) throw new InvalidOperationException(context);
        }

        static void Reject(Action attempt,string context)
        {
            try { attempt(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(context);
        }

        static Dictionary<string,string> ReadGrants() =>
            new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText("grants.json"));

        async Task ExerciseDialog(PromoSession session, bool revoke)
        {
            bool opened=false;
            Exception failure=null;
            var poll = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
            poll.Tick += (s,e) => {
                var dlg = window.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
                if (dlg==null) return;
                poll.Stop();
                try
                {
                    opened=true;
                    var panel=(DockPanel)((Border)dlg.Content).Child;
                    var rows=(StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content;
                    var first=(DockPanel)rows.Children.OfType<DockPanel>().First();
                    var control=first.Children[1];
                    if (control is ComboBox combo) combo.SelectedIndex=(combo.SelectedIndex+1)%combo.Items.Count;
                    else if (control is System.Windows.Controls.Primitives.ToggleButton toggle) toggle.IsChecked=toggle.IsChecked!=true;
                    else ((DockPanel)control).Children.OfType<Slider>().Single().Value=revoke ? 65 : 42;
                    if (revoke) File.WriteAllText("server/access.json","{\"schema\":1,\"codes\":[]}");
                    panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>()
                        .Single(b=>b.Content as string=="Сохранить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch(Exception ex) { failure=ex; dlg.Close(); }
            };
            poll.Start();
            try
            {
                var card=Card(session.Item);
                var gear=(Button)LogicalTreeHelper.FindLogicalNode(card,"CardGear");
                AssertAccess(gear?.IsEnabled==true,"inactive granted gear");
                gear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (confirming) await Task.Delay(20);
            }
            finally { poll.Stop(); }
            if (failure!=null) throw failure;
            AssertAccess(opened,"No WPF editor");
        }

        internal async Task TestAccess()
        {
            var grants=ReadGrants();
            var root=Path.GetFullPath("client");
            var config=Path.Combine(root,"mods","configs","EnchantressII");
            var empty=clientRoot;
            SetTarget(root);
            Render();
            AssertAccess(!sessions.Any() && tabs[Danger].Visibility==Visibility.Collapsed &&
                !installed.Keys.Except(available.Keys).Any(),"package without grant");
            SetTarget(empty);
            window.Opacity=0;
            window.ShowInTaskbar=false;
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            foreach (var pair in grants)
            {
                await UnlockPromoAsync(pair.Value);
                var card=sessions.Single(s=>s.Item.key==pair.Key);
                AssertAccess(SettingsGear(card.Item)==null && !installed.ContainsKey(card.Item.id),"activation before install");
                AssertAccess(!card.Snapshot.Contains("\"editor\""),"saved editor");
            }
            AssertAccess(!Directory.Exists(config),"pre-install config");
            var live=sessions.First(s=>s.HasEditor);
            var restored=PromoSession.Restore(live.Code,live.Item.key,clientGame,live.Snapshot);
            var download=await Task.Run(()=>restored.Download(restored.Item,CancellationToken.None,_=>{}));
            try
            {
                AssertAccess(restored.HasEditor && SettingsGear(live.Item)==null,"download is not installation");
                Installer.Apply(target,new Dictionary<Item,string>{{live.Item,download}});
            }
            finally { PromoSession.Discard(download); restored.Close(); }
            SetTarget(empty);
            AssertAccess(SettingsGear(live.Item)!=null,"gear after install");
            Installer.Apply(target,new Dictionary<Item,string>(),false,new[] {removable[live.Item.id]});
            SetTarget(empty);
            AssertAccess(SettingsGear(live.Item)==null,"gear after removal");
            Console.WriteLine("PASS authenticated download, install, removal");
            SetTarget(root);
            Render();
            var active=sessions.Where(s=>s.HasEditor).ToArray();
            AssertAccess(active.Length==4 && sessions.Length==5,"unexpected coverage");
            foreach (var session in sessions)
            {
                var item=session.Item;
                AssertAccess((SettingsGear(item)!=null)==session.HasEditor,"wrong gear visibility");
                AssertAccess(!PromoSession.Restore(session.Code,item.key,clientGame,session.Snapshot).HasEditor,"offline");
            }
            Console.WriteLine("PASS absent grant, grant without installation, no snapshot profile, supported installs");
            var selectedSession=active[0];
            var selection=selectedSession.Item;
            var selectedFile=removable[selection.id].SinglePath;
            File.Copy(selectedFile,selectedFile+".copy.wotmod");
            SetTarget(root);
            AssertAccess(SettingsGear(selection)==null,"duplicate");
            File.Delete(selectedFile+".copy.wotmod");
            var original=File.ReadAllBytes(selectedFile);
            File.AppendAllText(selectedFile,"x");
            SetTarget(root);
            AssertAccess(SettingsGear(selection)==null,"changed archive");
            File.WriteAllBytes(selectedFile,original);
            SetTarget(root);
            Choose(selection,false);
            AssertAccess(SettingsGear(selection)==null,"pending removal");
            Choose(selection,true);
            File.WriteAllText("server/test-expire","");
            var valid=await CheckGrant(selectedSession,CancellationToken.None);
            var changed=Convert.FromBase64String(valid);
            changed[changed.Length-1]^=1;
            Reject(()=>Model.FromPackage(removable[selection.id],selection,Convert.ToBase64String(changed),true),"bad MAC");
            Reject(()=>Model.FromPackage(removable[active[1].Item.id],active[1].Item,valid,true),"other package");
            AssertAccess(!Directory.Exists(config),"failed check wrote files");
            Console.WriteLine("PASS duplicate, tamper, pending removal, expired session, MAC and cross-package isolation");
            foreach(var session in active)
            {
                var item=session.Item;
                var envelope=await CheckGrant(session,CancellationToken.None);
                Model NewModel() => Model.FromPackage(removable[item.id],item,envelope,true);
                var model=NewModel();
                model.Load(root);
                var first=model.Fields.First();
                await ExerciseDialog(session,false);
                var read=NewModel();
                read.Load(root);
                AssertAccess(read.Fields.First().Value!=first.Value,"WPF did not commit");
                var keys=read.Fields.Where(f=>f.Hotkey).ToArray();
                if (keys.Length>1)
                {
                    var before=keys[0].Value;
                    keys[0].Value=keys[1].Value;
                    try { read.Save(root); throw new Exception("duplicate hotkey"); }
                    catch (Model.DuplicateKeyException) { keys[0].Value=before; }
                }
                foreach(var f in read.Fields)
                    f.Value=f.Color ? "#123ABC" : f.Hotkey ? f.Options[Array.IndexOf(keys,f)] :
                        f.Options!=null ? f.Options.Last() : "19";
                read.Save(root);
                var after=NewModel();
                after.Load(root);
                AssertAccess(after.Fields.Select(f=>f.Value).SequenceEqual(read.Fields.Select(f=>f.Value)),"roundtrip");
                foreach(var f in after.Fields.Where(x=>x.Mirror!=null))
                    AssertAccess(File.ReadAllText(Path.Combine(config,f.File)).Contains("\""+f.Mirror+"\":false"),"mirror");
            }
            Console.WriteLine("PASS all WPF dialogs, XML/JSON, volume, switches, colors and key conflicts");
            var baseline=Directory.GetFiles(config).ToDictionary(f=>f,File.ReadAllBytes);
            await ExerciseDialog(selectedSession,true);
            AssertAccess(baseline.All(k=>k.Value.SequenceEqual(File.ReadAllBytes(k.Key))),"revoked write");
            AssertAccess(!sessions.Contains(selectedSession) && !promoVault.Read().Any(g=>g.code==selectedSession.Code),"revoked grant");
            promoVault.Clear();
            foreach (var s in active) AssertAccess(SettingsGear(s.Item)==null,"logout");
            LockPromo();
            Render();
            AssertAccess(tabs[Danger].Visibility==Visibility.Collapsed,"logout UI");
            Console.WriteLine("PASS revocation during save, logout, no stale controls");
        }
    }

    internal static class EditorAccess
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (!File.Exists("isolated-test") || args.Length!=1 || !new Uri(args[0]).IsLoopback ||
                !Path.GetFullPath(".").Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                return 2;
            PromoSession.TestEndpoint=args[0];
            Installer.TestClientRunning=_=>false;
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.BeginInvoke(new Action(async () => {
                try { await new MainWindow(true).TestAccess(); app.Shutdown(0); }
                catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            }));
            return app.Run();
        }
    }
}
