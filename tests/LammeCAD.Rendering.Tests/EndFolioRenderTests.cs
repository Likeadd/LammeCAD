using FluentAssertions;
using SkiaSharp;
using System.Text;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Printing;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Folios de fin de dossier (P20/b) rendus par Skia raster (cadre et cartouche du projet compris) : PNG dans artifacts/report-shots/.</summary>
public class EndFolioRenderTests
{
    private const double Scale = 2;   // px/mm

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static SKBitmap Render(EndFolioProject p, Folio folio, string name, Point2? origin = null, double zoom = Scale, int? width = null, int? height = null)
    {
        using var index = new SceneIndex(p.Doc, p.Catalog);
        var renderer = new SceneRenderer(p.Doc, index);
        var cam = new Camera();
        cam.SetView(origin ?? new Point2(0, 0), zoom);
        int w = width ?? (int)(folio.Width * Scale), h = height ?? (int)(folio.Height * Scale);
        var png = renderer.RenderPng(folio.Id, w, h, cam, new RenderOptions { ShowGrid = false });
        png.Length.Should().BeGreaterThan(3000);
        var dir = Path.Combine(Root(), "artifacts", "report-shots");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return SKBitmap.Decode(png);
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
    public void Every_generated_type_renders_with_frame_and_title_block()
    {
        var p = new EndFolioProject(terminals: 70);
        // un second folio dessiné et des folios plus nombreux pour un sommaire réaliste
        using (var tx = p.Doc.Begin("folios")) { for (int i = 2; i <= 6; i++) tx.Add(new Folio { Id = EntityId.New(), Name = $"Schéma {i}", Number = i, Title = $"Distribution {i}" }); tx.Commit(); }
        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds));

        var shots = new (string Name, Folio Folio)[]
        {
            ("sommaire", p.GroupFolios("summary")[0]),
            ("bornier-x1-p1", p.GroupFolios(p.StripGroup(p.X1))[0]),
            ("bornier-x1-p2", p.GroupFolios(p.StripGroup(p.X1))[1]),
            ("bornier-x2", p.GroupFolios(p.StripGroup(p.X2))[0]),
            ("nomenclature", p.GroupFolios("bom")[0]),
            ("cables", p.GroupFolios("cables")[0]),
            ("fils-p1", p.GroupFolios("wires")[0]),
            ("fils-p3", p.GroupFolios("wires")[2]),
        };
        foreach (var (name, folio) in shots)
        {
            using var bmp = Render(p, folio, name);
            bmp.Width.Should().Be(840);
            Ink(bmp, 0, 0, 420, 297).Should().BeGreaterThan(5000, name + " : dessin non vide");
            Ink(bmp, 15, 40, 405, 250).Should().BeGreaterThan(500, name + " : zone de contenu dessinée");
            Ink(bmp, 0, 247, 420, 297).Should().BeGreaterThan(500, name + " : cartouche du projet");
        }
    }

    [Fact]
    public void Terminal_plan_draws_the_strip_in_the_middle_and_connections_above_and_below()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.TerminalPlan }));
        using var bmp = Render(p, p.GroupFolios(p.StripGroup(p.X1))[0], "bornier-x1-reglette");

        using var detail = Render(p, p.GroupFolios(p.StripGroup(p.X1))[0], "bornier-x1-detail", new Point2(10, 60), 6, 1260, 840);
        Ink(detail, 0, 0, 210, 140).Should().BeGreaterThan(0);
        Ink(bmp, 40, 125, 400, 165).Should().BeGreaterThan(1000, "réglette de bornes au milieu");
        Ink(bmp, 40, 50, 400, 120).Should().BeGreaterThan(200, "raccordements amont (texte vertical)");
        Ink(bmp, 40, 170, 400, 240).Should().BeGreaterThan(200, "raccordements aval (texte vertical)");
    }

    [Fact]
    public void A4_landscape_format_is_rendered_too()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Cables, EndFolioKind.Wires }, Format: new LammeCAD.Domain.Terminals.GeneratedFolioOptions(297, 210)));
        var folio = p.GroupFolios("wires")[0];
        using var bmp = Render(p, folio, "fils-a4-p1");
        bmp.Width.Should().Be(594);
        bmp.Height.Should().Be(420);
        Ink(bmp, 15, 28, 282, 150).Should().BeGreaterThan(500);
    }

    [Fact]
    public void Minimal_cover_summary_and_bom_have_no_reference_grid()
    {
        var p = new EndFolioProject();
        using (var tx = p.Doc.Begin("palette"))
        {
            tx.Update(p.Doc.Info! with { Settings = p.Doc.Info!.Settings.With(DrawingThemes.PresetKey, "vert").With(TitleBlocks.SettingTemplate, "minimal") });
            tx.Commit();
        }
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Cover, EndFolioKind.Summary, EndFolioKind.Bom }));
        foreach (var group in new[] { "cover", "summary", "bom" })
        {
            var folio = p.GroupFolios(group)[0];
            using var bmp = Render(p, folio, "minimal-" + group);
            // bande des repères de colonnes (entre le bord extérieur et le bord intérieur du haut) : vide
            Ink(bmp, FolioFrame.OuterMargin + 1, FolioFrame.OuterMargin + 0.5, folio.Width - FolioFrame.OuterMargin - 1, FolioFrame.InnerMargin - 1).Should().Be(0, $"{group} : pas de grille de repérage");
        }
    }

    [Fact]
    public void Generated_folios_are_exported_to_pdf_like_any_other_folio()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds));
        var folios = p.Doc.Folios.ToList();
        var entities = p.Doc.Entities.ToList();
        var job = PrintLayout.Plan(folios, new PrintSettings { Paper = PaperKind.FolioSize }, "Exemple");
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(pg => (new FolioDrawing(pg.FolioId, byId[pg.FolioId].Width, byId[pg.FolioId].Height,
            FolioDrawingBuilder.Build(byId[pg.FolioId], entities, p.Catalog, new DrawingInputs(null, null, null, folios.Count, TitleBlocks.Standard)).Items), pg)).ToList();
        using var ms = new MemoryStream();

        new PdfFolioExport().Write(ms, pages, new PdfMetadata("Exemple", "LammeCAD", new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero)), CancellationToken.None);

        pages.Should().HaveCount(folios.Count);
        Encoding.Latin1.GetString(ms.ToArray()).Should().StartWith("%PDF-");
        ms.Length.Should().BeGreaterThan(20_000);
        var cableFolio = p.GroupFolios("cables")[0];
        pages.Single(pg => pg.Item1.FolioId == cableFolio.Id).Item1.Items.Count.Should().BeGreaterThan(100, "le tableau des câbles est dessiné dans la page PDF");
    }
}
