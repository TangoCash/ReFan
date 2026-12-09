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
            Text = "", // kein Windows-Tooltip: ReFan zeigt einen eigenen (siehe HoverStarted)
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) toggleFlyout();
        };

        _icon.MouseMove += (_, _) =>
        {
            _lastPos = Forms.Cursor.Position;
            _lastMove = DateTime.UtcNow;
            if (!_hovering && !_hoverTimer.Enabled)
            {
                _hoverSince = _lastMove;
                _hoverTimer.Start();
            }
        };
        // Klick: Tooltip weg, bis die Maus das Icon einmal verlassen hat.
        _icon.MouseDown += (_, _) =>
        {
            _suppressed = true;
            EndHover();
        };
        _hoverTimer.Tick += (_, _) => OnHoverTick();
    }

    // NotifyIcon kennt kein MouseLeave: Die Maus gilt als weg, wenn sie sich bewegt hat,
    // ohne dass das Icon noch MouseMove meldet.
    private readonly Forms.Timer _hoverTimer = new() { Interval = 100 };
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(400);
    private System.Drawing.Point _lastPos;
    private DateTime _lastMove, _hoverSince;
    private bool _hovering, _suppressed;

    /// <summary>Maus ruht kurz auf dem Icon; Argument: Mausposition in physischen Pixeln.</summary>
    public event Action<System.Drawing.Point>? HoverStarted;
    /// <summary>Maus hat das Icon verlassen oder es wurde geklickt.</summary>
    public event Action? HoverEnded;

    private void OnHoverTick()
    {
        var pos = Forms.Cursor.Position;
        bool left = pos != _lastPos && (DateTime.UtcNow - _lastMove).TotalMilliseconds > 250;
        if (left)
        {
            _suppressed = false;
            _hoverTimer.Stop();
            EndHover();
            return;
        }
        if (!_hovering && !_suppressed && DateTime.UtcNow - _hoverSince >= HoverDelay)
        {
            _hovering = true;
            HoverStarted?.Invoke(pos);
        }
    }

    private void EndHover()
    {
        if (!_hovering) return;
        _hovering = false;
        HoverEnded?.Invoke();
    }

    private Action? _balloonClick;

    /// <summary>Windows-Benachrichtigung am Tray-Icon; Klick darauf ruft <paramref name="onClick"/> auf.</summary>
    public void ShowBalloon(string title, string text, Action? onClick = null, bool warning = false)
    {
        if (_balloonClick is null) _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
        _balloonClick = onClick ?? (() => { });
        _icon.ShowBalloonTip(8000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _hoverTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _drawn.Dispose();
    }
}
