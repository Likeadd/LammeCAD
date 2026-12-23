using LammeCAD.Domain.Entities;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Articles;

/// <summary>
/// Articles du projet (F-09) : contrôles, mise à jour des références, liaison aux canaux. Les plans ne modifient rien ; leur application est
/// UNE transaction, refusée (<see cref="StalePlanException"/>) si le document a changé depuis le calcul.
/// </summary>
public sealed class ArticleService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly Func<IArticleCatalog?> _articles;

    public ArticleService(ProjectDocument doc, ISymbolCatalog symbols, Func<IArticleCatalog?>? articles = null)
    {
        _doc = doc; _symbols = symbols; _articles = articles ?? (() => null);
    }

    private IArticleCatalog Catalog => _articles() ?? new InMemoryArticleCatalog();

    /// <summary>Références mal formées, inconnues, obsolètes, accessoires inconnus.</summary>
    public IReadOnlyList<ArticleIssue> Check() => ObsoleteArticleDetector.Detect(_doc.Entities.ToList(), Catalog);

    public ArticleUpdatePlan PlanUpdate(IReadOnlyDictionary<string, string>? replacements = null, bool replaceObsolete = true, bool canonicalize = true) =>
        ArticleUpdatePlanner.Plan(_doc.Entities.ToList(), Catalog, replacements, replaceObsolete, canonicalize);

    public bool IsStale(ArticleUpdatePlan plan) => plan.IsStale(_doc.Entities.ToList());

    /// <summary>Applique le plan en UNE transaction ; retourne le nombre d'entités modifiées. Plan périmé → <see cref="StalePlanException"/> (document intact).</summary>
    public int Apply(ArticleUpdatePlan plan, string name = "Mettre à jour les articles")
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsEmpty) return 0;
        if (plan.Stale(_doc.Entities.ToList()) is { Count: > 0 } stale) throw new StalePlanException(stale.Count);
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes) tx.Update(ArticleUpdatePlan.Apply(_doc.Get(c.Entity)!, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    /// <summary>Lie les symboles des équipements aux canaux des articles qu'ils portent (lecture seule : le rapport décrit les liaisons et canaux libres).</summary>
    public ChannelReport LinkChannels() => ChannelLinker.Link(_doc.Entities.ToList(), _symbols, Catalog);

    /// <summary>Anomalies de connectivité (repères de broches ≠ repères de bornes du canal d'article).</summary>
    public IReadOnlyList<ArticleIssue> CheckPins() => LinkChannels().Issues.Where(i => i.Kind == ArticleIssueKind.PinMismatch).ToList();

    /// <summary>
    /// Écrit sur les symboles (tous si <paramref name="only"/> est nul) les repères de bornes de leur canal d'article, en UNE transaction ;
    /// retourne le nombre de symboles modifiés (0 : rien à faire, aucune étape d'annulation).
    /// </summary>
    public int ApplyPins(IReadOnlyCollection<EntityId>? only = null)
    {
        var updates = new List<SymbolInstance>();
        foreach (var link in LinkChannels().Links.Where(l => l.Pins.Count > 0 && (only == null || only.Contains(l.Symbol))))
        {
            if (_doc.Get<SymbolInstance>(link.Symbol) is not { } s || _symbols.Find(s.SymbolKey) is not { } def || def.ConnectionPoints.Count != link.Pins.Count) continue;
            var after = PinLabelOverrides.With(s, def.ConnectionPoints.Select((cp, i) => new KeyValuePair<string, string>(cp.Id, link.Pins[i])));
            if (after != s) updates.Add(after);
        }
        if (updates.Count == 0) return 0;
        using var tx = _doc.Begin("Appliquer les repères de l'article");
        foreach (var u in updates) tx.Update(u);
        tx.Commit();
        return updates.Count;
    }

    /// <summary>Symbole maître de l'article (canal maître, sinon premier canal à symbole, sinon premier symbole associé) ; nul si aucun.</summary>
    public static string? MasterSymbol(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var ch = a.Channels.FirstOrDefault(c => c.Master && c.SymbolKey.Trim().Length > 0) ?? a.Channels.FirstOrDefault(c => c.SymbolKey.Trim().Length > 0);
        return ch?.SymbolKey.Trim() ?? a.SymbolKeys.FirstOrDefault(k => k.Trim().Length > 0)?.Trim() ?? ReferenceProfiles.SymbolFor(a);
    }

    /// <summary>Articles du catalogue qui ont un symbole maître connu de la bibliothèque, triés par référence (au plus <paramref name="limit"/>).</summary>
    public IReadOnlyList<Article> InsertableArticles(string? text = null, int limit = 500) =>
        Catalog.Search(new ArticleQuery { Text = text ?? "", Limit = 10_000 })
            .Where(a => !a.Obsolete && MasterSymbol(a) is { } k && _symbols.Find(k) != null)
            .OrderBy(a => a.Reference, StringComparer.Ordinal).Take(limit).ToList();

    /// <summary>
    /// Après la pose du symbole maître (dans la transaction de pose) : l'article est porté par le symbole, puis les repères de bornes
    /// de son canal sont écrits. Joint la transaction ouverte.
    /// </summary>
    public void BindPlaced(EntityId symbol, string reference)
    {
        var s = _doc.Get<SymbolInstance>(symbol) ?? throw new InvalidOperationException("symbole introuvable");
        if (Catalog.Find(reference) is not { } a) throw new InvalidOperationException($"article inconnu : {reference}");
        var with = ProjectArticleRefs.Write(s, a.Reference) as SymbolInstance ?? throw new InvalidOperationException("référence d'article invalide");
        using var tx = _doc.Begin("Insérer par article");
        tx.Update(with);
        tx.Commit();
        ApplyPins(new[] { symbol });
    }
}
