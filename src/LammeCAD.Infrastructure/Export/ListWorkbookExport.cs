using System.Text;
using ClosedXML.Excel;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Export des listes d'échange : classeur .xlsx (une feuille par nature, en-têtes canoniques, nombres écrits comme nombres, textes neutralisés par
/// <see cref="SpreadsheetText.Neutralize(string?)"/>, aucune formule, aucun lien, aucune macro) ou CSV (un fichier par nature, UTF-8 avec BOM, « ; »).
/// Écriture atomique.
/// </summary>
public sealed class ListWorkbookExport : IListExporter
{
    private readonly IAtomicFileWriter _writer = new AtomicFileWriter();

    public IReadOnlyList<string> Write(string path, IReadOnlyList<ReportTable> tables, ListFormat format, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(tables);
        if (tables.Count == 0) throw new ArgumentException("aucune liste à exporter", nameof(tables));
        if (format == ListFormat.Xlsx)
        {
            _writer.Write(path, s => { using var wb = Build(tables); wb.SaveAs(s); }, overwrite);
            return [path];
        }
        var written = new List<string>();
        var stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path));
        foreach (var t in tables)
        {
            var file = tables.Count == 1 ? stem + ".csv" : $"{stem}-{ExportFileSafe(t.Title)}.csv";
            _writer.Write(file, s => { var b = Encoding.UTF8.GetPreamble(); s.Write(b); s.Write(new UTF8Encoding(false).GetBytes(ToCsv(t))); }, overwrite);
            written.Add(file);
        }
        return written;
    }

    private static string ExportFileSafe(string s) => LammeCAD.Domain.Exchange.ExportFileNames.Sanitize(s);

    public static string ToCsv(ReportTable t)
    {
        var sb = new StringBuilder();
        Line(sb, t.Columns.Select(c => SpreadsheetText.Neutralize(c.Header)));
        foreach (var r in t.Rows) Line(sb, r.Cells.Select(c => SpreadsheetText.Neutralize(c)));
        return sb.ToString();
    }

    /// <summary>Une ligne CSV de cellules déjà neutralisées (un nombre n'est pas préfixé).</summary>
    private static void Line(StringBuilder sb, IEnumerable<string> cells)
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

    private static XLWorkbook Build(IReadOnlyList<ReportTable> tables)
    {
        var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tables)
        {
            var name = new string(t.Title.Select(ch => "[]:*?/\\".Contains(ch) ? '_' : ch).ToArray());
            if (name.Length == 0) name = "Feuille";
            if (name.Length > 31) name = name[..31];
            for (int i = 2; !used.Add(name); i++) name = name[..Math.Min(name.Length, 28)] + "~" + i;
            var ws = wb.Worksheets.Add(name);
            for (int c = 0; c < t.Columns.Count; c++) PutText(ws.Cell(1, c + 1), t.Columns[c].Header);
            for (int r = 0; r < t.Rows.Count; r++)
                for (int c = 0; c < t.Rows[r].Cells.Count; c++)
                {
                    var v = t.Rows[r].Cells[c];
                    var cell = ws.Cell(r + 2, c + 1);
                    if (v.Number is { } n)
                    {
                        cell.SetValue((double)n);
                        cell.Style.NumberFormat.Format = FormatFor(t.Columns[c].Kind);
                    }
                    else PutText(cell, v.Text);
                }
            var header = ws.Range(1, 1, 1, Math.Max(1, t.Columns.Count));
            header.Style.Font.Bold = true;
            ws.SheetView.FreezeRows(1);
        }
        return wb;
    }

    private static string FormatFor(FieldKind k) => k switch { FieldKind.Integer => "0", FieldKind.UnitPrice => "0.00####", _ => "0.###" };

    private static void PutText(IXLCell cell, string text)
    {
        var s = SpreadsheetText.Neutralize(text);
        if (s.StartsWith('\'')) s = "'" + s;   // ClosedXML consomme une apostrophe initiale : on la double
        cell.SetValue(s.Length > 32_767 ? s[..32_767] : s);
        cell.Style.NumberFormat.Format = "@";
    }
}
