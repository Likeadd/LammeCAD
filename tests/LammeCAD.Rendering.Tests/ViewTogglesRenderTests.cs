using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Spec P12 § 4 : grille masquée (<c>view.grid.toggle</c>) et règles graduées (<c>view.rulers.toggle</c>), rendu raster → PNG.</summary>
public class ViewTogglesRenderTests
{
    private const int W = 840, H = 594;

    private static (SceneRenderer R, EntityId Folio) Scene()
    {
        var doc = ProjectDocument.CreateNew("V");
        return (new SceneRenderer(doc, new SceneIndex(doc, new InMemorySymbolCatalog())), doc.Folios.First().Id);
    }

    private static SKBitmap Render(Action<RenderOptions> tweak, string name)
    {
        var (r, folio) = Scene();
        var cam = new Camera();
        cam.SetView(new Point2(-10, -10), 2);
        var o = new RenderOptions();
        tweak(o);
        var png = r.RenderPng(folio, W, H, cam, o);
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        var dir = Path.Combine(d!.FullName, "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return SKBitmap.Decode(png);
    }

    private static int CountColor(SKBitmap b, SKColor c, SKRectI area)
    {
        int n = 0;
        for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++)
                if (b.GetPixel(x, y) == c) n++;
        return n;
    }

    [Fact]
    public void Grid_is_absent_when_disabled()
    {
        using var on = Render(o => o.ShowGrid = true, "p12-grid-on");
        using var off = Render(o => o.ShowGrid = false, "p12-grid-off");
        var inside = SKRectI.Create(200, 200, 200, 120);           // intérieur de la feuille, loin du cadre et du cartouche
        var paper = Theme.Light.Paper;
        CountColor(off, paper, inside).Should().Be(inside.Width * inside.Height);
        CountColor(on, paper, inside).Should().BeLessThan(inside.Width * inside.Height);
    }

    [Fact]
    public void Rulers_are_drawn_on_top_and_left_only_when_enabled()
    {
        using var plain = Render(o => o.ShowGrid = false, "p12-rulers-off");
        using var ruled = Render(o => { o.ShowGrid = false; o.ShowRulers = true; }, "p12-rulers-on");
        var top = SKRectI.Create(SceneRenderer.RulerSize, 0, W - SceneRenderer.RulerSize, SceneRenderer.RulerSize);
        var left = SKRectI.Create(0, SceneRenderer.RulerSize, SceneRenderer.RulerSize, H - SceneRenderer.RulerSize);
        var ink = Theme.Light.Muted;
        CountColor(ruled, ink, top).Should().BeGreaterThan(100, "graduations de la règle du haut");
        CountColor(ruled, ink, left).Should().BeGreaterThan(100, "graduations de la règle de gauche");
        // hors des bandes : image identique pixel pour pixel
        for (int x = SceneRenderer.RulerSize; x < W; x += 7)
            for (int y = SceneRenderer.RulerSize; y < H; y += 7)
                ruled.GetPixel(x, y).Should().Be(plain.GetPixel(x, y));
        // origine −10 mm à 2 px/mm : x = 0 mm tombe à 20 px ; pas mineur 5 mm (10 px), trait majeur (10 px de haut) tous les 10 pas
        CountColor(ruled, ink, SKRectI.Create(19, 9, 3, 8)).Should().BeGreaterThan(0, "trait majeur à x = 0 mm");
        CountColor(ruled, ink, SKRectI.Create(29, 9, 3, 4)).Should().Be(0, "trait mineur à x = 5 mm : 4 px de haut seulement");
    }
}
