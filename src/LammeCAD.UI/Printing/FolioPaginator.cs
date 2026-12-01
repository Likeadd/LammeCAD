using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Printing;

namespace LammeCAD.UI.Printing;

/// <summary>
/// Paginateur d'impression <b>vectoriel</b> : chaque page est un <see cref="DrawingVisual"/> peint depuis le <see cref="FolioDrawing"/> avec la mise en page
/// de sa <see cref="PrintPage"/> ; la taille de page suit <see cref="PrintPage.PaperWidth"/> × <see cref="PrintPage.PaperHeight"/> (mm → 1/96 pouce).
/// Aucune dépendance à une imprimante : testable par <c>RenderTargetBitmap</c>.
/// </summary>
public sealed class FolioPaginator : DocumentPaginator
{
    private readonly IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> _pages;
    private readonly bool _monochrome;
    /// <summary>Logo et images décodés une fois pour toute l'impression, pas à chaque page.</summary>
    private readonly WpfImageCache _images = new();

    /// <summary>Cache d'images de cette impression (diagnostic/tests).</summary>
    public WpfImageCache Images => _images;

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
        using (var dc = visual.RenderOpen()) WpfDrawingPainter.PaintPage(dc, drawing, page, _monochrome, _images);
        var size = SizeOf(page);
        return new DocumentPage(visual, size, new Rect(size), new Rect(size));
    }
}
