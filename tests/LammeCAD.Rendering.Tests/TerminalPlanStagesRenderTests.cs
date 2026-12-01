using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>P24 : plan de bornier à bornes à étages et pont sur plusieurs pages, rendus par Skia raster (PNG dans artifacts/report-shots/).</summary>
public class TerminalPlanStagesRenderTests
{
    private const double Scale = 2;

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static int Ink(SKBitmap bmp, double x0, double y0, double x1, double y1)
    {
        int n = 0;
        for (int x = (int)(x0 * Scale); x < (int)(x1 * Scale) && x < bmp.Width; x++)
            for (int y = (int)(y0 * Scale); y < (int)(y1 * Scale) && y < bmp.Height; y++)
            {
                var c = bmp.GetPixel(x, y);
                if (Math.Abs(c.Red - 255) + Math.Abs(c.Green - 255) + Math.Abs(c.Blue - 255) > 120) n++;
            }
        return n;
    }

    [Fact]
    public void A_two_stage_strip_with_a_bridge_over_two_pages_is_rendered()
    {
        var p = new EndFolioProject();
        var x3 = p.Terminals.CreateStrip("X3");
        var terms = p.Terminals.AddTerminals(x3.Id, 60, levels: 2);
        p.Terminals.SetBridge(new[] { terms[20].Id, terms[40].Id }, "P1", 1);
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.TerminalPlan }));

        var pages = p.GroupFolios(p.StripGroup(x3));
        pages.Count.Should().BeGreaterThan(1);
        foreach (var (folio, i) in pages.Select((f, i) => (f, i)))
        {
            using var index = new SceneIndex(p.Doc, p.Catalog);
            var png = new SceneRenderer(p.Doc, index).RenderPng(folio.Id, (int)(folio.Width * Scale), (int)(folio.Height * Scale), CameraAt(), new RenderOptions { ShowGrid = false });
            var dir = Path.Combine(Root(), "artifacts", "report-shots");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, $"bornier-etages-p{i + 1}.png"), png);
            using var bmp = SKBitmap.Decode(png);
            Ink(bmp, 40, 110, 400, 190).Should().BeGreaterThan(1000, $"page {i + 1} : réglette à étages");
        }

        var texts = p.Doc.All<TextItem>().Where(t => pages.Any(f => f.Id == t.FolioId)).Select(t => t.Text).ToList();
        texts.Should().Contain("P1 → 2");
        texts.Should().Contain("← 1 P1");
    }

    [Fact]
    public void A_six_stage_strip_keeps_every_stage_readable_and_fits_the_page_height()
    {
        var p = new EndFolioProject();
        var x4 = p.Terminals.CreateStrip("X4");
        p.Terminals.AddTerminals(x4.Id, 3, levels: 6);
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.TerminalPlan }));

        var folio = p.GroupFolios(p.StripGroup(x4)).Should().ContainSingle().Subject;
        var onPage = p.Doc.All<GraphicShape>().Where(s => s.FolioId == folio.Id).ToList();
        onPage.SelectMany(s => s.Points).Should().OnlyContain(pt => pt.Y >= 0 && pt.Y <= folio.Height - 30, "bandes et réglette tiennent dans le format");
        onPage.Where(s => s.Kind == ShapeKind.Rect).Select(s => Math.Round(s.Points[0].Y, 3)).Distinct().Count().Should().BeGreaterThanOrEqualTo(6, "six étages, aucun replié dans la 4e colonne");

        using var index = new SceneIndex(p.Doc, p.Catalog);
        var png = new SceneRenderer(p.Doc, index).RenderPng(folio.Id, (int)(folio.Width * Scale), (int)(folio.Height * Scale), CameraAt(), new RenderOptions { ShowGrid = false });
        var dir = Path.Combine(Root(), "artifacts", "report-shots");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "bornier-6-etages.png"), png);
        using var bmp = SKBitmap.Decode(png);
        Ink(bmp, 20, 20, folio.Width - 20, folio.Height - 30).Should().BeGreaterThan(1000);
    }

    private static Camera CameraAt()
    {
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Scale);
        return cam;
    }
}
