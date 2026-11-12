using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;

namespace VoltCAD.Infrastructure.Import;

/// <summary>Fichier refusé en bloc (taille, format, contenu hostile). <see cref="Line"/> : ligne fautive, 0 si sans objet.</summary>
public sealed class ImportException : Exception
{
    public ImportException(string message, int line = 0)
        : base(line > 0 ? $"ligne {line} : {message}" : message)
    {
        Line = line;
    }

    public int Line { get; }
}

/// <summary>Erreur sur une ligne (1 = première ligne du fichier) ; la ligne est ignorée, le reste est importé.</summary>
public sealed record ImportError(int Line, string Message);

public sealed record TabularRow(int Line, IReadOnlyList<string> Cells);

/// <summary>Table lue : en-têtes, lignes non vides et erreurs de lecture (formules refusées).</summary>
public sealed class TabularData
{
    public TabularData(IReadOnlyList<string> header, IReadOnlyList<TabularRow> rows, IReadOnlyList<ImportError> errors)
    {
        Header = header;
        Rows = rows;
        Errors = errors;
    }

    public IReadOnlyList<string> Header { get; }
    public IReadOnlyList<TabularRow> Rows { get; }
    public IReadOnlyList<ImportError> Errors { get; }

    /// <summary>Indice de la première colonne dont l'en-tête (sans casse, sans accent, sans espace) vaut l'un des noms ; -1 sinon.</summary>
    public int Column(params string[] names)
    {
        var wanted = names.Select(Fold).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < Header.Count; i++)
            if (wanted.Contains(Fold(Header[i]))) return i;
        return -1;
    }

    internal static string Fold(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }
}

/// <summary>
/// Lecture sûre de .xlsx / .csv (entrée non fiable) : fichier ≤ 20 Mo, ≤ 100 000 lignes, cellules ≤ 4 096 caractères,
/// archive vérifiée contre les bombes de décompression, formules jamais évaluées (cellule refusée), encodage UTF-8/UTF-16/Windows-1252.
/// </summary>
public static class TabularReader
{
    public const long MaxFileBytes = 20L * 1024 * 1024;
    public const int MaxRows = 100_000;
    public const int MaxColumns = 256;
    public const int MaxCellLength = 4096;
    public const long MaxUncompressedBytes = 200L * 1024 * 1024;
    public const int MaxZipEntries = 1000;

