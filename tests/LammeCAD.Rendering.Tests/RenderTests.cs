using System.Diagnostics;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Rendering;
using Xunit;

namespace LammeCAD.Rendering.Tests;

public class CameraTests
{
    [Fact]
    public void View_world_roundtrip()
    {
        var c = new Camera();
        c.SetView(new Point2(-12.5, 40), 4.25);
        foreach (var p in new[] { new Point2(0, 0), new Point2(123.4, -56.7), new Point2(420, 297) })
        {
            var (x, y) = c.WorldToView(p);
            var back = c.ViewToWorld(x, y);
            back.X.Should().BeApproximately(p.X, 1e-9);
            back.Y.Should().BeApproximately(p.Y, 1e-9);
        }
        c.ViewToWorld(0, 0).Should().Be(new Point2(-12.5, 40));
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(0.5)]
    [InlineData(10)]
    public void ZoomAt_keeps_world_point_under_cursor(double factor)
    {
        var c = new Camera();
        c.SetView(new Point2(30, 20), 3);
        var before = c.ViewToWorld(250, 180);
        c.ZoomAt(250, 180, factor);
        c.Zoom.Should().BeApproximately(3 * factor, 1e-9);
        var after = c.ViewToWorld(250, 180);
        after.X.Should().BeApproximately(before.X, 1e-9);
        after.Y.Should().BeApproximately(before.Y, 1e-9);
    }

    [Fact]
    public void Zoom_is_clamped_and_pan_moves_origin()
    {
        var c = new Camera();
        c.ZoomAt(0, 0, 1e9); c.Zoom.Should().Be(Camera.MaxZoom);
        c.ZoomAt(0, 0, 1e-12); c.Zoom.Should().Be(Camera.MinZoom);
        c.SetView(new Point2(0, 0), 2);
        c.PanByPixels(20, -10);
        c.Origin.Should().Be(new Point2(-10, 5));
    }

    [Fact]
    public void Fit_centers_and_contains_the_area()
    {
        var c = new Camera();
        var area = new Rect2(0, 0, 420, 297);
        c.Fit(area, 840, 594, 12);
        var vis = c.VisibleWorld(840, 594);
        vis.Contains(area).Should().BeTrue();
        vis.Center.X.Should().BeApproximately(210, 1e-9);
        vis.Center.Y.Should().BeApproximately(148.5, 1e-9);
        var (_, y0) = c.WorldToView(new Point2(0, 0));
        y0.Should().BeApproximately(12, 1e-6, "marge respectée sur l'axe contraignant (hauteur)");
        int n = 0; c.Changed += (_, _) => n++;
        c.Fit(Rect2.Empty, 100, 100); n.Should().Be(0);
        c.Fit(area, 0, 100); n.Should().Be(0);
    }
}

