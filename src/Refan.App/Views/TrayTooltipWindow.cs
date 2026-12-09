using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Refan.App.ViewModels;

namespace Refan.App.Views;

/// <summary>
/// Eigener Tooltip fürs Tray-Icon (der von Windows kann keine Spalten und nur 127 Zeichen):
/// Bezeichnungen links, Werte rechtsbündig. Durchklickbar, ohne Fokus, ohne Taskleisteneintrag.
/// </summary>
public sealed class TrayTooltipWindow : Window
{
    private readonly StackPanel _body = new();

    public TrayTooltipWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000; // erst nach dem Messen an die richtige Stelle
        Top = -10000;
        Title = "ReFan";
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        Content = new Border
        {
            Margin = new Thickness(10), // Platz für den Schatten
            Padding = new Thickness(14, 10, 14, 12),
            CornerRadius = new CornerRadius(10),
            Background = Brush("PopupBg"),
            BorderBrush = Brush("CardBorder"),
            BorderThickness = new Thickness(1),
            MinWidth = 230,
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.5 },
            Child = _body,
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        };
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    public void Update(TrayInfo info)
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = info.Header, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Brush("Fg") });

        if (info.Temperatures.Count > 0)
        {
            _body.Children.Add(Caption("Temperaturen"));
            _body.Children.Add(Table(info.Temperatures.Select(t => new[] { t.Name, t.Value })));
        }
        if (info.Fans.Count > 0)
        {
            _body.Children.Add(Caption("Lüfter"));
            _body.Children.Add(Table(info.Fans.Select(f => new[] { f.Name, f.Percent, f.Rpm })));
        }
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Brush("FgDim"),
        Margin = new Thickness(0, 10, 0, 3),
    };

    /// <summary>Erste Spalte links (dezent), alle weiteren rechtsbündig.</summary>
    private static Grid Table(IEnumerable<string[]> rows)
    {
        var grid = new Grid();
        var list = rows.ToList();
        int cols = list.Count == 0 ? 1 : list.Max(r => r.Length);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int c = 1; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        for (int r = 0; r < list.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < list[r].Length; c++)
            {
                var cell = new TextBlock
                {
                    Text = list[r][c],
                    Margin = new Thickness(c == 0 ? 0 : 18, 1, 0, 1),
                    HorizontalAlignment = c == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    Foreground = c == 0 ? Brush("FgDim") : c == 1 ? Brush("Fg") : Brush("FgDim"),
                    FontWeight = c == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return grid;
    }

    /// <summary>
    /// Zeigt den Tooltip neben dem Mauszeiger (physische Pixel), innerhalb des Arbeitsbereichs,
    /// bei einer Taskleiste unten also darüber.
    /// </summary>
    public void ShowNear(System.Drawing.Point cursor, System.Drawing.Rectangle workArea)
    {
        if (!IsVisible) Show();
        UpdateLayout();
        var hwnd = new WindowInteropHelper(this).Handle;
        GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;

        int x = Math.Clamp(cursor.X - w / 2, workArea.Left, Math.Max(workArea.Left, workArea.Right - w));
        int y;
        if (cursor.Y >= workArea.Bottom) y = workArea.Bottom - h;          // Taskleiste unten
        else if (cursor.Y < workArea.Top) y = workArea.Top;                 // Taskleiste oben
        else y = Math.Clamp(cursor.Y - h - 12, workArea.Top, workArea.Bottom - h); // Überlaufbereich
        if (cursor.X >= workArea.Right) x = workArea.Right - w;             // Taskleiste rechts
        else if (cursor.X < workArea.Left) x = workArea.Left;               // Taskleiste links

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
