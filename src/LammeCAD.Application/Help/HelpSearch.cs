using System.Globalization;
using System.Text;

namespace LammeCAD.Application.Help;

/// <summary>Résultat de recherche : page (nom de fichier), titre de section, extrait de la première ligne trouvée, score (plus haut = mieux).</summary>
public sealed record HelpHit(string File, string Section, string Excerpt, int Score);

/// <summary>
/// Recherche plein texte dans les pages d'aide (Markdown) : une section (titre « # » et texte qui suit) correspond si elle contient tous les
/// mots de la requête, casse et accents ignorés. Les sections dont le titre contient des mots passent devant. Fonction pure.
/// </summary>
public static class HelpSearch
{
    public const int MaxHits = 50, ExcerptLength = 140;

    public static IReadOnlyList<HelpHit> Find(IReadOnlyDictionary<string, string> pages, string query, int max = MaxHits)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var words = Fold(query ?? "").Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        if (words.Count == 0) return Array.Empty<HelpHit>();
        var hits = new List<HelpHit>();
        foreach (var (file, text) in pages.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            foreach (var (title, lines) in Sections(text ?? ""))
            {
                var foldedBody = lines.Select(Fold).ToList();
                var all = Fold(title) + "\n" + string.Join("\n", foldedBody);
                if (!words.All(w => all.Contains(w, StringComparison.Ordinal))) continue;
                int inTitle = words.Count(w => Fold(title).Contains(w, StringComparison.Ordinal));
                int line = foldedBody.FindIndex(l => words.Any(w => l.Contains(w, StringComparison.Ordinal)));
                var excerpt = line < 0 ? "" : Clean(lines[line]);
                if (excerpt.Length > ExcerptLength) excerpt = excerpt[..ExcerptLength] + "…";
                int occurrences = words.Sum(w => Count(all, w));
                hits.Add(new HelpHit(file, title, excerpt, inTitle * 100 + Math.Min(occurrences, 99)));
            }
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.File, StringComparer.Ordinal).Take(Math.Max(0, max)).ToList();
    }

    /// <summary>Sections d'une page : titre (sans les « # ») et lignes qui suivent jusqu'au titre suivant ; texte avant le premier titre : titre vide.</summary>
    internal static IEnumerable<(string Title, List<string> Lines)> Sections(string text)
    {
        string title = "";
        var lines = new List<string>();
        bool inCode = false;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal)) inCode = !inCode;
            if (!inCode && raw.StartsWith('#'))
            {
                if (title.Length > 0 || lines.Any(l => l.Trim().Length > 0)) yield return (title, lines);
                title = raw.TrimStart('#').Trim();
                lines = new List<string>();
                continue;
            }
            lines.Add(raw);
        }
        if (title.Length > 0 || lines.Any(l => l.Trim().Length > 0)) yield return (title, lines);
    }

    /// <summary>Minuscules sans accents (é → e, ß → ss).</summary>
    public static string Fold(string s)
    {
        var d = s.ToLowerInvariant().Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string Clean(string line) => line.Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).TrimStart('-', '*', ' ', '|').Trim();

    private static int Count(string s, string w)
    {
        int n = 0;
        for (int i = s.IndexOf(w, StringComparison.Ordinal); i >= 0; i = s.IndexOf(w, i + w.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
