namespace LammeCAD.Domain.Articles;

/// <summary>
/// Règle de fusion d'un lot d'articles importés avec le catalogue :
/// <see cref="AddOnly"/> = seuls les articles nouveaux sont ajoutés (les existants ne sont pas touchés) ;
/// <see cref="Update"/> = nouveaux ajoutés + existants fusionnés (champs renseignés du fichier prioritaires, caractéristiques
/// complétées ; symboles, canaux, implantation, prix et dimensions locaux conservés si le fichier n'en donne pas) ;
/// <see cref="Replace"/> = nouveaux ajoutés + existants remplacés EN ENTIER par la version du fichier (données locales perdues,
/// réversible par les versions du catalogue).
/// </summary>
public enum CatalogMergeMode { AddOnly, Update, Replace }

public enum MergeOutcome { Added, Updated, Replaced, Unchanged, Ignored }

/// <summary>Ligne du rapport : une référence du lot, son sort et la raison (toujours renseignée pour <see cref="MergeOutcome.Ignored"/>).</summary>
public sealed record MergeLine(string Reference, MergeOutcome Outcome, string Reason = "");

/// <summary>Plan de fusion (aucune écriture) : <see cref="Upserts"/>/<see cref="Before"/> parallèles (nul = article nouveau), triés par clé.</summary>
public sealed record CatalogMergePlan(CatalogMergeMode Mode, ValueList<MergeLine> Lines, ValueList<Article> Upserts, ValueList<Article?> Before)
{
    public int Added => Lines.Count(l => l.Outcome == MergeOutcome.Added);
    public int Updated => Lines.Count(l => l.Outcome is MergeOutcome.Updated or MergeOutcome.Replaced);
    public int Unchanged => Lines.Count(l => l.Outcome == MergeOutcome.Unchanged);
    public int Ignored => Lines.Count(l => l.Outcome == MergeOutcome.Ignored);
    public bool HasWork => Upserts.Count > 0;
}

public static class CatalogMerge
{
    /// <summary>
    /// Plan de fusion. Doublon de clé dans le lot : le premier est retenu, les suivants sont ignorés. Article invalide ou fusion invalide :
    /// ignoré avec la raison. <paramref name="rejected"/> : lignes déjà refusées en amont (lecture), reprises telles quelles au rapport.
    /// </summary>
    public static CatalogMergePlan Plan(IEnumerable<Article> incoming, IArticleCatalog catalog, CatalogMergeMode mode, IEnumerable<MergeLine>? rejected = null)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(catalog);
        var lines = new List<MergeLine>(rejected ?? []);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ups = new List<Article>();
        var befores = new List<Article?>();
        foreach (var a in incoming)
        {
            if (ArticleValidator.Error(a) is { } err) { lines.Add(new(a?.Reference ?? "", MergeOutcome.Ignored, "article invalide : " + err)); continue; }
            if (!seen.Add(a.Key)) { lines.Add(new(a.Reference, MergeOutcome.Ignored, "doublon dans le fichier (la première occurrence est retenue)")); continue; }
            var ex = catalog.Find(a.Reference);
            if (ex == null) { ups.Add(a with { Updated = null }); befores.Add(null); lines.Add(new(a.Reference, MergeOutcome.Added)); continue; }
            if (mode == CatalogMergeMode.AddOnly) { lines.Add(new(a.Reference, MergeOutcome.Ignored, "existe déjà (mode « ajouter seulement »)")); continue; }
            var next = mode == CatalogMergeMode.Replace ? a with { Reference = ex.Reference, Updated = null } : Merge(ex, a);
            if (ArticleValidator.Error(next) is { } merr) { lines.Add(new(a.Reference, MergeOutcome.Ignored, "fusion invalide : " + merr)); continue; }
            if (next == ex with { Updated = null }) { lines.Add(new(a.Reference, MergeOutcome.Unchanged)); continue; }
            ups.Add(next); befores.Add(ex);
            lines.Add(new(a.Reference, mode == CatalogMergeMode.Replace ? MergeOutcome.Replaced : MergeOutcome.Updated));
        }
        var order = Enumerable.Range(0, ups.Count).OrderBy(i => ups[i].Key, StringComparer.Ordinal).ToList();
        return new CatalogMergePlan(mode, lines.ToValueList(), order.Select(i => ups[i]).ToValueList(), order.Select(i => befores[i]).ToValueList());
    }

    /// <summary>Fusion « mettre à jour » : le fichier prime là où il renseigne une valeur ; le reste de l'existant est conservé.</summary>
    public static Article Merge(Article existing, Article file)
    {
        static string T(string old, string nw) => nw.Trim().Length > 0 ? nw : old;
        var ch = new Dictionary<string, string>(existing.Characteristics, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in file.Characteristics) ch[kv.Key] = kv.Value;
        return existing with
        {
            Manufacturer = T(existing.Manufacturer, file.Manufacturer),
            Family = T(existing.Family, file.Family),
            Designation = T(existing.Designation, file.Designation),
            Supplier = T(existing.Supplier, file.Supplier),
            SupplierReference = T(existing.SupplierReference, file.SupplierReference),
            Price = file.Price ?? existing.Price,
            Weight = file.Weight ?? existing.Weight,
            Size = file.Size ?? existing.Size,
            DatasheetUrl = T(existing.DatasheetUrl, file.DatasheetUrl),
            Characteristics = new ValueMap(ch),
            SymbolKeys = file.SymbolKeys.Count > 0 ? file.SymbolKeys : existing.SymbolKeys,
            LayoutKey = T(existing.LayoutKey, file.LayoutKey),
            Channels = file.Channels.Count > 0 ? file.Channels : existing.Channels,
            Accessories = file.Accessories.Count > 0 ? file.Accessories : existing.Accessories,
            Associated = file.Associated.Count > 0 ? file.Associated : existing.Associated,
            Obsolete = existing.Obsolete || file.Obsolete,
            Replacement = T(existing.Replacement, file.Replacement),
            Updated = null,
        };
    }
}
