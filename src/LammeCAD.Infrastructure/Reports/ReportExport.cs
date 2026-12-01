using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.Infrastructure.Reports;

/// <summary>Cellule exportée : texte invariant ; <see cref="Number"/> non nul = écrit comme nombre (Excel), jamais neutralisé.</summary>
public sealed record ExportCell(string Text, decimal? Number = null)
{
    public static readonly ExportCell Blank = new("");
}

public enum ExportRowKind { Data, Group, Subtotal, Total }

/// <summary>Ligne exportée ; <see cref="Error"/>/<see cref="Warning"/> : ligne signalée (fond rouge / jaune dans Excel et PDF).</summary>
public sealed record ExportRow(IReadOnlyList<ExportCell> Cells, ExportRowKind Kind = ExportRowKind.Data, bool Error = false, bool Warning = false);

/// <summary>
/// Table neutre prête à écrire : <see cref="Currency"/> (affichée dans le titre et les en-têtes monétaires) ;
/// <see cref="Banners"/> : avertissements obligatoires (en-tête de chaque page PDF, feuille « Avertissements » du classeur, lignes finales du CSV).
/// </summary>
public sealed record ExportTable(string Title, IReadOnlyList<string> Headers, IReadOnlyList<ExportRow> Rows, string Currency = "",
    IReadOnlyList<string>? Banners = null);

/// <summary>
/// Export d'une <see cref="ReportTable"/> ou d'une nomenclature (<see cref="Bom"/>) vers Excel (ClosedXML), CSV (<c>;</c>, BOM UTF-8) et PDF
/// (QuestPDF). Écriture atomique. Tableur/CSV : TOUT texte (cellule, en-tête, titre) passe par <see cref="SpreadsheetText.Neutralize(string?)"/> ;
/// un nombre est écrit comme nombre ; un prix inconnu est une cellule vide ; les lignes en erreur sont colorées et portent un texte d'état.
/// </summary>
public static class ReportExport
{
    // ---------- modèles ----------

    public static ExportTable From(ReportTable table, string currency = "")
    {
        ArgumentNullException.ThrowIfNull(table);
        currency ??= "";
        bool anyFlag = table.Rows.Any(r => r.Flags != ReportRowFlags.None);
        var headers = table.Columns.Select(c => c.Kind == FieldKind.Currency && currency.Length > 0 ? $"{c.Header} ({currency})" : c.Header).ToList();
        if (anyFlag) headers.Add("État");
        var rows = new List<ExportRow>();

        ExportRow Data(ReportRow r)
        {
            var cells = r.Cells.Select(v => new ExportCell(v.Text, v.Number)).ToList();
            if (anyFlag) cells.Add(new ExportCell(FlagText(r.Flags)));
            return new ExportRow(cells, ExportRowKind.Data, (r.Flags & ReportRowFlags.Error) != 0,
                (r.Flags & (ReportRowFlags.Warning | ReportRowFlags.Unknown | ReportRowFlags.Obsolete)) != 0);
        }

        ExportRow Sum(string label, IReadOnlyList<ReportValue?> values, ExportRowKind kind)
        {
            var cells = new ExportCell[headers.Count];
            Array.Fill(cells, ExportCell.Blank);
            for (int i = 0; i < table.Columns.Count && i < values.Count; i++)
                if (values[i] is { } v) cells[i] = new ExportCell(v.Text, v.Number);
            int labelCol = Enumerable.Range(0, table.Columns.Count).FirstOrDefault(i => cells[i].Text.Length == 0, -1);
            if (labelCol >= 0) cells[labelCol] = new ExportCell(label);
            return new ExportRow(cells, kind);
        }

        if (table.Groups.Count > 0)
            foreach (var g in table.Groups)
            {
                if (g.Key.Length > 0)
                {
                    var cells = new ExportCell[headers.Count];
                    Array.Fill(cells, ExportCell.Blank);
                    if (cells.Length > 0) cells[0] = new ExportCell(g.Key);
                    rows.Add(new ExportRow(cells, ExportRowKind.Group));
                }
                for (int i = g.First; i < g.First + g.Count && i < table.Rows.Count; i++) rows.Add(Data(table.Rows[i]));
                if (g.Subtotals.Any(s => s != null)) rows.Add(Sum("Sous-total", g.Subtotals, ExportRowKind.Subtotal));
            }
        else rows.AddRange(table.Rows.Select(Data));
        if (table.Totals.Any(t => t != null)) rows.Add(Sum("Total", table.Totals, ExportRowKind.Total));
        return new ExportTable(table.Title, headers, rows, currency);
    }

