using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using VoltCAD.Domain.Plc;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Infrastructure.Export;

/// <summary>Feuille neutre à exporter : en-têtes + lignes de texte.</summary>
public sealed record ExportSheet(string Name, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Export tableur (.xlsx) et CSV (`;`, BOM UTF-8) des tables d'E/S et des listes de raccordement.</summary>
public static class TableExport
{
    public const int MaxExcelRows = 1_048_575;
    public const int MaxExcelCell = 32_767;

    public static readonly IReadOnlyList<string> ConnectionColumns =
        ["Niveau", "Côté", "De", "Vers", "Fil", "Potentiel", "Câble", "Âme", "Couleur", "Section (mm²)"];

    public static ExportSheet FromIoTable(IoTable table) =>
        new("E-S", IoTable.Columns, table.Rows.Select(r => (IReadOnlyList<string>)r.Cells().ToArray()).ToList());

    public static ExportSheet FromConnectionList(ConnectionList list) =>
        new(list.Title, ConnectionColumns, list.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Level.ToString(CultureInfo.InvariantCulture), r.Side, r.From, r.To, r.WireNumber, r.Potential, r.Cable, r.Core, r.Color,
            r.Section > 0 ? r.Section.ToString("0.###", CultureInfo.InvariantCulture) : "",
        }).ToList());

    /// <summary>Une feuille par bornier, puis par câble, puis par équipement.</summary>
    public static IReadOnlyList<ExportSheet> FromReport(ConnectionReport report) =>
        report.Strips.Concat(report.Cables).Concat(report.Components).Select(FromConnectionList).ToList();

    /// <summary>Neutralise l'injection de formule : une cellule commençant par <c>= + - @</c> (ou tabulation/retour) est préfixée par <c>'</c>.</summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        // « '=x » littéral est aussi préfixé : l'import retire exactement une apostrophe devant un déclencheur.
        var probe = text[0] == '\'' && text.Length > 1 ? text[1] : text[0];
        return probe is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;
    }

    public static string ToCsv(ExportSheet sheet)
    {
        var sb = new StringBuilder();
        Line(sb, sheet.Columns);
        foreach (var r in sheet.Rows) Line(sb, r);
        return sb.ToString();
    }

    private static void Line(StringBuilder sb, IEnumerable<string> cells)
    {
        bool first = true;
        foreach (var c in cells)
        {
            if (!first) sb.Append(';');
            first = false;
            var s = Sanitize(c);
            if (s.AsSpan().IndexOfAny(";\"\r\n") >= 0) sb.Append('"').Append(s.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
            else sb.Append(s);
        }
        sb.Append("\r\n");
    }

    /// <summary>CSV UTF-8 avec BOM (lisible par Excel). Écriture atomique.</summary>
    public static void WriteCsv(ExportSheet sheet, string path) =>
        AtomicWrite(path, tmp => File.WriteAllText(tmp, ToCsv(sheet), new UTF8Encoding(true)));

    /// <summary>Classeur Excel : en-têtes gras et figés, filtre, largeur auto ; une feuille par entrée. Écriture atomique.</summary>
    public static void WriteExcel(IReadOnlyList<ExportSheet> sheets, string path)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        if (sheets.Count == 0) throw new ArgumentException("aucune feuille à exporter", nameof(sheets));
        using var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sheets)
        {
            if (s.Rows.Count > MaxExcelRows) throw new InvalidOperationException($"« {s.Name} » : {s.Rows.Count} lignes, maximum {MaxExcelRows}");
            var ws = wb.Worksheets.Add(SheetName(s.Name, used));
            for (int c = 0; c < s.Columns.Count; c++) Put(ws.Cell(1, c + 1), s.Columns[c]);
            for (int r = 0; r < s.Rows.Count; r++)
                for (int c = 0; c < s.Rows[r].Count; c++) Put(ws.Cell(r + 2, c + 1), s.Rows[r][c]);
            var header = ws.Range(1, 1, 1, Math.Max(1, s.Columns.Count));
            header.Style.Font.Bold = true;
            ws.SheetView.FreezeRows(1);
            header.SetAutoFilter();
            ws.Columns().AdjustToContents(1, Math.Min(s.Rows.Count + 1, 1000));
        }
        AtomicWrite(path, tmp => wb.SaveAs(tmp));
    }

    private static void Put(IXLCell cell, string text)
    {
        var s = Sanitize(text);
        if (s.StartsWith('\'')) s = "'" + s; // ClosedXML consomme une apostrophe initiale (préfixe de citation Excel) : on la double
        cell.SetValue(s.Length > MaxExcelCell ? s[..MaxExcelCell] : s);
        cell.Style.NumberFormat.Format = "@";
    }

    private static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string((name ?? "").Select(ch => "[]:*?/\\".Contains(ch) ? '_' : ch).ToArray()).Trim('\'', ' ');
        if (clean.Length == 0) clean = "Feuille";
        var candidate = clean.Length > 31 ? clean[..31] : clean;
        for (int i = 2; !used.Add(candidate); i++)
        {
            var suffix = "~" + i.ToString(CultureInfo.InvariantCulture);
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return candidate;
    }

    internal static void AtomicWrite(string path, Action<string> write)
    {
        var name = Path.GetFileName(path);
        // un « : » dans le nom désigne un flux de données alternatif NTFS (« projet.vcad:x.csv ») : jamais écrit
        if (name.Length == 0 || name.Contains(':')) throw new IOException($"nom de fichier de sortie refusé : {name}");
        var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        var tmp = Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + "." + Guid.NewGuid().ToString("N") + Path.GetExtension(name)); // ClosedXML exige l'extension .xlsx
        try
        {
            write(tmp);
            using (var fs = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) fs.Flush(flushToDisk: true);   // contenu durable avant le remplacement
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
