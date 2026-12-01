using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Articles;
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
}