    /// <summary>Nomenclature : une ligne par article ; prix inconnu = cellule vide ; ligne en erreur : texte « Erreur » et message.</summary>
    public static ExportTable From(Bom bom)
    {
        ArgumentNullException.ThrowIfNull(bom);
        var cur = bom.Currency ?? "";
        string P(string h) => cur.Length > 0 ? $"{h} ({cur})" : h;
        var headers = new[] { "Référence", "Désignation", "Fabricant", "Famille", "Quantité", "Unité", "Repères", P("Prix unitaire"), P("Prix total"), "Folios", "État", "Erreur" };
        static string Join(IEnumerable<string> l) => string.Join(", ", l);
        ExportCell Price(decimal? p, string fmt) => p is { } v ? new ExportCell(v.ToString(fmt, CultureInfo.InvariantCulture), v) : ExportCell.Blank;
        var rows = new List<ExportRow>();
        foreach (var l in bom.Lines)
        {
            var status = l.Error.Length > 0 ? "Erreur" : l.Status switch { BomStatus.Unknown => "Inconnu", BomStatus.Obsolete => "Obsolète", _ => "" };
            rows.Add(new ExportRow(new[]
            {
                new ExportCell(l.Reference), new ExportCell(l.Article?.Designation ?? ""), new ExportCell(l.Article?.Manufacturer ?? ""), new ExportCell(l.Article?.Family ?? ""),
                new ExportCell(l.Quantity.ToString("0.###", CultureInfo.InvariantCulture), l.Quantity),
                new ExportCell(l.Unit == ArticleUnit.Meter ? "m" : "pièce"), new ExportCell(Join(l.Tags)),
                Price(l.UnitPrice, "0.00####"), Price(l.TotalPrice, "0.00"), new ExportCell(Join(l.Folios)), new ExportCell(status), new ExportCell(l.Error),
            }, ExportRowKind.Data, l.Error.Length > 0, l.Error.Length == 0 && l.Status != BomStatus.Ok));
        }
        var total = new ExportCell[headers.Length];
        Array.Fill(total, ExportCell.Blank);
        total[0] = new ExportCell("Total");
        total[8] = Price(bom.Total, "0.00");
        if (bom.UnpricedLines > 0) total[10] = new ExportCell($"{bom.UnpricedLines} ligne(s) sans prix");
        rows.Add(new ExportRow(total, ExportRowKind.Total));
        return new ExportTable("Nomenclature", headers, rows, cur);
    }

    private static string FlagText(ReportRowFlags f)
    {
        var parts = new List<string>();
        if ((f & ReportRowFlags.Error) != 0) parts.Add("Erreur");
        if ((f & ReportRowFlags.Unknown) != 0) parts.Add("Inconnu");
        if ((f & ReportRowFlags.Obsolete) != 0) parts.Add("Obsolète");
        if ((f & ReportRowFlags.Warning) != 0) parts.Add("Avertissement");
        return string.Join(", ", parts);
    }

    // ---------- Excel ----------

    public const int MaxExcelRows = TableExport.MaxExcelRows, MaxExcelCell = TableExport.MaxExcelCell;

    public static void WriteExcel(ReportTable table, string path, string currency = "") => WriteExcel(From(table, currency), path);
    public static void WriteExcel(Bom bom, string path) => WriteExcel(From(bom), path);

