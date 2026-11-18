using SkiaSharp;
using VoltCAD.Application.Exchange;
using VoltCAD.Domain.Drawing;
using VoltCAD.Domain.Printing;

namespace VoltCAD.Rendering;

/// <summary>
/// Export PDF vectoriel des pages imprimées (<c>SKDocument.CreatePdf</c>) dans un flux fourni : aucune image tramée, aucun lien, aucun script, aucun
/// fichier joint ; une page par <see cref="PrintPage"/> (points = mm × 72 / 25,4) ; police Arial incorporée (sous-ensemble) ; annulation entre les pages.
/// Rien n'est écrit dans un fichier par le Rendering.
/// </summary>
public sealed class PdfFolioExport : IFolioPdfWriter
{
    public const double PointsPerMm = 72.0 / 25.4;
    /// <summary>Limite de taille de page PDF : 14 400 unités = 5 080 mm.</summary>
    public const double MaxPageMm = 5080;
    private readonly bool _monochrome;

    public PdfFolioExport(bool monochrome = false) => _monochrome = monochrome;

    public void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(metadata);
        if (pages.Count == 0) throw new ArgumentException("aucune page à exporter", nameof(pages));
        foreach (var (_, p) in pages)
            if (p.PaperWidth > MaxPageMm || p.PaperHeight > MaxPageMm)
                throw new InvalidOperationException($"page de {p.PaperWidth:0.#} × {p.PaperHeight:0.#} mm : au-delà de la limite PDF de {MaxPageMm:0} mm (choisissez un papier plus petit avec « ajuster »)");
        cancel.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream();
        using var wstream = new SKManagedWStream(buffer, false);
        var meta = new SKDocumentPdfMetadata
        {
            Title = metadata.Title, Creator = metadata.Creator, Producer = metadata.Creator,
            Creation = metadata.Created.UtcDateTime, Modified = metadata.Created.UtcDateTime,
        };
        using var doc = SKDocument.CreatePdf(wstream, meta);
        using var painter = new DrawingPainter(_monochrome || monochrome);
        foreach (var (drawing, page) in pages)
        {
            if (cancel.IsCancellationRequested)
            {
                doc.Abort();
                cancel.ThrowIfCancellationRequested();
            }
            var canvas = doc.BeginPage((float)(page.PaperWidth * PointsPerMm), (float)(page.PaperHeight * PointsPerMm));
            canvas.Scale((float)PointsPerMm);
            painter.PaintPage(canvas, drawing, page);
            doc.EndPage();
        }
        doc.Close();
        wstream.Flush();
        var fixedPdf = PdfMediaBoxFix.Apply(buffer.ToArray(), pages.Select(p => (Math.Round(p.Page.PaperWidth * PointsPerMm, 2), Math.Round(p.Page.PaperHeight * PointsPerMm, 2))).ToList());
        stream.Write(fixedPdf);
    }
}
