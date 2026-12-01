using SkiaSharp;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;

namespace LammeCAD.Rendering;

/// <summary>
/// Peint un <see cref="FolioDrawing"/> (projection papier) sur un <see cref="SKCanvas"/> — PDF vectoriel, aperçu, tests raster — avec la transformation
/// d'une <see cref="PrintPage"/> et le découpage <see cref="PrintPage.FolioClip"/>. Monochrome : toute couleur non blanche devient noire.
/// Même police que <see cref="SceneRenderer"/>. Les éléments « pleins » ne sont que le remplissage (le contour est un autre élément).
/// </summary>
public sealed class DrawingPainter : IDisposable
{
    private readonly SKTypeface _face;
    private readonly bool _mono;
    private readonly Theme _theme;
    private readonly Dictionary<(uint, double, DashStyle, bool), SKPaint> _paints = new();
    private readonly Dictionary<(double, bool, bool), SKFont> _fonts = new();
    private readonly SKPaint _measure = new();
    private readonly Dictionary<EntityId, SKImage?> _images = new();
    private readonly SKPaint _imagePaint = new() { IsAntialias = true };

    public DrawingPainter(bool monochrome = false, Theme? theme = null, SKTypeface? face = null)
    {
        _mono = monochrome;
        _theme = theme ?? Theme.Light;
        _face = face ?? SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
    }

    public void Dispose()
    {
        foreach (var p in _paints.Values) p.Dispose();
        foreach (var f in _fonts.Values) f.Dispose();
        _measure.Dispose();
        foreach (var i in _images.Values) i?.Dispose();
        _images.Clear();
        _imagePaint.Dispose();
        _paints.Clear();
        _fonts.Clear();
    }

    /// <summary>Couleur sémantique d'un thème : encre, fil et texte discret suivent le thème ; les autres couleurs sont conservées.</summary>
    internal static SKColor MapColor(uint argb, Theme th) => argb switch
    {
        DrawPlacement.InkColor => th.Ink,
        DrawPlacement.WireColor => th.Wire,
        DrawPlacement.MutedColor => th.Muted,
        _ => new SKColor(argb),
    };

    private SKColor Color(uint argb)
    {
        var c = MapColor(argb, _theme);
        if (!_mono) return c;
        return c.Alpha > 0 && !(c.Red == 255 && c.Green == 255 && c.Blue == 255) ? new SKColor(0, 0, 0, c.Alpha) : c;
    }

    /// <summary>Peint les éléments en coordonnées folio (mm). <paramref name="minStroke"/> : épaisseur plancher (mm ; 0 = aucune).</summary>
    public void Paint(SKCanvas c, FolioDrawing d, double minStroke = 0) => PaintItems(c, d.Items, minStroke);

    /// <summary>Page imprimée : fond blanc non peint (laissé à l'appelant), découpage au folio visible, échelle et décalage de la page, pied de page, repères de coupe.</summary>
    public void PaintPage(SKCanvas c, FolioDrawing d, PrintPage p)
    {
        c.Save();
        var tl = PrintLayout.ToPaper(p, new Point2(p.FolioClip.X, p.FolioClip.Y));
        var br = PrintLayout.ToPaper(p, new Point2(p.FolioClip.Right, p.FolioClip.Bottom));
        c.ClipRect(new SKRect((float)tl.X, (float)tl.Y, (float)br.X, (float)br.Y));
        c.Translate((float)p.Offset.X, (float)p.Offset.Y);
        c.Scale((float)p.Scale);
        PaintItems(c, d.Items, 0);
        c.Restore();
        if (p.TileRows * p.TileColumns > 1) CropMarks(c, tl, br);
        if (p.Footer.Length > 0)
            Text(c, new DrawText("VC_FOOTER", DrawPlacement.InkColor, 0, DashStyle.Solid, new Point2(p.PaperWidth / 2, p.PaperHeight - 3.5), p.Footer, 2.5, 0, TextAnchor.BottomCenter, false));
    }

