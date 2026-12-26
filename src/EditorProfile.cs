using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Pack
{
    internal static partial class Installer
    {
        internal sealed partial class ModSettings
        {
            // No names, paths, or control definitions from the public feed.
            sealed class Profile
            {
                public int schema;
                public string suffix, backup;
                public bool distanceColors;
                public Entry[] fields;
            }
            sealed class Entry
            {
                public string kind, key, label, initial, mirror;
                public string[] names, options;
                public bool hotkey;
            }

            static bool Exact(Removal package, Item item) =>
                item.Restricted && package?.Item == item && package.Count == 1 && package.Version == item.version;

            internal static bool MatchesPackage(Removal package, Item item)
            {
                if (!Exact(package,item)) return false;
                PlainPath(package.SinglePath);
                return Matches(package.SinglePath,item);
            }

            // The public SHA-256 in the manifest is deliberately insufficient to read this field.
            // Verify the exact installed archive and authenticate the envelope before parsing.
            static Profile Unseal(Removal package, Item item, string envelope)
            {
                if (!Exact(package,item) || string.IsNullOrEmpty(envelope) || envelope.Length > PromoSession.MaxEditor)
                    throw new InvalidDataException();
                PlainPath(package.SinglePath);
                byte[] key;
                using (var stream = File.OpenRead(package.SinglePath))
                using (var hash = SHA512.Create())
                {
                    if (!Matches(stream,item)) throw new InvalidDataException();
                    stream.Position=0;
                    var domain = Encoding.ASCII.GetBytes("EnchantressII/editor/v1");
                    hash.TransformBlock(domain,0,domain.Length,null,0);
                    key = hash.ComputeHash(stream);
                }
                try
                {
                    var bytes = Convert.FromBase64String(envelope);
                    int length = bytes.Length - 32;
                    if (length < 32 || length % 16 != 0) throw new InvalidDataException();
                    using (var mac = new HMACSHA256(key.Skip(32).ToArray()))
                    {
                        var expected = mac.ComputeHash(bytes,0,length);
                        int mismatch = 0;
                        for (int i=0; i<expected.Length; i++) mismatch |= expected[i] ^ bytes[length+i];
                        if (mismatch != 0) throw new InvalidDataException();
                    }
                    using (var aes = Aes.Create())
                    using (var decrypt = aes.CreateDecryptor(key.Take(32).ToArray(),bytes.Take(16).ToArray()))
                    {
                        var plain = decrypt.TransformFinalBlock(bytes,16,length-16);
                        try
                        {
                            var serializer = new JavaScriptSerializer { MaxJsonLength=24576, RecursionLimit=6 };
                            return serializer.Deserialize<Profile>(new UTF8Encoding(false,true).GetString(plain));
                        }
                        finally { Array.Clear(plain,0,plain.Length); }
                    }
                }
                finally { Array.Clear(key,0,key.Length); }
            }

            static bool Id(string s) => Regex.IsMatch(s ?? "", @"\A[A-Za-z][A-Za-z0-9_]{0,62}\z");

            internal static ModSettings FromPackage(Removal package, Item item, string envelope, bool shared)
            {
                var p = Unseal(package,item,envelope);
                if (p?.schema != 1 || p.fields == null || p.fields.Length < 1 || p.fields.Length > 24 ||
                    (p.suffix != "" && p.suffix != "Settings") ||
                    (p.backup != null && p.backup != ".bak" && p.backup != ".previous") ||
                    !item.key.StartsWith("EnchantressII_",StringComparison.Ordinal))
                    throw new InvalidDataException();

                var stem = item.key.Substring("EnchantressII_".Length);
                if (!Id(stem) || Regex.IsMatch(stem,@"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new InvalidDataException();
                var m = new ModSettings { provider=char.ToLowerInvariant(stem[0])+stem.Substring(1), backup=p.backup };
                var xml = p.fields.All(f => f.kind=="option" || f.kind=="color");
                if (!xml) m.json = stem+p.suffix+".json";
                foreach (var e in p.fields)
                {
                    if (!Id(e.key) || !Catalog.Caption(e.label,24) || string.IsNullOrEmpty(e.initial) ||
                        xml != (e.kind=="option" || e.kind=="color") ||
                        (e.mirror != null && (!Id(e.mirror) || e.kind != "text")) ||
                        (e.hotkey && e.kind != "text" && e.kind != "integer"))
                        throw new InvalidDataException();
                    var field = new Field { Key=e.key, Label=e.label, Default=e.initial, Hotkey=e.hotkey,
                        File=m.json ?? (e.kind=="color" ? "colors.xml" : "settings.xml"), Mirror=e.mirror };
                    switch (e.kind)
                    {
                        case "volume": field.Step=1; field.Max=100; break;
                        case "color": break;
                        case "bool":
                            field.Options=new[] {"true","false"};
                            field.Names=new[] {"Вкл.","Выкл."};
                            break;
                        case "option":
                        case "text":
                        case "integer":
                            if (e.options == null || e.options.Length < 2 || e.options.Length > 128 ||
                                e.names?.Length != e.options.Length || e.options.Distinct().Count() != e.options.Length ||
                                e.names.Any(n => !Catalog.Caption(n,24)) ||
                                e.options.Any(o => e.kind == "integer" ? !byte.TryParse(o,out var n) || n == 0 || o != n.ToString() : !Id(o)))
                                throw new InvalidDataException();
                            field.TextValue=e.kind=="text";
                            field.Names=e.names;
                            field.Options=e.options;
                            break;
                        default: throw new InvalidDataException();
                    }
                    field.Default=field.Validate(e.initial);
                    m.Fields.Add(field);
                }
                var keys=m.Fields.SelectMany(f => new[] { f.Key, f.Mirror }).Where(k=>k!=null);
                if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=keys.Count()) throw new InvalidDataException();
                if (p.distanceColors && shared && !xml) m.DistanceColors();
                return m;
            }
        }
    }
}