    /// <summary>Lit un .xlsx (première feuille, ou <paramref name="sheet"/>) ou un .csv/.txt (séparateur `;`, `,` ou tabulation détecté).</summary>
    public static TabularData Read(string path, string? sheet = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FileInfo info;
        try { info = new FileInfo(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        { throw new ImportException($"chemin invalide : {ex.Message}"); }
        if (!info.Exists) throw new ImportException($"fichier introuvable : {path}");
        if (info.Length > MaxFileBytes) throw new ImportException($"fichier trop gros ({info.Length / 1024 / 1024} Mo, maximum {MaxFileBytes / 1024 / 1024} Mo)");
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return info.Extension.ToLowerInvariant() switch
            {
                ".xlsx" or ".xlsm" => ReadExcel(fs, sheet),
                ".csv" or ".txt" or ".tsv" => ReadCsv(fs),
                var e => throw new ImportException($"extension non prise en charge : « {e} » (attendu .xlsx ou .csv)"),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"lecture impossible : {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- CSV

    public static TabularData ReadCsv(Stream stream)
    {
        var text = Decode(ReadBounded(stream));
        if (text.Contains('\0', StringComparison.Ordinal)) throw new ImportException("fichier binaire (caractère nul) : ce n'est pas un CSV");
        return Build(ParseCsv(text));
    }

    private static byte[] ReadBounded(Stream s)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > MaxFileBytes) throw new ImportException("fichier trop gros");
        }
        return ms.ToArray();
    }

    private static string Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(b);
        }
    }

    private static List<TabularRow> ParseCsv(string t)
    {
        char delim = DetectDelimiter(t);
        var records = new List<TabularRow>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        int line = 1, start = 1;
        bool quoted = false, wasQuoted = false;

        void EndCell()
        {
            cells.Add(Unquote(cell.ToString()));
            cell.Clear();
            wasQuoted = false;
        }

        void EndRecord()
        {
            EndCell();
            if (cells.Any(c => c.Length > 0))
            {
                if (records.Count > MaxRows) throw new ImportException($"plus de {MaxRows} lignes", start);
                records.Add(new TabularRow(start, cells.ToArray()));
            }
            cells.Clear();
        }

        for (int i = 0; i < t.Length; i++)
        {
            char ch = t[i];
            if (cell.Length > MaxCellLength) throw new ImportException($"cellule de plus de {MaxCellLength} caractères", start);
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < t.Length && t[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else
                {
                    if (ch == '\n') line++;
                    cell.Append(ch);
                }
            }
            else if (ch == '"' && cell.Length == 0 && !wasQuoted) { quoted = wasQuoted = true; }
            else if (ch == delim) EndCell();
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && i + 1 < t.Length && t[i + 1] == '\n') i++;
                EndRecord();
                start = ++line;
            }
            else cell.Append(ch);
        }
        if (quoted) throw new ImportException("guillemet non refermé", start);
        if (cell.Length > 0 || cells.Count > 0) EndRecord();
        return records;
    }

    private static char DetectDelimiter(string t)
    {
        int semi = 0, comma = 0, tab = 0;
        bool q = false;
        foreach (var ch in t)
        {
            if (ch == '"') q = !q;
            else if (!q && ch is '\n' or '\r') break;
            else if (!q) { if (ch == ';') semi++; else if (ch == ',') comma++; else if (ch == '\t') tab++; }
        }
        return tab > semi && tab > comma ? '\t' : comma > semi ? ',' : ';';
    }

    // ---------------------------------------------------------------- Excel

    private static TabularData ReadExcel(Stream fs, string? sheet)
    {
        CheckArchive(fs);
        fs.Position = 0;
        try
        {
            using var wb = new XLWorkbook(fs);
            var ws = sheet == null ? wb.Worksheets.FirstOrDefault() : wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, sheet, StringComparison.OrdinalIgnoreCase));
            if (ws == null) throw new ImportException(sheet == null ? "classeur sans feuille" : $"feuille « {sheet} » introuvable");
            if ((ws.LastRowUsed()?.RowNumber() ?? 0) > MaxRows + 1) throw new ImportException($"plus de {MaxRows} lignes");
            if ((ws.LastColumnUsed()?.ColumnNumber() ?? 0) > MaxColumns) throw new ImportException($"plus de {MaxColumns} colonnes");
            int width = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
            var errors = new List<ImportError>();
            var records = new List<TabularRow>();
            foreach (var row in ws.RowsUsed())
            {
                int rn = row.RowNumber();
                var cells = new string[width];
                Array.Fill(cells, "");
                bool bad = false;
                foreach (var c in row.CellsUsed())
                {
                    if (c.HasFormula)
                    {
                        errors.Add(new ImportError(rn, $"cellule {c.Address} : formule refusée (les formules ne sont pas évaluées)"));
                        bad = true;
                        continue;
                    }
                    var s = Text(c.Value);
                    if (s.Length > MaxCellLength) throw new ImportException($"cellule {c.Address} de plus de {MaxCellLength} caractères", rn);
                    cells[c.Address.ColumnNumber - 1] = Unquote(s);
                }
                if (bad || cells.All(x => x.Length == 0)) continue;
                records.Add(new TabularRow(rn, cells));
            }
            var data = Build(records);
            return new TabularData(data.Header, data.Rows, errors.Concat(data.Errors).OrderBy(e => e.Line).ToList());
        }
        catch (Exception ex) when (ex is not ImportException and not OutOfMemoryException)
        {
            throw new ImportException($"classeur Excel illisible : {ex.Message}");
        }
    }

    private static string Text(XLCellValue v) => v.Type switch
    {
        XLDataType.Blank => "",
        XLDataType.Text => v.GetText(),
        XLDataType.Number => v.GetNumber().ToString("R", CultureInfo.InvariantCulture),
        XLDataType.Boolean => v.GetBoolean() ? "TRUE" : "FALSE",
        XLDataType.DateTime => v.GetDateTime().ToString("s", CultureInfo.InvariantCulture),
        XLDataType.TimeSpan => v.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture),
        _ => throw new ImportException("valeur d'erreur Excel"),
    };

    /// <summary>Refuse bombes de décompression et archives absurdes avant de laisser une bibliothèque XML les ouvrir.</summary>
    private static void CheckArchive(Stream fs)
    {
        try
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count is 0 or > MaxZipEntries) throw new ImportException($"archive invalide ({zip.Entries.Count} entrées)");
            long total = 0;
            var buf = new byte[81920];
            foreach (var e in zip.Entries)
            {
                if (e.Length > MaxUncompressedBytes) throw new ImportException("classeur refusé : contenu décompressé démesuré");
                using var s = e.Open();
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    if ((total += n) > MaxUncompressedBytes) throw new ImportException("classeur refusé : contenu décompressé démesuré (bombe de décompression ?)");
            }
        }
        catch (InvalidDataException ex)
        {
            throw new ImportException($"ce n'est pas un classeur .xlsx valide : {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- commun

    private static TabularData Build(List<TabularRow> records)
    {
        if (records.Count == 0) throw new ImportException("fichier vide");
        var header = records[0].Cells.Select(h => h.Trim()).ToArray();
        return new TabularData(header, records.Skip(1).ToList(), []);
    }

    /// <summary>Inverse de <c>TableExport.Sanitize</c> : retire l'apostrophe ajoutée devant <c>= + - @</c>.</summary>
    private static string Unquote(string s)
    {
        if (s.Length < 2 || s[0] != '\'') return s;
        var probe = s[1] == '\'' && s.Length > 2 ? s[2] : s[1];
        return probe is '=' or '+' or '-' or '@' or '\t' or '\r' ? s[1..] : s;
    }
}
