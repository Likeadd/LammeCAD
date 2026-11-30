using FluentAssertions;
using SkiaSharp;
using VoltCAD.Application.Reports;
using VoltCAD.Application.Scene;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Reports;
using VoltCAD.TestSupport;
using Xunit;

namespace VoltCAD.Rendering.Tests;

/// <summary>P24 : plan de bornier à bornes à étages et pont sur plusieurs pages, rendus par Skia raster (PNG dans artifacts/report-shots/).</summary>
public class TerminalPlanStagesRenderTests
{
    private const double Scale = 2;

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "VoltCAD.slnx"))) d = d.Parent;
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

    private static Camera CameraAt()
    {
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Scale);
        return cam;
    }
}
