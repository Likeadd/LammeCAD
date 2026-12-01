namespace LammeCAD.Domain.Articles;

/// <summary>Article associé proposé : <see cref="ForReference"/> = article affecté qui le suggère ; <see cref="Article"/> nul si absent du catalogue.</summary>
public sealed record AssociateSuggestion(string ForReference, ArticleAccessory Item, Article? Article)
{
    public string Reference => Item.Reference;
}

/// <summary>Articles associés (suggérés, jamais comptés d'office) d'un ou plusieurs articles affectés.</summary>
public static class ArticleAssociates
{
    /// <summary>
    /// Associés des articles <paramref name="assigned"/> trouvés dans le catalogue. Exclus : articles déjà affectés, accessoires déjà comptés
    /// d'office par la nomenclature. Même associé suggéré par plusieurs articles : une seule proposition, quantités cumulées (× quantité affectée) ;
    /// quantité totale hors bornes : proposition omise. Ordre : ordre d'affectation puis d'association.
    /// </summary>
    public static IReadOnlyList<AssociateSuggestion> Suggest(IEnumerable<ArticleRefEntry> assigned, IArticleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(assigned);
        ArgumentNullException.ThrowIfNull(catalog);
        var entries = assigned.ToList();
        var skip = new HashSet<string>(entries.Select(e => e.Key), StringComparer.Ordinal);
        foreach (var e in entries)
            if (catalog.Find(e.Reference) is { } a) foreach (var x in a.Accessories) skip.Add(CatalogText.Key(x.Reference));
        var byKey = new Dictionary<string, (string For, string Ref, decimal Qty)>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var e in entries)
        {
            if (catalog.Find(e.Reference) is not { } a) continue;
            foreach (var x in a.Associated)
            {
                var k = CatalogText.Key(x.Reference);
                if (skip.Contains(k)) continue;
                var q = e.Quantity * x.Quantity;
                if (byKey.TryGetValue(k, out var cur)) byKey[k] = (cur.For, cur.Ref, cur.Qty + q);
                else { byKey[k] = (a.Reference, x.Reference.Trim(), q); order.Add(k); }
            }
        }
        return order.Where(k => byKey[k].Qty is > 0 and <= ArticleRefText.MaxQuantity)
            .Select(k => new AssociateSuggestion(byKey[k].For, new ArticleAccessory(byKey[k].Ref, byKey[k].Qty), catalog.Find(byKey[k].Ref))).ToList();
    }

    /// <summary>Texte de référence du composant complété par les associés retenus (<c>[n*]REF; …</c>) ; entrées existantes conservées, associés déjà présents omis.</summary>
    public static string AppendTo(string? current, IEnumerable<AssociateSuggestion> chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        var entries = ArticleRefText.Parse(current).Entries.ToList();
        var keys = entries.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var s in chosen)
            if (keys.Add(CatalogText.Key(s.Reference))) entries.Add(new ArticleRefEntry(s.Reference.Trim(), s.Item.Quantity));
        return ArticleRefText.Format(entries);
    }
}
