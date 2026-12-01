using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Navigation;

/// <summary>
/// « Aller à », explorateur de données et édition en masse (F-20, F-21). <see cref="Resolver"/> et <see cref="Explorer"/> sont des index
/// d'instantané reconstruits paresseusement quand <see cref="ProjectDocument.Revision"/> (ou le catalogue d'articles, voir
/// <see cref="NotifyCatalogChanged"/>) a changé ; pendant une transaction, un index frais est construit sans être mémorisé.
/// Accès depuis un seul thread (celui du premier appel) : sinon <see cref="InvalidOperationException"/>.
/// </summary>
public sealed class NavigationService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly PotentialService? _potentials;
    private readonly Func<IArticleCatalog?> _articles;
    private int _owner;
    private GoToResolver? _resolver;
    private DataExplorerModel? _explorer;
    private IArticleCatalog? _explorerCatalog;
    private long _catalogVersion;
    private long _explorerCatalogVersion;

    public NavigationService(ProjectDocument doc, ISymbolCatalog symbols, PotentialService? potentials, Func<IArticleCatalog?>? articles = null)
    {
        _doc = doc; _symbols = symbols; _potentials = potentials; _articles = articles ?? (() => null);
    }

    /// <summary>À appeler après une modification du catalogue d'articles (Upsert, import) : l'explorateur est reconstruit au prochain accès.</summary>
    public void NotifyCatalogChanged() => _catalogVersion++;

    private void CheckThread()
    {
        int id = Environment.CurrentManagedThreadId;
        if (_owner == 0) _owner = id;
        else if (_owner != id) throw new InvalidOperationException("NavigationService n'est pas thread-safe : accès depuis un seul thread");
    }

    /// <summary>Index « Aller à » à jour (<see cref="GoToResolver.Version"/> = révision du document).</summary>
    public GoToResolver Resolver
    {
        get
        {
            CheckThread();
            if (_doc.InTransaction) return BuildResolver();
            if (_resolver == null || _resolver.Version != _doc.Revision) _resolver = BuildResolver();
            return _resolver;
        }
    }

    /// <summary>Modèle de l'explorateur à jour (<see cref="DataExplorerModel.Version"/> = révision du document).</summary>
    public DataExplorerModel Explorer
    {
        get
        {
            CheckThread();
            if (_doc.InTransaction) return BuildExplorer();
            var catalog = _articles();
            if (_explorer == null || _explorer.Version != _doc.Revision || !ReferenceEquals(catalog, _explorerCatalog) || _explorerCatalogVersion != _catalogVersion)
            {
                _explorer = BuildExplorer();
                _explorerCatalog = catalog;
                _explorerCatalogVersion = _catalogVersion;
            }
            return _explorer;
        }
    }

    public IReadOnlyList<NavigationTarget> Resolve(string? text) => Resolver.Resolve(text);

    private GoToResolver BuildResolver()
    {
        var s = ElectricalSnapshot.Take(_doc, _symbols, _potentials);
        return new GoToResolver(s.Entities, _symbols, s.Potentials, _doc.Revision);
    }

    private DataExplorerModel BuildExplorer()
    {
        var s = ElectricalSnapshot.Take(_doc, _symbols, _potentials);
        return DataExplorerModel.Build(s.Entities, _symbols, _articles(), s.Potentials, _doc.Revision);
    }

    // ---------- édition en masse ----------

    /// <summary>Plan d'édition en masse des lignes (Id de l'entité principale de chaque ligne) ; aucune écriture.</summary>
    public BulkEditPlan PlanBulkEdit(IEnumerable<EntityId> rows, string field, string value) =>
        BulkEdit.Plan(_doc.Entities.ToList(), rows, field, value, _articles(), _symbols);

    public bool IsStale(BulkEditPlan plan) => plan.IsStale(_doc.Entities.ToList());

    /// <summary>Applique le plan en UNE transaction (une étape d'annulation) ; retourne le nombre d'entités modifiées. Plan périmé → <see cref="StalePlanException"/> (document intact).</summary>
    public int Apply(BulkEditPlan plan, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsEmpty) return 0;
        if (plan.Stale(_doc.Entities.ToList()) is { Count: > 0 } stale) throw new StalePlanException(stale.Count);
        using var tx = _doc.Begin(name ?? $"Modifier « {plan.Field} » en masse");
        foreach (var c in plan.Changes) tx.Update(BulkEditPlan.Apply(_doc.Get(c.Entity)!, c));
        tx.Commit();
        return plan.Changes.Count;
    }
}
