using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        readonly PromoVault promoVault;
        PromoSession[] sessions = Array.Empty<PromoSession>();
        Item[] restricted => sessions.Select(session => session.Item).ToArray();
        string promoGame;
        readonly Brush red = Paint("#FF9BAA");
        readonly Brush redEdge = Paint("#9C4355");
        readonly Brush redPanel = Surface("#241521", "#110F19");
        readonly Brush redMarked = Surface("#562331", "#2B1D2B");
        readonly Brush redHover = Surface("#42202C", "#241A28");

        void InitPromo()
        {
            Find<Button>("PromoOpen").Click += (s,e) => ShowPromoDialog();
            Find<Button>("PromoLogout").Click += (s,e) => {
                if (checking || applying || waiting) return;
                try { promoVault.Clear(); }
                catch (Exception) { notice = "Не удалось удалить сохранённые коды."; Render(); return; }
                LockPromo();
                notice = "Коды удалены. Установленные моды сохранены.";
                Render();
            };
            Find<Button>("PromoRefresh").Click += async (s,e) => {
                if (checking || applying || waiting || sessions.Length == 0) return;
                try { await UnlockPromoAsync(null); }
                catch (Exception ex)
                {
                    if (disposed) return;
                    notice = PromoError(ex);
                    Render();
                }
            };
        }

        void UpdatePromo()
        {
            bool enabled = !checking && !applying && !waiting && !changingOptions;
            var open = Find<Button>("PromoOpen");
            open.Visibility = Show(!string.IsNullOrEmpty(PromoSession.Endpoint));
            open.IsEnabled = enabled;
            var title = sessions.FirstOrDefault()?.Item.group ?? "";
            Text("PromoTitle").Text = title;
            AutomationProperties.SetName(tabs[Danger], title);
            tabs[Danger].Visibility = Show(sessions.Length > 0);
            tabs[Danger].Foreground = page == Danger ? Brushes.White : red;
            Find<Border>("PromoPanel").Visibility = Show(page == Danger && sessions.Length > 0);
            Find<Button>("PromoLogout").IsEnabled = Find<Button>("PromoRefresh").IsEnabled = enabled;
            Text("DangerCount").Text = sessions.Length.ToString();
        }

        void LockPromo()
        {
            var old = sessions;
            promoGame = null;
            foreach (var item in restricted)
            {
                selected.Remove(item.id);
                removals.Remove(item.id);
                removable.Remove(item.id);
                installed.Remove(item.id);
                duplicates.Remove(item.id);
            }
            sessions = Array.Empty<PromoSession>();
            if (!disposed && page == Danger) tabs[Mods].IsChecked = true;
            foreach (var session in old) _ = Task.Run(session.Close);
        }

        static string PromoError(Exception ex) =>
            ex is UnauthorizedAccessException || ex is IOException || ex is InvalidDataException
                ? ex.Message : "Не удалось получить закрытый каталог. Повторите попытку.";

        void RestorePromoCards(string detectedGame = null)
        {
            try
            {
                var game = detectedGame ?? clientGame ?? feedGame;
                foreach (var grant in promoVault.Read())
                {
                    var card = PromoSession.Restore(grant.code, grant.key, game, grant.snapshot);
                    if (card == null) continue;
                    PromoSession.CheckConflicts(card.Item, available.Values.Concat(restricted));
                    sessions = sessions.Append(card).ToArray();
                    promoGame = game;
                }
                if (sessions.Length > 0 && clientRoot != null) SetTarget(clientRoot);
            }
            catch (Exception) { LockPromo(); } // Re-fetch on the next successful check.
        }

        void RevokePromo(Item item)
        {
            var session = sessions.FirstOrDefault(s => s.Item == item);
            if (session == null) return;
            try { promoVault.Forget(session.Code); }
            catch (Exception) { /* A revoked code cannot authorize a download. */ }
            selected.Remove(item.id);
            removals.Remove(item.id);
            removable.Remove(item.id);
            installed.Remove(item.id);
            duplicates.Remove(item.id);
            sessions = sessions.Where(s => s != session).ToArray();
            if (sessions.Length == 0) LockPromo();
        }

        async Task<PromoSession> RenewPromo(PromoGrant grant, string game, CancellationToken token)
        {
            try
            {
                var session = await Task.Run(() => PromoSession.Open(grant.code, game, token), token);
                if (session.Item.key == grant.key) return session;
                _ = Task.Run(session.Close);
                throw new InvalidDataException("Проверьте список доступных модов.");
            }
            catch (PromoDeniedException) { promoVault.Forget(grant.code); return null; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                token.ThrowIfCancellationRequested();
                // Timeouts and unavailable builds do not invalidate an activation.
                var previous = sessions.FirstOrDefault(s => s.Code == grant.code && s.Item.key == grant.key && promoGame == game);
                previous?.DisableEditor();
                return previous;
            }
        }

        internal async Task UnlockPromoAsync(string code, CancellationToken cancel = default, bool restore = false)
        {
            if (disposed || checking || applying || waiting) return;
            var grants = code == null ? promoVault.Read() : null;
            if (grants?.Length == 0)
            {
                if (sessions.Length != 0) { LockPromo(); Render(); }
                return;
            }
            int checkId = ++checkNumber;
            var original = sessions;
            var root = clientRoot;
            if (!restore) { checking = true; Update(); }
            PromoSession[] pendingSessions = Array.Empty<PromoSession>();
            try
            {
                if (!restore && clientRoot != null) SetTarget(clientRoot);
                var game = clientGame ?? feedGame;
                if (!Compatible) throw new InvalidDataException("Сначала обновите каталог для WoT EU " + game + ".");
                using (var pending = CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token))
                {
                    var token = pending.Token;
                    PromoSession opened = null;
                    if (code != null)
                    {
                        opened = await Task.Run(() => PromoSession.Open(code, game, token), token);
                        pendingSessions = sessions.Where(s => s.Item.key != opened.Item.key).Append(opened).ToArray();
                    }
                    else
                    {
                        var renewed = await Task.WhenAll(grants.Select(g => RenewPromo(g, game, token)));
                        pendingSessions = renewed.Where(s => s != null).ToArray();
                    }
                    token.ThrowIfCancellationRequested();
                    if (restore && (checkId != checkNumber || sessions != original || root != clientRoot ||
                        applying || waiting || confirming || checking)) return;
                    if (clientRoot != null && Installer.GameVersion(clientRoot) != game)
                        throw new InvalidDataException("Версия игры изменилась. Повторите проверку.");
                    if (code == null)
                    {
                        var saved = promoVault.Read();
                        pendingSessions = pendingSessions.Where(s => saved.Any(g => g.code == s.Code)).ToArray();
                    }
                    var items = pendingSessions.Select(s => s.Item).ToArray();
                    foreach (var row in items)
                    {
                        PromoSession.CheckConflicts(row, available.Values.Concat(items.Where(i => i != row)));
                        var prior = restricted.FirstOrDefault(i => i.key == row.key);
                        if (prior != null && (new Version(row.version) < new Version(prior.version) ||
                            (row.version == prior.version && row.sha256 != prior.sha256)))
                            throw new InvalidDataException("Проверьте версии в каталоге.");
                    }
                    if (opened != null) promoVault.Remember(opened.Code, opened.Item.key, opened.Snapshot);
                    else foreach (var session in pendingSessions)
                        if (grants.Any(g => g.code == session.Code && g.snapshot != session.Snapshot))
                            promoVault.UpdateSnapshot(session.Code, session.Snapshot);

                    var previous = sessions;
                    sessions = pendingSessions;
                    try { if (clientRoot != null) SetTarget(clientRoot); }
                    catch { sessions = previous; throw; }
                    promoGame = sessions.Length == 0 ? null : game;
                    var changed = false;
                    foreach (var old in previous)
                    {
                        if (!sessions.Contains(old)) _ = Task.Run(old.Close);
                        if (!selected.TryGetValue(old.Item.id, out var job)) continue;
                        var same = items.FirstOrDefault(i => i.id == old.Item.id && i.sha256 == old.Item.sha256);
                        if (same != null) job.item = same;
                        else changed |= selected.Remove(old.Item.id);
                    }
                    if (!restore) notice = "";
                    if (changed) notice = "Список изменился. Проверьте выбор модов.";
                    if (opened != null && Watching && clientRoot != null)
                    {
                        try
                        {
                            installed.TryGetValue(opened.Item.id, out var version);
                            updater.AttachPromo(clientRoot, game, opened.Item, version);
                        }
                        catch (Exception) { notice = "Чтобы возобновить автообновление, выключите и снова включите его."; }
                    }
                    if (sessions.Length == 0)
                    {
                        if (page == Danger) tabs[Mods].IsChecked = true;
                    }
                    else if (!restore)
                    {
                        tabs[Danger].IsChecked = true;
                    }
                }
            }
            finally
            {
                foreach (var session in pendingSessions)
                    if (!sessions.Contains(session) && !original.Contains(session)) _ = Task.Run(session.Close);
                if (!restore) checking = false;
                if (!disposed && checkId == checkNumber) Render();
            }
        }

