using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pack
{
    internal static partial class Installer
    {
        static readonly Regex FileVersion = new Regex(@"_(?<v>[0-9]+\.[0-9]+(?:\.[0-9]+)?)\.wotmod\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Some historical styles in mods/_backup predate meta.xml. Require the precise
        // catalog filename family and matching internal resources. Never extract or run code.
        static bool LegacyStyle(string path,Item style)
        {
            if (style==null || !style.camo || !Path.GetFileName(path).StartsWith("__EnchantressII_Camouflage_",StringComparison.Ordinal)) return false;
            using var source=File.OpenRead(path);
            using var zip=new ZipArchive(source,ZipArchiveMode.Read);
            string key=style.key.ToLowerInvariant();
            const string scripts="res/scripts/client/gui/mods/mod_enchantressii_";
            return zip.Entries.All(e=>e.FullName.StartsWith("res/",StringComparison.Ordinal) && !e.FullName.Contains("..") &&
                e.FullName.IndexOf('\\')<0 && e.Length==e.CompressedLength) &&
                (zip.GetEntry(scripts+"selected_"+key+".pyc")!=null || zip.GetEntry(scripts+"camo_"+key+".pyc")!=null) &&
                zip.Entries.Any(e=>e.FullName.StartsWith("res/gui/flash/",StringComparison.Ordinal) &&
                    e.FullName.EndsWith(".swf",StringComparison.OrdinalIgnoreCase) && e.FullName.IndexOf("enchantressii",StringComparison.OrdinalIgnoreCase)>=0);
        }

        static bool OwnedPackage(Package package,Item known,string stem)
        {
            if (known!=null && BelongsTo(known,package)) return true;
            // A newer catalog or a locally activated package can be absent from this build.
            // Match both the exact internal identity and its canonical, versioned filename.
            var key=stem.TrimStart('_');
            var candidate=new Item { key=key, id=package.Id, file=Path.GetFileName(package.Path), version=package.Version };
            if (PromoSession.Identity(candidate)) return true;
            string Normalize(string value) => value.Replace("_","");
            var id=Regex.Match(package.Id,@"\A(?:sergey\.)?(?<family>enchantress(?:ii)?)\.(?<key>[a-zA-Z0-9_]+)\z");
            if (id.Success && Names.Equals(Normalize(key),id.Groups["family"].Value+Normalize(id.Groups["key"].Value))) return true;
            const string prefix="__EnchantressII_Camouflage_";
            return stem.StartsWith(prefix,StringComparison.Ordinal) &&
                Names.Equals(package.Id,"enchantressii.camouflage."+stem.Substring(prefix.Length));
        }

        internal static OldPackage[] FindForUninstall(string root,Item[] known)
        {
            root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            var mods=Path.GetDirectoryName(DetectTarget(root,GameVersion(root)));
            var byStem=known.Where(i=>FileVersion.IsMatch(i.file)).ToDictionary(i=>FileVersion.Replace(i.file,""),Names);
            var results=new List<OldPackage>();
            void ScanFolder(string folder,bool backup,bool oldStyles=false)
            {
                if (!Directory.Exists(folder)) return;
                foreach (string path in OldFiles(folder))
                {
                    string name=Path.GetFileName(path);
                    var suffix=FileVersion.Match(name);
                    if (!suffix.Success || !Version.TryParse(suffix.Groups["v"].Value,out var version) ||
                        version.ToString()!=suffix.Groups["v"].Value) continue;
                    string stem=name.Substring(0,suffix.Index);
                    if (!byStem.TryGetValue(stem,out var item) &&
                        !Regex.IsMatch(stem,@"\A_{0,2}Enchantress(?:II)?_[a-zA-Z][a-zA-Z0-9_]{0,88}\z")) continue;
                    try
                    {
                        using var stream=UninstallFiles.Open(path,false);
                        var identity=UninstallFiles.Identity(stream,path,package:true);
                        var pkg=ReadPackage(path);
                        bool legacy=pkg==null && oldStyles && LegacyStyle(path,item);
                        if (!legacy && (pkg==null || pkg.Version!=version.ToString() || !OwnedPackage(pkg,item,stem))) continue;
                        var info=new FileInfo(path);
                        results.Add(new OldPackage { File=path,Relative=path.Substring(root.Length+1),Backup=backup,
                            Legacy=legacy,Identity=identity,Id=legacy ? item.id : pkg.Id,Version=version.ToString(),
                            Size=info.Length,Written=info.LastWriteTimeUtc.Ticks,Created=info.CreationTimeUtc.Ticks });
                    }
                    catch (InvalidDataException) { }
                    catch (System.Xml.XmlException) { }
                }
            }
            foreach (var folder in Directory.EnumerateDirectories(mods))
            {
                string name=Path.GetFileName(folder);
                if (Version.TryParse(name,out var v) && v.Revision>=0 && v.ToString(4)==name)
                    ScanFolder(folder,false);
            }
            ScanFolder(Path.Combine(mods,"_backup"),true,true);
            ScanFolder(Path.Combine(root,"EnchantressII_Backups"),true);
            return results.OrderBy(p=>p.File,Names).ToArray();
        }

        internal static void DeleteForUninstall(string root,Item[] known,OldPackage[] requested,Action beforeRemoval=null)
        {
            CheckClosed(root);
            string game=GameVersion(root);
            const string changed="Состав модов изменился. Обновите список перед удалением.";
            var actual=FindForUninstall(root,known);
            Require(actual.Length==requested.Length && actual.Zip(requested,(a,b)=>a.Same(b) && a.Identity==b.Identity).All(x=>x),changed);
            var handles=new List<FileStream>();
            try
            {
                // Refuse the whole operation if even one package changed or is still in use.
                foreach (var item in actual)
                {
                    PlainPath(item.File);
                    // Some historical backups are NTFS hard links. Only unlink the
                    // confirmed directory entry, never change the underlying data.
                    var file=UninstallFiles.Open(item.File,true,package:true);
                    handles.Add(file);
                    var info=new FileInfo(item.File);
                    Require(UninstallFiles.Identity(file,item.File,package:true)==item.Identity && info.Length==item.Size &&
                        info.LastWriteTimeUtc.Ticks==item.Written && info.CreationTimeUtc.Ticks==item.Created,changed);
                }
                CheckClosed(root);
                beforeRemoval?.Invoke();
                Require(GameVersion(root)==game,changed);
                CheckClosed(root);
                int marked=0;
                try
                {
                    foreach (var file in handles) { UninstallFiles.MarkPackage(file,true); marked++; }
                    CheckClosed(root);
                }
                catch
                {
                    for (int i=0;i<marked;i++) UninstallFiles.MarkPackage(handles[i],false);
                    throw;
                }
            }
            finally { foreach (var file in handles) file.Dispose(); }
        }
    }
}
