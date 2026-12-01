using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Printing;
using DashStyle = LammeCAD.Domain.Entities.DashStyle;

namespace LammeCAD.UI.Printing;

/// <summary>
/// Images décodées pour une impression (une instance par paginateur) : chaque <see cref="ImageAsset"/> n'est décodée qu'une fois (clé = identifiant,
/// octets vérifiés par référence : une image remplacée sous le même identifiant est redécodée). Illisible = nul, mémorisé aussi.
/// </summary>
public sealed class WpfImageCache
{
    private readonly Dictionary<EntityId, (byte[] Data, System.Windows.Media.Imaging.BitmapSource? Bitmap)> _byId = new();

    /// <summary>Nombre de décodages effectués (diagnostic/tests).</summary>
    public int Decoded { get; private set; }

    public System.Windows.Media.Imaging.BitmapSource? Get(ImageAsset image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_byId.TryGetValue(image.Id, out var hit) && ReferenceEquals(hit.Data, image.Data)) return hit.Bitmap;
        Decoded++;
        var bmp = Decode(image.Data);
        _byId[image.Id] = (image.Data, bmp);
        return bmp;
    }

    /// <summary>Décode des octets d'image (déjà contrôlés par <see cref="ImageFormats"/>) ; illisible = nul.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Decode(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit();
            b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            b.StreamSource = ms;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or IOException or FileFormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// Peint un <see cref="FolioDrawing"/> sur un <see cref="DrawingContext"/> WPF en <b>vectoriel</b> (aucune trame) : même projection papier que le PDF
/// et le DXF. Unité de page WPF = 1/96 pouce ; le dessin est en mm. Monochrome : toute couleur non blanche devient noire.
/// </summary>
public static class WpfDrawingPainter
{
    public const double DipPerMm = 96.0 / 25.4;
    private static readonly Typeface Face = new("Arial");

    private static Color Map(uint argb, bool mono)
    {
        uint c = argb switch
        {
            DrawPlacement.InkColor => 0xFF000000u,
            DrawPlacement.WireColor => 0xFF1F2FBFu,
            DrawPlacement.MutedColor => 0xFF666666u,
            _ => argb,
        };
        byte a = (byte)(c >> 24), r = (byte)(c >> 16), g = (byte)(c >> 8), b = (byte)c;
        if (mono && !(r == 255 && g == 255 && b == 255)) { r = g = b = 0; }
        return Color.FromArgb(a, r, g, b);
    }

