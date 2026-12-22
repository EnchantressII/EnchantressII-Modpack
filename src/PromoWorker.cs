using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Pack
{
    internal sealed partial class AutoUpdate
    {
        void TrackPromo(string root, string game, Item[] known, Dictionary<string, string> installed, bool reset)
        {
            var vault = new PromoVault(folder);
            if (reset) vault.ClearTracking();
            if (!known.Any(i => i.Restricted)) return;
            foreach (var grant in vault.Read())
            {
                var item = known.FirstOrDefault(i => i.Restricted && i.key == grant.key);
                if (item != null && installed.TryGetValue(item.id, out var version))
                    vault.Track(grant.code, root, game, version, item.version == version ? item.sha256 : null);
            }
        }

        // Upgrade the existing, opted-in worker on activation, without replacing the public subscriptions.
        internal void AttachPromo(string root, string game, Item item, string installed)
        {
            using (Lock())
            {
                if (!Same(Load()?.root, root) || Installer.GameVersion(root) != game) return;
                if (!sandbox) UpdateTask.Install(folder, catalog.InstallerTag);
                if (installed == null) return;
                // The activation UI can have observed this item before a concurrent
                // removal. Only attach it if that same version is still present.
                var path = Installer.DetectTarget(root, game);
                if (!Directory.Exists(path)) return;
                var current = Installer.Scan(path, new[] { item });
                if (current.TryGetValue(item.id, out var actual) && actual == installed)
                    TrackPromo(root, game, new[] { item }, current, reset: false);
            }
        }

        static bool Deferred(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException ||
            ex is FormatException || ex is OverflowException || ex is System.Security.Cryptography.CryptographicException;

        int RunPromo(Profile profile, CancellationToken token)
        {
            var vault = new PromoVault(folder);
            PromoGrant[] grants;
            try { grants = vault.Read(); }
            catch (Exception ex) when (Deferred(ex)) { return 0; }
            int count = 0;
            foreach (var grant in grants)
            {
                if (!Same(grant.root, profile.root) || grant.version == null) continue;
                token.ThrowIfCancellationRequested();
                try
                {
                    if (Load()?.revision != profile.revision || Installer.ClientRunning(profile.root)) break;
                    var game = Installer.GameVersion(profile.root);
                    if (!Version.TryParse(grant.game, out var before) || before.Revision < 0 ||
                        before.ToString(4) != grant.game || !Version.TryParse(grant.version, out var tracked) ||
                        new Version(game) < before || new Version(game) < new Version(profile.game)) continue;
                    try { count += UpdatePromo(profile, vault, grant, game, tracked, token); }
                    catch (PromoDeniedException) { vault.Forget(grant.code); }
                }
                // Retry a failed package on a later check without blocking other codes or the public feed.
                catch (Exception ex) when (Deferred(ex)) { token.ThrowIfCancellationRequested(); }
            }
            return count;
        }

        int UpdatePromo(Profile profile, PromoVault vault, PromoGrant grant, string game,
                        Version tracked, CancellationToken token)
        {
            bool Active() => vault.Read().Any(g => g.code == grant.code && g.key == grant.key &&
                Same(g.root, profile.root) && g.game == grant.game && g.version == grant.version && g.hash == grant.hash);
            if (!Active()) return 0;
            var session = PromoSession.Open(grant.code, game, token);
            string download = null;
            try
            {
                var item = session.Item;
                if (item.key != grant.key) return 0;
                PromoSession.CheckConflicts(item, catalog.items);
                if (grant.snapshot != session.Snapshot && new Version(item.version) >= tracked)
                    vault.UpdateSnapshot(grant.code, session.Snapshot);
                bool patch = game != grant.game;
                var path = Installer.DetectTarget(profile.root, game);
                var oldPath = Path.Combine(profile.root, "mods", grant.game);
                // A missing folder (null) can be a launcher cleanup. A missing file in an
                // existing folder ("") is a manual removal and cancels this subscription.
                string Snapshot(string directory)
                {
                    if (!Directory.Exists(directory)) return null;
                    return Installer.Scan(directory, new[] { item }).TryGetValue(item.id, out var version) ? version : "";
                }
                var current = Snapshot(path);
                var previous = patch ? Snapshot(oldPath) : current;
                if (!patch && current == null) return 0;
                bool removed = previous == "" && string.IsNullOrEmpty(current);
                var next = new Version(item.version);
                var highest = new[] { previous, current }.Where(v => !string.IsNullOrEmpty(v))
                    .OrderByDescending(v => new Version(v)).FirstOrDefault();
                bool newerLocal = highest != null && new Version(highest) > next;
                if (!removed && (next < tracked || (next == tracked && grant.hash != null && grant.hash != item.sha256)))
                    return 0;
                if (!removed && !newerLocal && (patch || current != item.version))
                {
                    if (!Active() || Load()?.revision != profile.revision || Installer.ClientRunning(profile.root)) return 0;
                    download = session.Download(item, token, _ => { });
                }
                else if (!removed && !newerLocal && next == tracked && grant.hash == item.sha256) return 0;

                using (Lock())
                {
                    token.ThrowIfCancellationRequested();
                    if (Load()?.revision != profile.revision || Installer.GameVersion(profile.root) != game ||
                        Installer.ClientRunning(profile.root) || Snapshot(path) != current ||
                        (patch && Snapshot(oldPath) != previous) || !Active()) return 0;
                    if (download != null)
                    {
                        token.ThrowIfCancellationRequested();
                        Installer.Apply(Installer.EnsureTarget(profile.root, game),
                            new Dictionary<Item, string> { { item, download } });
                    }
                    if (removed) vault.Track(grant.code, profile.root, game, null, null);
                    else if (newerLocal)
                        vault.Track(grant.code, profile.root, highest == current ? game : grant.game, highest, null);
                    else vault.Track(grant.code, profile.root, game, item.version, item.sha256);
                    // Refresh an open installer without moving the public profile to a new patch.
                    if (download != null) Save(profile);
                    return download != null ? 1 : 0;
                }
            }
            finally
            {
                PromoSession.Discard(download);
                session.Close();
            }
        }
    }
}
