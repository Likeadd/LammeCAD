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
/// P24 : rendu Skia raster d'une vue de la plaque 2 d'une armoire à deux plaques (seuls les éléments de cette plaque sont dessinés) et du taux de
/// remplissage d'une goulotte (couleur d'anomalie quand le seuil est dépassé). Échelle 1:5, 2 px/mm papier.
/// </summary>
public class LayoutSheetsRenderTests
{
    private const int W = 840, H = 594;
    private const double Px = 2;

    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = new();
        public LayoutService Service { get; }
        public SceneRenderer Renderer { get; }
        public LayoutView View { get; }
        public Folio Folio { get; }
        public LayoutItem Rail1 { get; }
        public LayoutItem Rail2 { get; }
        public LayoutItem Duct2 { get; }

        public Rig(int sheet)
        {
            Service = new LayoutService(Doc, SymbolCatalog(), () => ArticleCatalog());
            var enc = Cabinet(minGap: 0, edgeMargin: 0) with { Plates = 2 };
            Folio = new Folio { Id = Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
            Rail1 = RailItem(100, enc, 100, 100, 300);
            Rail2 = RailItem(101, enc, 100, 400, 300) with { Sheet = 2 };
            Duct2 = Item(102, enc, LayoutItemKind.Duct, null, 100, 200, new Dimensions(300, 40, 60), label: "G") with { Sheet = 2 };
            View = (LammeCAD.TestSupport.LayoutKit.View(500, enc, Folio.Id, LayoutFace.MountingPlate, 5, 20, 20)) with { Sheet = sheet };
            Doc.Load(new Entity[] { new ProjectInfo { Id = Id(901) }, Folio, enc, Rail1, Rail2, Duct2, View });
            var index = new SceneIndex(Doc, SymbolCatalog()) { Layout = Service };
            Renderer = new SceneRenderer(Doc, index);
        }

        public byte[] Png()
        {
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), Px);
            return Renderer.RenderPng(Folio.Id, W, H, cam, new RenderOptions { Layout = Service, ShowGrid = false });
        }

        /// <summary>Rectangle papier d'un rectangle de face.</summary>
        public Rect2 Paper(double x, double y, double w, double h) =>
            Rect2.FromPoints(LayoutProjector.ToPaper(View, new Point2(x, y)), LayoutProjector.ToPaper(View, new Point2(x + w, y + h)));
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

    private static bool IsDark(SKColor c) => c.Red < 90 && c.Green < 90 && c.Blue < 90;
    /// <summary>Texte de 1,8 mm papier (≈ 4 px) : pixels adoucis, d'où des seuils larges.</summary>
    private static bool IsPin(SKColor c) => c.Red > c.Green + 50 && c.Red > c.Blue + 50;

    [Fact]
    public void Plate_two_view_draws_its_own_rail_and_not_the_rail_of_plate_one()
    {
        var two = new Rig(2);
        var png2 = two.Png();
        Count(png2, two.Paper(100, 400, 300, 35), IsDark).Should().BeGreaterThan(50, "rail 2 hachuré sur la plaque 2");
        Count(png2, two.Paper(100, 100, 300, 35), IsDark).Should().Be(0, "le rail de la plaque 1 n'est pas dessiné dans la vue de la plaque 2");

        var one = new Rig(1);
        var png1 = one.Png();
        Count(png1, one.Paper(100, 100, 300, 35), IsDark).Should().BeGreaterThan(50);
        Count(png1, one.Paper(100, 400, 300, 35), IsDark).Should().Be(0);
    }

    [Fact]
    public void An_overfull_duct_shows_its_ratio_in_the_anomaly_colour_and_a_normal_one_in_ink()
    {
        var rig = new Rig(2);
        // goulotte 300 × 40 sur la plaque 2 ; le texte du taux est posé juste sous elle (0,4 mm papier plus bas)
        var below = rig.Paper(100, 240, 300, 40);
        Count(rig.Png(), below, IsPin).Should().Be(0, "sans taux calculé, rien sous la goulotte");

        Row(0.9, true);
        var pin = Count(rig.Png(), below, IsPin);
        pin.Should().BeGreaterThan(0, "taux au-dessus du seuil : texte et anomalie en couleur d'anomalie");

        Row(0.2, false);
        var ok = rig.Png();
        Count(ok, below, IsPin).Should().Be(0);
        Count(ok, below, c => c.Red < 150 && c.Green < 150 && c.Blue < 150).Should().BeGreaterThan(0, "taux sous le seuil : texte en encre");

        void Row(double ratio, bool exceeded)
        {
            var row = new DuctFillRow(rig.Duct2.Id, rig.Duct2.EnclosureId, LayoutFace.MountingPlate, 2, 3, 0, ratio * 2400, 2400, ratio, exceeded);
            rig.Service.DuctFillSource = _ => new DuctFillReport(new[] { row }.ToValueList(), 0.7, 1.5, 3, 0, 0, "test");
            rig.Service.InvalidateCatalog();
        }
    }
}