#if ISOLATED_TESTS
        internal static Action<Window> TestPromoDialog;
#endif
        void ShowPromoDialog()
        {
            if (disposed || checking || applying || waiting || confirming) return;
            var dialog = new Window {
                Title = "Промокод", Icon = window.Icon, Owner = window.IsLoaded ? window : null,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Width = Math.Min(460, SystemParameters.WorkArea.Width - 16), SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, Background = Paint("#161620"), Foreground = Brushes.White,
                FontFamily = window.FontFamily, FontSize = 14, UseLayoutRounding = true
            };
            var body = new StackPanel { Margin = new Thickness(24,21,24,22) };
            body.Children.Add(Label("Промокод", 21, Brushes.White, true));
            var hint = Label("Бонускод из 8 символов привяжется к этому компьютеру и профилю Windows. Обычный промокод содержит 25 символов. Используйте латинские буквы и цифры.", 14, textSoft);
            hint.Margin = new Thickness(0,8,0,15);
            body.Children.Add(hint);
            var password = new PasswordBox {
                Padding = new Thickness(10,9,10,9), MaxLength = 128, FontSize = 15,
                CaretBrush = Brushes.White, Background = Paint("#101119"), Foreground = Brushes.White,
                BorderBrush = Paint("#9C79F8")
            };
            AutomationProperties.SetName(password, "Промокод");
            body.Children.Add(password);
            var feedback = Label("Доступ сохранится для вашей учётной записи Windows.", 13, sub);
            feedback.Margin = new Thickness(0,8,0,20);
            body.Children.Add(feedback);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var style = window.FindResource(typeof(Button)) as Style;
            var back = new Button { Style = style, Content = "Отмена", IsCancel = true, Margin = new Thickness(0,0,10,0) };
            var submit = new Button { Style = style, Content = "Активировать", IsDefault = true, IsEnabled = false,
                Background = Paint("#7036CB"), BorderBrush = Paint("#B583FF"), Foreground = Brushes.White };
            actions.Children.Add(back);
            actions.Children.Add(submit);
            body.Children.Add(actions);
            dialog.Content = body;
            using (var cancel = new CancellationTokenSource())
            {
                dialog.ContentRendered += (s,e) => password.Focus();
                dialog.Closed += (s,e) => { cancel.Cancel(); password.Clear(); };
                back.Click += (s,e) => dialog.Close();
                password.PasswordChanged += (s,e) => {
                    using (var value = password.SecurePassword) submit.IsEnabled = value.Length > 0;
                };
                submit.Click += async (s,e) => {
                    if (!password.IsEnabled) return;
                    string code = password.Password;
                    password.Clear();
                    password.IsEnabled = false;
                    feedback.Foreground = sub;
                    feedback.Text = "Проверяю промокод…";
                    try
                    {
                        var before = restricted;
                        var task = UnlockPromoAsync(code, cancel.Token);
                        code = null;
                        await task;
                        if (cancel.IsCancellationRequested || sessions.Length == 0) return;
                        var item = sessions.Last().Item;
                        if (dialog.IsVisible) dialog.DialogResult = true;
                        OpenPreview(item, before.Any(i => i.key == item.key) ? "Уже доступен мод" : "Добавлен мод");
                    }
                    catch (Exception ex)
                    {
                        if (!dialog.IsVisible) return;
                        feedback.Foreground = red;
                        feedback.Text = PromoError(ex);
                        password.IsEnabled = true;
                        password.Focus();
                    }
                };
                confirming = true;
                try
                {
#if ISOLATED_TESTS
                    if (TestPromoDialog != null) { TestPromoDialog(dialog); return; }
#endif
                    dialog.ShowDialog();
                }
                finally { confirming = false; }
            }
        }
    }
}
