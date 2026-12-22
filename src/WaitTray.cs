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
        bool busy, disposed;
        internal bool Visible { get; private set; }

#if !ISOLATED_TESTS
        Icon icon;
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip menu;
        Forms.ToolStripMenuItem openItem, cancelItem, exitItem;
#endif

        internal WaitTray(Action restore, Action cancel, Action exit)
        {
            this.restore = restore ?? throw new ArgumentNullException(nameof(restore));
            this.cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
            this.exit = exit ?? throw new ArgumentNullException(nameof(exit));
        }

        internal void Show(int count, bool installing, bool changes = false)
        {
            if (disposed) throw new ObjectDisposedException(nameof(WaitTray));
            busy = installing;
#if !ISOLATED_TESTS
            try
            {
                if (tray == null)
                {
                    icon = Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath)
                        ?? throw new InvalidOperationException("Не удалось получить значок установщика.");
                    menu = new Forms.ContextMenuStrip();
                    openItem = new Forms.ToolStripMenuItem("Открыть", null, Open);
                    cancelItem = new Forms.ToolStripMenuItem("Отменить установку", null, Cancel);
                    exitItem = new Forms.ToolStripMenuItem("Выход", null, Exit);
                    menu.Items.AddRange(new Forms.ToolStripItem[] { openItem, cancelItem, exitItem });
                    tray = new Forms.NotifyIcon { Icon = icon, ContextMenuStrip = menu };
                    tray.MouseDoubleClick += DoubleClick;
                }
                cancelItem.Enabled = exitItem.Enabled = !busy;
                cancelItem.Text = changes ? "Отменить изменения" : "Отменить установку";
                tray.Text = "Enchantress II • " + (busy ? changes ? "Применяю изменения" : "Установка" : "Жду закрытия игры") + ". Пакетов — " + count;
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
        void Cancel(object sender, EventArgs e) { if (Visible && !busy) cancel(); }
        void Exit(object sender, EventArgs e) { if (Visible && !busy) exit(); }

#if ISOLATED_TESTS
        internal void TestRestore() => Open(this, EventArgs.Empty);
        internal void TestCancel() => Cancel(this, EventArgs.Empty);
        internal void TestExit() => Exit(this, EventArgs.Empty);
#else
        void DoubleClick(object sender, Forms.MouseEventArgs e)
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
                tray.MouseDoubleClick -= DoubleClick;
                tray.Visible = false;
                tray.ContextMenuStrip = null;
                tray.Dispose();
            }
            if (openItem != null) openItem.Click -= Open;
            if (cancelItem != null) cancelItem.Click -= Cancel;
            if (exitItem != null) exitItem.Click -= Exit;
            menu?.Dispose();
            icon?.Dispose();
#endif
        }
    }
}
