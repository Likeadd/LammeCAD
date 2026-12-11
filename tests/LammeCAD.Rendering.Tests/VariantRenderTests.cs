using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Variants;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Éléments absents de la variante active : atténués à l'écran, non dessinés dans les aperçus.</summary>
public class VariantRenderTests
{
    [Fact]
    public void Absent_items_are_dimmed_on_screen_and_missing_from_previews()
    {
        var doc = ProjectDocument.CreateNew("V");
        var folio = doc.Folios.First().Id;
        GraphicShape Line(double y) => new() { Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(30, y), new Point2(130, y)), Stroke = new Stroke(2, 0xFF000000) };
        var kept = Line(60);
        var option = Line(100);
        using (var tx = doc.Begin("init")) { tx.Add(kept); tx.Add(option); tx.Commit(); }
        var svc = new VariantService(doc);
        var v = svc.Create("Base");
        svc.Assign(new[] { option.Id }, Array.Empty<string>());
        var index = new SceneIndex(doc, new InMemorySymbolCatalog());
        byte Gray(double y, bool hide)
        {
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), 4);
            using var bmp = SKBitmap.Decode(new SceneRenderer(doc, index).RenderPng(folio, 640, 640, cam,
                new RenderOptions { Theme = Theme.Light with { Background = SKColors.White }, ShowGrid = false, HideAbsent = hide }));
            return bmp.GetPixel(320, (int)(y * 4)).Red;
        }
        var full = Gray(100, false);
        full.Should().BeLessThan(100);
        svc.Activate(v.Id);
        Gray(60, false).Should().Be(full, "les éléments de la variante ne changent pas");
        var dimmed = Gray(100, false);
        dimmed.Should().BeInRange(120, 230);
        Gray(100, true).Should().BeGreaterThan(dimmed);
        Gray(60, true).Should().Be(full);
    }
}
