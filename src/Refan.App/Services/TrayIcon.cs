using Forms = System.Windows.Forms;

namespace Refan.App.Services;

/// <summary>Tray-Icon: Linksklick öffnet das Flyout, Rechtsklick das Menü mit Profilen.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _drawn;
    private readonly Forms.ContextMenuStrip _menu = new();

    /// <param name="profiles">Liefert beim Öffnen des Menüs die Profile (Name, aktiv, aktivieren).</param>
    public TrayIcon(Action open, Action exit, Action toggleFlyout,
        Func<IEnumerable<(string Name, bool Active, Action Activate)>> profiles)
    {
        _drawn = Logo.CreateTrayIcon(Math.Max(16, Forms.SystemInformation.SmallIconSize.Width));
        _menu.Opening += (_, _) =>
        {
            _menu.Items.Clear();
            foreach (var (name, active, activate) in profiles())
                _menu.Items.Add(new Forms.ToolStripMenuItem(name, null, (_, _) => activate()) { Checked = active });
            if (_menu.Items.Count > 0) _menu.Items.Add(new Forms.ToolStripSeparator());
            _menu.Items.Add("Hauptfenster öffnen", null, (_, _) => open());
            _menu.Items.Add("Beenden", null, (_, _) => exit());
        };
        _menu.Items.Add("…"); // Platzhalter, sonst öffnet WinForms ein leeres Menü nicht

        _icon = new Forms.NotifyIcon
        {
            Icon = _drawn,
            Text = "ReFan",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) toggleFlyout();
        };
    }

    private Action? _balloonClick;

    /// <summary>Windows-Benachrichtigung am Tray-Icon; Klick darauf ruft <paramref name="onClick"/> auf.</summary>
    public void ShowBalloon(string title, string text, Action? onClick = null)
    {
        if (_balloonClick is null) _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
        _balloonClick = onClick ?? (() => { });
        _icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.Info);
    }

    public string Text
    {
        set => _icon.Text = value.Length > 63 ? value[..63] : value;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _drawn.Dispose();
    }
}
