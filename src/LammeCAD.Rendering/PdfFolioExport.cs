using SkiaSharp;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;

namespace LammeCAD.Rendering;

/// <summary>
/// Export PDF vectoriel des pages imprimées (<c>SKDocument.CreatePdf</c>) dans un flux fourni : aucune image tramée, aucun script ; liens internes et signets seulement sur demande, aucun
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

    public void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome = false) =>
        Write(stream, pages, metadata, cancel, monochrome, null);

    /// <summary>
    /// Avec <paramref name="navigation"/> : signets (un par folio, vers sa première page), liens internes sur les renvois croisés
    /// (<see cref="DrawPlacement.LayerXref"/>) vers la première page du folio cité, PDF/A-2b demandé à Skia. Nul : PDF sans lien ni signet.
    /// </summary>
    public void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome, PdfNavigation? navigation)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(metadata);
        if (pages.Count == 0) throw new ArgumentException("aucune page à exporter", nameof(pages));
        foreach (var (_, p) in pages)
            if (p.PaperWidth > MaxPageMm || p.PaperHeight > MaxPageMm)
                throw new InvalidOperationException($"page de {p.PaperWidth:0.#} × {p.PaperHeight:0.#} mm : au-delà de la limite PDF de {MaxPageMm:0} mm (choisissez un papier plus petit avec « ajuster »)");
        cancel.ThrowIfCancellationRequested();
        var sizes = pages.Select(p => (Math.Round(p.Page.PaperWidth * PointsPerMm, 2), Math.Round(p.Page.PaperHeight * PointsPerMm, 2))).ToList();
        // Skia retourne l'axe vertical sur la hauteur ARRONDIE au point (841,89 → 842) : une fois la MediaBox remise à la taille exacte, le dessin
        // serait décalé de cet écart (jusqu'à 0,5 pt = 0,18 mm). On le compense ; si la MediaBox ne peut pas être corrigée, on redessine sans compensation.
        var fixedPdf = PdfMediaBoxFix.Apply(Render(pages, metadata, cancel, monochrome, navigation, compensate: true), sizes, out bool fixedBoxes);
        if (!fixedBoxes) fixedPdf = Render(pages, metadata, cancel, monochrome, navigation, compensate: false);
        if (navigation != null)
        {
            var bookmarks = navigation.Options.Bookmarks ? Bookmarks(pages, navigation) : [];
            var links = navigation.Options.Links ? Links(pages, navigation) : [];
            fixedPdf = WithNavigation(fixedPdf, bookmarks, links, navigation.Warn, navigation.Files);
        }
        stream.Write(fixedPdf);
    }

    /// <summary>Hauteur de page telle que Skia l'écrit et la retourne (point entier le plus proche).</summary>
    internal static double SkiaPageHeight(double heightPt) => Math.Round(heightPt, MidpointRounding.AwayFromZero);

    private byte[] Render(IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome,
        PdfNavigation? navigation, bool compensate)
    {
        using var buffer = new MemoryStream();
        using var wstream = new SKManagedWStream(buffer, false);
        var meta = new SKDocumentPdfMetadata
        {
            Title = metadata.Title, Creator = metadata.Creator, Producer = metadata.Creator,
            Author = metadata.Author, Subject = metadata.Subject,
            Creation = metadata.Created.UtcDateTime, Modified = metadata.Created.UtcDateTime,
            PdfA = navigation?.Options.PdfA == true,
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
            float heightPt = (float)(page.PaperHeight * PointsPerMm);
            var canvas = doc.BeginPage((float)(page.PaperWidth * PointsPerMm), heightPt);
            if (compensate) canvas.Translate(0, (float)(SkiaPageHeight(heightPt) - Math.Round(page.PaperHeight * PointsPerMm, 2)));
            canvas.Scale((float)PointsPerMm);
            painter.PaintPage(canvas, drawing, page);
            doc.EndPage();
        }
        doc.Close();
        wstream.Flush();
        return buffer.ToArray();
    }

    /// <summary>
    /// Signets et liens ajoutés au PDF ; structure non reconnue (ou toute erreur d'analyse) : PDF d'origine rendu tel quel, avertissement transmis à
    /// <paramref name="warn"/> et à <see cref="System.Diagnostics.Trace"/>. La navigation ne fait jamais échouer l'export entier.
    /// </summary>
    internal static byte[] WithNavigation(byte[] pdf, IReadOnlyList<PdfBookmark> bookmarks, IReadOnlyList<PdfLinkAnnotation> links, Action<string>? warn,
        IReadOnlyList<PdfEmbeddedFile>? files = null)
    {
        try { return PdfNavigationPatch.Apply(pdf, bookmarks, links, files); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var message = "PDF exporté sans navigation : " + (ex is InvalidOperationException
                ? ex.Message
                : "structure PDF inattendue (" + ex.GetType().Name + ") : signets, liens et documents joints non ajoutés");
            System.Diagnostics.Trace.TraceWarning(message);
            warn?.Invoke(message);
            return pdf;
        }
    }

    /// <summary>Index de la première page de chaque folio exporté.</summary>
    private static Dictionary<EntityId, int> FirstPages(IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages)
    {
        var first = new Dictionary<EntityId, int>();
        for (int i = 0; i < pages.Count; i++) first.TryAdd(pages[i].Page.FolioId, i);
        return first;
    }

    /// <summary>
    /// Plan dans l'ordre des pages. Section › folio : chaque <b>suite contiguë</b> de folios d'une même section forme un signet de section (une section
    /// interrompue par une autre reparaît plus loin, jamais regroupée hors de l'ordre des pages) ; folio sans section : au premier niveau, à sa place.
    /// </summary>
    internal static List<PdfBookmark> Bookmarks(IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfNavigation nav)
    {
        var first = FirstPages(pages);
        var shown = nav.Folios.Where(f => first.ContainsKey(f.Id)).OrderBy(f => first[f.Id]).ToList();
        var result = new List<PdfBookmark>();
        for (int i = 0; i < shown.Count;)
        {
            var section = shown[i].Section;
            if (section.Length == 0) { result.Add(new PdfBookmark(shown[i].Label, first[shown[i].Id])); i++; continue; }
            var items = new List<PdfBookmark>();
            for (; i < shown.Count && string.Equals(shown[i].Section, section, StringComparison.Ordinal); i++)
                items.Add(new PdfBookmark(shown[i].Label, first[shown[i].Id]));
            result.Add(new PdfBookmark(section, items[0].Page, items));
        }
        return result;
    }

    private static List<PdfLinkAnnotation> Links(IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfNavigation nav)
    {
        var first = FirstPages(pages);
        var target = new Dictionary<string, (int Page, int Columns)>(StringComparer.Ordinal);   // numéro affiché du folio → (première page, colonnes) ; en cas de doublon, le premier
        foreach (var f in nav.Folios.Where(f => first.ContainsKey(f.Id)).OrderBy(f => first[f.Id]))
            target.TryAdd(f.Display.Length > 0 ? f.Display : f.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), (first[f.Id], f.Columns));
        var result = new List<PdfLinkAnnotation>();
        var face = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
        var fonts = new Dictionary<double, SKPaint>();
        try
        {
            for (int pi = 0; pi < pages.Count; pi++)
            {
                var (drawing, page) = pages[pi];
                var xrefs = drawing.Items.OfType<DrawText>().Where(t => t.Layer == DrawPlacement.LayerXref && t.AngleDeg == 0 && t.Text.Length > 0).ToList();
                double hPt = Math.Round(page.PaperHeight * PointsPerMm, 2);
                var clip = page.FolioClip;
                foreach (var t in xrefs)
                {
                    // colonne des emplacements d'un tableau de contacts : seul le texte le plus à droite d'une ligne peut être un renvoi (bornes « 13-14 » exclues)
                    if (xrefs.Any(o => !ReferenceEquals(o, t) && Math.Abs(o.Position.Y - t.Position.Y) < 0.05 && o.Position.X > t.Position.X)) continue;
                    var tokens = PdfXrefTokens.FindLabeled(t.Text, nav.Format);
                    if (tokens.Count == 0) continue;
                    if (!fonts.TryGetValue(t.Height, out var font)) fonts[t.Height] = font = new SKPaint { Typeface = face, TextSize = (float)t.Height };
                    double total = font.MeasureText(t.Text);
                    double x0 = t.Anchor is TextAnchor.TopRight or TextAnchor.MiddleRight or TextAnchor.BottomRight ? -total
                        : t.Anchor is TextAnchor.TopCenter or TextAnchor.Center or TextAnchor.BottomCenter ? -total / 2 : 0;
                    double dy = t.Anchor is TextAnchor.TopLeft or TextAnchor.TopCenter or TextAnchor.TopRight ? t.Height * 0.716
                        : t.Anchor is TextAnchor.MiddleLeft or TextAnchor.Center or TextAnchor.MiddleRight ? t.Height * 0.358 : 0;
                    foreach (var k in tokens)
                    {
                        if (!target.TryGetValue(k.Folio, out var dest) || k.Column < 1 || k.Column > dest.Columns) continue;
                        double left = x0 + font.MeasureText(t.Text[..k.Start]);
                        double right = left + font.MeasureText(t.Text.Substring(k.Start, k.Length));
                        // rectangle folio (mm) : ligne de base y + dy, hauteur de ligne 1,0 × corps (0,8 au-dessus, 0,2 au-dessous)
                        var a = PrintLayout.ToPaper(page, new Point2(t.Position.X + left, t.Position.Y + dy - (t.Height * 0.8)));
                        var b = PrintLayout.ToPaper(page, new Point2(t.Position.X + right, t.Position.Y + dy + (t.Height * 0.2)));
                        // limité à la partie visible de la page (tuiles) ; rectangle vide : pas de lien
                        var ca = PrintLayout.ToPaper(page, new Point2(clip.X, clip.Y));
                        var cb = PrintLayout.ToPaper(page, new Point2(clip.Right, clip.Bottom));
                        double lx = Math.Max(a.X, ca.X), rx = Math.Min(b.X, cb.X), ty = Math.Max(a.Y, ca.Y), by = Math.Min(b.Y, cb.Y);
                        if (rx - lx < 0.2 || by - ty < 0.2) continue;
                        result.Add(new PdfLinkAnnotation(pi, lx * PointsPerMm, hPt - (by * PointsPerMm), rx * PointsPerMm, hPt - (ty * PointsPerMm), dest.Page));
                    }
                }
            }
        }
        finally { foreach (var f in fonts.Values) f.Dispose(); }
        return result;
    }
}
