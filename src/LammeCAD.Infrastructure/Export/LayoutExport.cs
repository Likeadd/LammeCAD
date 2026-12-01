using System.Buffers.Binary;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Export de la liste d'implantation (Excel, CSV, PDF). La liste est la source unique (<see cref="LayoutTable"/>) ; les cellules sont du
/// texte (jamais un nombre) donc toujours neutralisées contre l'injection de formules par <see cref="ReportExport"/>. Le bandeau
/// <see cref="LayoutReport.Disclaimer"/> est la dernière ligne des tableurs et figure en en-tête de chaque page du PDF : les contrôles
/// sont géométriques, sur des seuils saisis, sans valeur normative. Écriture atomique.
/// </summary>
public static class LayoutExport
{
    public const string Title = "Liste d'implantation";

    /// <summary>Taille maximale du PNG du plan (entrée non fiable).</summary>
    public const long MaxPngBytes = 50L * 1024 * 1024;

    /// <summary>Plus grand nombre de pixels accepté pour le plan (garde contre les images piégées).</summary>
    public const long MaxPngPixels = 100_000_000;

    /// <summary>
    /// Table d'export : une ligne par élément, puis les anomalies qui ne se rattachent à aucune ligne (non placé, armoires en double…),
    /// puis le bandeau d'avertissement en dernière ligne.
    /// </summary>
    public static ExportTable From(LayoutTable t, LayoutReport r)
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(r);
        var rows = new List<ExportRow>();
        var items = t.Rows.Select(x => x.Item).ToHashSet();
        foreach (var row in t.Rows)
            rows.Add(new ExportRow(row.Cells().Select(c => new ExportCell(c)).ToList(), ExportRowKind.Data, Error: false, Warning: row.Issues.Length > 0));
        var loose = r.Issues.Where(i => !items.Contains(i.Subject) && (i.Other is not { } o || !items.Contains(o) || i.Kind is not (LayoutIssueKind.Overlap or LayoutIssueKind.GapViolation))).ToList();
        if (loose.Count > 0)
        {
            rows.Add(Blank(LayoutTable.Columns.Count, "Anomalies non rattachées à un élément", ExportRowKind.Group));
            foreach (var i in loose)
            {
                var cells = Enumerable.Repeat(ExportCell.Blank, LayoutTable.Columns.Count).ToArray();
                cells[2] = new ExportCell("Anomalie");
                cells[3] = new ExportCell(i.Detail);
                cells[LayoutTable.Columns.Count - 1] = new ExportCell(LayoutTable.Label(i));
                rows.Add(new ExportRow(cells, ExportRowKind.Data, Warning: true));
            }
        }
        rows.Add(Blank(LayoutTable.Columns.Count, LayoutReport.Disclaimer, ExportRowKind.Total));
        return new ExportTable(Title, LayoutTable.Columns.ToList(), rows);
    }

    private static ExportRow Blank(int width, string first, ExportRowKind kind)
    {
        var cells = Enumerable.Repeat(ExportCell.Blank, width).ToArray();
        cells[0] = new ExportCell(first);
        return new ExportRow(cells, kind);
    }

    public static void WriteExcel(ExportTable t, string path) => ReportExport.WriteExcel(t, path);

    public static void WriteCsv(ExportTable t, string path) => ReportExport.WriteCsv(t, path);

    /// <summary>
    /// PDF A4 paysage : page 1 = image du plan (PNG, ajustée à la page, proportions conservées) si fournie, pages suivantes = liste.
    /// Le bandeau d'avertissement est en en-tête de chaque page. Le PNG est une entrée non fiable : taille ≤ 50 Mo, signature et dimensions
    /// vérifiées, décodage en échec → <see cref="InvalidDataException"/>, aucun fichier n'est créé ni remplacé.
    /// </summary>
    public static void WritePdf(ExportTable t, byte[]? planPng, string path)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (planPng != null) CheckPng(planPng);
        QuestPDF.Settings.License = LicenseType.Community;
        var doc = Document.Create(c =>
        {
            if (planPng != null)
                c.Page(p =>
                {
                    Frame(p, t);
                    p.Content().PaddingTop(6).Image(planPng).FitArea();
                });
            c.Page(p =>
            {
                Frame(p, t);
                p.Content().PaddingTop(6).Table(tb =>
                {
                    tb.ColumnsDefinition(cd => { foreach (var _ in t.Headers) cd.RelativeColumn(); });
                    tb.Header(h => { foreach (var name in t.Headers) h.Cell().Background(Colors.Grey.Lighten2).Padding(2).Text(name).Bold(); });
                    foreach (var r in t.Rows)
                        foreach (var cell in r.Cells)
                        {
                            var box = tb.Cell().BorderBottom(0.25f).Padding(2);
                            if (r.Error) box = box.Background(Colors.Red.Lighten4);
                            else if (r.Warning) box = box.Background(Colors.Yellow.Lighten4);
                            var txt = box.Text(cell.Text);
                            if (r.Kind != ExportRowKind.Data) txt.Bold();
                        }
                });
            });
        });
        try { TableExport.AtomicWrite(path, tmp => doc.GeneratePdf(tmp)); }
        catch (Exception ex) when (planPng != null && ex is not (IOException or UnauthorizedAccessException))
        {
            throw new InvalidDataException("image du plan illisible : " + ex.Message, ex);
        }
    }

    private static void Frame(PageDescriptor p, ExportTable t)
    {
        p.Size(PageSizes.A4.Landscape());
        p.Margin(15);
        p.DefaultTextStyle(s => s.FontSize(7));
        p.Header().Column(h =>
        {
            h.Item().Text(t.Title).FontSize(12).Bold();
            foreach (var banner in t.Banners is { Count: > 0 } ? t.Banners : new[] { LayoutReport.Disclaimer }) h.Item().Background(Colors.Yellow.Lighten3).Padding(3).Text(banner).Bold();
        });
        p.Footer().AlignCenter().Text(x => { x.Span("Page "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); });
    }

    /// <summary>Signature PNG, bloc IHDR, dimensions non nulles et bornées (taille et nombre de pixels).</summary>
    internal static void CheckPng(byte[] png)
    {
        if (png.LongLength > MaxPngBytes) throw new InvalidDataException($"image du plan supérieure à {MaxPngBytes / (1024 * 1024)} Mo refusée");
        ReadOnlySpan<byte> sig = stackalloc byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(sig) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("image du plan illisible : ce n'est pas un PNG");
        uint w = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)), h = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        if (w == 0 || h == 0 || (long)w * h > MaxPngPixels) throw new InvalidDataException($"dimensions de l'image du plan refusées : {w} × {h}");
    }
}
