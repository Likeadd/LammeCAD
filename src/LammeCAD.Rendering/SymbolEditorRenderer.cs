using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Rendering;

/// <summary>
/// Contenu d'une image de l'éditeur de symboles : symbole, sélection, éléments en anomalie, tracé en cours (<see cref="Ghost"/>, <see cref="GhostPin"/>),
/// curseur accroché, cadre de sélection et aperçu des textes posés automatiquement par le rendu (repère, numéros de bornes).
/// </summary>
public sealed record SymbolEditorScene(SymbolDefinition Symbol)
{
    public IReadOnlyList<SymbolItemRef> Selection { get; init; } = Array.Empty<SymbolItemRef>();
    public IReadOnlyList<SymbolItemRef> Flagged { get; init; } = Array.Empty<SymbolItemRef>();
    public SymbolPrimitive? Ghost { get; init; }
    public Point2? GhostPin { get; init; }
    public Point2? Cursor { get; init; }
    public Rect2? Marquee { get; init; }
    /// <summary>Aperçu du repère (« -K1 ») et des numéros de bornes tels que <see cref="DrawPlacement"/> les posera sur le folio.</summary>
    public bool ShowPlacement { get; init; } = true;
}

/// <summary>
/// Rendu Skia de l'éditeur de symboles (spec 21 § 6) : grille au pas de 1 mm (5 mm accentué = grille de raccordement), origine (point
/// d'insertion), symbole tracé par <see cref="SceneRenderer.RenderSymbolBody"/> (même dessin que le folio), broches, sélection, anomalies.
/// Sans dépendance WPF : testable en raster → PNG.
/// </summary>
public sealed class SymbolEditorRenderer : IDisposable
{
    private readonly ProjectDocument _doc = new();
    private readonly SceneIndex _index;
    private readonly SceneRenderer _scene;
    private readonly SKTypeface _face = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;

    public SymbolEditorRenderer()
    {
        _index = new SceneIndex(_doc, new InMemorySymbolCatalog());
        _scene = new SceneRenderer(_doc, _index);
    }

    public void Dispose() => _index.Dispose();

    /// <summary>Caméra cadrant le symbole (et l'origine) dans une vue de <paramref name="w"/> × <paramref name="h"/> pixels.</summary>
    public static Camera FitCamera(SymbolDefinition def, double w, double h)
    {
        var cam = new Camera();
        var b = def.Primitives.Count + def.ConnectionPoints.Count == 0 ? new Rect2(-15, -15, 30, 30) : def.Bounds().Union(new Rect2(0, 0, 0, 0)).Inflate(8);
        cam.Fit(b, w, h);
        return cam;
    }

