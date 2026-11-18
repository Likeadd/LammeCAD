using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using VoltCAD.Domain.Drawing;
using VoltCAD.Domain.Printing;

namespace VoltCAD.UI.Printing;

/// <summary>
/// Paginateur d'impression <b>vectoriel</b> : chaque page est un <see cref="DrawingVisual"/> peint depuis le <see cref="FolioDrawing"/> avec la mise en page
/// de sa <see cref="PrintPage"/> ; la taille de page suit <see cref="PrintPage.PaperWidth"/> × <see cref="PrintPage.PaperHeight"/> (mm → 1/96 pouce).
/// Aucune dépendance à une imprimante : testable par <c>RenderTargetBitmap</c>.
/// </summary>
public sealed class FolioPaginator : DocumentPaginator
{
    private readonly IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> _pages;
    private readonly bool _monochrome;

    public FolioPaginator(IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, bool monochrome)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
        _monochrome = monochrome;
        PageSize = pages.Count > 0 ? SizeOf(pages[0].Page) : new Size(793.7, 1122.5);
    }

    public static Size SizeOf(PrintPage p) => new(p.PaperWidth * WpfDrawingPainter.DipPerMm, p.PaperHeight * WpfDrawingPainter.DipPerMm);

    public override bool IsPageCountValid => true;
    public override int PageCount => _pages.Count;
    public override Size PageSize { get; set; }
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= _pages.Count) return DocumentPage.Missing;
        var (drawing, page) = _pages[pageNumber];
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) WpfDrawingPainter.PaintPage(dc, drawing, page, _monochrome);
        var size = SizeOf(page);
        return new DocumentPage(visual, size, new Rect(size), new Rect(size));
    }
}