    /// <summary>Classeur d'une feuille : en-têtes gras et figés, filtre ; texte neutralisé, nombres écrits comme nombres, lignes en erreur en rouge. Écriture atomique.</summary>
    public static void WriteExcel(ExportTable t, string path)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (t.Rows.Count > MaxExcelRows) throw new InvalidOperationException($"{t.Rows.Count} lignes, maximum {MaxExcelRows}");
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SheetName(t.Title));
        for (int c = 0; c < t.Headers.Count; c++) PutText(ws.Cell(1, c + 1), t.Headers[c]);
        for (int r = 0; r < t.Rows.Count; r++)
        {
            var row = t.Rows[r];
            for (int c = 0; c < row.Cells.Count; c++)
            {
                var cell = ws.Cell(r + 2, c + 1);
                if (row.Cells[c].Number is { } n)
                {
                    cell.Value = n;
                    var text = row.Cells[c].Text;
                    int dot = text.IndexOf('.', StringComparison.Ordinal);
                    cell.Style.NumberFormat.Format = dot < 0 ? "0" : "0." + new string('0', text.Length - dot - 1);
                }
                else PutText(cell, row.Cells[c].Text);
            }
            var range = ws.Range(r + 2, 1, r + 2, Math.Max(1, t.Headers.Count));
            if (row.Kind is ExportRowKind.Group or ExportRowKind.Subtotal or ExportRowKind.Total) range.Style.Font.Bold = true;
            if (row.Error) range.Style.Fill.BackgroundColor = XLColor.LightSalmon;
            else if (row.Warning) range.Style.Fill.BackgroundColor = XLColor.LightYellow;
        }
        var header = ws.Range(1, 1, 1, Math.Max(1, t.Headers.Count));
        header.Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        header.SetAutoFilter();
        ws.Columns().AdjustToContents(1, Math.Min(t.Rows.Count + 1, 1000));
        if (t.Banners is { Count: > 0 })
        {
            var bs = wb.Worksheets.Add("Avertissements");
            for (int i = 0; i < t.Banners.Count; i++) PutText(bs.Cell(i + 1, 1), t.Banners[i]);
            bs.Column(1).Width = 120;
        }
        TableExport.AtomicWrite(path, tmp => wb.SaveAs(tmp));
    }

    private static void PutText(IXLCell cell, string text)
    {
        var s = SpreadsheetText.Neutralize(text);
        if (s.StartsWith('\'')) s = "'" + s; // ClosedXML consomme une apostrophe initiale (préfixe de citation Excel) : on la double
        cell.SetValue(s.Length > MaxExcelCell ? s[..MaxExcelCell] : s);
        cell.Style.NumberFormat.Format = "@";
    }

    private static string SheetName(string title)
    {
        var clean = new string((title ?? "").Select(ch => "[]:*?/\\".Contains(ch) ? '_' : ch).ToArray()).Trim('\'', ' ');
        if (clean.Length == 0) clean = "Rapport";
        return clean.Length > 31 ? clean[..31].TrimEnd('\'', ' ') is { Length: > 0 } s ? s : "Rapport" : clean;
    }

    // ---------- CSV ----------

    public static string ToCsv(ReportTable table, string currency = "") => ToCsv(From(table, currency));
    public static string ToCsv(Bom bom) => ToCsv(From(bom));

    public static string ToCsv(ExportTable t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var sb = new StringBuilder();
        CsvLine(sb, t.Headers.Select(h => SpreadsheetText.Neutralize(h)));
        foreach (var r in t.Rows)
            CsvLine(sb, r.Cells.Select(c => c.Number != null ? c.Text : SpreadsheetText.Neutralize(c.Text)));
        if (t.Banners is { Count: > 0 })
            foreach (var b in t.Banners) CsvLine(sb, new[] { SpreadsheetText.Neutralize("Avertissement : " + b) });
        return sb.ToString();
    }

    private static void CsvLine(StringBuilder sb, IEnumerable<string> cells)
    {
        bool first = true;
        foreach (var s in cells)
        {
            if (!first) sb.Append(';');
            first = false;
            if (s.AsSpan().IndexOfAny(";\"\r\n") >= 0) sb.Append('"').Append(s.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
            else sb.Append(s);
        }
        sb.Append("\r\n");
    }

    public static void WriteCsv(ReportTable table, string path, string currency = "") => WriteCsv(From(table, currency), path);
    public static void WriteCsv(Bom bom, string path) => WriteCsv(From(bom), path);
    /// <summary>CSV UTF-8 avec BOM, séparateur <c>;</c>. Écriture atomique.</summary>
    public static void WriteCsv(ExportTable t, string path)
    {
        var text = ToCsv(t);
        TableExport.AtomicWrite(path, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(true)));
    }

    // ---------- PDF ----------

    public static void WritePdf(ReportTable table, string path, string currency = "") => WritePdf(From(table, currency), path);
    public static void WritePdf(Bom bom, string path) => WritePdf(From(bom), path);

    /// <summary>PDF A4 paysage : titre (et devise) en en-tête, tableau, pagination. Le texte est écrit tel quel (aucune formule n'est évaluée dans un PDF). Écriture atomique.</summary>
    public static void WritePdf(ExportTable t, string path)
    {
        ArgumentNullException.ThrowIfNull(t);
        QuestPDF.Settings.License = LicenseType.Community;
        var doc = Document.Create(c => c.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(15);
            p.DefaultTextStyle(s => s.FontSize(7));
            p.Header().Column(h =>
            {
                h.Item().Text(t.Title).FontSize(12).Bold();
                if (t.Currency.Length > 0) h.Item().Text($"Devise : {t.Currency}");
                foreach (var b in t.Banners ?? Array.Empty<string>()) h.Item().Background(Colors.Yellow.Lighten3).Padding(3).Text(b).Bold();
            });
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
            p.Footer().AlignCenter().Text(x => { x.Span("Page "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); });
        }));
        TableExport.AtomicWrite(path, tmp => doc.GeneratePdf(tmp));
    }
}
