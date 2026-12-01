using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Infrastructure.Import;

/// <summary>Erreur sur une ligne (1 = première ligne du fichier) ; la ligne est ignorée, le reste est importé.</summary>
public sealed record ImportError(int Line, string Message);

public sealed record TabularRow(int Line, IReadOnlyList<string> Cells);

/// <summary>Table lue (adaptateur P5) : en-têtes, lignes non vides et erreurs de lecture (formules refusées).</summary>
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
/// Lecture sûre de .xlsx / .xlsm (sans macro) / .csv / .txt / .tsv (entrée non fiable, spec P10 § 4.2) : fichier ≤ 20 Mo, ≤ 100 000 lignes de données,
/// ≤ 256 colonnes, ≤ 1 000 000 cellules non vides, cellules ≤ 4 096 caractères ; archive vérifiée en flux contre les bombes, chemins et DTD avant
/// toute bibliothèque XML ; formules jamais évaluées (ligne refusée, valeur en cache ignorée) ; encodage et séparateur détectés et signalés.
/// Défaut de conteneur → <see cref="ImportException"/> ; défaut de contenu → message dans <see cref="TabularSource.ReadMessages"/>.
/// </summary>
public static class TabularReader
{
    public const long MaxFileBytes = 20L * 1024 * 1024;
    public const int MaxRows = 100_000;
    public const int MaxColumns = 256;
    public const int MaxCellLength = 4096;
    public const long MaxCells = 1_000_000;
    public const long MaxUncompressedBytes = 200L * 1024 * 1024;
    public const int MaxZipEntries = 1000;

    /// <summary>Lit un fichier (adaptateur P5) : première feuille, ou <paramref name="sheet"/>.</summary>
    public static TabularData Read(string path, string? sheet = null) => ToData(ReadTable(path, new TabularReadOptions(sheet)));

    private static TabularData ToData(TabularTable t) => new(
        t.Header.Select(h => h.Trim()).ToList(),
        t.Rows.Select(r => new TabularRow(r.Line, r.Cells.ToList())).ToList(),
        t.Source.ReadMessages.Where(m => m.Severity == ImportSeverity.Error && m.Line > 0).Select(m => new ImportError(m.Line, m.Text)).ToList());

    private static FileInfo Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FileInfo info;
        try { info = new FileInfo(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        { throw new ImportException($"chemin invalide : {ex.Message}"); }
        if (!info.Exists) throw new ImportException($"fichier introuvable : {path}");
        if (info.Length > MaxFileBytes)
            throw new ImportException($"fichier trop gros ({info.Length / 1024 / 1024} Mo, maximum {MaxFileBytes / 1024 / 1024} Mo)", 0, "file.too-large");
        return info;
    }

    /// <summary>Noms des feuilles d'un classeur (vide pour un CSV).</summary>
    public static IReadOnlyList<string> Sheets(string path)
    {
        var info = Open(path);
        if (info.Extension.ToLowerInvariant() is not (".xlsx" or ".xlsm")) return [];
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            CheckArchive(fs, out _);
            fs.Position = 0;
            return SheetNames(fs);   // lecture de xl/workbook.xml seul : le classeur n'est pas chargé (coût d'un aperçu divisé par deux)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"lecture impossible : {ex.Message}");
        }
        catch (Exception ex) when (ex is not ImportException and not OutOfMemoryException)
        {
            throw new ImportException($"classeur Excel illisible : {ex.Message}", 0, "file.xml");
        }
    }

