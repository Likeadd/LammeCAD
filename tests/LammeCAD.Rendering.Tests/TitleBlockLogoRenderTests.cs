using System.Text;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Printing;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Logo et tableau de révisions : rendu raster → PNG (écran, papier), PDF vectoriel avec image, image illisible tolérée.</summary>
public class TitleBlockLogoRenderTests
{
    private const double Px = 2;   // pixels par mm

    /// <summary>PNG réel 40 × 20 : moitié gauche rouge, moitié droite bleue.</summary>
    private static byte[] RealPng()
    {
        using var bmp = new SKBitmap(40, 20);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Red);
            using var p = new SKPaint { Color = SKColors.Blue };
            c.DrawRect(20, 0, 20, 20, p);
        }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static Entity[] Project(out Folio folio, bool withLogo, bool withRevisions)
    {
        var logo = ImageFormats.Create(RealPng(), "logo.png").Value!;
        var settings = ValueMap.Empty.With(TitleBlocks.SettingTemplate, "full");
        if (withLogo) settings = settings.With(TitleBlocks.SettingLogo, logo.Id.ToString());
        var revs = withRevisions
            ? ValueList.Of(new DrawingRevision("A", "2026-01-05", "Alice", "Première émission", ValueMap.Empty), new DrawingRevision("B", "2026-02-09", "Bob", "Ajout du départ moteur", ValueMap.Empty))
            : default;
        folio = new Folio { Id = EntityId.New(), Name = "Folio 1", Number = 1, Revision = "B" };
        return new Entity[] { new ProjectInfo { Id = EntityId.New(), Name = "Projet", Settings = settings, Revisions = revs }, folio, logo };
    }

    private static SKBitmap Paper(Entity[] entities, Folio folio)
    {
        var drawing = FolioDrawingBuilder.Build(folio, entities, new InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 1, TitleBlocks.Full));
        var png = DrawingPainter.RenderPng(drawing, Px);
        Save(png, "p22-cartouche-" + (entities.OfType<ProjectInfo>().Single().Settings.ContainsKey(TitleBlocks.SettingLogo) ? "logo" : "sans-logo"));
        return SKBitmap.Decode(png);
    }

    private static void Save(byte[] png, string name)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        var dir = Path.Combine(d!.FullName, "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
    }

    /// <summary>Pixel au centre d'une fraction du cadre du logo : le cadre (28 × 22 mm) est à (1, 41) dans le cartouche 180 × 64 posé à 15 mm des bords.</summary>
    private static SKColor LogoPixel(SKBitmap bmp, double fx, double fy)
    {
        double x0 = 420 - 15 - 180 + 1, y0 = 297 - 15 - 64 + 41;
        // image 40 × 20 ajustée à 28 × 22 : 28 × 14 mm centrée verticalement (y0 + 4)
        return bmp.GetPixel((int)((x0 + (28 * fx)) * Px), (int)((y0 + 4 + (14 * fy)) * Px));
    }

    private static bool Near(SKColor c, SKColor e) => Math.Abs(c.Red - e.Red) < 40 && Math.Abs(c.Green - e.Green) < 40 && Math.Abs(c.Blue - e.Blue) < 40;

    [Fact]
    public void Logo_is_painted_in_its_frame_keeping_proportions()
    {
        var entities = Project(out var folio, withLogo: true, withRevisions: false);
        using var bmp = Paper(entities, folio);
        Near(LogoPixel(bmp, 0.25, 0.5), SKColors.Red).Should().BeTrue("moitié gauche rouge");
        Near(LogoPixel(bmp, 0.75, 0.5), SKColors.Blue).Should().BeTrue("moitié droite bleue");
        // au-dessus de l'image ajustée (marge de 4 mm du cadre) : fond blanc, pas d'étirement
        double x0 = 420 - 15 - 180 + 1, y0 = 297 - 15 - 64 + 41;
        Near(bmp.GetPixel((int)((x0 + 14) * Px), (int)((y0 + 1.5) * Px)), SKColors.White).Should().BeTrue();
    }

    [Fact]
    public void Without_a_logo_the_frame_stays_empty_and_the_rest_of_the_title_block_is_identical()
    {
        using var with = Paper(Project(out var f1, true, false), f1);
        using var without = Paper(Project(out var f2, false, false), f2);
        Near(LogoPixel(without, 0.25, 0.5), SKColors.White).Should().BeTrue();
        with.Bytes.AsSpan().SequenceEqual(without.Bytes).Should().BeFalse();
        // hors du cadre du logo : mêmes pixels (ligne du haut du cartouche, 10 mm au-dessus du logo)
        int y = (int)((297 - 15 - 64 + 10) * Px);
        for (int x = (int)((420 - 15 - 180) * Px); x < (int)((420 - 15) * Px); x++)
            with.GetPixel(x, y).Should().Be(without.GetPixel(x, y));
    }

    [Fact]
    public void Revision_table_changes_the_raster_and_lists_most_recent_first()
    {
        var withRev = Project(out var f1, true, true);
        var drawing = FolioDrawingBuilder.Build(f1, withRev, new InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 1, TitleBlocks.Full));
        var texts = drawing.Items.OfType<DrawText>().Where(t => t.Layer == TitleBlocks.Layer).Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "Ajout du départ moteur", "Première émission", "Alice", "Bob" });
        texts.IndexOf("Ajout du départ moteur").Should().BeLessThan(texts.IndexOf("Première émission"));
        using var a = Paper(withRev, f1);
        using var b = Paper(Project(out var f2, true, false), f2);
        a.Bytes.AsSpan().SequenceEqual(b.Bytes).Should().BeFalse();
    }

    [Fact]
    public void Screen_renderer_shows_the_same_logo_as_the_paper_drawing()
    {
        var entities = Project(out var folio, true, true);
        var doc = new ProjectDocument();
        doc.Load(entities);
        var r = new SceneRenderer(doc, new SceneIndex(doc, new InMemorySymbolCatalog()));
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var png = r.RenderPng(folio.Id, (int)(420 * Px), (int)(297 * Px), cam, new RenderOptions { ShowGrid = false });
        Save(png, "p22-cartouche-ecran");
        using var bmp = SKBitmap.Decode(png);
        Near(LogoPixel(bmp, 0.25, 0.5), SKColors.Red).Should().BeTrue();
        Near(LogoPixel(bmp, 0.75, 0.5), SKColors.Blue).Should().BeTrue();
    }

    [Fact]
    public void Unreadable_image_bytes_draw_nothing_and_do_not_throw()
    {
        // en-tête valide pour le contrôle du domaine mais octets non décodables : le rendu ignore l'image
        var broken = ImageFormats.Create(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 40, 0, 0, 0, 20, 8, 2, 0, 0, 0, 0, 0, 0, 0 }, "x.png").Value!;
        var entities = Project(out var folio, true, false);
        entities[2] = broken with { Id = entities.OfType<ImageAsset>().Single().Id };
        var act = () => Paper(entities, folio);
        act.Should().NotThrow();
    }

    [Fact]
    public void Pdf_embeds_the_logo_only_when_there_is_one()
    {
        string Pdf(bool logo)
        {
            var entities = Project(out var folio, logo, true);
            var d = FolioDrawingBuilder.Build(folio, entities, new InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 1, TitleBlocks.Full));
            var page = PrintLayout.Plan(new[] { folio }, new PrintSettings { Paper = PaperKind.FolioSize }, "P").Pages.Single();
            using var ms = new MemoryStream();
            new PdfFolioExport().Write(ms, new List<(FolioDrawing, PrintPage)> { (d, page) }, new PdfMetadata("P", "LammeCAD", new DateTimeOffset(2026, 11, 18, 0, 0, 0, TimeSpan.Zero)), CancellationToken.None);
            return Encoding.Latin1.GetString(ms.ToArray());
        }
        var with = Pdf(true);
        with.Should().StartWith("%PDF-");
        (with.Contains("/Subtype /Image") || with.Contains("/Subtype/Image")).Should().BeTrue("le logo est une image du PDF");
        var without = Pdf(false);
        (without.Contains("/Subtype /Image") || without.Contains("/Subtype/Image")).Should().BeFalse();
    }

    [Fact]
    public void Print_service_drawing_carries_the_logo_set_by_the_editor()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new PrintService(doc, new InMemorySymbolCatalog());
        svc.SetTitleBlock(TitleBlocks.Full, new Dictionary<string, string>());
        new TitleBlockEditor(doc).SetLogo(RealPng(), "logo.png");
        var drawing = svc.Drawing(doc.Folios.First());
        using var bmp = SKBitmap.Decode(DrawingPainter.RenderPng(drawing, Px));
        Near(LogoPixel(bmp, 0.25, 0.5), SKColors.Red).Should().BeTrue();
    }
}