    private void CropMarks(SKCanvas c, Point2 tl, Point2 br)
    {
        var pen = Pen(DrawPlacement.InkColor, 0.15, DashStyle.Solid, 0);
        foreach (var (x, y) in new[] { (tl.X, tl.Y), (br.X, tl.Y), (tl.X, br.Y), (br.X, br.Y) })
        {
            c.DrawLine((float)(x - 3), (float)y, (float)(x + 3), (float)y, pen);
            c.DrawLine((float)x, (float)(y - 3), (float)x, (float)(y + 3), pen);
        }
    }

    internal void PaintItems(SKCanvas c, IEnumerable<DrawItem> items, double px)
    {
        foreach (var it in items)
            switch (it)
            {
                case DrawLine l:
                    c.DrawLine((float)l.A.X, (float)l.A.Y, (float)l.B.X, (float)l.B.Y, Pen(l.Color, l.Width, l.Dash, px));
                    break;
                case DrawPolyline pl: Polyline(c, pl, px); break;
                case DrawCircle ci:
                    c.DrawCircle((float)ci.Center.X, (float)ci.Center.Y, (float)ci.Radius, ci.Filled ? Brush(ci.Color) : Pen(ci.Color, ci.Width, ci.Dash, px));
                    break;
                case DrawArc a:
                    c.DrawArc(SKRect.Create((float)(a.Center.X - a.Radius), (float)(a.Center.Y - a.Radius), (float)(2 * a.Radius), (float)(2 * a.Radius)),
                        (float)a.StartDeg, (float)a.SweepDeg, false, Pen(a.Color, a.Width, a.Dash, px));
                    break;
                case DrawText t: Text(c, t); break;
                case DrawImage im: Image(c, im); break;
            }
    }

