using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        // A missing checkmark by itself is never permission to remove a file.
        // Only explicit edits to a real, scanned package enter this queue.
        Dictionary<string, Installer.Removal> removable = new Dictionary<string, Installer.Removal>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Installer.Removal> removals = new Dictionary<string, Installer.Removal>(StringComparer.OrdinalIgnoreCase);
        int ChangeCount => selected.Count + removals.Count;

        void SetRemovalInventory(Dictionary<string, Installer.Removal> scanned, bool sameTarget)
        {
            removable = scanned;
            foreach (var pair in removals.ToArray())
            {
                if (sameTarget && Compatible && scanned.TryGetValue(pair.Key, out var current) &&
                    pair.Value.SameAs(current)) continue;
                removals.Remove(pair.Key);
                notice = "Папка или состав модов изменились. Проверьте выбор.";
            }
        }

        bool CanToggle(Item item) => page == Updates ? HasUpdate(item) :
            installed.ContainsKey(item.id) ? removable.ContainsKey(item.id) : CanSelect(item);

        bool IsChecked(Item item) => page != Updates && installed.ContainsKey(item.id)
            ? !removals.ContainsKey(item.id) : selected.ContainsKey(item.id);

        void Choose(Item item, bool on)
        {
            if (!CanToggle(item)) return;
            if (page == Updates || !installed.ContainsKey(item.id))
            {
                // This checkbox chooses an update. Cancelling it keeps the installed version.
                if (on) removals.Remove(item.id);
                Select(item, on);
                if (on && selected.TryGetValue(item.id, out var job)) job.preset = false;
                return;
            }
            if (on) { removals.Remove(item.id); return; }
            selected.Remove(item.id);
            removals[item.id] = removable[item.id];
            // Removing a mod must not silently install the default Settings choice.
            foreach (var job in selected.Values.Where(x => x.preset).ToArray())
                selected.Remove(job.item.id);
        }

        static string RemovalNames(IEnumerable<Installer.Removal> plan) =>
            string.Join(", ", plan.OrderBy(r => r.Item.title).Select(r =>
                r.Item.title + (r.Count == 1 ? "" : " (" + r.Count + " коп.)")));

        // Do not offer a removed Settings package again as an automatic selection on restart.
        void RememberSettingsChoice(Item[] added, Installer.Removal[] removed)
        {
            bool skip = removed.Any(r => r.Item.key == "Enchantress_Settings");
            if (!skip && !added.Any(i => i.key == "Enchantress_Settings")) return;
            try
            {
                var options = DesktopOptions.Read(desktopHome);
                if (!skip && !string.Equals(options.skipSettingsFor, clientRoot, StringComparison.OrdinalIgnoreCase)) return;
                options.skipSettingsFor = skip ? clientRoot : null;
                options.Save(desktopHome);
                desktop = options;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                        ex is InvalidOperationException || ex is ArgumentException)
            {
                notice += " Не удалось запомнить выбор «Настроек».";
            }
        }
    }
}
