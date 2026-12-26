using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Pack
{
    internal static partial class Installer
    {
        internal sealed partial class ModSettings
        {
            internal sealed class Field
            {
                internal string File, Key, Label, Hint, Initial, Value, Default, Mirror;
                internal bool TextValue, Hotkey;
                internal string[] Options, Names;
                internal decimal Min, Max, Step;
                internal bool Color => File == "colors.xml";
                internal string Validate(string value)
                {
                    if (Color && Regex.IsMatch(value, @"\A#[0-9a-fA-F]{6}\z")) return value.ToUpperInvariant();
                    if (Options != null && Options.Contains(value)) return value;
                    if (Step > 0 && decimal.TryParse(value, NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var n) && n >= Min && n <= Max && (Step != 1 || n == decimal.Truncate(n)))
                        return n.ToString(CultureInfo.InvariantCulture);
                    throw new InvalidDataException();
                }
            }

            internal readonly List<Field> Fields = new List<Field>();
            string provider, json, backup;
            string[] volumeSources;
            byte[] fallback;
            void Color(string key, string label, string rgb, string hint=null) =>
                Fields.Add(new Field { File="colors.xml", Key=key, Label=label, Hint=hint, Default="#"+rgb });
            void Choice(string key, string label, string options, string names, string initial=null, string hint=null) =>
                Fields.Add(new Field { File=json ?? "settings.xml", Key=key, Label=label, Hint=hint,
                    Options=options.Split('|'), Names=names.Split('|'), Default=initial ?? options.Split('|')[0] });
            void Number(string key, string label, decimal initial, decimal min=0, decimal max=100, decimal step=1, string hint=null) =>
                Fields.Add(new Field { File=json, Key=key, Label=label, Hint=hint, Min=min, Max=max, Step=step,
                    Default=initial.ToString(CultureInfo.InvariantCulture) });
            void Style() => Choice("displayMode","Стиль панели в бою","modern|classic","Современный|Классический");
            void DistanceColors()
            {
                provider="distanceChecker";
                Color("danger","Рентген","FF4D4D","До 50 м включительно.");
                Color("safe","Правило 6 скоростей","96CC29","Дистанция, на которой действует правило 6 скоростей полёта снаряда.");
                Color("medium","Возможен засвет","FFB347","На этой дистанции вас могут обнаружить.");
                Color("far","Свыше 445 м","FFF0D0");
            }

            // Only public IDs. Neither the catalog nor a config can supply paths or controls.
            internal static ModSettings For(Item item, string version)
            {
                if (item.Restricted || item.camo || item.IsObject || !Version.TryParse(version, out var v)) return null;
                var m = new ModSettings();
                switch (item.id)
                {
                    case "sergey.duppel.gunhighlight":
                        m.provider="gunHighlight";
                        if (v >= new Version(1,8,0)) m.Choice("virtualPoint","Точка второго ствола при залпе","on|off","Вкл.|Выкл.",
                            hint:"При наведении на танк цвет точки показывает шанс пробития вторым снарядом.");
                        m.Color("activeGun","Активный ствол","4CFF64");
                        m.Color("secondaryGun","Второй ствол","FF912B");
                        m.Color("unloadedGun","Незаряженный ствол","A84B4B");
                        break;
                    case "sergey.enchantressii.distancechecker":
                        m.DistanceColors();
                        m.Color("zoom","Кратность прицела","F5F0E5");
                        break;
                    case "sergey.enchantressii.distance_marker":
                        m.provider="distanceMarker";
                        const string gradient="Между 50 и 445 м цвет расстояния над противником меняется плавно.";
                        m.Color("enemyNear","Рентген (до 50 м)","7AFCFF",gradient);
                        m.Color("enemyFar","Враг от 445 м","FFFBFB",gradient);
                        break;
                    case "sergey.enchantressii.loadinfo":
                        m.provider="loadInfo";
                        m.Color("warning","Предупреждение над прицелом","FF5A1F",
                            "Появляется при перезарядке, если в магазине ещё есть снаряды.");
                        break;
                    case "sergey.enchantressii.elocalc":
                        m.provider="eloCalc";
                        m.Style();
                        m.Color("allyElo","Эло нашего клана","F0F6F1");
                        m.Color("enemyElo","Эло соперника","F6F0F0");
                        m.Color("win","Изменение Эло при победе","9EEB86");
                        m.Color("draw","Изменение Эло при ничьей","F0CC65");
                        m.Color("loss","Изменение Эло при поражении","DE6A56");
                        break;
                    case "sergey.enchantressii.marks":
                        m.provider="marks";
                        m.Choice("enabled","Панель в бою","on|off","Вкл.|Выкл.");
                        m.Choice("hangarEnabled","Панель в ангаре","on|off","Вкл.|Выкл.");
                        m.Style();
                        m.Choice("panelScale","Размер панели в бою","scale60|scale70|scale75|scale85|scale90|scale100|scale110|scale125|scale150",
                            "60%|70%|75%|85%|90%|100%|110%|125%|150%","scale85");
                        m.Color("primary","Процент отметки и суммарка","F0F6F1","Суммарка — свой урон плюс наибольший из трёх видов помощи.");
                        m.Color("secondary","Порог удержания процента","F6F0F0","Сколько урона с учётом помощи нужно, чтобы процент отметки не упал.");
                        m.Color("labels","Подписи показателей","CCCCCC");
                        m.Color("divider","Рамка и разделители","B9B7B6");
                        m.Color("red","Свой урон и падение процента","DE8A80");
                        m.Color("aqua","Помощь по гусенице и оглушению","8FB8E1","Учитывается больший из двух показателей помощи союзникам.");
                        m.Color("green","Насвет и рост процента","A1CBA3");
                        m.Color("gold","Звёзды и удержание процента","F0CC65","Цвет звёзд и изменения процента отметки в пределах ±0,05 п. п.");
                        break;
                    case "sergey.enchantress.statistics":
                        m.provider="statistics";
                        m.Choice("showWinChance","Показывать шанс победы","enabled|disabled","Вкл.|Выкл.");
                        m.Choice("fontSize","Размер шрифта прогноза","small|medium|large","75%|100%|125%","medium");
                        break;
                    case "sergey.enchantressii.commandercamera":
                        m.provider="commanderCamera";
                        m.Choice("zoomMode","Отдаление камеры","standard|commander","С подъёмом|Без подъёма",
                            hint:"Без подъёма — 15 ступеней отдаления с сохранением угла обзора.");
                        break;
                    case "sergey.enchantressii.penetrationmarker":
                        m.provider="penetrationMarker";
                        m.Choice("labelMode","Показатель в прицеле","probability|armorPenetration","Шанс пробития, %|Броня / пробитие, мм",
                            hint:"Ближе к центру — приведённая броня, дальше — пробитие снаряда.");
                        break;
                    case "enchantressii.rancorous":
                        m.provider="rancorous";
                        m.Choice("display","Где показывать сектор","both|world|map|off","На земле и миникарте|Только на земле|Только на миникарте|Скрыть");
                        m.Color("sector","Сектор наведения (10°)","76E8FF","Показывает направление орудия. Срабатывание навыка не подтверждает.");
                        break;
                    case "enchantressii.shot_sound":
                        m.json="ShotSoundSettings.json";
                        m.volumeSources=new[] { m.json+".bak" };
                        m.Number("alliedShots","Выстрелы союзников",100,hint:"На громкость вашего выстрела не влияет.");
                        m.Number("enemyShots","Выстрелы врагов",100);
                        break;
                    case "enchantressii.breakage_sound":
                        m.json="BreakageSoundSettings.json";
                        m.volumeSources=new[] { m.json+".bak", "BreakageSound.json", "BreakageSound.json.bak" };
                        m.Number("objects","Обычная камера",50);
                        m.Number("cameraObjects","Вид сверху",50,hint:"Громкость разрушений в артиллерийском и стратегическом режимах и на карте.");
                        break;
                    case "sergey.enchantressii.sensitivityeditor":
                        m.json="SensitivityEditor.json";
                        m.Choice("enabled","Ввод числом","true|false","Вкл.|Выкл.");
                        m.Number("decimalPlaces","Знаков после запятой",4,1,6);
                        m.Number("stepMultiplier","Шаг кнопок −/+",1,0.1m,10,0.1m,"1× — половина деления шкалы. 2× — целое деление.");
                        break;
                    default: return null;
                }
                return m;
            }

            const int ConfigLimit = 64 * 1024;
            internal const string SharedId = "sergey.enchantress.settings";
            internal bool Shared => Fields.Any(f => f.File != json);
            readonly Dictionary<string, byte[]> originals = new Dictionary<string, byte[]>();
            readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength=ConfigLimit, RecursionLimit=16 };

            static string PathFor(string root, string file, bool create)
            {
                var dir = Path.Combine(root,"mods");
                PlainPath(dir);
                foreach (var part in new[] {"configs","EnchantressII"})
                {
                    dir = Path.Combine(dir,part);
                    if (create && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    if (Directory.Exists(dir)) PlainPath(dir);
                }
                var path = Path.Combine(dir,file);
                if (File.Exists(path)) PlainPath(path);
                return path;
            }

            static byte[] Read(string path)
            {
                if (!File.Exists(path)) return new byte[0];
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length == 0 || stream.Length > ConfigLimit) throw new InvalidDataException();
                    return new BinaryReader(stream).ReadBytes((int)stream.Length);
                }
            }

            static XmlElement Element(XmlElement parent, string tag, string id)
            {
                var node = parent.ChildNodes.OfType<XmlElement>().SingleOrDefault(e =>
                    e.Name == tag && e.GetAttribute("id") == id);
                if (node == null)
                {
                    node = parent.OwnerDocument.CreateElement(tag);
                    node.SetAttribute("id",id);
                    parent.AppendChild(node);
                }
                return node;
            }

            // Read only this mod's missing volume keys. The old file can contain
            // settings belonging to other mods and must never be copied wholesale.
            void LoadMissingVolumes(string root, Dictionary<string,object> data)
            {
                foreach (var source in volumeSources)
                {
                    if (Fields.All(f=>data.ContainsKey(f.Key))) break;
                    var bytes=originals[source]=Read(PathFor(root,source,false));
                    if (bytes.Length==0) continue;
                    var prior=serializer.Deserialize<Dictionary<string,object>>(
                        new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'));
                    if (prior==null) continue;
                    foreach (var field in Fields)
                    {
                        if (data.ContainsKey(field.Key) || !prior.TryGetValue(field.Key,out var value)) continue;
                        if (decimal.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),NumberStyles.Float,
                            CultureInfo.InvariantCulture,out var volume))
                            data[field.Key]=(int)Math.Round(Math.Min(100,Math.Max(0,volume)),MidpointRounding.AwayFromZero);
                    }
                }
            }

            byte[] ProcessFile(string file, byte[] bytes, IEnumerable<Field> fields, bool save, string root=null)
            {
                var utf = new UTF8Encoding(false,true);
                if (file == json)
                {
                    if (bytes.Length == 0 && fallback != null) bytes = fallback;
                    var data = bytes.Length == 0 ? new Dictionary<string,object>() :
                        serializer.Deserialize<Dictionary<string,object>>(utf.GetString(bytes).TrimStart('\uFEFF'));
                    if (data == null) throw new InvalidDataException();
                    if (volumeSources!=null)
                    {
                        if (save) fields=Fields;
                        else LoadMissingVolumes(root,data);
                    }
                    foreach (var f in fields)
                    {
                        if (save)
                        {
                            var valueText = f.Validate(f.Value);
                            data[f.Key] = f.TextValue ? valueText : serializer.DeserializeObject(valueText);
                            if (f.Mirror != null) data[f.Mirror] = valueText == f.Options[0];
                        }
                        else if (data.TryGetValue(f.Key,out var value))
                            f.Initial = f.Value = f.Validate(f.TextValue ? value as string : serializer.Serialize(value));
                        else if (f.Mirror != null && data.TryGetValue(f.Mirror,out var flag) && flag is bool enabled)
                            f.Initial = f.Value = f.Options[enabled ? 0 : 1];
                        else if (f.Key == "cameraObjects")
                            f.Initial = f.Value = Fields.Single(x => x.Key == "objects").Value;
                        else f.Initial = f.Value = f.Default;
                    }
                    return save ? utf.GetBytes(serializer.Serialize(data)) : null;
                }
                var name = Path.GetFileNameWithoutExtension(file);
                var doc = bytes.Length == 0 ? new XmlDocument { XmlResolver=null } : ReadXml(new MemoryStream(bytes));
                if (bytes.Length == 0) doc.LoadXml("<" + name + " version='1'/>");
                var top = doc.DocumentElement;
                if (top.Name != name || top.GetAttribute("version") != "1") throw new InvalidDataException();
                var section = Element(top,"provider",provider);
                foreach (var f in fields)
                {
                    var node = Element(section,f.Color ? "color" : "setting",f.Key);
                    var attr = f.Color ? "value" : "option";
                    if (save) node.SetAttribute(attr,f.Validate(f.Value));
                    else f.Initial = f.Value = node.HasAttribute(attr) ? f.Validate(node.GetAttribute(attr)) : f.Default;
                }
                if (!save) return null;
                if (top.GetElementsByTagName(name == "colors" ? "color" : "setting").Count > 256)
                    throw new InvalidDataException();
                using (var output = new MemoryStream())
                {
                    using (var writer = XmlWriter.Create(output,new XmlWriterSettings { Encoding=utf, Indent=true }))
                        doc.Save(writer);
                    return output.ToArray();
                }
            }

            internal void Load(string root)
            {
                foreach (var group in Fields.GroupBy(f => f.File))
                {
                    var bytes = Read(PathFor(root,group.Key,false));
                    if (group.Key == json && backup != null && bytes.Length == 0)
                        fallback = Read(PathFor(root,json+backup,false));
                    ProcessFile(group.Key,bytes,group,false,root);
                    originals[group.Key] = bytes;
                }
            }

            internal void Save(string root)
            {
                CheckClosed(root);
                if (Fields.Where(f => f.Hotkey).GroupBy(f => f.Value).Any(g => g.Count()>1))
                    throw new DuplicateKeyException();
                var changes = Fields.Where(f => f.Value != f.Initial).GroupBy(f => f.File)
                    .ToDictionary(g => g.Key,g => ProcessFile(g.Key,originals[g.Key],g,true));
                if (volumeSources!=null && changes.ContainsKey(json))
                    foreach (var source in volumeSources)
                        if (originals.TryGetValue(source,out var loaded) && !Read(PathFor(root,source,false)).SequenceEqual(loaded))
                            throw new InvalidDataException();
                foreach (var pair in changes)
                    if (pair.Value.Length > ConfigLimit || !Read(PathFor(root,pair.Key,false)).SequenceEqual(originals[pair.Key]))
                        throw new InvalidDataException();
                foreach (var pair in changes)
                {
                    if (pair.Key == json && fallback != null && !Read(PathFor(root,json+backup,false)).SequenceEqual(fallback))
                        throw new InvalidDataException();
                    string path = PathFor(root,pair.Key,true), temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        try { stream.Write(pair.Value,0,pair.Value.Length); stream.Flush(true); }
                        catch { stream.Close(); File.Delete(temp); throw; }
                    }
                    try
                    {
                        CheckClosed(root);
                        if (!Read(PathFor(root,pair.Key,false)).SequenceEqual(originals[pair.Key])) throw new InvalidDataException();
                        if (originals[pair.Key].Length == 0) File.Move(temp,path);
                        else File.Replace(temp,path,null);
                        originals[pair.Key] = pair.Value;
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
            }
            internal sealed class DuplicateKeyException : Exception { }
        }
    }

    internal sealed partial class MainWindow
    {
        const string SettingsDependency = "Для настроек нужен Enchantress Settings.";

        PromoSession EditorSession(Item item, Installer.Removal package, PromoGrant[] grants = null)
        {
            if (disposed || !Compatible || promoGame != clientGame || clientRoot == null ||
                removals.ContainsKey(item.id)) return null;
            var session = sessions.FirstOrDefault(s => s.Item == item && s.HasEditor);
            if (session == null || !(grants ?? promoVault.Read()).Any(g => g.code == session.Code && g.key == item.key))
                return null;
            return Installer.ModSettings.MatchesPackage(package,item) ? session : null;
        }

        static bool CheckPackages(IEnumerable<Installer.Package> packages, Item[] known, Item item, Installer.Removal original)
        {
            var repeated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scanned = new Dictionary<string,Installer.Removal>(StringComparer.OrdinalIgnoreCase);
            Installer.Scan(packages,known,repeated,scanned);
            if (repeated.Contains(item.id) || !scanned.TryGetValue(item.id,out var current) || !original.SameAs(current))
                throw new InvalidDataException();
            const string shared=Installer.ModSettings.SharedId;
            return scanned.ContainsKey(shared) && !repeated.Contains(shared);
        }

        void CheckSelection(string root, Item item, PromoSession session)
        {
            if (disposed || exitRequested || root != clientRoot || applying || waiting || removals.ContainsKey(item.id) ||
                !Compatible || item.Restricted != (session != null) ||
                (session != null && (!sessions.Contains(session) || !session.HasEditor || session.Item != item)))
                throw new InvalidDataException();
        }

        bool CheckEditor(string root, Item item, Installer.Removal original, PromoSession session, bool preview = false)
        {
            CheckSelection(root,item,session);
            string folder = Installer.ValidateRoot(root,clientGame);
            const string shared=Installer.ModSettings.SharedId;
            var packages = preview && session == null ?
                Installer.Removal.EditorInventory(folder,original,removable.Values,shared) : Installer.Inventory(folder);
            bool hasShared=CheckPackages(packages,available.Values.Concat(restricted).ToArray(),item,original);
            if (session != null && EditorSession(item,original) != session) throw new InvalidDataException();
            return hasShared && !removals.ContainsKey(shared);
        }

        async Task<string> CheckGrant(PromoSession session, CancellationToken token)
        {
            try { return await Task.Run(() => session.AuthorizeEditor(token),token); }
            catch (PromoDeniedException)
            {
                if (!disposed && sessions.Contains(session))
                {
                    RevokePromo(session.Item);
                    notice="Доступ отозван.";
                    Render();
                }
                throw;
            }
        }

        async Task OpenEditor(Item item, Installer.Removal package, PromoSession session)
        {
            string root=clientRoot;
            if (root == null || applying || waiting || checking || confirming || removals.ContainsKey(item.id)) return;
            confirming=true;
            try
            {
                string envelope=null;
                Installer.ModSettings model;
                if (session != null)
                {
                    CheckSelection(root,item,session);
                    if (EditorSession(item,package) != session) throw new InvalidDataException();
                    var game=clientGame;
                    var known=available.Values.Concat(restricted).ToArray();
                    const string message="Проверяю доступ к настройкам…";
                    var previous=notice;
                    notice=message;
                    checking=true;
                    Update();
                    try
                    {
                        envelope=await CheckGrant(session,lifetime.Token);
                        CheckSelection(root,item,session);
                        bool useShared=!removals.ContainsKey(Installer.ModSettings.SharedId);
                        // Only the live grant can open these controls. Read the full inventory once,
                        // after the response, and keep archive I/O and decoding off the dispatcher.
                        model=await Task.Run(() => {
                            var files=Installer.Inventory(Installer.ValidateRoot(root,game));
                            bool shared=CheckPackages(files,known,item,package) && useShared;
                            var settings=Installer.ModSettings.FromPackage(package,item,envelope,shared);
                            if (settings.Shared && !shared) throw new InvalidOperationException(SettingsDependency);
                            settings.Load(root);
                            return settings;
                        },lifetime.Token);
                        CheckSelection(root,item,session);
                        if (game!=clientGame || EditorSession(item,package)!=session ||
                            (model.Shared && removals.ContainsKey(Installer.ModSettings.SharedId)))
                            throw new InvalidDataException();
                    }
                    finally
                    {
                        checking=false;
                        if (notice==message) notice=previous;
                        if (!disposed) Update();
                    }
                }
                else
                {
                    bool shared=CheckEditor(root,item,package,null,preview:true);
                    model=Installer.ModSettings.For(item,package.Version);
                    if (model == null) return;
                    if (model.Shared && !shared) throw new InvalidOperationException(SettingsDependency);
                    model.Load(root);
                }
                EditSettings(item.title,model,async token => {
                    Installer.CheckClosed(root);
                    if (session != null)
                    {
                        if (EditorSession(item,package) != session) throw new InvalidDataException();
                        var current=await CheckGrant(session,token);
                        if (current != envelope) throw new InvalidDataException();
                    }
                    token.ThrowIfCancellationRequested();
                    // A scheduled update must not swap the package between verification and write.
                    Installer.WithInstallLock(() => {
                        if (!CheckEditor(root,item,package,session) && model.Shared) throw new InvalidDataException();
                        model.Save(root);
                        return true;
                    });
                });
            }
            finally { confirming=false; if (!disposed) Update(); }
        }

        bool ReadyForSettings(Item item, out Installer.Removal package) =>
            removable.TryGetValue(item.id,out package) && installed.TryGetValue(item.id,out var version) &&
            package.Version == version && !duplicates.Contains(item.id);

        async Task TryEditSettings(Item item, Installer.Removal package, PromoSession session)
        {
            try
            {
                await OpenEditor(item,package,session);
            }
            catch (PromoDeniedException) { }
            catch (Exception ex)
            {
                if (disposed || exitRequested) return;
                if (session != null) Render();
                MessageBox.Show(window,ex.Message == SettingsDependency ? SettingsDependency :
                    session != null ? "Не удалось проверить доступ. Проверьте соединение и обновите список." :
                    "Не удалось открыть настройки. Проверьте установку мода и файлы настроек.",
                    "Настройки",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }

        Button SettingsGear(Item item, PromoGrant[] grants = null)
        {
            bool ready=ReadyForSettings(item,out var package);
            PromoSession session=null;
            if (item.Restricted)
            {
                if (!ready) return null;
                try { session=EditorSession(item,package,grants); }
                catch (Exception) { return null; }
                if (session == null) return null;
            }
            else if (Installer.ModSettings.For(item,ready ? package.Version : item.version)==null) return null;
            var gear = new Button {
                Name="CardGear", Style=(Style)window.FindResource("CardGear"),
                IsEnabled=ready, ToolTip=ready ? "Настройки" : duplicates.Contains(item.id)
                    ? "Сначала устраните дубликаты" : "Настройки после установки"
            };
            AutomationProperties.SetName(gear,"Настройки · "+item.title);
            if (ready) gear.Click += async (s,e) => {
                e.Handled=true;
                if (gear.IsEnabled) await TryEditSettings(item,package,session);
            };
            return gear;
        }

        static string Shade(Color color)
        {
            var names = new[] { "Красный","Оранжевый","Жёлтый","Лайм","Зелёный","Мятный",
                "Бирюзовый","Голубой","Синий","Фиолетовый","Пурпурный","Розовый" };
            var rgb = System.Drawing.Color.FromArgb(color.R,color.G,color.B);
            if (rgb.GetBrightness() < .08) return "Чёрный";
            if (rgb.GetBrightness() > .94) return "Белый";
            if (rgb.GetSaturation() < .14) return "Серый";
            return names[(int)((rgb.GetHue()+15)/30)%12];
        }

        void EditSettings(string title, Installer.ModSettings model, Func<CancellationToken,Task> save)
        {
            var panel = new DockPanel();
            var frame = new Border { Background=Paint("#191B26"), BorderBrush=Paint("#44465B"),
                CornerRadius=new CornerRadius(14), BorderThickness=new Thickness(1), Child=panel };
            var dialog = new Window {
                Owner=window, Title="Настройки · "+title, Background=Brushes.Transparent, Content=frame,
                WindowStyle=WindowStyle.None, AllowsTransparency=true, FontFamily=window.FontFamily,
                FontSize=14, UseLayoutRounding=true, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ShowInTaskbar=false, Width=Math.Min(470,SystemParameters.WorkArea.Width-24),
                SizeToContent=SizeToContent.Height, ResizeMode=ResizeMode.NoResize,
                MaxHeight=Math.Min(728,SystemParameters.WorkArea.Height-36)
            };
            TextOptions.SetTextFormattingMode(dialog,TextFormattingMode.Display);
            dialog.Resources[typeof(ScrollBar)]=window.FindResource(typeof(ScrollBar));
            var style = (Style)window.FindResource(typeof(Button));
            Button ActionButton(string caption) => new Button { Style=style, Content=caption,
                Padding=new Thickness(15,0,15,0), Height=36, FontSize=14 };
            var titleRow=new DockPanel();
            var headerBar=new Border { Child=titleRow, Padding=new Thickness(22,17,15,17),
                BorderThickness=new Thickness(0,0,0,1), BorderBrush=edge, Background=Brushes.Transparent };
            headerBar.MouseLeftButtonDown += (s,e) => { if (e.LeftButton==MouseButtonState.Pressed) dialog.DragMove(); };
            DockPanel.SetDock(headerBar,Dock.Top);
            panel.Children.Add(headerBar);
            var icon=new Border {
                Width=34, Height=34, CornerRadius=new CornerRadius(10), Background=Paint("#332D54"),
                Margin=new Thickness(0,0,12,0),
                Child=new System.Windows.Shapes.Path {
                    Stroke=Paint("#C5B7FF"), StrokeThickness=1.7, StrokeStartLineCap=PenLineCap.Round,
                    StrokeEndLineCap=PenLineCap.Round, VerticalAlignment=VerticalAlignment.Center,
                    HorizontalAlignment=HorizontalAlignment.Center,
                    Data=Geometry.Parse("M1,4 H4 M9,4 H17 M4,4 A2.5,2.5 0 1 1 9,4 A2.5,2.5 0 1 1 4,4 M1,13 H9 M14,13 H17 M9,13 A2.5,2.5 0 1 1 14,13 A2.5,2.5 0 1 1 9,13")
                }
            };
            titleRow.Children.Add(icon);
            var close=new Button { Style=(Style)window.FindResource("CaptionButton"), ToolTip="Закрыть",
                Content=new System.Windows.Shapes.Path { Style=(Style)window.FindResource("CaptionIcon"),
                    Data=Geometry.Parse("M1,1 L11,11 M1,11 L11,1") } };
            close.Click+=(s,e)=>dialog.Close();
            DockPanel.SetDock(close,Dock.Right);
            titleRow.Children.Add(close);
            titleRow.Children.Add(Label(title,18,Brushes.White,true));
            var footer = new DockPanel { Margin=new Thickness(16,16,22,18), LastChildFill=false };
            DockPanel.SetDock(footer,Dock.Bottom);
            panel.Children.Add(footer);
            var rule=new Border { Height=1,Background=edge };
            DockPanel.SetDock(rule,Dock.Bottom);
            panel.Children.Add(rule);
            var reset = ActionButton("Сбросить");
            reset.Background=reset.BorderBrush=Brushes.Transparent;
            reset.Foreground=Paint("#B1B6CA");
            reset.Padding=new Thickness(8,0,8,0);
            var apply = ActionButton("Сохранить");
            apply.Tag="Primary";
            apply.Foreground=Brushes.White;
            apply.Background=Paint("#7050ED");
            apply.BorderBrush=Paint("#8E73FF");
            apply.MinWidth=112;
            var cancel = ActionButton("Отмена");
            cancel.IsCancel=true;
            cancel.Background=Paint("#272936");
            cancel.BorderBrush=Paint("#3A3D50");
            cancel.Margin=new Thickness(0,0,9,0);
            DockPanel.SetDock(apply,Dock.Right);
            DockPanel.SetDock(cancel,Dock.Right);
            footer.Children.Add(reset);
            footer.Children.Add(apply);
            footer.Children.Add(cancel);
            var rows = new StackPanel { Margin=new Thickness(22,0,16,0) };
            panel.Children.Add(new ScrollViewer { Content=rows, Margin=new Thickness(0,13,6,13),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var resets = new List<Action>();
            bool colors=false;
            foreach (var f in model.Fields)
            {
                if (f.Color && !colors)
                {
                    colors=true;
                    var section=new DockPanel { Margin=new Thickness(0,rows.Children.Count==0 ? 1 : 13,0,5) };
                    var header=Label("Цвета",13,Paint("#B9A8FF"),true);
                    header.Margin=new Thickness(0,0,12,0);
                    section.Children.Add(header);
                    section.Children.Add(new Border { Background=edge, Height=1, VerticalAlignment=VerticalAlignment.Center });
                    rows.Children.Add(section);
                }
                var row = new DockPanel { Margin=new Thickness(0,3,0,3), MinHeight=36 };
                var label=Label(f.Label,14,Paint("#DBDDEB"));
                bool binary=f.Names?.Length==2 && f.Names[0]=="Вкл." && f.Names[1]=="Выкл.";
                label.Width=f.Color ? 250 : binary ? 310 : f.Options!=null ? 191 : 166;
                label.ToolTip=f.Hint;
                row.Children.Add(label);
                rows.Children.Add(row);
                FrameworkElement control;
                if (f.Color)
                {
                    var pick=ActionButton("");
                    pick.Padding=new Thickness(10,0,10,0);
                    pick.Background=Paint("#252734");
                    pick.BorderBrush=Paint("#393B4C");
                    var chip=new Border { Height=16, CornerRadius=new CornerRadius(5),
                        BorderThickness=new Thickness(1), BorderBrush=Paint("#40FFFFFF") };
                    var swatch=new DockPanel { Width=119 };
                    var arrow=new System.Windows.Shapes.Path {
                        Data=Geometry.Parse("M0,0 L4,4 8,0"), Stroke=Paint("#B8BBCE"), StrokeThickness=1.6,
                        VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(14,0,0,0),
                        StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round
                    };
                    DockPanel.SetDock(arrow,Dock.Right);
                    swatch.Children.Add(arrow);
                    swatch.Children.Add(chip);
                    pick.Content=swatch;
                    void Display(string hex)
                    {
                        f.Value=hex;
                        var brush=(SolidColorBrush)Paint(hex);
                        chip.Background=brush;
                        pick.ToolTip=f.Label+" · "+Shade(brush.Color)+" "+hex;
                        AutomationProperties.SetName(pick,(string)pick.ToolTip);
                    }
                    pick.Click += (s,e) => PickColor(pick,f.Label,f.Value,Display);
                    Display(f.Value);
                    resets.Add(() => Display(f.Default));
                    control=pick;
                }
                else if (binary)
                {
                    var toggle=new ToggleButton { Style=(Style)window.FindResource("EditorSwitch"), IsChecked=f.Value==f.Options[0] };
                    toggle.Checked+=(s,e)=>f.Value=f.Options[0];
                    toggle.Unchecked+=(s,e)=>f.Value=f.Options[1];
                    resets.Add(()=>toggle.IsChecked=f.Default==f.Options[0]);
                    control=toggle;
                }
                else if (f.Options != null)
                {
                    var combo=new ComboBox { ItemsSource=f.Names, SelectedIndex=Array.IndexOf(f.Options,f.Value),
                        Style=(Style)window.FindResource("EditorSelect"), FontSize=13.5, VerticalContentAlignment=VerticalAlignment.Center };
                    combo.SelectionChanged += (s,e) => f.Value=f.Options[combo.SelectedIndex];
                    resets.Add(() => combo.SelectedIndex=Array.IndexOf(f.Options,f.Default));
                    control=combo;
                }
                else
                {
                    var box=new DockPanel();
                    var value=Label("",14,Paint("#CEC4FF"),true);
                    value.Width=52;
                    value.TextAlignment=TextAlignment.Right;
                    DockPanel.SetDock(value,Dock.Right);
                    box.Children.Add(value);
                    var slider=new Slider { Style=(Style)window.FindResource("EditorSlider"), Minimum=(double)f.Min,Maximum=(double)f.Max,TickFrequency=(double)f.Step,
                        SmallChange=(double)f.Step, IsSnapToTickEnabled=true, VerticalAlignment=VerticalAlignment.Center };
                    void ShowNumber(double n)
                    {
                        f.Value=((decimal)n).ToString(CultureInfo.InvariantCulture);
                        value.Text=n.ToString("0.##")+(f.Max==100 ? "%" : f.Step<1 ? "×" : "");
                    }
                    slider.Value=double.Parse(f.Value,CultureInfo.InvariantCulture);
                    ShowNumber(slider.Value);
                    slider.ValueChanged += (s,e) => ShowNumber(e.NewValue);
                    resets.Add(() => slider.Value=double.Parse(f.Default,CultureInfo.InvariantCulture));
                    AutomationProperties.SetName(slider,f.Label);
                    box.Children.Add(slider);
                    control=box;
                }
                if (!f.Color)
                {
                    AutomationProperties.SetName(control,f.Label);
                    control.ToolTip=f.Hint;
                }
                if (f.Hint!=null) AutomationProperties.SetHelpText(control,f.Hint);
                row.Children.Add(control);
            }
            reset.Click += (s,e) => resets.ForEach(set => set());
            using var cancelSave=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token=cancelSave.Token;
            dialog.Closed += (s,e) => cancelSave.Cancel();
            apply.Click += async (s,e) => {
                if (!apply.IsEnabled || token.IsCancellationRequested) return;
                rows.IsEnabled=reset.IsEnabled=apply.IsEnabled=false;
                apply.Content="Сохраняю…";
                try
                {
                    await save(token);
                    if (dialog.IsVisible) dialog.DialogResult=true;
                }
                catch (PromoDeniedException) { if (dialog.IsVisible) dialog.Close(); }
                catch (Exception ex)
                {
                    if (!dialog.IsVisible || token.IsCancellationRequested) return;
                    rows.IsEnabled=reset.IsEnabled=apply.IsEnabled=true;
                    apply.Content="Сохранить";
                    MessageBox.Show(dialog,ex is Installer.ClientRunningException ? "Сначала закройте игру." :
                        ex is Installer.ModSettings.DuplicateKeyException ? "Выберите разные клавиши." :
                        "Не удалось сохранить. Проверьте доступ и откройте настройки заново.",
                        "Настройки",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            };
            dialog.ShowDialog();
        }
    }
}
