using System;
#if !ISOLATED_TESTS
using System.Drawing;
using Forms = System.Windows.Forms;
#endif

namespace Pack
{
    internal sealed class WaitTray : IDisposable
    {
        Action restore, cancel, exit;
        bool waiting, disposed;
        internal bool Visible { get; private set; }

#if !ISOLATED_TESTS
        Icon icon;
        Forms.NotifyIcon tray;
        Forms.ContextMenu menu;
        Forms.MenuItem cancelItem;
#endif

        internal WaitTray(Action restore, Action cancel, Action exit)
        {
            this.restore = restore ?? throw new ArgumentNullException(nameof(restore));
            this.cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
            this.exit = exit ?? throw new ArgumentNullException(nameof(exit));
        }

        internal void Show(int count, bool installing, bool changes, bool pending)
        {
            if (disposed) throw new ObjectDisposedException(nameof(WaitTray));
            waiting = pending;
#if !ISOLATED_TESTS
            try
            {
                if (tray == null)
                {
                    icon = ResidentTray.CreateIcon();
                    // Use the same native per-monitor menu as the logon worker.
                    menu = new Forms.ContextMenu();
                    menu.MenuItems.Add("Открыть", Open);
                    cancelItem = menu.MenuItems.Add("Отменить установку", Cancel);
                    menu.MenuItems.Add("-");
                    menu.MenuItems.Add("Выход", Exit);
                    tray = new Forms.NotifyIcon { Icon = icon, ContextMenu = menu };
                    tray.MouseClick += Click;
                }
                cancelItem.Visible = waiting;
                cancelItem.Text = changes ? "Отменить изменения" : "Отменить установку";
                tray.Text = waiting ? "Enchantress II • Жду закрытия игры. Пакетов — " + count :
                    installing ? "Enchantress II • Применяю изменения" : "Enchantress II • Модпак";
                tray.Visible = true;
            }
            catch
            {
                Dispose();
                throw;
            }
#endif
            Visible = true;
        }

        void Open(object sender, EventArgs e) { if (Visible) restore(); }
        void Cancel(object sender, EventArgs e) { if (Visible && waiting) cancel(); }
        void Exit(object sender, EventArgs e) { if (Visible) exit(); }

#if ISOLATED_TESTS
        internal void TestRestore() => Open(this, EventArgs.Empty);
        internal void TestCancel() => Cancel(this, EventArgs.Empty);
        internal void TestExit() => Exit(this, EventArgs.Empty);
#else
        void Click(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left) Open(sender, e);
        }
#endif

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Visible = false;
            restore = cancel = exit = null;
#if !ISOLATED_TESTS
            if (tray != null)
            {
                tray.MouseClick -= Click;
                tray.Visible = false;
                tray.ContextMenu = null;
                tray.Dispose();
            }
            menu?.Dispose();
            icon?.Dispose();
#endif
        }
    }
}