    private static List<string> SheetNames(Stream fs)
    {
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new ImportException("classeur Excel illisible : xl/workbook.xml absent", 0, "file.xml");
        var names = new List<string>();
        using var es = entry.Open();
        using var xr = System.Xml.XmlReader.Create(es, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        while (xr.Read())
            if (xr.NodeType == System.Xml.XmlNodeType.Element && xr.LocalName == "sheet" && xr.GetAttribute("name") is { } n) names.Add(n);
        return names;
    }

    /// <summary>Lit un fichier en <see cref="TabularTable"/> neutre (Domaine).</summary>
    public static TabularTable ReadTable(string path, TabularReadOptions? options = null)
    {
        options ??= new TabularReadOptions();
        var info = Open(path);
        var name = info.Name;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return info.Extension.ToLowerInvariant() switch
            {
                ".xlsx" or ".xlsm" => ReadExcel(fs, name, options),
                ".csv" or ".txt" or ".tsv" => ReadCsvTable(fs, name, options),
                var e => throw new ImportException($"extension non prise en charge : « {e} » (attendu .xlsx ou .csv)", 0, "file.format"),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"lecture impossible : {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- CSV

    public static TabularData ReadCsv(Stream stream) => ToData(ReadCsvTable(stream, "", new TabularReadOptions()));

    public static TabularTable ReadCsvTable(Stream stream, string fileName, TabularReadOptions options)
    {
        var bytes = ReadBounded(stream);
        var msgs = new List<ImportMessage>();
        var (text, encoding) = Decode(bytes, options.Encoding, msgs);
        if (text.Contains('\0', StringComparison.Ordinal))
            throw new ImportException("fichier binaire (caractère nul) : ce n'est pas un CSV", 0, "file.binary");
        char delim = options.Delimiter ?? DetectDelimiter(text);
        if (options.Delimiter == null)
            msgs.Add(new ImportMessage(0, "", ImportSeverity.Info, "file.delimiter", $"séparateur détecté : {(delim == '\t' ? "tabulation" : "« " + delim + " »")}"));
        var records = ParseCsv(text, delim);
        return Build(records, new TabularSource(fileName, "csv", encoding, delim, null, msgs.ToValueList()), msgs);
    }

    private static byte[] ReadBounded(Stream s)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > MaxFileBytes) throw new ImportException("fichier trop gros", 0, "file.too-large");
        }
        return ms.ToArray();
    }

