#if !ISOLATED_TESTS
#error Isolated tests only
#endif
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.IO.Compression;
using System.Windows.Threading;
using Model = Pack.Installer.ModSettings;

namespace Pack
{
    internal static class SettingsTests
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
        }
        [STAThread]
        public static int Main()
        {
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
                var dir=Directory.CreateDirectory(Path.Combine(root,"mods","configs","EnchantressII")).FullName;
                try
                {
                    var settings=Path.Combine(dir,"settings.xml");
                    var positions=Path.Combine(dir,"positions.xml");
                    File.WriteAllText(positions,"untouched");
                    File.WriteAllText(settings,"<settings version='1'><provider id='other'><setting id='keep' option='yes'/></provider></settings>");
                    var items=Catalog.BuiltIn().items;
                    var profiles=items.Where(i=>Model.For(i,i.version)!=null).ToArray();
                    string[] ReadValues(Item item)
                    {
                        var model=Model.For(item,item.version);
                        model.Load(root);
                        return model.Fields.Select(f=>f.Value).ToArray();
                    }
                    var expected=profiles.ToDictionary(i=>i.id,ReadValues);
                    Check(Model.For(items.Single(i=>i.id==Model.SharedId),"1.0.0")==null,"shared mod has no standalone editor");
                    int count=0;
                    foreach (var item in profiles)
                    {
                        var model=Model.For(item,item.version);
                        count++;
                        item.Restricted=true;
                        Check(Model.For(item,item.version)==null,"restricted");
                        item.Restricted=false;
                        model.Load(root);
                        foreach(var f in model.Fields)
                        {
                            Check(f.Label.Length>0 && !f.Key.StartsWith("move"),"labels");
                            f.Value=f.Color ? "#1020"+count.ToString("X2") :
                                f.Options!=null ? f.Options.Last(option=>option!=f.Value) : f.Value=="2" ? "3" : "2";
                        }
                        model.Save(root);
                        expected[item.id]=model.Fields.Select(f=>f.Value).ToArray();
                        foreach(var other in profiles)
                            Check(ReadValues(other).SequenceEqual(expected[other.id]),item.id+" changed "+other.id);
                    }
                    Check(count==13,"profiles "+count);
                    Check(File.ReadAllText(positions)=="untouched" && File.ReadAllText(settings).Contains("keep"),"preserve");
                    var shots=profiles.Single(i=>i.key=="EnchantressII_ShotSound");
                    var objects=profiles.Single(i=>i.key=="EnchantressII_BreakageSound");
                    var shotPath=Path.Combine(dir,"ShotSoundSettings.json");
                    var objectPath=Path.Combine(dir,"BreakageSoundSettings.json");
                    var legacy=Path.Combine(dir,"BreakageSound.json");
                    const string oldConfig="{\"objects\":16,\"cameraObjects\":37,\"enemyShots\":41,\"other\":82}";
                    File.WriteAllText(legacy,oldConfig);
                    File.WriteAllText(shotPath,"{\"alliedShots\":52}");
                    Check(ReadValues(shots).SequenceEqual(new[]{"52","100"}),"shots read another mod's file");
                    File.WriteAllText(shotPath+".bak","{\"alliedShots\":76,\"enemyShots\":64}");
                    File.WriteAllText(objectPath,"{\"objects\":24}");
                    Check(ReadValues(shots).SequenceEqual(new[]{"52","64"}),"shot volume priority");
                    Check(ReadValues(objects).SequenceEqual(new[]{"24","37"}),"legacy volume priority");
                    var edit=Model.For(objects,objects.version);
                    edit.Load(root);
                    edit.Fields.First().Value="83";
                    File.WriteAllText(objectPath+".bak","{\"cameraObjects\":35}");
                    try { edit.Save(root); throw new Exception("changed backup"); } catch (InvalidDataException) {}
                    edit.Load(root);
                    edit.Fields.First().Value="83";
                    edit.Save(root);
                    Check(ReadValues(objects).SequenceEqual(new[]{"83","35"}) && File.ReadAllText(legacy)==oldConfig &&
                        !File.ReadAllText(objectPath).Contains("other") && !File.ReadAllText(objectPath).Contains("enemyShots") &&
                        File.ReadAllText(objectPath).Contains("cameraObjects"),"audio fallback isolation");
                    Console.WriteLine("PASS 13 x 13 independent profile reads and audio fallback isolation");
                    var gun=items.Single(i=>i.key=="EnchantressII_GunHighlight");
                    var m=Model.For(gun,gun.version);
                    m.Load(root);
                    m.Fields[0].Value="on";
                    File.AppendAllText(settings," ");
                    try { m.Save(root); throw new Exception("conflict"); } catch(InvalidDataException) {}
                    Installer.TestClientRunning = _ => true;
                    try { m.Save(root); throw new Exception("running"); } catch(Installer.ClientRunningException) {}
                    Installer.TestClientRunning = _ => false;
                    File.WriteAllText(settings,"<!DOCTYPE settings><settings version='1'/>");
                    try { m.Load(root); throw new Exception("DTD"); } catch(System.Xml.XmlException) {}
                    Console.WriteLine("PASS 13 profiles, isolation, XML/JSON, conflicts, live client, DTD");
                    var ui=new MainWindow(true);
                    string client=Path.Combine(root,"fixture");
                    var mods=Directory.CreateDirectory(Path.Combine(client,"mods",Catalog.BuiltIn().game)).FullName;
                    File.WriteAllText(Path.Combine(client,"version.xml"),"<version.xml><version>v."+Catalog.BuiltIn().game+"</version><meta><realm>EU</realm></meta></version.xml>");
                    foreach(var item in items.Where(i=>i.id==gun.id || i.id==Model.SharedId || i.key=="EnchantressII_Marks"))
                    using(var file=File.Create(Path.Combine(mods,item.file)))
                    using(var zip=new ZipArchive(file,ZipArchiveMode.Create))
                    using(var writer=new StreamWriter(zip.CreateEntry("meta.xml").Open()))
                        writer.Write("<root><id>"+item.id+"</id><version>"+item.version+"</version></root>");
                    ui.TestEditor(gun,client);
                    Console.WriteLine("PASS WPF gear, installed-only, restricted, dialog, cancel");
                }
                finally { Directory.Delete(root,true); }
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }

    internal sealed partial class MainWindow
    {
        internal void TestEditor(Item gun,string client)
        {
            // This fixture defines its own inventory, independent of the developer's preview.
            previewVersions?.Clear();
            window.Opacity=0; window.ShowInTaskbar=false; window.Show();
            SetTarget(client);
            page=Mods;
            Render();
            window.UpdateLayout();
            Border Row(Item item) => list.Children.OfType<Border>().Single(c=>(string)c.Tag==item.file);
            Button Gear(Item item) => (Button)LogicalTreeHelper.FindLogicalNode(Row(item),"CardGear");
            void CheckLayout(Item item,bool active,bool removing=false)
            {
                window.UpdateLayout();
                var row=Row(item);
                var button=Gear(item);
                var box=(CheckBox)LogicalTreeHelper.FindLogicalNode(row,"CardCheck");
                if (button==null || button.IsEnabled!=active || !button.IsVisible) throw new Exception("gear state");
                var center=button.TranslatePoint(new Point(button.ActualWidth/2,0),row);
                var bottom=box.TranslatePoint(new Point(box.ActualWidth/2,box.ActualHeight),row);
                if (Math.Abs(center.X-bottom.X)>1 || center.X>35 || bottom.Y>=center.Y ||
                    center.Y+button.ActualHeight>row.ActualHeight) throw new Exception("gear alignment");
                var thumb=(Border)box.Template.FindName("Thumb",box);
                var title=(TextBlock)LogicalTreeHelper.FindLogicalNode(row,"CardTitle");
                var status=(TextBlock)LogicalTreeHelper.FindLogicalNode(row,"CardStatus");
                var preview=(Button)LogicalTreeHelper.FindLogicalNode(row,"CardPreview");
                var icon=(Border)((Border)preview.Content).Child;
                double Mid(FrameworkElement el) => el.TranslatePoint(new Point(0,el.ActualHeight/2),row).Y;
                if (Math.Abs(Mid(thumb)-(Mid(title)+2))>2 || Math.Abs(Mid(button)-Mid(status))>2 ||
                    Math.Abs(Mid(icon)-row.ActualHeight/2)>1) throw new Exception("card alignment");
                var color=((System.Windows.Media.SolidColorBrush)thumb.Background).Color;
                if ((color.R>color.G)!=removing || (status.Text=="К удалению")!=removing ||
                    box.IsChecked!=IsChecked(item)) throw new Exception("toggle state");
            }
            var other=available.Values.Single(i=>i.key=="EnchantressII_ShotSound");
            var shared=available[Model.SharedId];
            var package=removable[gun.id];
            var unrelated=removable[available.Values.Single(i=>i.key=="EnchantressII_Marks").id].SinglePath;
            using (File.Open(unrelated,FileMode.Open,FileAccess.Read,FileShare.None))
                if (!CheckEditor(client,gun,package,null,preview:true)) throw new Exception("missing shared file");
            string copy=Path.Combine(Path.GetDirectoryName(unrelated),"renamed.wotmod");
            File.Copy(package.SinglePath,copy);
            try
            {
                try { CheckEditor(client,gun,package,null,preview:true); throw new Exception("duplicate after render"); }
                catch (InvalidDataException) {}
            }
            finally { File.Delete(copy); }
            Console.WriteLine("PASS public editor skips unrelated archives and rejects new duplicates");
            if (Gear(shared)!=null || LogicalTreeHelper.FindLogicalNode(Row(shared),"CardCheck")==null ||
                LogicalTreeHelper.FindLogicalNode(Row(shared),"CardPreview")==null)
                throw new Exception("shared card must only offer selection and preview");
            CheckLayout(gun,true);
            CheckLayout(other,false);
            void Toggle(Item item)
            {
                var box=(CheckBox)LogicalTreeHelper.FindLogicalNode(Row(item),"CardCheck");
                box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            void CheckVersion(Item item,string expected)
            {
                var row=Row(item);
                var title=(TextBlock)LogicalTreeHelper.FindLogicalNode(row,"CardTitle");
                if (row.ToolTip!=null || title.HorizontalAlignment!=HorizontalAlignment.Left ||
                    ToolTipService.GetInitialShowDelay(title)!=0 || !(title.ToolTip is ToolTip tip) ||
                    (string)tip.Content!="v"+expected || tip.IsHitTestVisible)
                    throw new Exception("expected an immediate title-only version tip for "+item.key);
                var right=title.TranslatePoint(new Point(title.ActualWidth+4,title.ActualHeight/2),row);
                if (row.InputHitTest(right)==title)
                    throw new Exception("the version hit area extends beyond the title");
            }
            CheckVersion(other,other.version);
            CheckVersion(gun,gun.version);
            foreach (var local in new[]{"0.1.0","999.0.0"})
            {
                installed[gun.id]=local;
                Render();
                window.UpdateLayout();
                CheckVersion(gun,local=="0.1.0" ? local+" → "+gun.version : local);
            }
            installed[gun.id]=gun.version;
            Render();
            window.UpdateLayout();
            Console.WriteLine("PASS title-only version tips for absent, installed, outdated and newer packages");
            var otherCard=Row(other);
            if (otherCard.BorderBrush!=edge) throw new Exception("unselected card should have a neutral edge");
            var initialBackground=otherCard.Background;
            var initialBorder=otherCard.BorderBrush;
            var status=(TextBlock)LogicalTreeHelper.FindLogicalNode(otherCard,"CardStatus");
            var before=status.Text;
            var otherBox=(CheckBox)LogicalTreeHelper.FindLogicalNode(otherCard,"CardCheck");
            // Mouse clicks also set IsKeyboardFocused. Only the keyboard adorner
            // should draw a focus ring on the switch and settings button.
            var focusStyle=(Style)window.FindResource("CardKeyboardFocus");
            foreach (var control in new Control[] { otherBox, Gear(gun) })
                if (!control.IsTabStop || !control.Focusable || control.FocusVisualStyle!=focusStyle ||
                    control.Template.Triggers.OfType<Trigger>().Any(t=>t.Property==UIElement.IsKeyboardFocusedProperty))
                    throw new Exception("card focus should only be visible during keyboard navigation");
            var otherThumb=(Border)otherBox.Template.FindName("Thumb",otherBox);
            var initialThumb=otherThumb.Background;
            var installAccent=window.FindResource("CardInstallAccent");
            Toggle(other);
            CheckLayout(other,false);
            if (!selected.TryGetValue(other.id,out var queued) || status.Text!="К установке · "+before ||
                status.Foreground!=installAccent || otherThumb.Background!=installAccent ||
                otherCard.Background!=initialBackground || otherCard.BorderBrush!=initialBorder)
                throw new Exception("pending installation should only change the accents");
            queued.error="test";
            queued.failure="Файл недоступен";
            Update();
            if (status.Text!=queued.failure || status.Opacity!=1 || status.Foreground!=warning)
                throw new Exception("install status obscured a download error");
            queued.error=queued.failure=null;
            Toggle(other);
            CheckLayout(other,false);
            if (selected.ContainsKey(other.id) || removals.ContainsKey(other.id) || status.Text!=before ||
                otherThumb.Background!=initialThumb) throw new Exception("deselect before install");
            void CheckInstalledCard()
            {
                if (Row(gun).Background!=marked || Row(gun).BorderBrush!=chosenEdge ||
                    ((TextBlock)LogicalTreeHelper.FindLogicalNode(Row(gun),"CardStatus")).Foreground!=cardInstalled)
                    throw new Exception("installed card highlight");
            }
            CheckInstalledCard();
            Toggle(gun);
            CheckLayout(gun,false,true);
            if (Row(gun).Background==marked || Row(gun).BorderBrush==chosenEdge ||
                Row(gun).Background==redMarked || Row(gun).BorderBrush==redEdge ||
                ((TextBlock)LogicalTreeHelper.FindLogicalNode(Row(gun),"CardStatus")).Foreground!=red)
                throw new Exception("removal should use a neutral card with red accents");
            Toggle(gun);
            CheckLayout(gun,true);
            CheckInstalledCard();
            gun.Restricted=true;
            if (SettingsGear(gun)!=null) throw new Exception("restricted");
            gun.Restricted=false;
            var gear=Gear(gun);
            if (gear==null) throw new Exception("no gear");
            bool closed=false;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() => {
                var dlg=window.OwnedWindows.Cast<Window>().Single();
                var panel=(DockPanel)((Border)dlg.Content).Child;
                var rows=(StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content;
                closed=rows.Children.Count==5 && dlg.ActualWidth>300 && dlg.ActualHeight>200;
                dlg.DialogResult=false;
            }));
            gear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!closed) throw new Exception("dialog");
            string chosen=null;
            var popup=PickColor(gear,"Тест","#123456",v=>chosen=v);
            var content=(StackPanel)((Border)popup.Child).Child;
            var colors=content.Children.OfType<UniformGrid>().Single();
            var line=content.Children.OfType<DockPanel>().Single();
            var input=((DockPanel)line.Children.OfType<Border>().Single().Child).Children.OfType<TextBox>().Single();
            var commit=line.Children.OfType<Button>().Single();
            input.Text="bad";
            if (commit.IsEnabled || colors.Children.Count!=32) throw new Exception("invalid palette");
            var first=(Button)colors.Children[0];
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (input.Text!=(string)first.Tag || chosen!=null) throw new Exception("palette preview");
            input.Text="abcdef";
            commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (popup.IsOpen || chosen!="#ABCDEF") throw new Exception("palette commit");
            PickColor(gear,"Тест",chosen,v=>chosen=null).IsOpen=false;
            if (chosen==null) throw new Exception("palette cancel");
            Console.WriteLine("PASS gear alignment and activation, no shared gear, palette and HEX");
            if (Directory.Exists(Path.Combine(client,"mods","configs"))) throw new Exception("cancel wrote");
        }
    }
}
