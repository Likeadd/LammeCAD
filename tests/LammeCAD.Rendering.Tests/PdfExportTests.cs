using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Printing;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Doré G6 : export PDF vectoriel des folios, tailles de page, absence d'image, métadonnées, annulation.</summary>
public class PdfExportTests
{
    private static Folio F(double w, double h, int n) => new() { Id = EntityId.New(), Width = w, Height = h, Number = n, Name = "F" + n };

    private static (List<(FolioDrawing, PrintPage)> Pages, string Pdf) Export(PrintSettings s, params Folio[] folios)
    {
        var job = PrintLayout.Plan(folios, s, "Projet P10");
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(p => (new FolioDrawing(p.FolioId, byId[p.FolioId].Width, byId[p.FolioId].Height,
            FolioDrawingBuilder.Build(byId[p.FolioId], new Entity[] { byId[p.FolioId] }, new Domain.Symbols.InMemorySymbolCatalog(), new DrawingInputs(null, null, null, folios.Length, TitleBlocks.Standard)).Items), p)).ToList();
        using var ms = new MemoryStream();
        new PdfFolioExport().Write(ms, pages, new PdfMetadata("Projet P10", "LammeCAD", new DateTimeOffset(2026, 11, 18, 0, 0, 0, TimeSpan.Zero)), CancellationToken.None);
        return (pages, Encoding.Latin1.GetString(ms.ToArray()));
    }

    private static List<(double W, double H)> MediaBoxes(string pdf) =>
        Regex.Matches(pdf, @"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();

    [Fact]
    public void G6_three_folios_in_folio_size_give_three_pages_with_exact_media_boxes_and_no_image()
    {
        var (pages, pdf) = Export(new PrintSettings { Paper = PaperKind.FolioSize }, F(420, 297, 1), F(210, 297, 2), F(420, 297, 3));
        pages.Should().HaveCount(3);
        pdf.Should().StartWith("%PDF-");
        var boxes = MediaBoxes(pdf);
        boxes.Should().HaveCount(3);
        boxes[0].W.Should().BeApproximately(1190.55, 0.01); boxes[0].H.Should().BeApproximately(841.89, 0.01);
        boxes[1].W.Should().BeApproximately(595.28, 0.01); boxes[1].H.Should().BeApproximately(841.89, 0.01);
        boxes[2].W.Should().BeApproximately(1190.55, 0.01);
        pdf.Should().NotContain("/Subtype /Image").And.NotContain("/Subtype/Image").And.NotContain("/JavaScript").And.NotContain("/URI").And.NotContain("/EmbeddedFile");
    }

    [Fact]
    public void Review_m10_a_title_that_looks_like_a_media_box_does_not_disable_the_exact_page_sizes()
    {
        var folios = new[] { F(420, 297, 1), F(210, 297, 2) };
        var job = PrintLayout.Plan(folios, new PrintSettings { Paper = PaperKind.FolioSize }, "Projet");
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(p => (new FolioDrawing(p.FolioId, byId[p.FolioId].Width, byId[p.FolioId].Height,
            FolioDrawingBuilder.Build(byId[p.FolioId], new Entity[] { byId[p.FolioId] }, new Domain.Symbols.InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 2, TitleBlocks.Standard)).Items), p)).ToList();
        const string evil = "/Type /Page /MediaBox [0 0 595 842]";
        using var ms = new MemoryStream();
        new PdfFolioExport().Write(ms, pages, new PdfMetadata(evil, "LammeCAD", new DateTimeOffset(2026, 11, 18, 0, 0, 0, TimeSpan.Zero)), CancellationToken.None);
        var pdf = Encoding.Latin1.GetString(ms.ToArray());
        pdf.Should().Contain("/MediaBox [0 0 1190.55 841.89]").And.Contain("/MediaBox [0 0 595.28 841.89]");
        pdf.Should().Contain("(" + evil + ")", "le titre reste intact");
        // startxref désigne bien la table xref après les décalages
        int sx = int.Parse(Regex.Match(pdf, @"startxref\n(\d+)\n").Groups[1].Value, CultureInfo.InvariantCulture);
        pdf[sx..].Should().StartWith("xref");
    }

