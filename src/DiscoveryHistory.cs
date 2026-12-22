using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    internal sealed class DiscoveryHistory
    {
        static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
        readonly string file;
        readonly string[] baselineIds;
        readonly HashSet<string> introduced;
        // Null denotes a baseline item that has never been recorded as new.
        volatile Dictionary<string, DateTime?> snapshot;

        public DiscoveryHistory(string folder, Catalog baseline)
        {
            file = Path.Combine(Directory.CreateDirectory(folder).FullName, "discovery.json");
            baselineIds = baseline.items.Select(i => i.id).Distinct(Ids).ToArray();
            introduced = new HashSet<string>(baseline.newIds ?? Array.Empty<string>(), Ids);
            introduced.IntersectWith(baselineIds);
            using (Acquire())
            {
                if (File.Exists(file)) snapshot = Read();
                else
                {
                    snapshot = baselineIds.ToDictionary(id => id, id => (DateTime?)null, Ids);
                    Save(snapshot);
                }
            }
        }

        // Lock a separate file because the history file itself is atomically replaced.
        FileStream Acquire()
        {
            var elapsed = Stopwatch.StartNew();
            while (true)
            {
                try { return File.Open(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 32 && elapsed.ElapsedMilliseconds < 3000)
                {
                    Thread.Sleep(15);
                }
            }
        }

        Dictionary<string, DateTime?> Read()
        {
            var rows = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
            if (rows == null) throw new InvalidDataException("Пустая история новинок.");
            var result = new Dictionary<string, DateTime?>(Ids);
            foreach (var row in rows)
            {
                DateTime? seen = null;
                if (row.Value != null)
                {
                    if (!DateTime.TryParseExact(row.Value, "O", CultureInfo.InvariantCulture,
                                                DateTimeStyles.RoundtripKind, out var time) || time.Kind != DateTimeKind.Utc)
                        throw new InvalidDataException("Некорректная дата в истории новинок.");
                    seen = time;
                }
                result.Add(row.Key, seen);
            }
            return result;
        }

        void Save(Dictionary<string, DateTime?> entries)
        {
            var rows = entries.ToDictionary(p => p.Key, p => p.Value?.ToString("O", CultureInfo.InvariantCulture));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(rows));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Local
            ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

        public void Observe(IEnumerable<Item> items, DateTime utcNow)
        {
            var ids = baselineIds.Concat(items.Select(i => i.id)).Distinct(Ids).ToArray();
            var now = Utc(utcNow);
            using (Acquire())
            {
                // Another installer may have observed a package since this process last read the file.
                var latest = Read();
                bool changed = false;
                foreach (var id in ids)
                {
                    // A fresh profile or an older preview may have marked this release's
                    // additions as baseline. Never overwrite an actual first-seen date.
                    if (latest.TryGetValue(id, out var seen) && (seen.HasValue || !introduced.Contains(id))) continue;
                    latest[id] = now;
                    changed = true;
                }
                if (changed) Save(latest);
                snapshot = latest;
            }
        }

        public DateTime? FirstSeen(string id) => snapshot.TryGetValue(id, out var time) ? time : null;

        public bool IsNew(string id, DateTime utcNow)
        {
            var seen = FirstSeen(id);
            if (!seen.HasValue) return false;
            var age = Utc(utcNow) - seen.Value;
            return age >= TimeSpan.Zero && age < TimeSpan.FromDays(1);
        }
    }
}