public class RenderTests
{
    [Fact]
    public void Issue_markers_are_drawn_in_the_interaction_layer_only()
    {
        var e = new Env();
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "t.box", Position = new Point2(100, 100) };
        e.Add(s);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), 2);
        var opt = new RenderOptions
        {
            ShowGrid = false,
            Markers = new LammeCAD.Application.Verification.IssueMarkers(new[] { new LammeCAD.Application.Verification.IssueMarker(e.Folio, s.Id, LammeCAD.Domain.Verification.Severity.Error) }),
        };
        // coin haut-droit du symbole (110, 90) mm → (220, 180) px
        static bool Red(SKColor c) => c.Red > 180 && c.Green < 90 && c.Blue < 90;
        using (var bmp = new SKBitmap(W, H))
        using (var canvas = new SKCanvas(bmp))
        {
            using var cache = e.Cache();
            cache.Render(canvas, W, H, e.Folio, cam, opt);
            canvas.Flush();
            Enumerable.Range(214, 4).Any(x => Red(bmp.GetPixel(x, 180))).Should().BeTrue("pastille rouge d'erreur sur le symbole");
            Red(cache.GetContent(e.Folio, W, H, cam, opt).GetPixel(215, 180)).Should().BeFalse("le contenu en cache ne porte pas les pastilles");
        }
        opt.Markers = null;
        using (var bmp = new SKBitmap(W, H))
        using (var canvas = new SKCanvas(bmp))
        {
            using var cache = e.Cache();
            cache.Render(canvas, W, H, e.Folio, cam, opt);
            Enumerable.Range(214, 4).Any(x => Red(bmp.GetPixel(x, 180))).Should().BeFalse("sans pastilles");
        }
    }

    // Médianes mesurées au repos : zoomé ~65 ms, entier ~105 ms. Seuils volontairement larges (~6 x) : le test détecte une régression d'ordre de grandeur,
    // jamais la simple contention CPU d'une machine chargée (suites de tests en parallèle).
    private const int ZOOMED_MS = 400, FULL_MS = 650, SAMPLES = 11;
    private const int W = 840, H = 594;                   // folio A3 à 2 px/mm

    private sealed class Env
    {
        public ProjectDocument Doc = ProjectDocument.CreateNew("R");
        public EntityId Folio;
        public InMemorySymbolCatalog Catalog = new();
        public SceneIndex Index = null!;
        public SceneRenderer Renderer = null!;
        public Selection Selection = new();

        public Env(ISymbolCatalog? catalog = null)
        {
            Folio = Doc.Folios.First().Id;
            Catalog.Add(new SymbolDefinition
            {
                Key = "t.box",
                Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-10, -10), new Point2(10, 10)), StrokeWidth = 1 }),
                ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -10), Label = "1" }),
            });
            Index = new SceneIndex(Doc, catalog ?? Catalog);
            Renderer = new SceneRenderer(Doc, Index);
            Selection.Attach(Doc);
        }

        public void Add(params Entity[] es) { using var tx = Doc.Begin("add"); foreach (var e in es) tx.Add(e); tx.Commit(); }
        public FolioRasterCache Cache() => new(Doc, Renderer, () => Index.Catalog);
        public byte[] Png(Theme? theme = null, Selection? sel = null, Tool? tool = null, bool grid = true, double origin = 0)
        {
            var cam = new Camera();
            cam.SetView(new Point2(origin, origin), 2);
            return Renderer.RenderPng(Folio, W, H, cam, new RenderOptions { Theme = theme ?? Theme.Light, ShowGrid = grid }, sel, tool);
        }
    }

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx")) && !File.Exists(Path.Combine(d.FullName, "LammeCAD.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static byte[] Save(string name, byte[] png)
    {
        var dir = Path.Combine(FindRoot(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return png;
    }

    private static SKBitmap Decode(byte[] png) => SKBitmap.Decode(png);

    private static int Dist(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);

    /// <summary>Nombre de pixels éloignés de la couleur du papier dans la zone monde (mm).</summary>
    private static int Ink(SKBitmap b, Rect2 world, SKColor paper, double zoom = 2, int threshold = 120)
    {
        int n = 0;
        for (int x = (int)(world.X * zoom); x <= (int)(world.Right * zoom); x++)
            for (int y = (int)(world.Y * zoom); y <= (int)(world.Bottom * zoom); y++)
                if (x >= 0 && y >= 0 && x < b.Width && y < b.Height && Dist(b.GetPixel(x, y), paper) > threshold) n++;
        return n;
    }

    private static int Near(SKBitmap b, Rect2 world, SKColor target, int tol = 90, double zoom = 2)
    {
        int n = 0;
        for (int x = (int)(world.X * zoom); x <= (int)(world.Right * zoom); x++)
            for (int y = (int)(world.Y * zoom); y <= (int)(world.Bottom * zoom); y++)
                if (x >= 0 && y >= 0 && x < b.Width && y < b.Height && Dist(b.GetPixel(x, y), target) <= tol) n++;
        return n;
    }

    /// <summary>Pixels nettement bleus (fil) : le trait fin est antialiasé, la couleur exacte n'est pas garantie.</summary>
    private static int Bluish(SKBitmap b, Rect2 world)
    {
        int n = 0;
        for (int x = (int)(world.X * 2); x <= (int)(world.Right * 2); x++)
            for (int y = (int)(world.Y * 2); y <= (int)(world.Bottom * 2); y++)
                if (b.GetPixel(x, y) is var c && c.Blue - c.Red > 30) n++;
        return n;
    }

    private static GraphicShape Shape(Env e, ShapeKind k, double radius = 0, uint color = 0xFF000000, params Point2[] pts) => new()
    {
        Id = EntityId.New(), FolioId = e.Folio, Kind = k, Points = new ValueList<Point2>(pts), Radius = radius, Stroke = new Stroke(1, color),
    };

    private static readonly Rect2 Blank = new(60, 60, 4, 4);

    private Env Populated()
    {
        var e = new Env();
        e.Add(
            Shape(e, ShapeKind.Line, 0, 0xFF000000, new Point2(100, 100), new Point2(200, 100)),
            Shape(e, ShapeKind.Rect, 0, 0xFF000000, new Point2(100, 120), new Point2(160, 160)),
            Shape(e, ShapeKind.Circle, 15, 0xFF000000, new Point2(250, 140)),
            new TextItem { Id = EntityId.New(), FolioId = e.Folio, Position = new Point2(100, 200), Text = "HELLO", Height = 8 },
            new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "t.box", Position = new Point2(300, 100) },
            new Wire { Id = EntityId.New(), FolioId = e.Folio, Points = ValueList.Of(new Point2(310, 100), new Point2(360, 100), new Point2(360, 150)) });
        return e;
    }

    /// <summary>Revue P10 m11 : un texte libre multi-ligne est dessiné ligne par ligne (image de référence versionnée, régénérée avec LAMMECAD_UPDATE_REFERENCES=1).</summary>
    [Fact]
    public void Multiline_free_text_matches_the_versioned_reference_image()
    {
        var e = new Env();
        e.Add(new TextItem { Id = EntityId.New(), FolioId = e.Folio, Position = new Point2(100, 120), Text = "Ligne un\nLigne deux\n\nLigne quatre", Height = 8 });
        var png = Save("06-multiline-text", e.Png(grid: false));
        var path = Path.Combine(FindRoot(), "tests", "LammeCAD.Rendering.Tests", "references", "multiline-text.png");
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, png);
        }
        File.Exists(path).Should().BeTrue("image de référence versionnée");
        using var actual = Decode(png);
        using var reference = Decode(File.ReadAllBytes(path));
        (actual.Width, actual.Height).Should().Be((reference.Width, reference.Height));
        long ink = 0, different = 0;
        var background = reference.GetPixel(0, 0);
        for (int y = 0; y < actual.Height; y++)
            for (int x = 0; x < actual.Width; x++)
            {
                SKColor a = actual.GetPixel(x, y), b = reference.GetPixel(x, y);
                if (Math.Abs(b.Red - background.Red) > 32 || Math.Abs(b.Green - background.Green) > 32 || Math.Abs(b.Blue - background.Blue) > 32) ink++;
                if (Math.Abs(a.Red - b.Red) > 32 || Math.Abs(a.Green - b.Green) > 32 || Math.Abs(a.Blue - b.Blue) > 32) different++;
            }
        ink.Should().BeGreaterThan(500);
        (different / (double)ink).Should().BeLessThanOrEqualTo(0.01);
        // trois lignes non vides à des hauteurs distinctes, ligne 3 vide : bandes d'encre aux lignes 1, 2 et 4 seulement
        int Band(int k) => Ink(actual, new Rect2(100, 120 + (k * 8 * 1.2) - 2, 80, 8), Theme.Light.Paper);
        Band(0).Should().BeGreaterThan(0); Band(1).Should().BeGreaterThan(0); Band(3).Should().BeGreaterThan(0);
    }

    [Fact]
    public void Empty_folio_shows_paper_frame_and_grid_with_theme_colors()
    {
        var e = new Env();
        var png = Save("01-empty-folio", e.Png());
        png.Take(8).Should().Equal(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A);
        using var b = Decode(png);
        (b.Width, b.Height).Should().Be((W, H));
        Theme.Light.Paper.Should().Be(b.GetPixel(105, 105));
        using (var off = Decode(e.Png(origin: -20))) off.GetPixel(5, 5).Should().Be(Theme.Light.Background, "hors feuille = fond");
        Ink(b, new Rect2(9, 100, 2, 2), Theme.Light.Paper).Should().BeGreaterThan(0, "cadre dessiné à 10 mm");
        // grille : point à (50,50) mm différent du papier
        Ink(b, new Rect2(49, 49, 2, 2), Theme.Light.Paper, threshold: 20).Should().BeGreaterThan(0, "point de grille en (50,50)");
        using var noGrid = Decode(e.Png(grid: false));
        Ink(noGrid, new Rect2(49, 49, 2, 2), Theme.Light.Paper, threshold: 5).Should().Be(0);
    }

    [Fact]
    public void Identical_renders_are_byte_identical_and_changes_alter_the_image()
    {
        var e = Populated();
        var a = e.Png(); var b = e.Png();
        a.Should().Equal(b);
        using (var tx = e.Doc.Begin("x")) { tx.Add(Shape(e, ShapeKind.Line, 0, 0xFF000000, new Point2(50, 250), new Point2(90, 250))); tx.Commit(); }
        e.Png().Should().NotEqual(a);
        e.Doc.Undo();
        e.Png().Should().Equal(a);
    }

    [Fact]
    public void Folio_with_shapes_text_and_symbol_has_ink_where_expected()
    {
        var e = Populated();
        using var b = Decode(Save("02-shapes-text-symbols", e.Png()));
        var paper = Theme.Light.Paper;
        Ink(b, new Rect2(100, 99, 100, 2), paper).Should().BeGreaterThan(150, "ligne 100 mm x 1 mm à 2 px/mm");
        Ink(b, new Rect2(120, 105, 10, 10), paper).Should().Be(0, "sous la ligne, intérieur vide");
        Ink(b, new Rect2(100, 119, 60, 2), paper).Should().BeGreaterThan(100, "bord haut du rectangle");
        Ink(b, new Rect2(264, 138, 3, 4), paper).Should().BeGreaterThan(5, "cercle à droite");
        Ink(b, new Rect2(235, 125, 30, 30).Inflate(-12), paper).Should().Be(0, "centre du cercle vide");
        Ink(b, new Rect2(100, 190, 45, 12), paper).Should().BeGreaterThan(30, "texte");
        Ink(b, new Rect2(289, 90, 22, 22), paper).Should().BeGreaterThan(40, "symbole en mémoire");
        Bluish(b, new Rect2(335, 98, 20, 4)).Should().BeGreaterThan(30, "fil en couleur de fil (bleu)");
        Ink(b, new Rect2(359, 110, 2, 30), paper).Should().BeGreaterThan(50, "fil vertical");
    }

    [Fact]
    public void Dark_theme_changes_background_paper_and_ink()
    {
        var e = Populated();
        var light = e.Png();
        var darkPng = Save("03-dark-theme", e.Png(Theme.Dark));
        using var d = Decode(darkPng);
        using (var off = Decode(e.Png(Theme.Dark, origin: -20))) off.GetPixel(5, 5).Should().Be(Theme.Dark.Background);
        Dist(d.GetPixel(105, 105), Theme.Dark.Paper).Should().BeLessThan(5);
        Bluish(d, new Rect2(335, 98, 20, 4)).Should().BeGreaterThan(30);
        Ink(d, new Rect2(9, 100, 2, 2), Theme.Dark.Paper).Should().BeGreaterThan(0);
        darkPng.Should().NotEqual(light);
    }

    [Fact]
    public void Selection_and_tool_preview_are_drawn_in_accent_color()
    {
        var e = Populated();
        var plain = e.Png();
        var line = e.Doc.All<GraphicShape>().First(s => s.Kind == ShapeKind.Line);
        e.Selection.Set(new[] { line.Id });
        var selPng = Save("04-selection", e.Png(sel: e.Selection));
        selPng.Should().NotEqual(plain);
        using (var s = Decode(selPng))
        {
            using var p = Decode(plain);
            Near(s, new Rect2(95, 90, 110, 20), Theme.Light.Accent, 90).Should().BeGreaterThan(Near(p, new Rect2(95, 90, 110, 20), Theme.Light.Accent, 90));
        }

        var ctx = new ToolContext(e.Doc, e.Selection, e.Index, new Snapper(e.Doc, e.Index), e.Folio);
        var tool = new RectTool(ctx);
        tool.PointerDown(new PointerInfo(new Point2(100, 220)));
        tool.PointerMove(new PointerInfo(new Point2(180, 270)));
        var prev = Save("05-tool-preview", e.Png(tool: tool));
        prev.Should().NotEqual(plain);
        using var pb = Decode(prev);
        using var plainB = Decode(plain);
        Ink(pb, new Rect2(95, 215, 90, 60), Theme.Light.Paper, threshold: 60).Should().BeGreaterThan(Ink(plainB, new Rect2(95, 215, 90, 60), Theme.Light.Paper, threshold: 60) + 20);
    }

    [Fact]
    public void Wire_tool_preview_and_ghost_symbol_are_rendered()
    {
        var e = Populated();
        var ctx = new ToolContext(e.Doc, e.Selection, e.Index, new Snapper(e.Doc, e.Index), e.Folio);
        var plain = e.Png();
        var wt = new WireTool(ctx);
        wt.PointerDown(new PointerInfo(new Point2(100, 250)));
        wt.PointerMove(new PointerInfo(new Point2(180, 280)));
        var w = e.Png(tool: wt);
        w.Should().NotEqual(plain);
        var ins = new InsertSymbolTool(ctx, "t.box");
        ins.PointerMove(new PointerInfo(new Point2(300, 250)));
        var g = Save("06-ghost-symbol", e.Png(tool: ins));
        using var gb = Decode(g);
        using var pb = Decode(plain);
        Ink(gb, new Rect2(289, 239, 22, 22), Theme.Light.Paper, threshold: 60).Should().BeGreaterThan(Ink(pb, new Rect2(289, 239, 22, 22), Theme.Light.Paper, threshold: 60) + 20);
    }

    [Fact]
    public void Five_real_symbols_from_the_reference_library_render_with_ink()
    {
        var path = Path.Combine(FindRoot(), "assets", "symbols", "iec", "_reference.json");
        var lib = SymbolJson.ParseLibrary(File.ReadAllText(path));
        var keys = new[] { "iec.coil.contactor", "iec.contact.no", "iec.protection.breaker1p", "iec.motor.3ph", "iec.terminal.single" };
        var catalog = new InMemorySymbolCatalog(lib.Symbols);
        keys.Should().OnlyContain(k => catalog.Find(k) != null);
        var e = new Env(catalog);
        var placed = new List<(string Key, Point2 Pos)>();
        double x = 50;
        foreach (var k in keys) { placed.Add((k, new Point2(x, 120))); x += 70; }
        e.Add(placed.Select(p => (Entity)new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = p.Key, Position = p.Pos, Tag = "X" }).ToArray());
        using var b = Decode(Save("07-real-symbols", e.Png()));
        foreach (var (key, pos) in placed)
        {
            var box = new Transform2(pos).Apply(catalog.Find(key)!.Bounds());
            Ink(b, box, Theme.Light.Paper).Should().BeGreaterThan(20, key);
        }
        // symbole retourné et pivoté : encre ailleurs
        var tx = e.Doc.Begin("rot");
        var first = e.Doc.All<SymbolInstance>().First();
        tx.Update(first with { Rotation = Rotation90.R90, Mirror = true });
        tx.Commit();
        using var b2 = Decode(e.Png());
        var rotBox = first with { Rotation = Rotation90.R90, Mirror = true };
        Ink(b2, EntityGeometry.Bounds(rotBox, catalog), Theme.Light.Paper).Should().BeGreaterThan(20);
    }

    [Fact]
    public void Dark_theme_with_real_symbols_snapshot()
    {
        var path = Path.Combine(FindRoot(), "assets", "symbols", "iec", "_reference.json");
        var catalog = new InMemorySymbolCatalog(SymbolJson.ParseLibrary(File.ReadAllText(path)).Symbols);
        var e = new Env(catalog);
        e.Add(new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "iec.motor.3ph", Position = new Point2(100, 100) });
        var png = Save("08-dark-real-symbol", e.Png(Theme.Dark));
        using var b = Decode(png);
        Ink(b, new Rect2(85, 85, 30, 30), Theme.Dark.Paper).Should().BeGreaterThan(20);
    }

    [Fact]
    public void Large_folio_renders_fast()
    {
        var e = new Env();
        var rnd = new Random(7);
        var list = new List<Entity>();
        foreach (var f in e.Doc.Entities.ToList()) list.Add(f);
        for (int i = 0; i < 5000; i++)
            list.Add(new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "t.box", Position = new Point2(20 + (rnd.NextDouble() * 380), 20 + (rnd.NextDouble() * 257)), ZOrder = i });
        for (int i = 0; i < 20000; i++)
        {
            double x = 20 + (rnd.NextDouble() * 380), y = 20 + (rnd.NextDouble() * 257);
            list.Add(new GraphicShape { Id = EntityId.New(), FolioId = e.Folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(x, y), new Point2(x + 3, y)), ZOrder = i });
        }
        e.Doc.Load(list);
        e.Doc.EntitiesOf(e.Folio).Count().Should().Be(25000);
        e.Png();                                           // échauffement (JIT, polices)
        // Budget F-02 : temps de Render() seul (hors encodage PNG), médiane de 11 rendus.
        double Median(Camera cam)
        {
            using var bmp = new SKBitmap(W, H);
            using var canvas = new SKCanvas(bmp);
            var t = new List<double>();
            for (int i = 0; i < SAMPLES; i++)
            {
                var sw = Stopwatch.StartNew();
                e.Renderer.Render(canvas, W, H, e.Folio, cam);
                t.Add(sw.Elapsed.TotalMilliseconds);
            }
            t.Sort();
            return t[SAMPLES / 2];
        }
        // vue courante (zoom 3 : environ la moitié du folio visible)
        var zoomed = new Camera();
        zoomed.SetView(new Point2(100, 80), 3);
        double zoomedMs = Median(zoomed);
        Save("09-large-folio-zoomed", e.Renderer.RenderPng(e.Folio, W, H, zoomed));
        zoomedMs.Should().BeLessThan(ZOOMED_MS, "vue zoomée d'un folio de 5 000 symboles + 20 000 segments");
        // pire cas : tout le folio visible (25 000 entités dessinées)
        var full = new Camera();
        full.Fit(new Rect2(0, 0, 420, 297), W, H, 12);
        double fullMs = Median(full);
        Save("10-large-folio-full", e.Png());
        fullMs.Should().BeLessThan(FULL_MS, "folio entier de 5 000 symboles + 20 000 segments visibles (pire cas)");
    }
}
