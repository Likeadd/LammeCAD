using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Points de jonction et broches non connectées : rendu raster, PNG écrits dans artifacts/render-tests/.</summary>
public class ConnectivityRenderTests
{
    private const int W = 840, H = 594;                   // folio A3 à 2 px/mm

    private sealed class Env : IDisposable
    {
        public ProjectDocument Doc = ProjectDocument.CreateNew("C");
        public EntityId Folio;
        public InMemorySymbolCatalog Catalog = new();
        public SceneIndex Index;
        public SceneRenderer Renderer;
        public PotentialService Svc;

        public Env()
        {
            Folio = Doc.Folios.First().Id;
            Catalog.Add(new SymbolDefinition
            {
                Key = "t.box",
                Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-10, -10), new Point2(10, 10)) }),
                ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -10) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 10) }),
            });
            Index = new SceneIndex(Doc, Catalog);
            Renderer = new SceneRenderer(Doc, Index);
            Svc = new PotentialService(Doc, Catalog);
        }

        public void Add(params Entity[] es) { using var tx = Doc.Begin("add"); foreach (var e in es) tx.Add(e); tx.Commit(); }

        public Wire Wire(params (double X, double Y)[] pts) => new()
        {
            Id = EntityId.New(), FolioId = Folio, Points = new ValueList<Point2>(pts.Select(p => new Point2(p.X, p.Y))),
        };

        public byte[] Png(string name, Action<RenderOptions>? tweak = null)
        {
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), 2);
            var o = new RenderOptions { ShowGrid = false, Potentials = Svc.Result };
            tweak?.Invoke(o);
            var png = Renderer.RenderPng(Folio, W, H, cam, o);
            var dir = Path.Combine(FindRoot(), "artifacts", "render-tests");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
            return png;
        }

        public void Dispose() => Svc.Dispose();
    }

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    /// <summary>Pixels éloignés de la couleur du papier dans un carré de ± r mm autour du point monde (2 px/mm).</summary>
    private static int Ink(byte[] png, Point2 c, double r, Func<SKColor, bool>? match = null)
    {
        using var b = SKBitmap.Decode(png);
        int n = 0;
        for (int x = (int)((c.X - r) * 2); x <= (int)((c.X + r) * 2); x++)
            for (int y = (int)((c.Y - r) * 2); y <= (int)((c.Y + r) * 2); y++)
            {
                var p = b.GetPixel(x, y);
                bool hit = match != null ? match(p) : Math.Abs(p.Red - 255) + Math.Abs(p.Green - 255) + Math.Abs(p.Blue - 255) > 120;
                if (hit) n++;
            }
        return n;
    }

    private static bool Reddish(SKColor c) => c.Red > 180 && c.Green < 110 && c.Blue < 110;

    [Fact]
    public void T_junction_gets_a_filled_disc_only_when_enabled()
    {
        using var e = new Env();
        e.Add(e.Wire((100, 100), (200, 100)), e.Wire((150, 100), (150, 160)));
        e.Svc.Result.JunctionsOf(e.Folio).Should().Equal(new Point2(150, 100));
        var on = e.Png("junction-on");
        var off = e.Png("junction-off", o => o.ShowJunctions = false);
        var noResult = e.Png("junction-no-result", o => o.Potentials = null);
        // Fenêtre de 3 mm autour du point, hors du fil vertical à ± 1,5 mm : le disque (rayon 1,5 mm) double la surface encrée.
        int disc = Ink(on, new Point2(150, 100), 2.5), plain = Ink(off, new Point2(150, 100), 2.5);
        disc.Should().BeGreaterThan(plain + 6, "un disque plein de rayon ≥ 1 mm s'ajoute aux deux fils");
        Ink(noResult, new Point2(150, 100), 2.5).Should().Be(plain);
        Ink(on, new Point2(120, 100), 1).Should().Be(Ink(off, new Point2(120, 100), 1), "aucun disque hors de la jonction");
    }

    [Fact]
    public void Wire_ends_meeting_without_a_third_branch_and_crossings_get_no_dot()
    {
        using var e = new Env();
        e.Add(e.Wire((100, 100), (150, 100)), e.Wire((150, 100), (150, 160)),     // simple coude formé de deux fils
              e.Wire((200, 100), (260, 100)), e.Wire((230, 70), (230, 130)));     // croisement
        e.Svc.Result.Junctions.Should().BeEmpty();
        Ink(e.Png("junction-none"), new Point2(230, 100), 2.5).Should().Be(Ink(e.Png("junction-none-off", o => o.ShowJunctions = false), new Point2(230, 100), 2.5));
    }

    [Fact]
    public void Unconnected_pin_gets_a_red_cross_connected_pin_does_not()
    {
        using var e = new Env();
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "t.box", Position = new Point2(150, 150) };
        e.Add(sym, e.Wire((150, 140), (150, 100)));                               // broche 1 (150,140) reliée ; broche 2 (150,160) libre
        var on = e.Png("unconnected-pin-on");
        var off = e.Png("unconnected-pin-off", o => o.ShowUnconnectedPins = false);
        Ink(on, new Point2(150, 160), 3, Reddish).Should().BeGreaterThan(2, "petite croix sur la broche 2");
        Ink(on, new Point2(150, 160), 1.25, Reddish).Should().Be(Ink(on, new Point2(150, 160), 3, Reddish), "marqueur discret : demi-diagonale ≤ 1 mm à 2 px/mm");
        Ink(off, new Point2(150, 160), 3, Reddish).Should().Be(0);
        Ink(on, new Point2(150, 140), 3, Reddish).Should().Be(0, "broche 1 connectée : pas de croix");
    }

    [Fact]
    public void Dark_theme_uses_the_theme_pin_colour_and_wire_colour()
    {
        using var e = new Env();
        e.Add(new SymbolInstance { Id = EntityId.New(), FolioId = e.Folio, SymbolKey = "t.box", Position = new Point2(150, 150) },
              e.Wire((100, 100), (200, 100)), e.Wire((150, 100), (150, 120)));
        var png = e.Png("connectivity-dark", o => o.Theme = Theme.Dark);
        Ink(png, new Point2(150, 160), 3, c => c.Red > 200 && c.Green < 140 && c.Blue < 140).Should().BeGreaterThan(2);
    }
}