    private static (string Text, string Encoding) Decode(byte[] b, string? forced, List<ImportMessage> msgs)
    {
        if (forced != null)
        {
            return forced.ToLowerInvariant() switch
            {
                "utf-8" or "utf8" => (new UTF8Encoding(false).GetString(Skip(b, 0xEF, 0xBB, 0xBF)), "utf-8"),
                "utf-16le" => (Encoding.Unicode.GetString(Skip(b, 0xFF, 0xFE)), "utf-16le"),
                "utf-16be" => (Encoding.BigEndianUnicode.GetString(Skip(b, 0xFE, 0xFF)), "utf-16be"),
                "windows-1252" => (Win1252().GetString(b), "windows-1252"),
                var other => throw new ImportException($"encodage non pris en charge : « {other} »", 0, "file.encoding"),
            };
        }
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return (Encoding.UTF8.GetString(b, 3, b.Length - 3), "utf-8");
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode.GetString(b, 2, b.Length - 2), "utf-16le");
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2), "utf-16be");
        if (Array.IndexOf(b, (byte)0) >= 0) throw new ImportException("fichier binaire (caractère nul) : ce n'est pas un CSV", 0, "file.binary");
        try { return (new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b), "utf-8"); }
        catch (DecoderFallbackException)
        {
            msgs.Add(new ImportMessage(0, "", ImportSeverity.Warning, "file.encoding-assumed", "encodage non UTF-8 : Windows-1252 supposé (modifiable dans l'aperçu)"));
            return (Win1252().GetString(b), "windows-1252");
        }
    }

    private static byte[] Skip(byte[] b, params byte[] bom)
    {
        if (b.Length < bom.Length) return b;
        for (int i = 0; i < bom.Length; i++) if (b[i] != bom[i]) return b;
        return b[bom.Length..];
    }

    private static Encoding Win1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    private sealed record Rec(int Line, List<string> Cells);

    private static List<Rec> ParseCsv(string t, char delim)
    {
        var records = new List<Rec>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        int line = 1, start = 1;
        bool quoted = false, wasQuoted = false;
        long nonEmpty = 0;

        void EndCell()
        {
            if (cell.Length > MaxCellLength) throw new ImportException($"cellule de plus de {MaxCellLength} caractères", start, "file.cell-too-long");
            if (cells.Count >= MaxColumns) throw new ImportException($"plus de {MaxColumns} colonnes", start, "file.too-many-columns");   // refus dès la cellule en trop : pas d'amplification mémoire
            var s = SpreadsheetText.Restore(cell.ToString());
            if (s.Length > 0 && ++nonEmpty > MaxCells) throw new ImportException($"plus de {MaxCells} cellules non vides", start, "file.too-many-cells");
            cells.Add(s);
            cell.Clear();
            wasQuoted = false;
        }

        void EndRecord()
        {
            EndCell();
            if (cells.Any(c => c.Length > 0))
            {
                if (cells.Count > MaxColumns) throw new ImportException($"plus de {MaxColumns} colonnes", start, "file.too-many-columns");
                if (records.Count > MaxRows) throw new ImportException($"plus de {MaxRows} lignes", start, "file.too-many-rows");
                records.Add(new Rec(start, cells.ToList()));
            }
            cells.Clear();
        }

        for (int i = 0; i < t.Length; i++)
        {
            char ch = t[i];
            if (cell.Length > MaxCellLength) throw new ImportException($"cellule de plus de {MaxCellLength} caractères", start, "file.cell-too-long");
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
        if (quoted) throw new ImportException("guillemet non refermé", start, "file.unclosed-quote");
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

    private static TabularTable ReadExcel(Stream fs, string fileName, TabularReadOptions options)
    {
        var msgs = new List<ImportMessage>();
        CheckArchive(fs, out var notes);
        msgs.AddRange(notes);
        fs.Position = 0;
        try
        {
            using var wb = new XLWorkbook(fs);
            var ws = options.Sheet == null
                ? wb.Worksheets.FirstOrDefault(w => w.Visibility == XLWorksheetVisibility.Visible) ?? wb.Worksheets.FirstOrDefault()
                : wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, options.Sheet, StringComparison.OrdinalIgnoreCase));
            if (ws == null) throw new ImportException(options.Sheet == null ? "classeur sans feuille" : $"feuille « {options.Sheet} » introuvable", 0, "file.sheet");
            if (ws.Visibility != XLWorksheetVisibility.Visible)
                msgs.Add(new ImportMessage(0, "", ImportSeverity.Info, "file.hidden", $"la feuille « {ws.Name} » est masquée : lue car choisie"));
            if ((ws.LastRowUsed()?.RowNumber() ?? 0) > MaxRows + 1) throw new ImportException($"plus de {MaxRows} lignes", 0, "file.too-many-rows");
            int width = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (width > MaxColumns) throw new ImportException($"plus de {MaxColumns} colonnes", 0, "file.too-many-columns");
            if (ws.MergedRanges.Any())
                msgs.Add(new ImportMessage(0, "", ImportSeverity.Info, "file.merged", "cellules fusionnées : seule la valeur de la cellule en haut à gauche est lue"));
            int hiddenRows = 0;
            var records = new List<Rec>();
            long nonEmpty = 0;
            foreach (var row in ws.RowsUsed())
            {
                int rn = row.RowNumber();
                if (row.IsHidden) hiddenRows++;
                var cells = new string[width];
                Array.Fill(cells, "");
                bool bad = false;
                foreach (var c in row.CellsUsed())
                {
                    if (c.HasFormula)
                    {
                        msgs.Add(new ImportMessage(rn, c.Address.ColumnLetter, ImportSeverity.Error, "file.formula", $"cellule {c.Address} : formule refusée (les formules ne sont pas évaluées)"));
                        bad = true;
                        continue;
                    }
                    if (c.Value.Type == XLDataType.Error)
                    {
                        msgs.Add(new ImportMessage(rn, c.Address.ColumnLetter, ImportSeverity.Error, "file.error-value", $"cellule {c.Address} : valeur d'erreur Excel refusée"));
                        bad = true;
                        continue;
                    }
                    var s = CellText(c.Value, c.Address.ToString()!);
                    if (s.Length > MaxCellLength) throw new ImportException($"cellule {c.Address} de plus de {MaxCellLength} caractères", rn, "file.cell-too-long");
                    if (s.Length > 0 && ++nonEmpty > MaxCells) throw new ImportException($"plus de {MaxCells} cellules non vides", rn, "file.too-many-cells");
                    cells[c.Address.ColumnNumber - 1] = c.Value.Type == XLDataType.Text ? SpreadsheetText.Restore(s) : s;
                }
                if (bad || cells.All(x => x.Length == 0)) continue;
                records.Add(new Rec(rn, cells.ToList()));
            }
            int hiddenCols = Enumerable.Range(1, width).Count(i => ws.Column(i).IsHidden);
            if (hiddenRows + hiddenCols > 0)
                msgs.Add(new ImportMessage(0, "", ImportSeverity.Info, "file.hidden", $"{hiddenRows} ligne(s) et {hiddenCols} colonne(s) masquées sont importées"));
            return Build(records, new TabularSource(fileName, "xlsx", "", null, ws.Name, msgs.ToValueList()), msgs);
        }
        catch (Exception ex) when (ex is not ImportException and not OutOfMemoryException)
        {
            throw new ImportException($"classeur Excel illisible : {ex.Message}", 0, "file.xml");
        }
    }

    /// <summary>Texte d'une cellule ; nombre → décimal sans exposant (forme aller-retour la plus courte), sinon la forme à exposant (refusée plus loin : <c>value.number</c>).</summary>
    private static string CellText(XLCellValue v, string address) => v.Type switch
    {
        XLDataType.Blank => "",
        XLDataType.Text => v.GetText(),
        XLDataType.Number => NumberText(v.GetNumber()),
        XLDataType.Boolean => v.GetBoolean() ? "TRUE" : "FALSE",
        XLDataType.DateTime => v.GetDateTime().ToString("s", CultureInfo.InvariantCulture),
        XLDataType.TimeSpan => v.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture),
        _ => throw new ImportException($"cellule {address} : valeur d'erreur Excel", 0, "file.error-value"),
    };

    internal static string NumberText(double d)
    {
        var r = d.ToString("R", CultureInfo.InvariantCulture);
        if (!r.Contains('E', StringComparison.Ordinal)) return r;
        return decimal.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? (m == 0 ? "0" : (m / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture)) : r;
    }

    /// <summary>
    /// Refuse bombes de décompression, archives absurdes, chemins absolus ou « .. », entrées chiffrées et DTD/entités XML avant de laisser
    /// une bibliothèque XML ouvrir quoi que ce soit. <paramref name="notes"/> : liaisons externes, connexions, macros (ignorées, jamais exécutées).
    /// </summary>
    private static void CheckArchive(Stream fs, out List<ImportMessage> notes)
    {
        notes = new List<ImportMessage>();
        try
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count is 0 or > MaxZipEntries) throw new ImportException($"archive invalide ({zip.Entries.Count} entrées)", 0, "file.archive");
            long total = 0;
            var buf = new byte[81920];
            bool external = false;
            foreach (var e in zip.Entries)
            {
                var name = e.FullName;
                if (name.StartsWith('/') || name.StartsWith('\\') || name.Contains(':', StringComparison.Ordinal) || name.Split('/', '\\').Contains(".."))
                    throw new ImportException($"archive refusée : chemin d'entrée dangereux « {Shorten(name)} »", 0, "file.archive");
                if (e.Length > MaxUncompressedBytes) throw new ImportException("classeur refusé : contenu décompressé démesuré", 0, "file.zip-bomb");
                if (name.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase) || name.Equals("xl/connections.xml", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) external = true;
                bool xml = name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);
                try
                {
                    using var s = e.Open();
                    int n;
                    var carry = new byte[DoctypeCarry];
                    int carried = 0;
                    var window = new byte[buf.Length + DoctypeCarry];
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        if ((total += n) > MaxUncompressedBytes) throw new ImportException("classeur refusé : contenu décompressé démesuré (bombe de décompression ?)", 0, "file.zip-bomb");
                        if (!xml) continue;
                        // TOUS les blocs sont examinés (fenêtre glissante : un motif à cheval sur deux blocs est vu) ; un commentaire géant avant la DTD ne la cache plus
                        Buffer.BlockCopy(carry, 0, window, 0, carried);
                        Buffer.BlockCopy(buf, 0, window, carried, n);
                        int len = carried + n;
                        if (ContainsDoctype(window, len)) throw new ImportException($"classeur refusé : déclaration DTD/entité XML dans « {Shorten(name)} »", 0, "file.xml");
                        carried = Math.Min(DoctypeCarry, len);
                        Buffer.BlockCopy(window, len - carried, carry, 0, carried);
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
                {
                    throw new ImportException($"archive refusée : entrée « {Shorten(name)} » chiffrée ou illisible", 0, "file.archive");
                }
            }
            if (external)
                notes.Add(new ImportMessage(0, "", ImportSeverity.Info, "file.external-ignored", "liaisons externes, connexions de données ou macros présentes : ignorées, jamais exécutées"));
        }
        catch (InvalidDataException ex)
        {
            throw new ImportException($"ce n'est pas un classeur .xlsx valide : {ex.Message}", 0, "file.archive");
        }
    }

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..59] + "…";

    /// <summary>Recouvrement entre deux blocs : le plus long motif (« &lt;!DOCTYPE » en UTF-16) fait 18 octets.</summary>
    private const int DoctypeCarry = 17;

    private static readonly byte[][] DoctypePatterns =
    {
        "<!DOCTYPE"u8.ToArray(), "<!ENTITY"u8.ToArray(),
        Encoding.Unicode.GetBytes("<!DOCTYPE"), Encoding.BigEndianUnicode.GetBytes("<!DOCTYPE"),
        Encoding.Unicode.GetBytes("<!ENTITY"), Encoding.BigEndianUnicode.GetBytes("<!ENTITY"),
    };

    private static bool ContainsDoctype(byte[] buf, int n)
    {
        var span = buf.AsSpan(0, n);
        foreach (var p in DoctypePatterns) if (span.IndexOf(p) >= 0) return true;
        return false;
    }

    // ---------------------------------------------------------------- commun

    private static TabularTable Build(List<Rec> records, TabularSource source, List<ImportMessage> msgs)
    {
        if (records.Count == 0) throw new ImportException("fichier vide", 0, "file.empty");
        var header = records[0].Cells;
        int width = header.Count;
        while (width > 0 && header[width - 1].Trim().Length == 0 && records.Skip(1).All(r => r.Cells.Count <= width || r.Cells.Skip(width).All(c => c.Length == 0))) width--;
        var rows = new List<TabularLine>(records.Count - 1);
        for (int i = 1; i < records.Count; i++)
        {
            var r = records[i];
            if (r.Cells.Count > width && r.Cells.Skip(width).Any(c => c.Length > 0))
                msgs.Add(new ImportMessage(r.Line, "", ImportSeverity.Warning, "file.extra-cells", $"{r.Cells.Skip(width).Count(c => c.Length > 0)} cellule(s) au-delà de l'en-tête ignorée(s)"));
            rows.Add(new TabularLine(r.Line, r.Cells.Take(width).ToValueList()));
        }
        msgs.Sort(ExchangeSchema.CompareMessages);
        return new TabularTable(header.Take(width).ToValueList(), rows.ToValueList(), source with { ReadMessages = msgs.ToValueList() });
    }
}
