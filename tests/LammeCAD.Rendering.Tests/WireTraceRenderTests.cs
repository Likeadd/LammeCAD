using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Spec P12 § 7 (<c>wire.trace</c>) : membres du potentiel en couleur de surbrillance, autres inchangés ; tracé hors cache de contenu.</summary>
public class WireTraceRenderTests
{
    private const int W = 840, H = 594;

    private sealed record Scene(ProjectDocument Doc, SceneRenderer R, SceneIndex Index, EntityId Folio, Wire Traced, Wire Other, SymbolInstance Sym);

    private static Scene Build()
    {
        var doc = ProjectDocument.CreateNew("T");
        var catalog = new InMemorySymbolCatalog(new[]
        {
            new SymbolDefinition { Key = "d", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, 0) }) },
        });
        var folio = doc.Folios.First().Id;
        var traced = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(100, 100), new Point2(200, 100)) };
        var other = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(100, 160), new Point2(200, 160)) };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "d", Position = new Point2(200, 100) };
        using (var tx = doc.Begin("s"))
        {
            tx.Add(traced); tx.Add(other); tx.Add(sym);
            tx.Commit();
        }
        var index = new SceneIndex(doc, catalog);
        return new Scene(doc, new SceneRenderer(doc, index), index, folio, traced, other, sym);
    }

    private static Camera Cam()
    {
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), 2);
        return cam;
    }

    private static SKBitmap Png(Scene s, RenderOptions o, string name)
    {
        var png = s.R.RenderPng(s.Folio, W, H, Cam(), o);
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        var dir = Path.Combine(d!.FullName, "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return SKBitmap.Decode(png);
    }

    private static int Count(SKBitmap b, SKColor c, SKRectI r)
    {
        int n = 0;
        for (int x = r.Left; x < r.Right; x++)
            for (int y = r.Top; y < r.Bottom; y++)
                if (b.GetPixel(x, y) == c) n++;
        return n;
    }

    [Fact]
    public void Traced_members_are_highlighted_and_other_entities_are_unchanged()
    {
        var s = Build();
        var trace = new TraceHighlight(new HashSet<EntityId> { s.Traced.Id }, new[] { new NodeRef(s.Sym.Id, "1") });
        using var plain = Png(s, new RenderOptions { ShowGrid = false }, "p12-trace-off");
        using var traced = Png(s, new RenderOptions { ShowGrid = false, Trace = trace }, "p12-trace-on");
        var tracedBand = SKRectI.Create(260, 194, 80, 12);        // fil tracé : y = 100 mm → 200 px, x 130…170 mm
        var otherBand = SKRectI.Create(260, 314, 80, 12);         // fil non tracé : y = 160 mm → 320 px
        Count(traced, TraceHighlight.Color, tracedBand).Should().BeGreaterThanOrEqualTo(150, "au moins deux lignes de pixels pleines");
        Count(plain, TraceHighlight.Color, tracedBand).Should().Be(0);
        Count(traced, TraceHighlight.Color, SKRectI.Create(396, 196, 8, 8)).Should().BeGreaterThan(0, "broche du potentiel marquée");
        for (int x = otherBand.Left; x < otherBand.Right; x++)
            for (int y = otherBand.Top; y < otherBand.Bottom; y++)
                traced.GetPixel(x, y).Should().Be(plain.GetPixel(x, y));
    }

    [Fact]
    public void Simulation_colours_live_wires_and_powered_symbols_in_the_overlay_only()
    {
        var s = Build();
        var none = new HashSet<EntityId>();
        var o = new RenderOptions { ShowGrid = false, Simulation = new SimulationHighlight(new HashSet<EntityId> { s.Traced.Id }, new HashSet<EntityId> { s.Sym.Id }, none, none) };
        using var sim = Png(s, o, "sim-live");
        Count(sim, SimulationHighlight.Live, SKRectI.Create(260, 194, 80, 12)).Should().BeGreaterThanOrEqualTo(100, "fil sous tension en rouge");
        Count(sim, SimulationHighlight.PoweredColor, SKRectI.Create(0, 0, W, H)).Should().BeGreaterThan(0, "symbole alimenté encadré");
        using var cache = new FolioRasterCache(s.Doc, s.R, () => s.Index.Catalog);
        Count(cache.GetContent(s.Folio, W, H, Cam(), o), SimulationHighlight.Live, SKRectI.Create(260, 194, 80, 12)).Should().Be(0, "jamais dans le contenu en cache");
    }

    [Fact]
    public void Trace_is_never_baked_into_the_raster_cache()
    {
        var s = Build();
        var o = new RenderOptions { ShowGrid = false, Trace = new TraceHighlight(new HashSet<EntityId> { s.Traced.Id }, Array.Empty<NodeRef>()) };
        using var cache = new FolioRasterCache(s.Doc, s.R, () => s.Index.Catalog);
        var content = cache.GetContent(s.Folio, W, H, Cam(), o);
        Count(content, TraceHighlight.Color, SKRectI.Create(260, 194, 80, 12)).Should().Be(0);
        using var bmp = new SKBitmap(W, H);
        using (var c = new SKCanvas(bmp)) cache.Render(c, W, H, s.Folio, Cam(), o);
        Count(bmp, TraceHighlight.Color, SKRectI.Create(260, 194, 80, 12)).Should().BeGreaterThanOrEqualTo(150, "au moins deux lignes de pixels pleines");
    }
}
