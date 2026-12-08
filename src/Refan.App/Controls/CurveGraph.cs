using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Refan.Core.Curves;

namespace Refan.App.Controls;

/// <summary>
/// Zeichnet eine Temperaturkurve. Im Editiermodus lassen sich Punkte ziehen,
/// per Doppelklick hinzufügen und per Rechtsklick entfernen.
/// </summary>
public sealed class CurveGraph : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<CurvePoint>), typeof(CurveGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((CurveGraph)d).LoadPoints()));

    public static readonly DependencyProperty CurrentTemperatureProperty = DependencyProperty.Register(
        nameof(CurrentTemperature), typeof(float?), typeof(CurveGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsEditableProperty = DependencyProperty.Register(
        nameof(IsEditable), typeof(bool), typeof(CurveGraph),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinTemperatureProperty = DependencyProperty.Register(
        nameof(MinTemperature), typeof(double), typeof(CurveGraph),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxTemperatureProperty = DependencyProperty.Register(
        nameof(MaxTemperature), typeof(double), typeof(CurveGraph),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<CurvePoint>? Points { get => (IReadOnlyList<CurvePoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public float? CurrentTemperature { get => (float?)GetValue(CurrentTemperatureProperty); set => SetValue(CurrentTemperatureProperty, value); }
    public bool IsEditable { get => (bool)GetValue(IsEditableProperty); set => SetValue(IsEditableProperty, value); }
    public double MinTemperature { get => (double)GetValue(MinTemperatureProperty); set => SetValue(MinTemperatureProperty, value); }
    public double MaxTemperature { get => (double)GetValue(MaxTemperatureProperty); set => SetValue(MaxTemperatureProperty, value); }

    private static readonly Brush Accent = Freeze(new SolidColorBrush(Color.FromRgb(0xB2, 0xE8, 0x0A)));
    private static readonly Brush LineBrush = Accent;
    private static readonly Brush PointBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF7)));
    private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Fill = Freeze(new LinearGradientBrush(
        Color.FromArgb(0x48, 0xB2, 0xE8, 0x0A), Color.FromArgb(0x00, 0xB2, 0xE8, 0x0A), 90));
    private static readonly Pen LinePen = Freeze(new Pen(Accent, 2.5) { LineJoin = PenLineJoin.Round });
    private static readonly Pen GridPen = Freeze(new Pen(GridBrush, 1));
    private static readonly Pen TempPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x8F, 0xC1, 0xDB)), 1) { DashStyle = DashStyles.Dash });
    private static readonly Typeface Font = new("Segoe UI");

    private List<CurvePoint> _pts = [];
    private int _drag = -1, _hover = -1;
    private bool _pushing;

    public CurveGraph()
    {
        ClipToBounds = true;
        Focusable = false;
    }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private void LoadPoints()
    {
        if (_pushing) return;
        _pts = Points is null ? [] : [.. Points.OrderBy(p => p.Temperature)];
    }

    private Rect Plot => IsEditable
        ? new Rect(44, 12, Math.Max(1, ActualWidth - 58), Math.Max(1, ActualHeight - 40))
        : new Rect(0, 0, ActualWidth, ActualHeight);

    private double X(double t) => Plot.Left + (t - MinTemperature) / (MaxTemperature - MinTemperature) * Plot.Width;
    private double Y(double p) => Plot.Top + (1 - p / 100.0) * Plot.Height;
    private double T(double x) => MinTemperature + (x - Plot.Left) / Plot.Width * (MaxTemperature - MinTemperature);
    private double P(double y) => (1 - (y - Plot.Top) / Plot.Height) * 100;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (ActualWidth < 2 || ActualHeight < 2) return;
        var plot = Plot;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (!IsEditable)
        {
            for (int t = (int)Math.Ceiling(MinTemperature / 20) * 20; t <= MaxTemperature; t += 20)
                dc.DrawLine(GridPen, new Point(X(t), plot.Top), new Point(X(t), plot.Bottom));
            for (int p = 25; p < 100; p += 25)
                dc.DrawLine(GridPen, new Point(plot.Left, Y(p)), new Point(plot.Right, Y(p)));
        }
        else
        {
            for (int t = (int)Math.Ceiling(MinTemperature / 10) * 10; t <= MaxTemperature; t += 10)
            {
                dc.DrawLine(GridPen, new Point(X(t), plot.Top), new Point(X(t), plot.Bottom));
                DrawText(dc, $"{t}°", new Point(X(t), plot.Bottom + 4), dpi, center: true);
            }
            for (int p = 0; p <= 100; p += 20)
            {
                dc.DrawLine(GridPen, new Point(plot.Left, Y(p)), new Point(plot.Right, Y(p)));
                DrawText(dc, $"{p} %", new Point(plot.Left - 6, Y(p) - 8), dpi, right: true);
            }
        }

        if (_pts.Count == 0) return;

        // Linie inkl. Fortsetzung bis zu den Rändern.
        var line = new List<Point> { new(X(MinTemperature), Y(_pts[0].Percent)) };
        line.AddRange(_pts.Select(p => new Point(X(p.Temperature), Y(p.Percent))));
        line.Add(new Point(X(MaxTemperature), Y(_pts[^1].Percent)));

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(line[0].X, plot.Bottom), true, true);
            g.PolyLineTo(line, true, true);
            g.LineTo(new Point(line[^1].X, plot.Bottom), true, true);
        }
        area.Freeze();
        dc.DrawGeometry(Fill, null, area);

        var stroke = new StreamGeometry();
        using (var g = stroke.Open())
        {
            g.BeginFigure(line[0], false, false);
            g.PolyLineTo(line.Skip(1).ToList(), true, true);
        }
        stroke.Freeze();
        dc.DrawGeometry(null, LinePen, stroke);

        if (CurrentTemperature is { } temp)
        {
            double tc = Math.Clamp(temp, MinTemperature, MaxTemperature);
            float pc = GraphCurve.Interpolate(_pts, (float)tc);
            if (IsEditable)
            {
                dc.DrawLine(TempPen, new Point(X(tc), plot.Top), new Point(X(tc), plot.Bottom));
                DrawText(dc, $"{temp:0.#} °C → {pc:0} %", new Point(X(tc) + 6, plot.Top + 2), dpi, accent: true);
            }
            dc.DrawEllipse(PointBrush, new Pen(Accent, 3), new Point(X(tc), Y(pc)), 5.5, 5.5);
        }

        if (IsEditable)
        {
            for (int i = 0; i < _pts.Count; i++)
            {
                var c = new Point(X(_pts[i].Temperature), Y(_pts[i].Percent));
                bool active = i == _drag || i == _hover;
                dc.DrawEllipse(active ? Accent : PointBrush, new Pen(new SolidColorBrush(Color.FromRgb(0x18, 0x19, 0x1C)), 2), c, active ? 8 : 6, active ? 8 : 6);
                if (active)
                {
                    string label = $"{_pts[i].Temperature:0} °C · {_pts[i].Percent:0} %";
                    var at = new Point(Math.Min(c.X + 10, plot.Right - 90), Math.Max(c.Y - 26, plot.Top));
                    DrawText(dc, label, at, dpi, accent: true);
                }
            }
        }
    }

    private void DrawText(DrawingContext dc, string text, Point at, double dpi, bool center = false, bool right = false, bool accent = false)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 12,
            accent ? Accent : LabelBrush, dpi);
        double x = center ? at.X - ft.Width / 2 : right ? at.X - ft.Width : at.X;
        dc.DrawText(ft, new Point(x, at.Y));
    }

    private int HitTest(Point pos)
    {
        for (int i = 0; i < _pts.Count; i++)
        {
            var c = new Point(X(_pts[i].Temperature), Y(_pts[i].Percent));
            if ((c - pos).Length <= 10) return i;
        }
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEditable) return;
        var pos = e.GetPosition(this);
        int hit = HitTest(pos);
        if (hit >= 0)
        {
            _drag = hit;
            CaptureMouse();
        }
        else if (e.ClickCount == 2 && Plot.Contains(pos))
        {
            var p = Snap(T(pos.X), P(pos.Y));
            if (_pts.Any(q => Math.Abs(q.Temperature - p.Temperature) < 1)) return;
            _pts.Add(p);
            _pts.Sort((a, b) => a.Temperature.CompareTo(b.Temperature));
            Push();
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsEditable) return;
        var pos = e.GetPosition(this);
        if (_drag >= 0 && e.LeftButton == MouseButtonState.Pressed)
        {
            var p = Snap(T(pos.X), P(pos.Y));
            // Reihenfolge der Punkte beibehalten.
            float lo = _drag > 0 ? _pts[_drag - 1].Temperature + 1 : (float)MinTemperature;
            float hi = _drag < _pts.Count - 1 ? _pts[_drag + 1].Temperature - 1 : (float)MaxTemperature;
            _pts[_drag] = p with { Temperature = Math.Clamp(p.Temperature, lo, hi) };
            Push();
        }
        else
        {
            int h = HitTest(pos);
            if (h != _hover) { _hover = h; InvalidateVisual(); }
            Cursor = h >= 0 ? Cursors.SizeAll : Cursors.Cross;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag < 0) return;
        _drag = -1;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (!IsEditable) return;
        int hit = HitTest(e.GetPosition(this));
        if (hit >= 0 && _pts.Count > 2)
        {
            _pts.RemoveAt(hit);
            _hover = -1;
            Push();
        }
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover >= 0) { _hover = -1; InvalidateVisual(); }
    }

    private CurvePoint Snap(double t, double p) => new(
        (float)Math.Round(Math.Clamp(t, MinTemperature, MaxTemperature)),
        (float)Math.Round(Math.Clamp(p, 0, 100)));

    private void Push()
    {
        _pushing = true;
        SetCurrentValue(PointsProperty, _pts.ToArray());
        _pushing = false;
        InvalidateVisual();
    }
}