    private static Pen MakePen(DrawItem it, bool mono)
    {
        var pen = new Pen(new SolidColorBrush(Map(it.Color, mono)), Math.Max(it.Width, 0.05)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        double u = Math.Max(it.Width, 0.25);
        var dashes = it.Dash switch
        {
            DashStyle.Dash => new DoubleCollection { 6, 3 },
            DashStyle.Dot => new DoubleCollection { 1, 2 },
            DashStyle.DashDot => new DoubleCollection { 6, 2, 1, 2 },
            _ => null,
        };
        if (dashes != null) pen.DashStyle = new System.Windows.Media.DashStyle(dashes, 0);
        _ = u;
        pen.Freeze();
        return pen;
    }

    /// <summary>Peint tous les éléments en coordonnées folio (mm) : le contexte doit déjà porter la transformation mm → page.</summary>
    /// <remarks><paramref name="images"/> : cache partagé par les pages d'une impression (nul : chaque image est décodée à chaque appel).</remarks>
    public static void Paint(DrawingContext dc, FolioDrawing d, bool monochrome = false, WpfImageCache? images = null)
    {
        foreach (var it in d.Items)
            switch (it)
            {
                case DrawLine l: dc.DrawLine(MakePen(l, monochrome), new Point(l.A.X, l.A.Y), new Point(l.B.X, l.B.Y)); break;
                case DrawPolyline p when p.Points.Count >= 2:
                    {
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(p.Points[0].X, p.Points[0].Y), p.Filled, p.Closed);
                            for (int i = 1; i < p.Points.Count; i++) ctx.LineTo(new Point(p.Points[i].X, p.Points[i].Y), !p.Filled, true);
                        }
                        g.Freeze();
                        dc.DrawGeometry(p.Filled ? new SolidColorBrush(Map(p.Color, monochrome)) : null, p.Filled ? null : MakePen(p, monochrome), g);
                        break;
                    }
                case DrawCircle c:
                    dc.DrawEllipse(c.Filled ? new SolidColorBrush(Map(c.Color, monochrome)) : null, c.Filled ? null : MakePen(c, monochrome), new Point(c.Center.X, c.Center.Y), c.Radius, c.Radius);
                    break;
                case DrawArc a:
                    {
                        double s = a.StartDeg * Math.PI / 180, e = (a.StartDeg + a.SweepDeg) * Math.PI / 180;
                        var p0 = new Point(a.Center.X + (a.Radius * Math.Cos(s)), a.Center.Y + (a.Radius * Math.Sin(s)));
                        var p1 = new Point(a.Center.X + (a.Radius * Math.Cos(e)), a.Center.Y + (a.Radius * Math.Sin(e)));
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(p0, false, false);
                            ctx.ArcTo(p1, new Size(a.Radius, a.Radius), 0, Math.Abs(a.SweepDeg) > 180, a.SweepDeg > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, true);
                        }
                        g.Freeze();
                        dc.DrawGeometry(null, MakePen(a, monochrome), g);
                        break;
                    }
                case DrawText t when t.Text.Length > 0: Text(dc, t, monochrome); break;
                case LammeCAD.Domain.Drawing.DrawImage im: Image(dc, im, images); break;
            }
    }

    /// <summary>Logo : décodé depuis les octets du projet (déjà contrôlés), ajusté sans déformation dans le cadre ; illisible = rien.</summary>
    private static void Image(DrawingContext dc, LammeCAD.Domain.Drawing.DrawImage im, WpfImageCache? images)
    {
        var bmp = images != null ? images.Get(im.Image) : WpfImageCache.Decode(im.Image.Data);
        if (bmp == null) return;
        if (im.Box.Width <= 0 || im.Box.Height <= 0 || bmp.PixelWidth == 0 || bmp.PixelHeight == 0) return;
        double k = Math.Min(im.Box.Width / bmp.PixelWidth, im.Box.Height / bmp.PixelHeight);
        double w = bmp.PixelWidth * k, h = bmp.PixelHeight * k;
        dc.DrawImage(bmp, new Rect(im.Box.X + ((im.Box.Width - w) / 2), im.Box.Y + ((im.Box.Height - h) / 2), w, h));
    }

    private static void Text(DrawingContext dc, DrawText t, bool mono)
    {
        var ft = new FormattedText(t.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            t.Bold ? new Typeface(Face.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : Face, t.Height, new SolidColorBrush(Map(t.Color, mono)), 1.0);
        double w = ft.WidthIncludingTrailingWhitespace;
        double dx = t.Anchor is TextAnchor.TopCenter or TextAnchor.Center or TextAnchor.BottomCenter ? -w / 2 : t.Anchor is TextAnchor.TopRight or TextAnchor.MiddleRight or TextAnchor.BottomRight ? -w : 0;
        double baseline = ft.Baseline;
        dc.PushTransform(new TranslateTransform(t.Position.X, t.Position.Y));
        if (t.AngleDeg != 0) dc.PushTransform(new RotateTransform(t.AngleDeg));
        dc.DrawText(ft, new Point(dx, -baseline));
        if (t.AngleDeg != 0) dc.Pop();
        dc.Pop();
    }

    /// <summary>Page imprimée : fond blanc, découpage au folio visible, échelle et décalage de la page, pied de page. Taille de la page en unités WPF (1/96 pouce).</summary>
    public static void PaintPage(DrawingContext dc, FolioDrawing d, PrintPage p, bool monochrome, WpfImageCache? images = null)
    {
        dc.PushTransform(new ScaleTransform(DipPerMm, DipPerMm));
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, p.PaperWidth, p.PaperHeight));
        dc.PushClip(new RectangleGeometry(new Rect(p.Offset.X + (p.FolioClip.X * p.Scale), p.Offset.Y + (p.FolioClip.Y * p.Scale), p.FolioClip.Width * p.Scale, p.FolioClip.Height * p.Scale)));
        dc.PushTransform(new TranslateTransform(p.Offset.X, p.Offset.Y));
        dc.PushTransform(new ScaleTransform(p.Scale, p.Scale));
        Paint(dc, d, monochrome, images);
        dc.Pop(); dc.Pop(); dc.Pop();
        if (p.Footer.Length > 0)
            Text(dc, new DrawText("VC_FOOTER", DrawPlacement.InkColor, 0, DashStyle.Solid, new LammeCAD.Domain.Geometry.Point2(p.PaperWidth / 2, p.PaperHeight - 3.5), p.Footer, 2.5, 0, TextAnchor.BottomCenter, false), monochrome);
        dc.Pop();
    }
}
