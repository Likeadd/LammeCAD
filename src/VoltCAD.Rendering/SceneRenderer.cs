using SkiaSharp;
using VoltCAD.Application;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Scene;
using VoltCAD.Application.Tools;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Rendering;

/// <summary>Palette de rendu (thème clair ou sombre).</summary>
public sealed record Theme(SKColor Background, SKColor Paper, SKColor Ink, SKColor Wire, SKColor Grid, SKColor Accent, SKColor Pin, SKColor Muted)
{
    public static Theme Light { get; } = new(new SKColor(0xE6, 0xE6, 0xE6), SKColors.White, SKColors.Black, new SKColor(0x1F, 0x2F, 0xBF), new SKColor(0x9A, 0xA6, 0xB2), new SKColor(0x00, 0x78, 0xD7), new SKColor(0xE6, 0x1E, 0x1E), new SKColor(0x66, 0x66, 0x66));
    public static Theme Dark { get; } = new(new SKColor(0x1A, 0x1A, 0x1A), new SKColor(0x0B, 0x0B, 0x0B), new SKColor(0x3C, 0xC8, 0xFF), new SKColor(0x5A, 0x86, 0xFF), new SKColor(0x33, 0x44, 0x66), new SKColor(0xFF, 0xB0, 0x00), new SKColor(0xFF, 0x52, 0x52), new SKColor(0x99, 0x99, 0x99));
}

public sealed class RenderOptions
{
    public Theme Theme { get; set; } = Theme.Light;
    public bool ShowGrid { get; set; } = true;
    public bool ShowPinLabels { get; set; } = true;
    public bool ShowTags { get; set; } = true;
}