    [Fact]
    public void Metadata_title_and_creator_are_written()
    {
        var (_, pdf) = Export(new PrintSettings { Paper = PaperKind.FolioSize }, F(420, 297, 1));
        pdf.Should().Contain("Projet P10").And.Contain("LammeCAD");
        pdf.Should().Contain("2026");
    }

    [Fact]
    public void Same_batch_fitted_on_a4_gives_a4_landscape_or_portrait_by_auto_orientation()
    {
        var (_, pdf) = Export(new PrintSettings(), F(420, 297, 1), F(210, 297, 2), F(420, 297, 3));
        var b = MediaBoxes(pdf);
        b.Should().HaveCount(3);
        b[0].W.Should().BeApproximately(841.89, 0.01); b[0].H.Should().BeApproximately(595.28, 0.01);
        b[1].W.Should().BeApproximately(595.28, 0.01); b[1].H.Should().BeApproximately(841.89, 0.01);
    }

    [Fact]
    public void Tiled_job_gives_one_pdf_page_per_tile_still_without_image()
    {
        var (pages, pdf) = Export(new PrintSettings { Scale = ScaleMode.Fixed }, F(420, 297, 1));
        pages.Should().HaveCount(4);
        MediaBoxes(pdf).Should().HaveCount(4);
        pdf.Should().NotContain("/Subtype /Image");
    }

    [Fact]
    public void Folio_over_5080_mm_is_refused_in_folio_size_but_accepted_fitted_on_a4()
    {
        var big = F(5081, 1000, 1);
        FluentActions.Invoking(() => Export(new PrintSettings { Paper = PaperKind.FolioSize }, big)).Should().Throw<InvalidOperationException>().WithMessage("*5080*");
        Export(new PrintSettings(), big).Pdf.Should().StartWith("%PDF-");
    }

    [Fact]
    public void Cancellation_before_or_between_pages_throws_and_the_caller_keeps_control_of_the_stream()
    {
        var folios = new[] { F(420, 297, 1), F(420, 297, 2) };
        var job = PrintLayout.Plan(folios, new PrintSettings(), "P");
        var pages = job.Pages.Select((p, i) => (new FolioDrawing(p.FolioId, 420, 297, ValueList<DrawItem>.Empty), p)).ToList();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var ms = new MemoryStream();
        FluentActions.Invoking(() => new PdfFolioExport().Write(ms, pages, new PdfMetadata("t", "LammeCAD", DateTimeOffset.UnixEpoch), cts.Token)).Should().Throw<OperationCanceledException>();
        ms.Length.Should().Be(0);
    }

    [Fact]
    public void Empty_page_list_is_refused()
    {
        FluentActions.Invoking(() => new PdfFolioExport().Write(new MemoryStream(), Array.Empty<(FolioDrawing, PrintPage)>(), new PdfMetadata("t", "c", DateTimeOffset.UnixEpoch), CancellationToken.None))
            .Should().Throw<ArgumentException>();
    }
}

public class PdfXrefTests
{
    [Fact]
    public void After_the_media_box_fix_every_xref_entry_still_points_at_its_object_and_startxref_at_the_table()
    {
        var f = new Folio { Id = EntityId.New(), Width = 420, Height = 297, Number = 1, Name = "F" };
        var job = PrintLayout.Plan(new[] { f }, new PrintSettings { Paper = PaperKind.FolioSize }, "P");
        var pages = job.Pages.Select(p => (new FolioDrawing(f.Id, 420, 297, ValueList<DrawItem>.Empty), p)).ToList();
        using var ms = new MemoryStream();
        new PdfFolioExport().Write(ms, pages, new PdfMetadata("t", "LammeCAD", DateTimeOffset.UnixEpoch), CancellationToken.None);
        var pdf = Encoding.Latin1.GetString(ms.ToArray());
        int sx = pdf.LastIndexOf("startxref\n", StringComparison.Ordinal);
        int start = int.Parse(pdf[(sx + 10)..].Split('\n')[0], CultureInfo.InvariantCulture);
        pdf[start..].Should().StartWith("xref\n0 ");
        var header = Regex.Match(pdf[start..], @"^xref\n0 (\d+)\n");
        int n = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
        for (int i = 1; i < n; i++)
        {
            var line = pdf.Substring(start + header.Length + (i * 20), 20);
            int off = int.Parse(line[..10], CultureInfo.InvariantCulture);
            pdf[off..].Should().StartWith($"{i} 0 obj");
        }
    }
}
