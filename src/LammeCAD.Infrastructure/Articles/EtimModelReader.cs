using System.Text;
using LammeCAD.Domain.Articles;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>
/// Options de lecture d'un export CSV de modèle ETIM. <see cref="Delimiter"/> nul : détecté sur l'en-tête (« ; », tabulation, « , »).
/// <see cref="CodeColumn"/>, <see cref="LabelColumn"/> : nom d'en-tête ou rang 1-based (« 2 ») ; nuls : détectés d'après l'en-tête
/// (<see cref="EtimModelReader.CodeAliases"/>, <see cref="EtimModelReader.LabelAliases"/>). <see cref="Encoding"/> nul : UTF-8 strict.
/// </summary>
public sealed record EtimCsvOptions(long MaxBytes = EtimModelReader.DefaultMaxBytes, char? Delimiter = null, string? CodeColumn = null, string? LabelColumn = null,
    Encoding? Encoding = null, string SourceName = "");

/// <summary>Ligne refusée (numéro 1-based dans le fichier, motif).</summary>
public sealed record EtimLineError(int Line, string Reason);

/// <summary>Résultat de lecture : modèle (lignes valides), lignes refusées (200 au plus), nombre total de refus, délimiteur et colonnes retenus, avertissements.</summary>
public sealed record EtimModelRead(EtimModel Model, IReadOnlyList<EtimLineError> Errors, int ErrorCount, int Lines, char Delimiter, string CodeColumn, string LabelColumn,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Lecteur d'export CSV d'un modèle ETIM (classes : code « EC000000 » + libellé), fichier téléchargé par l'utilisateur. Aucun code, libellé ni structure ETIM n'est
/// supposé : l'en-tête est lu, les colonnes sont trouvées par nom (alias usuels) ou désignées par l'utilisateur ; sans en-tête, une première ligne dont la
/// première cellule est un code de classe est lue comme donnée (colonnes 1 et 2). Seul le format CSV est pris en charge (le format XML « ETIM model » n'est pas
/// lu : sa structure n'est pas documentée publiquement dans ce dépôt). Entrée non fiable : taille et longueur de ligne bornées, UTF-8 strict, erreurs par ligne
/// (une ligne refusée n'arrête pas la lecture), code exactement EC + 6 chiffres, doublon de libellé différent refusé.
/// </summary>
public static class EtimModelReader
{
    public const long DefaultMaxBytes = 64L * 1024 * 1024;
    public const int MaxLineChars = 16 * 1024, MaxReportedErrors = 200;

    /// <summary>Noms d'en-tête reconnus (comparés sans casse ni séparateurs) : réglage de lecture, PAS une donnée ETIM ; sinon l'utilisateur désigne la colonne.</summary>
    public static readonly IReadOnlyList<string> CodeAliases = ["ARTCLASSID", "CLASSID", "ETIMCLASS", "ETIMCLASSID", "CLASSCODE", "CLASS", "CODE", "ECCODE", "EC"];
    public static readonly IReadOnlyList<string> LabelAliases = ["ARTCLASSDESC", "CLASSDESC", "CLASSDESCRIPTION", "CLASSNAME", "DESCRIPTION", "LABEL", "NAME", "LIBELLE", "DESIGNATION"];

    /// <summary>Lit un fichier. Trop gros, illisible, ni UTF-8 ni CSV exploitable : <see cref="InvalidDataException"/>.</summary>
    public static EtimModelRead Read(string path, EtimCsvOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var o = options ?? new EtimCsvOptions();
        if (o.SourceName.Length == 0) o = o with { SourceName = Path.GetFileName(path) };
        FileStream fs;
        try
        {
            if (new FileInfo(path).Length > o.MaxBytes) throw new InvalidDataException($"fichier trop volumineux (> {o.MaxBytes} octets)");
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("fichier illisible : " + e.Message, e);
        }
        using (fs) return Read(fs, o);
    }

    public static EtimModelRead Read(Stream stream, EtimCsvOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var o = options ?? new EtimCsvOptions();
        var enc = o.Encoding ?? new UTF8Encoding(false, throwOnInvalidBytes: true);
        try
        {
            using var reader = new StreamReader(stream, enc, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024, leaveOpen: true);
            return Run(reader, o);
        }
        catch (DecoderFallbackException e)
        {
            throw new InvalidDataException("le fichier n'est pas en UTF-8 valide (enregistrez-le en UTF-8 ou précisez l'encodage)", e);
        }
    }

    private static EtimModelRead Run(StreamReader reader, EtimCsvOptions o)
    {
        long chars = 0;
        int lineNo = 0;
        string? NextLine()
        {
            var sb = new StringBuilder();
            int c;
            bool any = false;
            while ((c = reader.Read()) >= 0)
            {
                any = true;
                if (++chars > o.MaxBytes) throw new InvalidDataException($"fichier trop volumineux (> {o.MaxBytes} caractères)");
                if (c == '\n') break;
                if (c == '\r') { if (reader.Peek() == '\n') reader.Read(); break; }
                if (sb.Length >= MaxLineChars) throw new InvalidDataException($"ligne {lineNo + 1} trop longue (> {MaxLineChars} caractères) : fichier non CSV ?");
                sb.Append((char)c);
            }
            if (!any) return null;
            lineNo++;
            return sb.ToString();
        }

        string? header;
        do { header = NextLine(); } while (header != null && header.Trim().Length == 0);
        if (header == null) throw new InvalidDataException("fichier vide");
        header = header.TrimStart('﻿');

        var delimiter = o.Delimiter ?? DetectDelimiter(header);
        var first = Split(header, delimiter) ?? throw new InvalidDataException($"ligne {lineNo} : guillemets non fermés");
        int codeIdx, labelIdx;
        string codeName, labelName;
        bool headerless = EtimModel.NormalizeCode(first[0]) != null && o.CodeColumn == null;
        var warnings = new List<string>();
        if (headerless)
        {
            codeIdx = 0; labelIdx = first.Count > 1 ? 1 : -1;
            codeName = "1"; labelName = labelIdx < 0 ? "" : "2";
            warnings.Add("aucun en-tête : première colonne = code de classe, deuxième = libellé");
        }
        else
        {
            codeIdx = Resolve(first, o.CodeColumn, CodeAliases, "code de classe");
            labelIdx = Resolve(first, o.LabelColumn, LabelAliases, "libellé");
            if (codeIdx == labelIdx) throw new InvalidDataException("la colonne du code et celle du libellé sont identiques");
            codeName = first[codeIdx]; labelName = first[labelIdx];
        }

        var classes = new SortedDictionary<string, EtimClassInfo>(StringComparer.Ordinal);
        var errors = new List<EtimLineError>();
        int errorCount = 0, lines = 0;
        void Fail(int line, string why) { errorCount++; if (errors.Count < MaxReportedErrors) errors.Add(new EtimLineError(line, why)); }

        void Data(string text, int line)
        {
            var cells = Split(text, delimiter);
            if (cells == null) { Fail(line, "guillemets non fermés"); return; }
            lines++;
            if (cells.Count <= Math.Max(codeIdx, labelIdx)) { Fail(line, $"{cells.Count} colonne(s), {Math.Max(codeIdx, labelIdx) + 1} attendue(s)"); return; }
            var raw = cells[codeIdx].Trim();
            var code = EtimModel.NormalizeCode(raw);
            if (code == null) { Fail(line, $"code de classe invalide « {Clip(raw)} » (EC suivi de 6 chiffres attendu)"); return; }
            var label = Collapse(cells[labelIdx]);
            if (EtimModel.LabelError(label) is { } why) { Fail(line, $"classe {code} : {why}"); return; }
            if (classes.TryGetValue(code, out var prev))
            {
                if (!string.Equals(prev.Label, label, StringComparison.Ordinal)) Fail(line, $"classe {code} en double avec un libellé différent (première ligne conservée)");
                return;
            }
            if (classes.Count >= EtimModel.MaxClasses) throw new InvalidDataException($"plus de {EtimModel.MaxClasses} classes");
            classes[code] = new EtimClassInfo(code, label);
        }

        if (headerless) Data(header, lineNo);
        string? l;
        while ((l = NextLine()) != null)
            if (l.Trim().Length > 0) Data(l, lineNo);

        return new EtimModelRead(new EtimModel(o.SourceName, classes), errors, errorCount, lines, delimiter, codeName, labelName, warnings);
    }

    private static string Clip(string s) => s.Length <= 40 ? s : s[..40] + "…";

    private static string Collapse(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static int Resolve(IReadOnlyList<string> header, string? spec, IReadOnlyList<string> aliases, string what)
    {
        if (spec != null)
        {
            if (int.TryParse(spec.Trim(), out var n) && n >= 1 && n <= header.Count) return n - 1;
            var i = header.ToList().FindIndex(h => Norm(h) == Norm(spec) && Norm(spec).Length > 0);
            if (i >= 0) return i;
            throw new InvalidDataException($"colonne « {Clip(spec)} » ({what}) introuvable dans l'en-tête : {Describe(header)}");
        }
        foreach (var a in aliases)
        {
            var i = header.ToList().FindIndex(h => Norm(h) == a);
            if (i >= 0) return i;
        }
        throw new InvalidDataException($"colonne du {what} non reconnue dans l'en-tête ({Describe(header)}) : désignez-la par son nom ou son rang");
    }

    private static string Describe(IReadOnlyList<string> header) =>
        string.Join(" | ", header.Take(12).Select((h, i) => $"{i + 1}={Clip(h)}")) + (header.Count > 12 ? " | …" : "");

    /// <summary>Délimiteur le plus fréquent de l'en-tête hors guillemets (« ; » en cas d'égalité).</summary>
    public static char DetectDelimiter(string line)
    {
        int semi = 0, tab = 0, comma = 0;
        bool quoted = false;
        foreach (var c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted) { if (c == ';') semi++; else if (c == '\t') tab++; else if (c == ',') comma++; }
        }
        return semi >= tab && semi >= comma ? ';' : tab >= comma ? '\t' : ',';
    }

    /// <summary>Découpe une ligne CSV (guillemets doublés « "" » admis) ; guillemets non fermés → nul. Les cellules multi-lignes ne sont pas prises en charge.</summary>
    internal static List<string>? Split(string line, char delimiter)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else quoted = false; }
                else sb.Append(c);
            }
            else if (c == '"' && sb.Length == 0) quoted = true;
            else if (c == delimiter) { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        if (quoted) return null;
        cells.Add(sb.ToString());
        return cells;
    }
}