    public void Render(SKCanvas c, int widthPx, int heightPx, Camera cam, SymbolEditorScene s, Theme th)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(cam);
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(th);
        c.Clear(th.Paper);
        if (widthPx <= 0 || heightPx <= 0) return;
        double px = 1 / cam.Zoom;
        c.Save();
        c.SetMatrix(cam.Matrix);
        var visible = cam.VisibleWorld(widthPx, heightPx);
        DrawGrid(c, visible, cam.Zoom, th, px);
        DrawOrigin(c, th, px);
        var def = s.Symbol;
        _scene.RenderSymbolBody(c, def, th.Ink, th, px, s.ShowPlacement);
        if (s.ShowPlacement) DrawTagPreview(c, def, th);
        if (s.Ghost != null)
            _scene.RenderSymbolBody(c, new SymbolDefinition { Key = "ghost.ghost", Primitives = Domain.ValueList.Of(s.Ghost) }, th.Accent, th, px, false);
        DrawPins(c, def, th, px);
        if (s.GhostPin is { } gp) Pin(c, gp, th.Accent, px, filled: true);
        using (var flag = Stroke(th.Pin, 2 * px))
            foreach (var r in s.Flagged) DrawBox(c, def, r, flag, 1.2);
        using (var sel = Stroke(th.Accent, 1.5 * px, dash: 4 * px))
            foreach (var r in s.Selection) DrawBox(c, def, r, sel, 0.8);
        if (s.Marquee is { } m && !m.IsEmpty)
        {
            using var fill = new SKPaint { Color = th.Accent.WithAlpha(0x22), Style = SKPaintStyle.Fill };
            using var edge = Stroke(th.Accent, px, dash: 3 * px);
            var rect = SKRect.Create((float)m.X, (float)m.Y, (float)m.Width, (float)m.Height);
            c.DrawRect(rect, fill);
            c.DrawRect(rect, edge);
        }
        if (s.Cursor is { } cur)
        {
            using var cp = Stroke(th.Accent, px);
            float r = (float)(6 * px);
            c.DrawLine((float)cur.X - r, (float)cur.Y, (float)cur.X + r, (float)cur.Y, cp);
            c.DrawLine((float)cur.X, (float)cur.Y - r, (float)cur.X, (float)cur.Y + r, cp);
        }
        c.Restore();
    }

    /// <summary>Image PNG de l'éditeur (tests, captures).</summary>
    public byte[] RenderPng(int widthPx, int heightPx, Camera cam, SymbolEditorScene s, Theme th)
    {
        using var bitmap = new SKBitmap(widthPx, heightPx);
        using (var canvas = new SKCanvas(bitmap)) Render(canvas, widthPx, heightPx, cam, s, th);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKPaint Stroke(SKColor color, double width, double dash = 0)
    {
        var p = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = (float)width, IsAntialias = true };
        if (dash > 0) p.PathEffect = SKPathEffect.CreateDash(new[] { (float)dash, (float)dash }, 0);
        return p;
    }

    private static void DrawGrid(SKCanvas c, Rect2 v, double zoom, Theme th, double px)
    {
        using var minor = Stroke(th.Grid.WithAlpha(0x40), px);
        using var major = Stroke(th.Grid.WithAlpha(0xA0), px);
        void Lines(double step, SKPaint paint, bool skipMajor)
        {
            if (step * zoom < 4) return;   // trop serré pour être lisible
            for (double x = Math.Floor(v.X / step) * step; x <= v.Right; x += step)
            {
                if (skipMajor && IsMultiple(x, SymbolEditorModel.PinGrid)) continue;
                c.DrawLine((float)x, (float)v.Y, (float)x, (float)v.Bottom, paint);
            }
            for (double y = Math.Floor(v.Y / step) * step; y <= v.Bottom; y += step)
            {
                if (skipMajor && IsMultiple(y, SymbolEditorModel.PinGrid)) continue;
                c.DrawLine((float)v.X, (float)y, (float)v.Right, (float)y, paint);
            }
        }
        Lines(SymbolEditorModel.DisplayGrid, minor, true);
        Lines(SymbolEditorModel.PinGrid, major, false);
    }

    private static bool IsMultiple(double v, double step) => Math.Abs((v / step) - Math.Round(v / step)) < 1e-6;

    private static void DrawOrigin(SKCanvas c, Theme th, double px)
    {
        using var p = Stroke(th.Accent, 1.5 * px);
        c.DrawLine(-4, 0, 4, 0, p);
        c.DrawLine(0, -4, 0, 4, p);
        c.DrawCircle(0, 0, 1.2f, p);
    }

    private void DrawTagPreview(SKCanvas c, SymbolDefinition def, Theme th)
    {
        if (def.Primitives.Count + def.ConnectionPoints.Count == 0) return;
        var letter = def.FunctionLetter.Length > 0 ? def.FunctionLetter : "?";
        var text = "-" + letter + "1";
        var at = DrawPlacement.TextPoint(def.Attributes, DrawPlacement.TagTextKey) ?? DrawPlacement.TagPosition(def.Bounds());
        using var font = new SKFont(_face, (float)DrawPlacement.TagHeight) { Subpixel = true };
        using var paint = new SKPaint { Color = th.Muted, IsAntialias = true, Typeface = _face, TextSize = (float)DrawPlacement.TagHeight };
        float w = paint.MeasureText(text);
        c.DrawText(text, (float)at.X - w, (float)at.Y, font, paint);
        // numéros de bornes là où le folio les écrira (position imposée ou automatique)
        using var small = new SKFont(_face, (float)DrawPlacement.PinLabelHeight) { Subpixel = true };
        foreach (var pin in def.ConnectionPoints.Where(p => p.Label.Length > 0))
        {
            var a = DrawPlacement.PinLabelAnchor(def, pin, pin.Label, false, DrawPlacement.PinLabelHeight);
            c.DrawText(pin.Label, (float)a.X, (float)a.Y, small, paint);
        }
    }

    private void DrawPins(SKCanvas c, SymbolDefinition def, Theme th, double px)
    {
        float size = (float)Math.Max(1.6, 9 * px);
        using var font = new SKFont(_face, size) { Subpixel = true };
        using var paint = new SKPaint { Color = th.Pin, IsAntialias = true, Typeface = _face, TextSize = size };
        foreach (var pin in def.ConnectionPoints)
        {
            Pin(c, pin.Position, th.Pin, px, filled: false);
            // identifiant à gauche de la broche : le libellé de borne (aperçu du rendu) est posé à droite
            c.DrawText(pin.Id, (float)(pin.Position.X - 1.2) - paint.MeasureText(pin.Id), (float)(pin.Position.Y - 1.2), font, paint);
        }
    }

    private static void Pin(SKCanvas c, Point2 p, SKColor color, double px, bool filled)
    {
        using var pen = Stroke(color, 1.5 * px);
        float r = (float)Math.Max(0.8, 4 * px);
        if (filled)
        {
            using var f = new SKPaint { Color = color.WithAlpha(0x80), Style = SKPaintStyle.Fill, IsAntialias = true };
            c.DrawCircle((float)p.X, (float)p.Y, r, f);
        }
        c.DrawCircle((float)p.X, (float)p.Y, r, pen);
    }

    private static void DrawBox(SKCanvas c, SymbolDefinition def, SymbolItemRef r, SKPaint paint, double margin)
    {
        var b = new SymbolEditorModel(def).Bounds(r);
        if (b.IsEmpty) return;
        b = b.Inflate(margin);
        c.DrawRect(SKRect.Create((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height), paint);
    }
}
