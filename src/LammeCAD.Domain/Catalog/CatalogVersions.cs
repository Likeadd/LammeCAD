namespace LammeCAD.Domain.Articles;

/// <summary>Nature d'une écriture du catalogue (ADR-0019 § 1).</summary>
public enum CatalogChangeKind { Create, Edit, Delete, ImportJson, ImportTable, Rollback }

/// <summary>Description d'une écriture à journaliser. <see cref="Source"/> = nom de fichier SANS chemin ; <see cref="Profile"/> = nom du profil de correspondance.</summary>
public sealed record CatalogVersionInfo(CatalogChangeKind Kind, string Label, string Source = "", string Profile = "");

/// <summary>Version conservée du catalogue (journal en ajout seul).</summary>
public sealed record CatalogVersion(long Id, DateTimeOffset CreatedUtc, CatalogChangeKind Kind, string Label, string Source, string Profile,
    int Added, int Changed, int Obsoleted, int Removed);

/// <summary>Changement d'un article par une version (<see cref="Before"/> nul : créé ; <see cref="After"/> nul : supprimé). <see cref="Key"/> = clé pliée.</summary>
public sealed record CatalogChange(long Version, string Key, Article? Before, Article? After);

/// <summary>
/// Plan de retour à la version <see cref="Target"/>. <see cref="Upserts"/> : articles à rétablir (état exact de la version) ;
/// <see cref="Deletes"/> : clés à supprimer ; <see cref="Expected"/> : état attendu dans le fichier, PARALLÈLE à <see cref="Upserts"/> puis
/// <see cref="Deletes"/> (nul : article absent). Tous triés par clé ordinale.
/// </summary>
public sealed record CatalogRollbackPlan(long Target, ValueList<Article> Upserts, ValueList<string> Deletes,
    ValueList<Article?> Expected, ValueList<string> Refusals)
{
    public bool IsRefused => Refusals.Count > 0;
}

/// <summary>Retour arrière du catalogue (fonction pure). Le retour est lui-même une version : l'opération est réversible.</summary>
public static class CatalogRollback
{
    public const int MaxVersions = 200;

    /// <summary>
    /// Retour vers l'état APRÈS la version <paramref name="target"/>. <paramref name="changesAfterTarget"/> : changements des versions &gt; target.
    /// Par clé : état cible = Before du premier changement ; état attendu = After du dernier ; la chaîne doit être continue et l'état attendu
    /// égal à l'état courant (sinon refus : catalogue modifié hors historique). Date de mise à jour ignorée dans les comparaisons.
    /// </summary>
    public static CatalogRollbackPlan Plan(IArticleCatalog current, IReadOnlyList<CatalogVersion> versions, IReadOnlyList<CatalogChange> changesAfterTarget, long target)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(changesAfterTarget);
        CatalogRollbackPlan Refuse(string why) => new(target, ValueList<Article>.Empty, ValueList<string>.Empty, ValueList<Article?>.Empty, ValueList.Of(why));

        if (versions.Count == 0) return Refuse("aucune version dans le catalogue");
        for (int i = 1; i < versions.Count; i++)
            if (versions[i].Id <= versions[i - 1].Id) return Refuse("historique incohérent : numéros de version non croissants");
        long min = versions[0].Id, max = versions[^1].Id;
        bool allowed = versions.Any(v => v.Id == target) || (target == min - 1 && versions[0].Kind != CatalogChangeKind.Create);
        if (!allowed) return Refuse($"version {target} indisponible (inconnue ou hors des {MaxVersions} versions conservées)");

        var byKey = new SortedDictionary<string, List<CatalogChange>>(StringComparer.Ordinal);
        foreach (var c in changesAfterTarget)
        {
            if (c == null || c.Version <= target || c.Version > max) return Refuse($"historique incohérent : changement de la version {c?.Version} hors de ]{target}, {max}]");
            if (c.Key != CatalogText.Key(c.Key) || c.Key.Length == 0) return Refuse($"historique incohérent : clé non pliée « {c.Key} »");
            if (c.Before == null && c.After == null) return Refuse($"historique incohérent : changement vide pour « {c.Key} »");
            if (!byKey.TryGetValue(c.Key, out var l)) byKey[c.Key] = l = new List<CatalogChange>();
            l.Add(c);
        }

        var upserts = new List<Article>();
        var deletes = new List<string>();
        var expUp = new List<Article?>();
        var expDel = new List<Article?>();
        foreach (var (key, list) in byKey)
        {
            var chain = list.OrderBy(c => c.Version).ToList();
            for (int i = 1; i < chain.Count; i++)
                if (!Same(chain[i - 1].After, chain[i].Before)) return Refuse($"historique incohérent pour « {key} » : chaîne rompue à la version {chain[i].Version}");
            var targetState = chain[0].Before;
            var expected = chain[^1].After;
            var now = current.Find(key);
            if (!Same(now, expected)) return Refuse($"l'article « {key} » a été modifié hors de l'historique : retour arrière impossible");
            if (Same(now, targetState)) continue;
            if (targetState != null) { upserts.Add(targetState); expUp.Add(expected); }
            else { deletes.Add(key); expDel.Add(expected); }
        }
        return new CatalogRollbackPlan(target, upserts.ToValueList(), deletes.ToValueList(), expUp.Concat(expDel).ToValueList(), ValueList<string>.Empty);
    }

    /// <summary>Égalité de contenu, date de mise à jour exclue.</summary>
    public static bool Same(Article? a, Article? b) => a == null ? b == null : b != null && a with { Updated = null } == b with { Updated = null };
}
