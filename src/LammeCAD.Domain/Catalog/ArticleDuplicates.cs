using System.Text;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Articles;

public enum DuplicateReason { CompactReference, SupplierReference }

/// <summary>Groupe de doublons PROBABLES (clés pliées distinctes, triées). Jamais fusionnés, jamais bloquants.</summary>
public sealed record DuplicateGroup(DuplicateReason Reason, string Signature, ValueList<string> Keys);

/// <summary>Doublons probables d'un catalogue (ADR-0019 § 2) : même référence compacte, ou même couple fournisseur / référence fournisseur.</summary>
public static class ArticleDuplicates
{
    /// <summary>Clé pliée sans aucun caractère autre que lettre ou chiffre (« LC1-D09 » ≡ « LC1D09 »).</summary>
    public static string Compact(string? reference)
    {
        var sb = new StringBuilder();
        foreach (var ch in CatalogText.Key(reference)) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }

    public static IReadOnlyList<DuplicateGroup> Find(IEnumerable<Article> articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var byKey = new SortedDictionary<string, Article>(StringComparer.Ordinal);
        foreach (var a in articles) byKey[a.Key] = a;
        return Group(byKey.Values);
    }

    /// <summary>Groupes de l'union catalogue + <paramref name="incoming"/> (l'entrant remplace l'article de même clé) qui touchent au moins un article entrant.</summary>
    public static IReadOnlyList<DuplicateGroup> FindAgainst(IArticleCatalog catalog, IEnumerable<Article> incoming)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(incoming);
        var inKeys = new HashSet<string>(StringComparer.Ordinal);
        var all = new SortedDictionary<string, Article>(StringComparer.Ordinal);
        foreach (var a in catalog.All) all[a.Key] = a;
        foreach (var a in incoming) { all[a.Key] = a; inKeys.Add(a.Key); }
        var own = catalog.All.ToDictionary(a => a.Key, StringComparer.Ordinal);
        // un entrant identique à l'existant ne crée pas de nouveau doublon : seuls les groupes contenant une clé entrante NOUVELLE ou modifiée comptent
        inKeys.RemoveWhere(k => own.TryGetValue(k, out var o) && CatalogRollback.Same(o, all[k]));
        return Group(all.Values).Where(g => g.Keys.Any(inKeys.Contains)).ToList().AsReadOnly();
    }

    private static IReadOnlyList<DuplicateGroup> Group(IEnumerable<Article> sorted)
    {
        var list = sorted.ToList();
        var groups = new List<DuplicateGroup>();
        foreach (var g in list.Select(a => (Sig: Compact(a.Reference), a.Key)).Where(x => x.Sig.Length > 0).GroupBy(x => x.Sig, StringComparer.Ordinal))
            if (g.Count() > 1) groups.Add(new DuplicateGroup(DuplicateReason.CompactReference, g.Key, g.Select(x => x.Key).Order(StringComparer.Ordinal).ToValueList()));
        foreach (var g in list.Select(a => (Sig: CatalogText.Fold(a.Supplier) + "|" + CatalogText.Fold(a.SupplierReference), S: CatalogText.Fold(a.Supplier), R: CatalogText.Fold(a.SupplierReference), a.Key))
                     .Where(x => x.S.Length > 0 && x.R.Length > 0).GroupBy(x => x.Sig, StringComparer.Ordinal))
            if (g.Count() > 1) groups.Add(new DuplicateGroup(DuplicateReason.SupplierReference, g.Key, g.Select(x => x.Key).Order(StringComparer.Ordinal).ToValueList()));
        return groups.OrderBy(g => g.Reason).ThenBy(g => g.Signature, StringComparer.Ordinal).ToList().AsReadOnly();
    }
}

/// <summary>Contrôle des clés de symboles citées par les articles (ADR-0019, liaison article ↔ symbole).</summary>
public static class ArticleSymbolCheck
{
    /// <summary>Avertissements (français) pour chaque clé de symbole ou de canal absente de <paramref name="symbols"/> ; <paramref name="symbols"/> nul : aucun contrôle.</summary>
    public static IReadOnlyList<string> Warnings(IEnumerable<Article> articles, ISymbolCatalog? symbols)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var w = new List<string>();
        if (symbols == null) return w;
        foreach (var a in articles)
        {
            foreach (var k in Unknown(a, symbols)) w.Add($"article « {a.Reference} » : clé de symbole inconnue « {k} »");
        }
        return w;
    }

    /// <summary>Clés (symboles puis canaux) absentes de la bibliothèque, dans l'ordre de l'article, sans répétition.</summary>
    public static IReadOnlyList<string> Unknown(Article a, ISymbolCatalog symbols)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var res = new List<string>();
        foreach (var k in a.SymbolKeys.Concat(a.Channels.Select(c => c.SymbolKey)))
            if (k.Length > 0 && symbols.Find(k) == null && seen.Add(k)) res.Add(k);
        return res;
    }
}
