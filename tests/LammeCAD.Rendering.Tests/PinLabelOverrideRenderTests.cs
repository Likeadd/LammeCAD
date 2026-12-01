using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>P24 : libellés de broches propres à une instance (contacts successifs 23-24…) tracés à l'écran sans modifier la définition ni les autres instances.</summary>
public class PinLabelOverrideRenderTests
{
    private const double Px = 8;

    private static byte[] Render(IReadOnlyDictionary<string, string>? labels, out int inkLeft, out int inkRight)
    {
        var catalog = RealSymbols.FullIec();
        var doc = ProjectDocument.CreateNew("P");
        var folio = doc.Folios.First();
        var left = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "iec.contact.no", Position = new Point2(40, 40) };
        var right = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "iec.contact.no", Position = new Point2(80, 40) };
        if (labels != null) right = PinLabelOverrides.With(right, labels);
        using (var tx = doc.Begin("s")) { tx.Add(left); tx.Add(right); tx.Commit(); }
        using var index = new SceneIndex(doc, catalog);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var png = new SceneRenderer(doc, index).RenderPng(folio.Id, (int)(folio.Width * Px), (int)(folio.Height * Px), cam,
            new RenderOptions { Theme = Theme.Light, ShowGrid = false, ShowPinLabels = true });
        using var bmp = SKBitmap.Decode(png);
        inkLeft = Ink(bmp, 25, 25, 55, 55);
        inkRight = Ink(bmp, 65, 25, 95, 55);
        return png;
    }

    private static int Ink(SKBitmap b, double x0, double y0, double x1, double y1)
    {
        int n = 0;
        for (int y = (int)(y0 * Px); y < (int)(y1 * Px); y++)
            for (int x = (int)(x0 * Px); x < (int)(x1 * Px); x++)
            {
                var p = b.GetPixel(x, y);
                if (p.Red + p.Green + p.Blue < 3 * 255 - 240) n++;
            }
        return n;
    }

    [Fact]
    public void An_overridden_label_changes_only_its_own_instance_on_screen()
    {
        var plain = Render(null, out var l0, out var r0);
        l0.Should().BeGreaterThan(100);
        Math.Abs(l0 - r0).Should().BeLessThan(5, "deux instances identiques se tracent à l'identique");
        var shown = Render(new Dictionary<string, string> { ["13"] = "23", ["14"] = "24" }, out var l1, out var r1);
        l1.Should().Be(l0, "l'instance sans surcharge est inchangée (définition intacte)");
        r1.Should().NotBe(r0, "les libellés 23-24 se dessinent autrement que 13-14");
        shown.Should().NotEqual(plain);
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "macro-shots");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "contacts-successifs.png"), shown);
    }
}