/// <summary>
/// Rendu SkiaSharp d'un folio. Sans dépendance WPF : alimenté par une <see cref="SKCanvas"/> (écran) ou un bitmap raster (tests, export).
/// </summary>
public sealed class SceneRenderer
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;
    private readonly SKTypeface _face = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;

    public SceneRenderer(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    public void Render(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options = null,
        Selection? selection = null, Tool? tool = null)
    {
        options ??= new RenderOptions();
        var th = options.Theme;
        var folio = _doc.Get<Folio>(folioId);
        canvas.Clear(th.Background);
        if (folio == null) return;

        canvas.Save();
        var mat = cam.Matrix;
        canvas.Concat(ref mat);
        double px = 1 / cam.Zoom;                        // 1 pixel en mm
        var view = cam.VisibleWorld(widthPx, heightPx);

        DrawPaper(canvas, folio, th, px);
        if (options.ShowGrid) DrawGrid(canvas, folio, th, cam, view);
        DrawFrame(canvas, folio, th, px);

        var visible = _index.Query(folioId, view.Inflate(2))
            .Select(id => _doc.Get(id)).OfType<FolioEntity>().OrderBy(e => e.ZOrder).ToList();
        foreach (var e in visible) DrawEntity(canvas, e, th, px, cam, options, null);

        DrawTitleBlock(canvas, folio, th, px);

        if (selection != null)
            foreach (var id in selection.Ids)
                if (_doc.Get(id) is FolioEntity e && e.FolioId == folioId) DrawSelection(canvas, e, th, px);

        if (tool != null) DrawTool(canvas, tool, th, px, options);
        canvas.Restore();
    }

    // ---------- feuille ----------

    private static SKPaint Fill(SKColor c) => new() { Color = c, Style = SKPaintStyle.Fill, IsAntialias = true };

    private static SKPaint Stroke(SKColor c, double w, double px, bool dashed = false)
    {
        var p = new SKPaint { Color = c, Style = SKPaintStyle.Stroke, StrokeWidth = (float)Math.Max(w, px), IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        if (dashed) p.PathEffect = SKPathEffect.CreateDash(new[] { (float)(4 * px), (float)(3 * px) }, 0);
        return p;
    }

    private void DrawPaper(SKCanvas c, Folio f, Theme th, double px)
    {
        using var shadow = Fill(new SKColor(0, 0, 0, 40));
        c.DrawRect(SKRect.Create(1.5f, 1.5f, (float)f.Width, (float)f.Height), shadow);
        using var paper = Fill(th.Paper);
        c.DrawRect(SKRect.Create(0, 0, (float)f.Width, (float)f.Height), paper);
    }

    private static void DrawGrid(SKCanvas c, Folio f, Theme th, Camera cam, Rect2 view)
    {
        double step = f.GridSpacing;
        if (step <= 0) return;
        while (step * cam.Zoom < 7) step *= 2;          // pas minimal de 7 px à l'écran
        using var p = Stroke(th.Grid, 0.25 / Math.Max(cam.Zoom, 1) + (1.0 / cam.Zoom), 1.0 / cam.Zoom);
        p.StrokeCap = SKStrokeCap.Round;
        double x0 = Math.Max(Math.Ceiling(Math.Max(view.X, 5) / step) * step, step), x1 = Math.Min(view.Right, f.Width - 5);
        double y0 = Math.Max(Math.Ceiling(Math.Max(view.Y, 5) / step) * step, step), y1 = Math.Min(view.Bottom, f.Height - 5);
        var pts = new List<SKPoint>();
        for (double x = x0; x <= x1; x += step)
            for (double y = y0; y <= y1; y += step) pts.Add(new SKPoint((float)x, (float)y));
        if (pts.Count > 0 && pts.Count < 200_000) c.DrawPoints(SKPointMode.Points, pts.ToArray(), p);
    }

    /// <summary>Cadre avec repères de colonnes (1…N) et de lignes (A…).</summary>
    private void DrawFrame(SKCanvas c, Folio f, Theme th, double px)
    {
        double m = 10, inner = 15;
        using var p = Stroke(th.Ink, 0.35, px);
        using var txt = Fill(th.Ink);
        using var font = new SKFont(_face, 2.6f) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        c.DrawRect(SKRect.Create((float)m, (float)m, (float)(f.Width - (2 * m)), (float)(f.Height - (2 * m))), p);
        c.DrawRect(SKRect.Create((float)inner, (float)inner, (float)(f.Width - (2 * inner)), (float)(f.Height - (2 * inner))), p);
        int cols = Math.Max(1, f.Columns), rows = Math.Max(1, f.Rows);
        double cw = (f.Width - (2 * inner)) / cols, rh = (f.Height - (2 * inner)) / rows;
        for (int i = 0; i < cols; i++)
        {
            double x = inner + (i * cw);
            if (i > 0) { c.DrawLine((float)x, (float)m, (float)x, (float)inner, p); c.DrawLine((float)x, (float)(f.Height - inner), (float)x, (float)(f.Height - m), p); }
            Txt(c, (i + 1).ToString(), (float)(x + (cw / 2)), (float)(inner - 2), SKTextAlign.Center, font, txt);
        }
        for (int j = 0; j < rows; j++)
        {
            double y = inner + (j * rh);
            if (j > 0) { c.DrawLine((float)m, (float)y, (float)inner, (float)y, p); c.DrawLine((float)(f.Width - inner), (float)y, (float)(f.Width - m), (float)y, p); }
            Txt(c, ((char)('A' + (j % 26))).ToString(), (float)(m + 2.5), (float)(y + (rh / 2) + 1), SKTextAlign.Center, font, txt);
        }
    }

    private void DrawTitleBlock(SKCanvas c, Folio f, Theme th, double px)
    {
        double w = 180, h = 28, x = f.Width - 15 - w, y = f.Height - 15 - h;
        using var p = Stroke(th.Ink, 0.35, px);
        using var txt = Fill(th.Ink);
        using var muted = Fill(th.Muted);
        using var small = new SKFont(_face, 2.2f) { Subpixel = true };
        using var mid = new SKFont(_face, 3.4f) { Subpixel = true };
        using var big = new SKFont(_face, 5f, 1, 0) { Subpixel = true, Embolden = true };
        c.DrawRect(SKRect.Create((float)x, (float)y, (float)w, (float)h), p);
        c.DrawLine((float)x, (float)(y + 9), (float)(x + w), (float)(y + 9), p);
        c.DrawLine((float)(x + 120), (float)y, (float)(x + 120), (float)(y + h), p);
        c.DrawLine((float)(x + 150), (float)(y + 9), (float)(x + 150), (float)(y + h), p);
        var info = _doc.Info;
        c.DrawText("Projet", (float)(x + 1.5), (float)(y + 3), small, muted);
        c.DrawText(Fit(info?.Name ?? "", 34), (float)(x + 3), (float)(y + 7.3), mid, txt);
        c.DrawText("Client : " + Fit(info?.Client ?? "", 24), (float)(x + 123), (float)(y + 5.5), small, txt);
        c.DrawText("Titre", (float)(x + 1.5), (float)(y + 12), small, muted);
        c.DrawText(Fit(f.Title.Length > 0 ? f.Title : f.Name, 24), (float)(x + 3), (float)(y + 22), big, txt);
        c.DrawText("Folio", (float)(x + 122), (float)(y + 12), small, muted);
        Txt(c, f.Number.ToString(), (float)(x + 135), (float)(y + 22), SKTextAlign.Center, big, txt);
        c.DrawText("Ind.", (float)(x + 152), (float)(y + 12), small, muted);
        Txt(c, string.IsNullOrEmpty(f.Revision) ? "-" : f.Revision, (float)(x + 165), (float)(y + 22), SKTextAlign.Center, mid, txt);
    }

    /// <summary>Texte aligné (SkiaSharp 2.88 n'a pas de surcharge avec alignement).</summary>
    private static void Txt(SKCanvas c, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
    {
        using var meas = new SKPaint { Typeface = font.Typeface, TextSize = font.Size };
        float w = align == SKTextAlign.Left ? 0 : meas.MeasureText(text);
        c.DrawText(text, align == SKTextAlign.Center ? x - (w / 2) : align == SKTextAlign.Right ? x - w : x, y, font, paint);
    }

    private static string Fit(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // ---------- entités ----------

    private void DrawEntity(SKCanvas c, FolioEntity e, Theme th, double px, Camera cam, RenderOptions o, SKColor? tint)
    {
        switch (e)
        {
            case GraphicShape s: DrawShape(c, s, th, px, tint); break;
            case TextItem t: DrawText(c, t, th, tint); break;
            case Wire w:
                using (var p = Stroke(tint ?? th.Wire, 0.4, px))
                    c.DrawPoints(SKPointMode.Polygon, w.Points.Select(q => new SKPoint((float)q.X, (float)q.Y)).ToArray(), p);
                break;
            case SymbolInstance i: DrawSymbol(c, i, th, px, cam, o, tint, 1f); break;
        }
    }

    private static SKColor Argb(uint c) => new(c);

    private static SKPathEffect? Dash(DashStyle d, double w, double px)
    {
        double u = Math.Max(w, px * 1.5);
        return d switch
        {
            DashStyle.Dash => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(3 * u) }, 0),
            DashStyle.Dot => SKPathEffect.CreateDash(new[] { (float)u, (float)(2 * u) }, 0),
            DashStyle.DashDot => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(2 * u), (float)u, (float)(2 * u) }, 0),
            _ => null,
        };
    }

    private void DrawShape(SKCanvas c, GraphicShape s, Theme th, double px, SKColor? tint)
    {
        // Le noir pur d'une forme suit l'encre du thème (lisible en thème sombre) ; les autres couleurs sont conservées.
        var col = tint ?? (s.Stroke.Color == 0xFF000000 ? th.Ink : Argb(s.Stroke.Color));
        using var p = Stroke(col, s.Stroke.Width, px);
        p.PathEffect = Dash(s.Stroke.Dash, s.Stroke.Width, px);
        using var f = Fill(new SKColor(col.Red, col.Green, col.Blue, 90));
        var pts = s.Points;
        switch (s.Kind)
        {
            case ShapeKind.Line when pts.Count == 2:
                c.DrawLine((float)pts[0].X, (float)pts[0].Y, (float)pts[1].X, (float)pts[1].Y, p); break;
            case ShapeKind.Polyline when pts.Count >= 2:
                c.DrawPoints(SKPointMode.Polygon, pts.Select(q => new SKPoint((float)q.X, (float)q.Y)).ToArray(), p); break;
            case ShapeKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                var sk = SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                if (s.Filled) c.DrawRect(sk, f);
                c.DrawRect(sk, p); break;
            case ShapeKind.Circle when pts.Count == 1:
                if (s.Filled) c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)s.Radius, f);
                c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)s.Radius, p); break;
            case ShapeKind.Arc when pts.Count == 1:
                c.DrawArc(SKRect.Create((float)(pts[0].X - s.Radius), (float)(pts[0].Y - s.Radius), (float)(2 * s.Radius), (float)(2 * s.Radius)),
                    (float)s.StartAngle, (float)s.SweepAngle, false, p); break;
        }
    }

    private void DrawText(SKCanvas c, TextItem t, Theme th, SKColor? tint)
    {
        using var font = new SKFont(_face, (float)t.Height) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var p = Fill(tint ?? (t.Color == 0xFF000000 ? th.Ink : Argb(t.Color)));
        var box = EntityGeometry.TextBox(t with { Angle = 0, Position = new Point2(0, 0) });
        // Ancrage : la boîte non pivotée donne le décalage entre le point de pose et l'origine du texte (ligne de base à gauche).
        float dx = (float)box.X, dy = (float)(box.Bottom - (t.Height * 0.2));
        c.Save();
        c.Translate((float)t.Position.X, (float)t.Position.Y);
        c.RotateDegrees((float)t.Angle);
        c.DrawText(t.Text, dx, dy, font, p);
        c.Restore();
    }

    private void DrawSymbol(SKCanvas c, SymbolInstance i, Theme th, double px, Camera cam, RenderOptions o, SKColor? tint, float alpha)
    {
        var def = _index.Catalog.Find(i.SymbolKey);
        var ink = tint ?? th.Ink;
        if (alpha < 1) ink = ink.WithAlpha((byte)(255 * alpha));
        using var p = Stroke(ink, 0.35, px);
        using var f = Fill(ink);
        using var font = new SKFont(_face, 2.5f) { Subpixel = true };
        c.Save();
        c.Translate((float)i.Position.X, (float)i.Position.Y);
        c.RotateDegrees((int)i.Rotation);
        c.Scale(i.Mirror ? -1 : 1, 1);
        if (def == null)
        {
            using var warn = Stroke(th.Pin, 0.4, px, dashed: true);
            c.DrawRect(SKRect.Create(-5, -5, 10, 10), warn);
            c.DrawLine(-5, -5, 5, 5, warn); c.DrawLine(5, -5, -5, 5, warn);
        }
        else
        {
            foreach (var pr in def.Primitives) DrawPrimitive(c, pr, p, f, font, i.Mirror);
            if (o.ShowPinLabels && cam.Zoom >= 4)
            {
                using var pinPaint = Fill((tint ?? th.Muted).WithAlpha(ink.Alpha));
                using var small = new SKFont(_face, 1.8f) { Subpixel = true };
                foreach (var pin in def.ConnectionPoints.Where(q => q.Label.Length > 0))
                    DrawLabelUnmirrored(c, pin.Label, pin.Position.X + 0.8, pin.Position.Y - 0.8, small, pinPaint, i.Mirror);
            }
        }
        c.Restore();
        if (o.ShowTags && i.Tag.Length > 0 && def != null)
        {
            var b = EntityGeometry.SymbolBounds(i, _index.Catalog);
            using var tagFont = new SKFont(_face, 3f) { Subpixel = true, Embolden = true };
            using var tp = Fill(th.Ink.WithAlpha(ink.Alpha));
            Txt(c, i.Tag, (float)(b.X - 1.2), (float)(b.Y + 3.5), SKTextAlign.Right, tagFont, tp);
        }
    }

    private static void DrawLabelUnmirrored(SKCanvas c, string text, double x, double y, SKFont font, SKPaint paint, bool mirror)
    {
        c.Save();
        c.Translate((float)x, (float)y);
        if (mirror) c.Scale(-1, 1);
        c.DrawText(text, 0, 0, font, paint);
        c.Restore();
    }

    private static void DrawPrimitive(SKCanvas c, SymbolPrimitive pr, SKPaint stroke, SKPaint fill, SKFont font, bool mirror)
    {
        var pts = pr.Points;
        SKPaint sp = stroke;
        float oldW = stroke.StrokeWidth;
        if (pr.StrokeWidth > 0) stroke.StrokeWidth = Math.Max((float)pr.StrokeWidth, oldW);
        switch (pr.Kind)
        {
            case PrimitiveKind.Line when pts.Count == 2:
                c.DrawLine((float)pts[0].X, (float)pts[0].Y, (float)pts[1].X, (float)pts[1].Y, sp); break;
            case PrimitiveKind.Polyline when pts.Count >= 2:
                var path = new SKPath();
                path.MoveTo((float)pts[0].X, (float)pts[0].Y);
                for (int k = 1; k < pts.Count; k++) path.LineTo((float)pts[k].X, (float)pts[k].Y);
                if (pr.Filled) c.DrawPath(path, fill);
                c.DrawPath(path, sp);
                path.Dispose();
                break;
            case PrimitiveKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                var sk = SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                if (pr.Filled) c.DrawRect(sk, fill);
                c.DrawRect(sk, sp); break;
            case PrimitiveKind.Circle when pts.Count == 1:
                if (pr.Filled) c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)pr.Radius, fill);
                c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)pr.Radius, sp); break;
            case PrimitiveKind.Arc when pts.Count == 1:
                c.DrawArc(SKRect.Create((float)(pts[0].X - pr.Radius), (float)(pts[0].Y - pr.Radius), (float)(2 * pr.Radius), (float)(2 * pr.Radius)),
                    (float)pr.Start, (float)pr.Sweep, false, sp); break;
            case PrimitiveKind.Text when pts.Count == 1 && !string.IsNullOrEmpty(pr.Text):
                using (var tf = new SKFont(font.Typeface, (float)pr.TextHeight) { Subpixel = true })
                    DrawLabelUnmirrored(c, pr.Text, pts[0].X, pts[0].Y, tf, fill, mirror);
                break;
        }
        stroke.StrokeWidth = oldW;
    }

    // ---------- sélection et outils ----------

    private void DrawSelection(SKCanvas c, FolioEntity e, Theme th, double px)
    {
        if (e is GraphicShape or Wire) DrawEntity(c, e, th, px, new Camera(), new RenderOptions { ShowPinLabels = false, ShowTags = false }, th.Accent);
        var b = _index.BoundsOf(e.Id);
        if (b.IsEmpty) return;
        b = b.Inflate(1.2);
        using var fill = Fill(th.Accent.WithAlpha(28));
        using var line = Stroke(th.Accent, 0.25, px, dashed: true);
        var r = SKRect.Create((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
        c.DrawRect(r, fill);
        c.DrawRect(r, line);
    }

    private void DrawTool(SKCanvas c, Tool tool, Theme th, double px, RenderOptions o)
    {
        foreach (var s in tool.Preview)
        {
            var g = new GraphicShape
            {
                Id = default, FolioId = default, Kind = s.Kind, Points = s.Points, Radius = s.Radius, StartAngle = s.Start, SweepAngle = s.Sweep,
                Stroke = new Stroke(0.35, s.Color, s.Dashed ? DashStyle.Dash : DashStyle.Solid),
            };
            DrawShape(c, g, th, px, th.Accent);
        }
        if (tool.GhostSymbol is { } ghost)
            DrawSymbol(c, ghost, th, px, new Camera(), new RenderOptions { ShowPinLabels = false, ShowTags = false }, th.Accent, 0.7f);
        if (tool.Marquee is { } m)
        {
            using var fill = Fill((tool.MarqueeCrossing ? new SKColor(0x2E, 0xA0, 0x43) : th.Accent).WithAlpha(30));
            using var line = Stroke(tool.MarqueeCrossing ? new SKColor(0x2E, 0xA0, 0x43) : th.Accent, 0.25, px, dashed: tool.MarqueeCrossing);
            var r = SKRect.Create((float)m.X, (float)m.Y, (float)m.Width, (float)m.Height);
            c.DrawRect(r, fill);
            c.DrawRect(r, line);
        }
        if (tool.CurrentSnap is { Kind: not SnapKind.None and not SnapKind.Grid } sn)
        {
            using var p = Stroke(new SKColor(0xE6, 0x7E, 0x00), 0.3, px);
            double h = 8 * px / 2;
            float x = (float)sn.Point.X, y = (float)sn.Point.Y, d = (float)h;
            switch (sn.Kind)
            {
                case SnapKind.Endpoint: c.DrawRect(SKRect.Create(x - d, y - d, 2 * d, 2 * d), p); break;
                case SnapKind.Midpoint: c.DrawLine(x - d, y + d, x, y - d, p); c.DrawLine(x, y - d, x + d, y + d, p); c.DrawLine(x + d, y + d, x - d, y + d, p); break;
                case SnapKind.Center: c.DrawCircle(x, y, d, p); break;
                case SnapKind.Pin: c.DrawCircle(x, y, d, p); c.DrawLine(x - d, y, x + d, y, p); c.DrawLine(x, y - d, x, y + d, p); break;
            }
        }
    }

    // ---------- export raster ----------

    /// <summary>Rend le folio en PNG (tests, vignettes, export d'image). Cadre toute la feuille si <paramref name="cam"/> est nul.</summary>
    public byte[] RenderPng(EntityId folioId, int widthPx, int heightPx, Camera? cam = null, RenderOptions? options = null, Selection? selection = null, Tool? tool = null)
    {
        var folio = _doc.Get<Folio>(folioId) ?? throw new InvalidOperationException("folio inconnu");
        cam ??= new Camera();
        if (cam.Zoom == 3 && cam.Origin.X == 0 && cam.Origin.Y == 0) cam.Fit(new Rect2(0, 0, folio.Width, folio.Height), widthPx, heightPx, 12);
        using var bmp = new SKBitmap(widthPx, heightPx);
        using (var canvas = new SKCanvas(bmp)) Render(canvas, widthPx, heightPx, folioId, cam, options, selection, tool);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
