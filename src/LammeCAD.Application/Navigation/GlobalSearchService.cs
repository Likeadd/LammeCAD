using System.Globalization;
using System.Text;

namespace LammeCAD.Application.Navigation;

/// <summary>Genre d'un résultat de recherche globale ; l'ordre départage les résultats de même score.</summary>
public enum SearchKind { Command, Tool, Symbol, Folio, Component, Check }

/// <summary>Élément cherchable. <paramref name="Keywords"/> est cherché sans être affiché (identifiant de commande, clé de symbole).</summary>
public sealed record SearchEntry(SearchKind Kind, string Title, string Detail, object Target, bool Enabled = true, string Keywords = "");

/// <summary>Résultat : <paramref name="Target"/> est rendu tel quel à l'appelant, qui sait l'activer.</summary>
public sealed record SearchHit(SearchKind Kind, string Title, string Detail, int Score, object Target, bool Enabled);

public interface ISearchSource
{
    IEnumerable<SearchEntry> Entries();
}

/// <summary>
/// Recherche globale pure (spec 18 § 4) : casse et diacritiques ignorés, tous les mots requis, préfixe &gt; début de mot &gt; sous-chaîne
/// (le titre avant le détail), 50 résultats dont 12 par genre. Préfixes : <c>&gt;</c> commandes et outils, <c>#</c> folios, <c>@</c> composants,
/// <c>:</c> symboles. Les sources sont lues une fois, à la construction (instantané de l'ouverture de la recherche).
/// </summary>
public sealed class GlobalSearchService
{
    public const int DefaultMax = 50;
    public const int MaxPerKind = 12;

    private sealed record Indexed(SearchEntry Entry, string Title, string Rest);

    private readonly List<Indexed> _index = new();

    public GlobalSearchService(IReadOnlyList<ISearchSource> sources)
    {
        foreach (var source in sources)
            foreach (var e in source.Entries())
                _index.Add(new Indexed(e, Fold(e.Title), Fold(e.Detail + " " + e.Keywords)));
    }

    /// <summary>Minuscules sans diacritiques.</summary>
    public static string Fold(string text)
    {
        bool ascii = true;
        foreach (var c in text)
            if (c > 127) { ascii = false; break; }
        if (ascii) return text.ToLowerInvariant();
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    public IReadOnlyList<SearchHit> Query(string text, int max, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var query = (text ?? "").Trim();
        SearchKind[]? kinds = null;
        if (query.Length > 0)
        {
            kinds = query[0] switch
            {
                '>' => new[] { SearchKind.Command, SearchKind.Tool },
                '#' => new[] { SearchKind.Folio },
                '@' => new[] { SearchKind.Component },
                ':' => new[] { SearchKind.Symbol },
                _ => null,
            };
            if (kinds != null) query = query[1..];
        }
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var found = new List<(Indexed Item, int Score)>();
        for (int i = 0; i < _index.Count; i++)
        {
            if ((i & 1023) == 0) cancel.ThrowIfCancellationRequested();
            var item = _index[i];
            if (kinds != null && Array.IndexOf(kinds, item.Entry.Kind) < 0) continue;
            int score = 0;
            bool all = true;
            foreach (var w in words)
            {
                int s = 10 * Rank(item.Title, w);
                if (s == 0) s = Rank(item.Rest, w);
                if (s == 0) { all = false; break; }
                score += s;
            }
            if (all) found.Add((item, score));
        }

        found.Sort(static (a, b) =>
        {
            int c = b.Score.CompareTo(a.Score);
            if (c == 0) c = b.Item.Entry.Enabled.CompareTo(a.Item.Entry.Enabled);
            if (c == 0) c = a.Item.Entry.Kind.CompareTo(b.Item.Entry.Kind);
            if (c == 0) c = a.Item.Title.Length.CompareTo(b.Item.Title.Length);
            return c != 0 ? c : string.CompareOrdinal(a.Item.Title, b.Item.Title);
        });

        var perKind = new int[Enum.GetValues<SearchKind>().Length];
        var hits = new List<SearchHit>();
        foreach (var (item, score) in found)
        {
            if (hits.Count >= max) break;
            var e = item.Entry;
            if (perKind[(int)e.Kind]++ >= MaxPerKind) continue;
            hits.Add(new SearchHit(e.Kind, e.Title, e.Detail, score, e.Target, e.Enabled));
        }
        return hits;
    }

    /// <summary>3 = préfixe du texte, 2 = début d'un mot, 1 = sous-chaîne, 0 = absent.</summary>
    private static int Rank(string text, string word)
    {
        int at = text.IndexOf(word, StringComparison.Ordinal);
        if (at < 0) return 0;
        if (at == 0) return 3;
        while (at >= 0)
        {
            if (!char.IsLetterOrDigit(text[at - 1])) return 2;
            at = text.IndexOf(word, at + 1, StringComparison.Ordinal);
        }
        return 1;
    }
}
