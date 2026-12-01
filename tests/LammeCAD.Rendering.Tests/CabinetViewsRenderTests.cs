using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// P26 : rendu Skia raster (PNG) d'une vue de gauche (appareil de plaque dessiné sur sa profondeur connue, appareil de profondeur inconnue repéré en couleur
/// d'anomalie sans rectangle) et du plan de perçage (découpe ronde au centre de l'appareil). Échelle 1:5, 2 px/mm papier.
/// </summary>
public class CabinetViewsRenderTests
{
    private const int W = 840, H = 594;
    private const double Px = 2;

    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = new();
        public SceneRenderer Renderer { get; }
        public LayoutView View { get; }
        public Folio Folio { get; }

        public Rig(LayoutProjection projection, Func<Enclosure, Enclosure>? tweak = null)
        {
            var service = new LayoutService(Doc, SymbolCatalog(), () => Catalog());
            var enc = Cabinet(minGap: 0, edgeMargin: 0);
            if (tweak != null) enc = tweak(enc);
            Folio = new Folio { Id = Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
            View = LammeCAD.TestSupport.LayoutKit.View(500, enc, Folio.Id, LayoutFace.Front, 5, 20, 20) with { Projection = projection };
            Doc.Load(new Entity[]
            {
                new ProjectInfo { Id = Id(901) }, Folio, enc, Comp(1, "K1", Contactor), Comp(2, "K2", NoSize), Comp(3, "S1", "DEMO-PB"),
                Item(31, enc, LayoutItemKind.Device, Id(1001), 100, 100, new Dimensions(40, 80, 50)),
                Item(32, enc, LayoutItemKind.Device, Id(1002), 300, 100),
                Item(33, enc, LayoutItemKind.Device, Id(1003), 100, 200, new Dimensions(30, 30, 40), face: LayoutFace.Front),
                View,
            });
            Renderer = new SceneRenderer(Doc, new SceneIndex(Doc, SymbolCatalog()) { Layout = service });
            Service = service;
        }

        public LayoutService Service { get; }

        public byte[] Png()
        {
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), Px);
            return Renderer.RenderPng(Folio.Id, W, H, cam, new RenderOptions { Layout = Service, ShowGrid = false });
        }

        public Rect2 Paper(double x, double y, double w, double h) =>
            Rect2.FromPoints(LayoutProjector.ToPaper(View, new Point2(x, y)), LayoutProjector.ToPaper(View, new Point2(x + w, y + h)));
    }

    private static IArticleCatalog Catalog()
    {
        var cat = ArticleCatalog();
        cat.Upsert(new Article { Reference = "DEMO-PB", Designation = "Bouton fictif", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5") });
        return cat;
    }

    private static int Count(byte[] png, Rect2 paper, Func<SKColor, bool> match)
    {
        using var bmp = SKBitmap.Decode(png);
        int n = 0;
        for (int y = Math.Max(0, (int)(paper.Y * Px)); y <= Math.Min(H - 1, (int)(paper.Bottom * Px)); y++)
            for (int x = Math.Max(0, (int)(paper.X * Px)); x <= Math.Min(W - 1, (int)(paper.Right * Px)); x++)
                if (match(bmp.GetPixel(x, y))) n++;
        return n;
    }

    /// <summary>Traits fins (0,35 mm papier = 0,7 px) : pixels adoucis, d'où un seuil large.</summary>
    private static bool IsDark(SKColor c) => c.Red < 200 && c.Green < 200 && c.Blue < 200 && !(c.Red > c.Green + 50 && c.Red > c.Blue + 50);
    private static bool IsPin(SKColor c) => c.Red > c.Green + 50 && c.Red > c.Blue + 50;

    [Fact]
    public void The_left_view_draws_the_known_depth_and_marks_the_unknown_one()
    {
        var rig = new Rig(LayoutProjection.Left);
        var png = rig.Png();
        using (var bmp = SKBitmap.Decode(png)) (bmp.Width, bmp.Height).Should().Be((W, H));
        // appareil de plaque : z 0 à 50, hauteur 100 à 180 (contour de 0,35 mm papier)
        Count(png, rig.Paper(0, 100, 50, 80), IsDark).Should().BeGreaterThan(10);
        // zone vide de la vue (entre l'appareil et la profondeur utile) : aucun trait
        Count(png, rig.Paper(70, 120, 100, 40), IsDark).Should().Be(0, "rien n'est dessiné là où aucun élément n'a de profondeur connue");
        // profondeur inconnue : « ? » et légende en couleur d'anomalie, sans rectangle
        Count(png, rig.Paper(-8, 90, 30, 30), IsPin).Should().BeGreaterThan(0);
        // lot A : cotes de profondeur des appareils sous la vue (2 profondeurs : 13 mm papier), la légende passe dessous
        Count(png, rig.Paper(0, 825, 250, 40), IsDark).Should().BeGreaterThan(10, "cotes de profondeur sous la vue");
        Count(png, rig.Paper(0, 880, 250, 40), IsPin).Should().BeGreaterThan(0, "légende des profondeurs inconnues");
        // cotes de position à droite de la vue (au-delà de la profondeur 250)
        Count(png, rig.Paper(255, 0, 60, 200), IsDark).Should().BeGreaterThan(10, "cotes de position à droite");
    }

    [Fact]
    public void The_drilling_plan_draws_the_round_cutout_at_the_device_centre()
    {
        var rig = new Rig(LayoutProjection.Drilling);
        var png = rig.Png();
        // appareil de porte en (100 ; 200) 30 × 30 : centre (115 ; 215), Ø 22,5
        Count(png, rig.Paper(115 - 14, 215 - 14, 28, 28), IsDark).Should().BeGreaterThan(8);
        // cercle : le centre lui-même n'est traversé que par le réticule ; hors de la découpe (loin), rien
        Count(png, rig.Paper(300, 400, 100, 100), IsDark).Should().Be(0);
    }

    [Fact]
    public void A_placed_door_is_outlined_with_end_marks_in_the_left_view_and_a_full_size_door_adds_nothing()
    {
        // porte 2 de 600 x 400 en (0 ; 400) : repère d'extrémité à y = 400, 2 mm papier vers l'intérieur depuis la face avant (x = 250)
        var placed = new Rig(LayoutProjection.Left, e =>
        {
            e = e with { Doors = 2 };
            e = e with { Attributes = e.WithDoorSize(2, 600, 400) };
            return e with { Attributes = e.WithDoorPosition(2, 0, 400) };
        });
        var plain = new Rig(LayoutProjection.Left);
        var mark = placed.Paper(235, 399, 13, 2);
        Count(placed.Png(), mark, IsDark).Should().BeGreaterThan(Count(plain.Png(), mark, IsDark) + 5, "repère d'extrémité de la porte 2, absent avec une porte pleine");
        // la porte 1 non placée n'ajoute aucun repère à y = 0 ni à y = 800 au-delà du contour
        Count(placed.Png(), placed.Paper(235, 790, 13, 5), IsDark).Should().Be(Count(plain.Png(), plain.Paper(235, 790, 13, 5), IsDark));
    }
}
