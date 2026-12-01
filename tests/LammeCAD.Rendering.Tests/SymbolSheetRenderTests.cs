using FluentAssertions;
using SkiaSharp;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>SA4 (spec 16 § 3.4) : chaque nouveau symbole dessine au moins un pixel, entièrement dans sa boîte + 1 mm.
/// Rendu Skia raster, sans écran. PNG : artifacts/render-tests/symbols-&lt;norme&gt;-&lt;fichier&gt;.png.</summary>
public class SymbolSheetRenderTests
{
    private static readonly string[] NewFiles =
    {
        "iec/meas_a.json", "iec/safe_a.json", "iec/conn_a.json",
        "ansi/meas_a.json", "ansi/sens_a.json", "ansi/term_a.json", "ansi/elec_a.json",
    };

    private const double PxPerMm = 10;   // raster de contrôle
    private const double Pad = 5;        // marge de cadrage (mm) pour ne rien couper
    private const double Tolerance = 1;  // tolérance imposée par SA4 (mm)

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx")) && !File.Exists(Path.Combine(d.FullName, "LammeCAD.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static IEnumerable<(string File, SymbolDefinition Def)> Load()
    {
        var assets = Path.Combine(FindRoot(), "assets", "symbols");
        foreach (var f in NewFiles)
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(Path.Combine(assets, f))).Symbols)
                yield return (f, s);
    }

    /// <summary>Dessine les primitives en unités mm (le canevas doit déjà être à l'échelle et centré).</summary>
    private static void Draw(SKCanvas c, SymbolDefinition def)
    {
        using var stroke = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.3f };
        using var fill = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };
        static SKPoint P(Point2 p) => new((float)p.X, (float)p.Y);

        foreach (var p in def.Primitives)
        {
            switch (p.Kind)
            {
                case PrimitiveKind.Line:
                    c.DrawLine(P(p.Points[0]), P(p.Points[1]), stroke);
                    break;
                case PrimitiveKind.Rect:
                {
                    var a = p.Points[0];
                    var b = p.Points[1];
                    var r = SKRect.Create((float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Abs(b.X - a.X), (float)Math.Abs(b.Y - a.Y));
                    c.DrawRect(r, p.Filled ? fill : stroke);
                    break;
                }
                case PrimitiveKind.Polyline:
                {
                    using var path = new SKPath();
                    path.MoveTo(P(p.Points[0]));
                    for (int i = 1; i < p.Points.Count; i++) path.LineTo(P(p.Points[i]));
                    c.DrawPath(path, p.Filled ? fill : stroke);
                    break;
                }
                case PrimitiveKind.Circle:
                {
                    var o = p.Points[0];
                    c.DrawCircle((float)o.X, (float)o.Y, (float)p.Radius, p.Filled ? fill : stroke);
                    break;
                }
                case PrimitiveKind.Arc:
                {
                    var o = p.Points[0];
                    var r = SKRect.Create((float)(o.X - p.Radius), (float)(o.Y - p.Radius), (float)(2 * p.Radius), (float)(2 * p.Radius));
                    c.DrawArc(r, (float)p.Start, (float)p.Sweep, false, stroke);
                    break;
                }
                case PrimitiveKind.Text:
                {
                    using var font = new SKFont(SKTypeface.Default, (float)p.TextHeight);
                    var t = P(p.Points[0]);
                    c.DrawText(p.Text ?? string.Empty, t.X, t.Y, font, fill);
                    break;
                }
            }
        }
    }

    private static SKBitmap Raster(SymbolDefinition def, Rect2 box)
    {
        int w = (int)Math.Ceiling((box.Width + (2 * Pad)) * PxPerMm);
        int h = (int)Math.Ceiling((box.Height + (2 * Pad)) * PxPerMm);
        var bmp = new SKBitmap(w, h);
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.White);
        c.Scale((float)PxPerMm);
        c.Translate((float)(-(box.X - Pad)), (float)(-(box.Y - Pad)));
        Draw(c, def);
        return bmp;
    }

    [Fact]
    public void Every_new_symbol_draws_a_pixel_inside_its_box_plus_one_millimetre()
    {
        var errors = new List<string>();
        int drawn = 0;
        foreach (var (file, def) in Load())
        {
            var box = def.Bounds();
            using var bmp = Raster(def, box);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.Red >= 200 && px.Green >= 200 && px.Blue >= 200) continue;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            if (maxX < 0) { errors.Add($"{def.Key} ({file}) : aucun pixel dessiné"); continue; }
            drawn++;
            // coordonnées mm des bords de pixels détectés
            double left = (minX / PxPerMm) + box.X - Pad, right = ((maxX + 1) / PxPerMm) + box.X - Pad;
            double top = (minY / PxPerMm) + box.Y - Pad, bottom = ((maxY + 1) / PxPerMm) + box.Y - Pad;
            if (left < box.X - Tolerance || top < box.Y - Tolerance || right > box.X + box.Width + Tolerance || bottom > box.Y + box.Height + Tolerance)
                errors.Add($"{def.Key} ({file}) : dessin hors boîte+1 mm ({left:0.0};{top:0.0})-({right:0.0};{bottom:0.0})");
        }
        drawn.Should().Be(63);
        errors.Should().BeEmpty();
    }

    [Fact]
    public void Symbol_sheets_are_written_as_png_artifacts()
    {
        const int cols = 6, cell = 64, scale = 4;   // mm par cellule, px par mm
        var groups = Load().GroupBy(x => x.File).ToList();
        var dir = Path.Combine(FindRoot(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);

        foreach (var g in groups)
        {
            var defs = g.Select(x => x.Def).ToList();
            int rows = (int)Math.Ceiling(defs.Count / (double)cols);
            int cw = cell * scale;
            using var bmp = new SKBitmap(cols * cw, rows * cw);
            using (var c = new SKCanvas(bmp))
            {
                c.Clear(SKColors.White);
                for (int i = 0; i < defs.Count; i++)
                {
                    var box = defs[i].Bounds();
                    float ox = (i % cols) * cw + (cw / 2f), oy = (i / cols) * cw + (cw / 2f);
                    c.Save();
                    c.Translate(ox, oy);
                    c.Scale(scale);
                    c.Translate((float)-(box.X + (box.Width / 2)), (float)-(box.Y + (box.Height / 2)));
                    Draw(c, defs[i]);
                    c.Restore();
                }
            }
            using var img = SKImage.FromBitmap(bmp);
            using var png = img.Encode(SKEncodedImageFormat.Png, 100);
            var name = "symbols-" + g.Key.Replace('/', '-').Replace(".json", string.Empty) + ".png";
            File.WriteAllBytes(Path.Combine(dir, name), png.ToArray());
        }
        File.Exists(Path.Combine(dir, "symbols-iec-meas_a.png")).Should().BeTrue();
    }
}