    /// <summary>Image du logo : décodée une fois par painter, ajustée dans le cadre sans déformation (centrée) ; octets illisibles = rien (jamais d'exception).</summary>
    private void Image(SKCanvas c, DrawImage im)
    {
        if (!_images.TryGetValue(im.Image.Id, out var img))
        {
            try { img = SKImage.FromEncodedData(im.Image.Data); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { img = null; }
            _images[im.Image.Id] = img;
        }
        if (img == null || im.Box.Width <= 0 || im.Box.Height <= 0) return;
        double k = Math.Min(im.Box.Width / img.Width, im.Box.Height / img.Height);
        double w = img.Width * k, h = img.Height * k;
        var dest = SKRect.Create((float)(im.Box.X + ((im.Box.Width - w) / 2)), (float)(im.Box.Y + ((im.Box.Height - h) / 2)), (float)w, (float)h);
        _imagePaint.FilterQuality = SKFilterQuality.High;
        c.DrawImage(img, dest, _imagePaint);
    }

    private void Polyline(SKCanvas c, DrawPolyline pl, double px)
    {
        var pts = pl.Points;
        if (pts.Count < 2) return;
        var paint = pl.Filled ? Brush(pl.Color) : Pen(pl.Color, pl.Width, pl.Dash, px);
        if (pl.Closed && pts.Count == 4 && IsRect(pts, out var r))
        {
            c.DrawRect(r, paint);
            return;
        }
        using var path = new SKPath();
        path.MoveTo((float)pts[0].X, (float)pts[0].Y);
        for (int k = 1; k < pts.Count; k++) path.LineTo((float)pts[k].X, (float)pts[k].Y);
        if (pl.Closed) path.Close();
        c.DrawPath(path, paint);
    }

    private static bool IsRect(ValueList<Point2> p, out SKRect r)
    {
        r = default;
        bool a = p[0].Y == p[1].Y && p[1].X == p[2].X && p[2].Y == p[3].Y && p[3].X == p[0].X;
        bool b = p[0].X == p[1].X && p[1].Y == p[2].Y && p[2].X == p[3].X && p[3].Y == p[0].Y;
        if (!a && !b) return false;
        var rc = Rect2.Bounding(new[] { p[0], p[1], p[2], p[3] });
        r = SKRect.Create((float)rc.X, (float)rc.Y, (float)rc.Width, (float)rc.Height);
        return true;
    }

    private SKPaint Pen(uint color, double width, DashStyle dash, double px)
    {
        var key = (color, Math.Max(width, px), dash, false);
        if (_paints.TryGetValue(key, out var p)) return p;
        p = new SKPaint { Color = Color(color), Style = SKPaintStyle.Stroke, StrokeWidth = (float)Math.Max(width, px), IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        double u = Math.Max(width, px * 1.5);
        p.PathEffect = dash switch
        {
            DashStyle.Dash => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(3 * u) }, 0),
            DashStyle.Dot => SKPathEffect.CreateDash(new[] { (float)u, (float)(2 * u) }, 0),
            DashStyle.DashDot => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(2 * u), (float)u, (float)(2 * u) }, 0),
            _ => null,
        };
        return _paints[key] = p;
    }

    private SKPaint Brush(uint color)
    {
        var key = (color, 0d, DashStyle.Solid, true);
        return _paints.TryGetValue(key, out var p) ? p : _paints[key] = new SKPaint { Color = Color(color), Style = SKPaintStyle.Fill, IsAntialias = true };
    }

    private void Text(SKCanvas c, DrawText t)
    {
        if (t.Text.Length == 0) return;
        bool edge = t.Layer == DrawPlacement.LayerFrame;   // le rendu écran n'applique le lissage « subpixel » qu'aux repères du cadre
        if (!_fonts.TryGetValue((t.Height, t.Bold, edge), out var font))
            _fonts[(t.Height, t.Bold, edge)] = font = new SKFont(_face, (float)t.Height) { Subpixel = true, Embolden = t.Bold, Edging = edge ? SKFontEdging.SubpixelAntialias : SKFontEdging.Antialias };
        float w = 0;
        bool right = t.Anchor is TextAnchor.TopRight or TextAnchor.MiddleRight or TextAnchor.BottomRight;
        bool center = t.Anchor is TextAnchor.TopCenter or TextAnchor.Center or TextAnchor.BottomCenter;
        if (right || center)
        {
            _measure.Typeface = font.Typeface;
            _measure.TextSize = font.Size;
            w = _measure.MeasureText(t.Text);
        }
        float dx = center ? -w / 2 : right ? -w : 0;
        float dy = t.Anchor is TextAnchor.TopLeft or TextAnchor.TopCenter or TextAnchor.TopRight ? (float)(t.Height * 0.716)
            : t.Anchor is TextAnchor.MiddleLeft or TextAnchor.Center or TextAnchor.MiddleRight ? (float)(t.Height * 0.358) : 0;
        c.Save();
        c.Translate((float)t.Position.X, (float)t.Position.Y);
        if (t.AngleDeg != 0) c.RotateDegrees((float)t.AngleDeg);
        c.DrawText(t.Text, dx, dy, font, Brush(t.Color));
        c.Restore();
    }

    // ---------- raster (tests, vignettes d'aperçu) ----------

    /// <summary>Rend un folio entier en PNG à <paramref name="pxPerMm"/> pixels par millimètre (fond blanc, thème clair).</summary>
    public static byte[] RenderPng(FolioDrawing d, double pxPerMm, bool monochrome = false)
    {
        int w = (int)Math.Ceiling(d.Width * pxPerMm), h = (int)Math.Ceiling(d.Height * pxPerMm);
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp))
        using (var painter = new DrawingPainter(monochrome))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale((float)pxPerMm);
            painter.Paint(canvas, d, 1 / pxPerMm);
        }
        return Encode(bmp);
    }

    /// <summary>Rend une page imprimée en PNG (aperçu).</summary>
    public static byte[] RenderPagePng(FolioDrawing d, PrintPage p, double pxPerMm, bool monochrome = false)
    {
        using var bmp = new SKBitmap((int)Math.Ceiling(p.PaperWidth * pxPerMm), (int)Math.Ceiling(p.PaperHeight * pxPerMm));
        using (var canvas = new SKCanvas(bmp))
        using (var painter = new DrawingPainter(monochrome))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale((float)pxPerMm);
            painter.PaintPage(canvas, d, p);
        }
        return Encode(bmp);
    }

    private static byte[] Encode(SKBitmap bmp)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
