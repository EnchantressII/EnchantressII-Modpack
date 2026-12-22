using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Pack
{
    internal sealed class PromoGrant
    {
        public string code, key, root, game, version, hash, snapshot;
    }

    // A saved code still has to be verified by the server before every new session.
    internal sealed class PromoVault
    {
        readonly string file;
        const DataProtectionScope Scope = DataProtectionScope.CurrentUser;

        internal PromoVault(string folder)
        {
            file = Path.Combine(Path.GetFullPath(folder), "promo.dat");
        }

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024, RecursionLimit = 6 };

        internal PromoGrant[] Read()
        {
            var endpoint = PromoSession.Endpoint;
            if (string.IsNullOrWhiteSpace(endpoint) || !File.Exists(file)) return Array.Empty<PromoGrant>();
            return Load(Encoding.UTF8.GetBytes(endpoint));
        }

        PromoGrant[] Load(byte[] entropy)
        {
            byte[] plain = null;
            try
            {
                byte[] encrypted;
                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length == 0 || stream.Length > 5 * 1024 * 1024) return Array.Empty<PromoGrant>();
                    encrypted = reader.ReadBytes((int)stream.Length);
                }
                plain = ProtectedData.Unprotect(encrypted, entropy, Scope);
                var rows = Json().Deserialize<PromoGrant[]>(Encoding.UTF8.GetString(plain));
                if (rows != null && rows.All(r => !string.IsNullOrWhiteSpace(r?.code) && !string.IsNullOrWhiteSpace(r.key)))
                    return rows;
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException ||
                ex is CryptographicException || ex is ArgumentException || ex is InvalidOperationException)
            {
                // Concurrent logout, different user/endpoint or unreadable ciphertext. Never use a partial grant.
            }
            finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
            return Array.Empty<PromoGrant>();
        }

        void Save(List<PromoGrant> rows, byte[] entropy, bool replace)
        {
            if (rows.Count == 0) { File.Delete(file); return; }
            var plain = Encoding.UTF8.GetBytes(Json().Serialize(rows));
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(plain, entropy, Scope); }
            finally { Array.Clear(plain, 0, plain.Length); }
            if (!replace) Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(encrypted, 0, encrypted.Length);
                if (replace) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // The installer and scheduled worker share this file. Re-read inside the mutex
        // so a late update cannot undo logout or overwrite a newer activation.
        void Change(Func<List<PromoGrant>, bool> edit, bool requireReadable = false)
        {
            var endpoint = PromoSession.Endpoint;
            if (edit != null && string.IsNullOrWhiteSpace(endpoint)) return;
            using (var mutex = new Mutex(false, @"Local\EnchantressII_Modpack_PromoVault"))
            {
                try
                {
                    if (!mutex.WaitOne(5000)) throw new IOException("Хранилище промокодов занято. Повторите попытку.");
                }
                catch (AbandonedMutexException) { /* Acquired after an interrupted write. */ }
                try
                {
                    bool exists = File.Exists(file);
                    if (edit == null) { if (exists) File.Delete(file); return; }
                    var entropy = Encoding.UTF8.GetBytes(endpoint);
                    var rows = exists ? Load(entropy).ToList() : new List<PromoGrant>();
                    if (requireReadable && exists && rows.Count == 0)
                        throw new InvalidDataException("Проверьте сохранённые настройки бонусных модов.");
                    if (edit(rows)) Save(rows, entropy, exists);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal void Remember(string code, string key, string snapshot = null) => Change(rows =>
        {
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Нет промокода или ключа мода.");
            code = code.Trim();
            var row = rows.FirstOrDefault(r => r.key == key);
            if (row?.code == code && row.snapshot == snapshot) return false;
            rows.RemoveAll(r => r.code == code);
            if (row == null) rows.Add(row = new PromoGrant { key = key });
            row.code = code;
            row.snapshot = snapshot;
            return true;
        });

        internal void UpdateSnapshot(string code, string snapshot) => Change(rows =>
        {
            var row = rows.FirstOrDefault(r => r.code == code);
            if (row == null || row.snapshot == snapshot) return false;
            row.snapshot = snapshot;
            return true;
        });

        internal void Forget(string code) => Change(rows => rows.RemoveAll(r => r.code == code) != 0);

        internal void Track(string code, string root, string game, string version, string hash) => Change(rows =>
        {
            var row = rows.FirstOrDefault(r => r.code == code);
            if (row == null || (row.root == root && row.game == game && row.version == version && row.hash == hash))
                return false;
            row.root = root;
            row.game = game;
            row.version = version;
            row.hash = hash;
            return true;
        });

        // Change all affected subscriptions in a single encrypted write. A saved
        // activation remains valid after removal and a logged-out code stays gone.
        internal void ChangeTracking(string root, string game, Item[] added, Item[] removed) => Change(rows =>
        {
            bool changed = false;
            foreach (var row in rows)
            {
                if (string.Equals(row.root, root, StringComparison.OrdinalIgnoreCase) &&
                    removed.Any(i => i.Restricted && i.key == row.key))
                {
                    row.root = row.game = row.version = row.hash = null;
                    changed = true;
                    continue;
                }
                var item = added.FirstOrDefault(i => i.Restricted && i.key == row.key);
                if (item == null) continue;
                row.root = root;
                row.game = game;
                row.version = item.version;
                row.hash = item.sha256;
                changed = true;
            }
            return changed;
        }, requireReadable: true);

        internal void ClearTracking() => Change(rows =>
        {
            if (rows.All(r => r.root == null && r.game == null && r.version == null && r.hash == null)) return false;
            foreach (var row in rows) row.root = row.game = row.version = row.hash = null;
            return true;
        });

        internal void Clear() => Change(null);
    }
}
