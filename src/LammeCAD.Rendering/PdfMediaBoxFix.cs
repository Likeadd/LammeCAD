using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LammeCAD.Rendering;

/// <summary>
/// Skia écrit les tailles de page PDF en points <b>entiers</b> (1190,55 → 1191). Ce correctif remplace chaque <c>/MediaBox</c> par la taille exacte demandée
/// (précision 0,01 pt) et recalcule les décalages de la table <c>xref</c> et <c>startxref</c> (les objets suivants sont décalés de la différence de longueur).
/// Le document Skia est classique (table xref, sans flux d'objets) ; sinon il est rendu tel quel (PDF valide, tailles arrondies au point : écart ≤ 0,5 pt).
/// Seuls les dictionnaires <c>/Type /Page</c> sont corrigés : un nom de projet contenant « /MediaBox [0 0 595 842] » ne fausse plus le compte.
/// </summary>
internal static partial class PdfMediaBoxFix
{
    [GeneratedRegex(@"/MediaBox \[0 0 \d+ \d+\]", RegexOptions.CultureInvariant)]
    private static partial Regex Box();

    [GeneratedRegex(@"/Type\s*/Page(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PageType();

    /// <summary>Vrai si la position est dans le dictionnaire d'un objet <c>/Type /Page</c> et hors de toute chaîne littérale « ( … ) ».</summary>
    private static bool IsPageBox(string text, int pos)
    {
        int obj = text.LastIndexOf(" obj", pos, StringComparison.Ordinal);
        int end = text.IndexOf("endobj", pos, StringComparison.Ordinal);
        if (obj < 0 || end < 0) return false;
        int depth = 0;
        for (int i = obj; i < pos; i++)
        {
            char c = text[i];
            if (c == '\\' && depth > 0) i++;
            else if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
        }
        if (depth > 0) return false;
        // /Type /Page hors chaîne dans le même objet (les chaînes sont retirées avant la recherche)
        var segment = StripStrings(text.AsSpan(obj, end - obj));
        return PageType().IsMatch(segment);
    }

    private static string StripStrings(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (depth > 0)
            {
                if (c == '\\') i++;
                else if (c == '(') depth++;
                else if (c == ')') depth--;
                continue;
            }
            if (c == '(') { depth++; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static byte[] Apply(byte[] pdf, IReadOnlyList<(double W, double H)> pagesPt) => Apply(pdf, pagesPt, out _);

    /// <summary><paramref name="applied"/> : vrai si toutes les MediaBox ont été remises à la taille exacte (sinon le PDF est rendu tel quel).</summary>
    public static byte[] Apply(byte[] pdf, IReadOnlyList<(double W, double H)> pagesPt, out bool applied)
    {
        applied = false;
        var text = Encoding.Latin1.GetString(pdf);
        // seuls les dictionnaires /Type /Page comptent : un texte « /MediaBox [0 0 595 842] » dans une chaîne (/Title) n'est jamais une page
        var matches = Box().Matches(text).Where(m => IsPageBox(text, m.Index)).ToList();
        if (matches.Count != pagesPt.Count) return pdf;
        // les pages Skia ne sont pas forcément écrites dans l'ordre : on associe chaque boîte à la page de même taille entière
        var pool = pagesPt.Select(p => (p.W, p.H, Used: false)).ToList();
        var edits = new List<(int Pos, int OldLen, string New)>();
        foreach (var m in matches)
        {
            var nums = Regex.Matches(m.Value, @"\d+").Select(x => int.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
            int k = pool.FindIndex(p => !p.Used && Math.Round(p.W) == nums[2] && Math.Round(p.H) == nums[3]);
            if (k < 0) k = pool.FindIndex(p => !p.Used && Math.Ceiling(p.W) == nums[2] && Math.Ceiling(p.H) == nums[3]);
            if (k < 0) return pdf;
            pool[k] = pool[k] with { Used = true };
            edits.Add((m.Index, m.Length, $"/MediaBox [0 0 {pool[k].W.ToString("0.##", CultureInfo.InvariantCulture)} {pool[k].H.ToString("0.##", CultureInfo.InvariantCulture)}]"));
        }
        int Map(int old) => old + edits.Where(e => e.Pos + e.OldLen <= old).Sum(e => e.New.Length - e.OldLen);

        int xref = text.LastIndexOf("\nxref\n", StringComparison.Ordinal);
        int sx = text.LastIndexOf("startxref\n", StringComparison.Ordinal);
        if (xref < 0 || sx < 0) return pdf;
        var sb = new StringBuilder(text.Length + 64);
        int last = 0;
        foreach (var e in edits)
        {
            sb.Append(text, last, e.Pos - last).Append(e.New);
            last = e.Pos + e.OldLen;
        }
        sb.Append(text, last, text.Length - last);
        var outText = sb.ToString();

        // table xref : entrées de 20 octets « oooooooooo ggggg n \n »
        int tableStart = Map(xref) + 1;
        var m2 = Regex.Match(outText[tableStart..], @"^xref\n0 (\d+)\n");
        if (!m2.Success) return pdf;
        int entries = int.Parse(m2.Groups[1].Value, CultureInfo.InvariantCulture);
        int first = tableStart + m2.Length;
        var table = new StringBuilder();
        for (int i = 0; i < entries; i++)
        {
            var line = outText.Substring(first + (i * 20), 20);
            if (line.Length != 20 || line[17] != 'n' && line[17] != 'f') return pdf;
            if (line[17] == 'n')
            {
                int old = int.Parse(line[..10], CultureInfo.InvariantCulture);
                line = Map(old).ToString("0000000000", CultureInfo.InvariantCulture) + line[10..];
            }
            table.Append(line);
        }
        outText = outText[..first] + table + outText[(first + (entries * 20))..];
        int sxNew = outText.LastIndexOf("startxref\n", StringComparison.Ordinal);
        var tail = Regex.Match(outText[sxNew..], @"^startxref\n(\d+)\n");
        if (!tail.Success) return pdf;
        outText = outText[..(sxNew + "startxref\n".Length)] + tableStart.ToString(CultureInfo.InvariantCulture) + outText[(sxNew + "startxref\n".Length + tail.Groups[1].Length)..];
        applied = true;
        return Encoding.Latin1.GetBytes(outText);
    }
}
