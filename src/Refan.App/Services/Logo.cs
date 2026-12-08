using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Refan.App.Services;

/// <summary>
/// ReFan-Logo: zwei Pfeile, die kreisförmig um „Re“ laufen. Als Vektor gezeichnet,
/// daraus entstehen Fenster-Icon, Tray-Icon und die .ico-Datei der Exe.
/// </summary>
public static class Logo
{
    private static readonly Color Lime = Color.FromRgb(0xB2, 0xE8, 0x0A);
    private static readonly Color Steel = Color.FromRgb(0x8F, 0xC1, 0xDB);
    private static readonly Color Back = Color.FromRgb(0x1E, 0x2A, 0x33);

    private static DrawingImage? _image;

    /// <summary>Logo als skalierbares Bild (100 × 100 Einheiten).</summary>
    public static DrawingImage Image => _image ??= CreateImage();

    private static DrawingImage? _disc, _arrows, _letters;

    /// <summary>Einzelne Ebenen für die Startanimation; alle mit demselben 100 × 100-Rahmen, damit sie deckungsgleich sind.</summary>
    public static DrawingImage DiscLayer => _disc ??= CreateImage(DrawDisc);
    public static DrawingImage ArrowsLayer => _arrows ??= CreateImage(DrawArrows);
    public static DrawingImage LettersLayer => _letters ??= CreateImage(DrawLetters);

    private static DrawingImage CreateImage() => CreateImage(Draw);

    private static DrawingImage CreateImage(Action<DrawingContext> draw)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            // Unsichtbarer Rahmen: legt die Bildgröße unabhängig vom Inhalt auf 100 × 100 fest.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 100));
            draw(dc);
        }
        group.Freeze();
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private static void Draw(DrawingContext dc)
    {
        DrawDisc(dc);
        DrawArrows(dc);
        DrawLetters(dc);
    }

    // Hintergrundscheibe, damit das Logo auch auf heller Taskleiste lesbar ist.
    private static void DrawDisc(DrawingContext dc) =>
        dc.DrawEllipse(new SolidColorBrush(Back), null, new Point(50, 50), 50, 50);

    private static void DrawArrows(DrawingContext dc)
    {
        // Oberer Pfeil (grün): von links über oben nach rechts, Spitze zeigt nach unten.
        DrawArrow(dc, Lime, startDeg: 195, endDeg: 335);
        // Unterer Pfeil (blau): von rechts über unten nach links, Spitze zeigt nach oben.
        DrawArrow(dc, Steel, startDeg: 15, endDeg: 155);
    }

    private static void DrawLetters(DrawingContext dc)
    {
        var ft = new FormattedText("Re", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            40, Brushes.White, 1.0);
        var geo = ft.BuildGeometry(new Point(0, 0));
        var b = geo.Bounds;
        // Optisch zentrieren (nach den tatsächlichen Glyphenkonturen, nicht der Zeilenhöhe).
        dc.PushTransform(new TranslateTransform(50 - b.X - b.Width / 2, 50 - b.Y - b.Height / 2));
        dc.DrawGeometry(Brushes.White, null, geo);
        dc.Pop();
    }

    private static Point OnCircle(double deg, double r = 38)
    {
        double a = deg * Math.PI / 180;
        return new Point(50 + r * Math.Cos(a), 50 + r * Math.Sin(a));
    }

    /// <summary>Kreisbogen im Uhrzeigersinn mit Pfeilspitze am Ende.</summary>
    private static void DrawArrow(DrawingContext dc, Color color, double startDeg, double endDeg)
    {
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };

        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(OnCircle(startDeg), false, false);
            g.ArcTo(OnCircle(endDeg), new Size(38, 38), 0, endDeg - startDeg > 180, SweepDirection.Clockwise, true, true);
        }
        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);

        // Spitze: Tangente in Laufrichtung (im Uhrzeigersinn) und radiale Normale.
        double a = endDeg * Math.PI / 180;
        var tangent = new Vector(-Math.Sin(a), Math.Cos(a));
        var normal = new Vector(Math.Cos(a), Math.Sin(a));
        var end = OnCircle(endDeg);
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(end + tangent * 13, true, true);
            g.LineTo(end + normal * 10 - tangent * 1, true, true);
            g.LineTo(end - normal * 10 - tangent * 1, true, true);
        }
        head.Freeze();
        dc.DrawGeometry(brush, null, head);
    }

    /// <summary>Logo als Bitmap in Pixelgröße.</summary>
    public static BitmapSource Render(int px)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 100.0, px / 100.0));
            Draw(dc);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Mehrgrößen-.ico mit PNG-Einträgen (Windows Vista+).</summary>
    public static byte[] BuildIco(params int[] sizes)
    {
        var pngs = sizes.Select(s =>
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Render(s)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }).ToArray();

        using var outStream = new MemoryStream();
        using var w = new BinaryWriter(outStream);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        w.Flush();
        return outStream.ToArray();
    }

    /// <summary>Tray-taugliches Icon (GDI) in der gewünschten Größe.</summary>
    public static System.Drawing.Icon CreateTrayIcon(int px)
    {
        var src = Render(px);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        ms.Position = 0;
        using var bmp = new System.Drawing.Bitmap(ms);
        IntPtr h = bmp.GetHicon();
        var icon = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(h).Clone();
        NativeMethods.DestroyIcon(h);
        return icon;
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);
    }
}
