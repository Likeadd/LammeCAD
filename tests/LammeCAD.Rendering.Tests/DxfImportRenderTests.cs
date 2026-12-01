using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Spec P15 L5-c critère X10 : rendu raster → PNG d'un import (non vide, dans la feuille ; images de référence existantes inchangées).</summary>
public class DxfImportRenderTests
{
    private const double Px = 4;
    private static readonly Theme PaperTheme = Theme.Light with { Background = SKColors.White };

    private sealed class Memory : IDxfFileSource
    {
        public byte[] Data = Array.Empty<byte>();
        public byte[] Read(string path) => Data;
    }

    private static byte[] Render(ProjectDocument doc, EntityId folio)
    {
        using var index = new SceneIndex(doc, new InMemorySymbolCatalog());
        var f = doc.Get<Folio>(folio)!;
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        return new SceneRenderer(doc, index).RenderPng(folio, (int)Math.Ceiling(f.Width * Px), (int)Math.Ceiling(f.Height * Px), cam,
            new RenderOptions { Theme = PaperTheme, ShowGrid = false, ShowUnconnectedPins = false });
    }

    private static string X2File() => File(Header("AC1015", 4), "", BlockSection(
            Block("IN", 0, 0, Line("0", 0, 0, 1, 0)),
            Block("OUT", 0, 0, Insert("0", "IN", 5, 0), Line("0", 0, 0, 0, 1))),
        Line("0", 0, 0, 10, 5),
        Ent("LWPOLYLINE", Pair(8, "0"), Pair(90, 3), Pair(70, 0), Pair(10, 0), Pair(20, 0), Pair(42, 1), Pair(10, 10), Pair(20, 0), Pair(10, 10), Pair(20, 10)),
        Circle("0", 5, 5, 3),
        Arc("0", 0, 0, 10, 0, 90),
        Ent("ELLIPSE", Pair(8, "0"), Pt(10, 20, 20), Pt(11, 10, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 2 * Math.PI)),
        TextEnt("0", 1, 2, 2.5, "K1"),
        Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 50), Pair(40, 2), Pair(71, 7), Pair(1, @"A\PB")),
        Insert("Eq", "OUT", 100, 0, 2, 2, 90),
        Ent("SPLINE", Pair(8, "0")), Ent("HATCH", Pair(8, "0")));

    private static bool[,] Ink(byte[] png, byte[] baseline)
    {
        using var a = SKBitmap.Decode(png);
        using var b = SKBitmap.Decode(baseline);
        a.Width.Should().Be(b.Width);
        a.Height.Should().Be(b.Height);
        var changed = new bool[a.Width, a.Height];
        for (int x = 0; x < a.Width; x++)
            for (int y = 0; y < a.Height; y++)
                changed[x, y] = a.GetPixel(x, y) != b.GetPixel(x, y);
        return changed;
    }

    [Fact]
    public void X10_fit_import_renders_non_empty_and_stays_inside_the_sheet_inner_area()
    {
        var doc = ProjectDocument.CreateNew("Rendu");
        var folio = doc.Folios.First();
        var baseline = Render(doc, folio.Id);
        var mem = new Memory { Data = Bytes(X2File()) };
        var svc = new DxfImportService(doc, mem);
        var preview = svc.Preview("x2.dxf", new DxfImportOptions(folio.Id));
        preview.Plan.IsRefused.Should().BeFalse(string.Join(";", preview.Plan.Refusals));
        svc.Apply(preview);

        var png = Render(doc, folio.Id);
        png.Should().NotEqual(baseline);
        var changed = Ink(png, baseline);
        int count = 0, outside = 0;
        for (int x = 0; x < changed.GetLength(0); x++)
            for (int y = 0; y < changed.GetLength(1); y++)
            {
                if (!changed[x, y]) continue;
                count++;
                double mx = x / Px, my = y / Px;
                if (mx < 14 || my < 14 || mx > folio.Width - 14 || my > folio.Height - 14) outside++;
            }
        count.Should().BeGreaterThan(500, "le dessin importé est visible");
        outside.Should().Be(0, "placement « ajuster » : tout reste dans la zone utile du folio");
    }

    [Fact]
    public void X10_import_into_a_new_folio_leaves_the_existing_folio_image_unchanged()
    {
        var doc = ProjectDocument.CreateNew("Rendu");
        var folio = doc.Folios.First();
        var before = Render(doc, folio.Id);
        var svc = new DxfImportService(doc, new Memory { Data = Bytes(X2File()) });
        svc.Apply(svc.Preview("x2.dxf", new DxfImportOptions(null)));
        Render(doc, folio.Id).Should().Equal(before, "le folio existant n'a pas changé d'un octet");
        var created = doc.Folios.Single(f => f.Id != folio.Id);
        Render(doc, created.Id).Should().NotEqual(before);
    }

    [Fact]
    public void X10_hidden_dxf_layer_is_not_drawn_and_its_color_replaces_black()
    {
        var doc = ProjectDocument.CreateNew("Rendu");
        var folio = doc.Folios.First();
        var baseline = Render(doc, folio.Id);
        var file = File(Header("AC1015", 4), LayerTable(("Murs", 1, 0), ("Cache", -3, 0)), "",
            Line("Murs", 0, 0, 100, 0), Line("Cache", 0, 20, 100, 20));
        var svc = new DxfImportService(doc, new Memory { Data = Bytes(file) });
        svc.Apply(svc.Preview("m.dxf", new DxfImportOptions(folio.Id, DxfPlacement.Scale, 1, new Point2(50, 100))));
        var png = Render(doc, folio.Id);
        using var bmp = SKBitmap.Decode(png);
        var red = Enumerable.Range((int)(100 * Px) - 2, 5).Select(y => bmp.GetPixel((int)(100 * Px), y)).MinBy(p => p.Green);
        red.Red.Should().BeGreaterThan(200);
        red.Green.Should().BeLessThan(140);
        red.Blue.Should().BeLessThan(140);
        var hiddenArea = bmp.GetPixel((int)(100 * Px), (int)(80 * Px));
        hiddenArea.Should().Be(SKColors.White, "calque éteint : masqué");
        _ = baseline;
    }
}
