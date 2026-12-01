namespace LammeCAD.Domain.Articles;

/// <summary>Aperçu d'un import JSON : ajoutés / modifiés (articles tels qu'écrits) / inchangés / rendus obsolètes ; doublons probables ; erreurs bloquantes.</summary>
public sealed record CatalogDiffResult(ValueList<Article> Added, ValueList<Article> Changed, int Unchanged, ValueList<Article> Obsoleted,
    ValueList<DuplicateGroup> Duplicates, ValueList<string> Errors)
{
    public bool HasErrors => Errors.Count > 0;
    public int Total => Added.Count + Changed.Count + Obsoleted.Count;
}

/// <summary>Comparaison d'un fichier d'articles avec le catalogue (fonction pure).</summary>
public static class CatalogDiff
{
    public static CatalogDiffResult Compute(IArticleCatalog current, ArticleFile incoming, bool obsoleteMissingOfManufacturer)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(incoming);
        var errors = new List<string>();
        if (current.Currency.Length > 0 && incoming.Currency.Length > 0 && current.Currency != incoming.Currency)
            errors.Add($"devise du fichier ({incoming.Currency}) différente de celle de la base ({current.Currency})");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<Article>();
        int i = 0;
        foreach (var a in incoming.Articles)
        {
            i++;
            if (a == null) { errors.Add($"article {i} nul"); continue; }
            if (ArticleValidator.Error(a) is { } e) { errors.Add($"article {i} ({a.Reference}) : {e}"); continue; }
            if (!keys.Add(a.Key)) { errors.Add($"article {i} : référence en double « {a.Reference} » (clé pliée {a.Key})"); continue; }
            valid.Add(a);
        }
        var added = new List<Article>();
        var changed = new List<Article>();
        int unchanged = 0;
        foreach (var a in valid)
        {
            var ex = current.Find(a.Reference);
            if (ex == null) added.Add(a);
            else if (CatalogRollback.Same(ex, a)) unchanged++;
            else changed.Add(a);
        }
        var obsoleted = new List<Article>();
        if (obsoleteMissingOfManufacturer)
        {
            var manufacturers = valid.Select(a => CatalogText.Fold(a.Manufacturer)).Where(m => m.Length > 0).ToHashSet(StringComparer.Ordinal);
            foreach (var a in current.All)
                if (!a.Obsolete && !keys.Contains(a.Key) && manufacturers.Contains(CatalogText.Fold(a.Manufacturer)))
                    obsoleted.Add(a with { Obsolete = true });
        }
        var dup = ArticleDuplicates.FindAgainst(current, added.Concat(changed));
        Order(added); Order(changed); Order(obsoleted);
        return new CatalogDiffResult(added.ToValueList(), changed.ToValueList(), unchanged, obsoleted.ToValueList(), dup.ToValueList(), errors.ToValueList());
    }

    private static void Order(List<Article> l) => l.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
}
