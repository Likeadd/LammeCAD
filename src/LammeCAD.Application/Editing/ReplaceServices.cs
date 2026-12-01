using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Editing;

/// <summary>Résultat d'un remplacement appliqué : occurrences remplacées, liens détachés (forcé), extrémités de fil laissées en place.</summary>
public sealed record ReplaceResult(int Replaced, int DetachedLinks, int Disconnected);

/// <summary>
/// Remplacer un symbole / un composant (spec P12 § 5.1-5.2, [CRITIQUE]) : plan pur (<see cref="SymbolReplace"/>) puis application en
/// <b>une</b> transaction. Un plan qui contient un refus n'est jamais appliqué partiellement : l'appelant affiche les refus.
/// </summary>
public sealed class SymbolReplaceService
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;

    public SymbolReplaceService(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    public SymbolReplacePlan Plan(IEnumerable<EntityId> symbols, string newKey, bool force) =>
        SymbolReplace.Plan(_doc.Entities.ToList(), _index.Catalog, symbols, newKey, force);

    /// <summary>Plan de remplacement de toutes les occurrences de <paramref name="oldKey"/> dans la portée (sélection, folio ou projet).</summary>
    public SymbolReplacePlan PlanComponent(IEnumerable<EntityId> scope, string oldKey, string newKey, bool force)
    {
        var entities = scope.Select(_doc.Get).Where(e => e != null).Select(e => e!);
        return Plan(SymbolReplace.Occurrences(entities, oldKey), newKey, force);
    }

    /// <summary>
    /// Applique un plan sans refus : clé de symbole changée, liens logiques des broches absentes détachés (plan forcé), fils élastiques
    /// pour les broches déplacées. <see cref="InvalidOperationException"/> si le plan est périmé, ou s'il contient un refus sans
    /// <paramref name="acceptPartial"/> (l'appelant a montré les refus et l'utilisateur a confirmé) ; rien n'est écrit.
    /// </summary>
    public ReplaceResult Apply(SymbolReplacePlan plan, string? name = null, bool acceptPartial = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Refused.Any() && !acceptPartial) throw new InvalidOperationException(Text.Get("p12.replace.refused"));
        var items = plan.Accepted.ToList();
        if (items.Count == 0) return new ReplaceResult(0, 0, 0);
        foreach (var it in items)
            if (_doc.Get<SymbolInstance>(it.Symbol) is not { } cur || cur with { SymbolKey = it.After!.SymbolKey } != it.After)
                throw new InvalidOperationException(Text.Get("p12.replace.stale"));

        // fils élastiques par folio, calculés avant écriture (broches lues à leur position d'origine)
        var replaced = items.Select(i => i.Symbol).ToHashSet();
        var rubber = new List<Wire>();
        int lost = 0;
        foreach (var g in items.GroupBy(i => i.After!.FolioId))
        {
            var pairs = g.SelectMany(i => i.Moves).Select(m => (m.Before, m.After)).ToList();
            var r = WireRubberBand.Compute(_doc, _index, g.Key, replaced, pairs.Select(p => p.Before).ToList(), WireRubberBand.FromPairs(pairs));
            rubber.AddRange(r.Moved);
            lost += r.Disconnected;
            // extrémités posées sur une broche absente du nouveau symbole : elles restent, donc déconnectées
            foreach (var it in g.Where(i => i.MissingPins.Count > 0))
            {
                var def = _index.Catalog.Find(_doc.Get<SymbolInstance>(it.Symbol)!.SymbolKey);
                if (def == null) continue;
                foreach (var pin in it.MissingPins)
                    if (def.Pin(pin) is { } cp)
                    {
                        var at = it.After!.Transform.Apply(cp.Position);
                        lost += _doc.EntitiesOf(g.Key).OfType<Wire>().Count(w => w.Points.Count >= 2 && (w.Points[0].Near(at) || w.Points[^1].Near(at)));
                    }
            }
        }

        var missing = items.Where(i => i.MissingPins.Count > 0).ToDictionary(i => i.Symbol, i => i.MissingPins.ToHashSet(StringComparer.Ordinal));
        bool Detach(SymbolLink? l) => l != null && missing.TryGetValue(l.Symbol, out var set) && set.Contains(l.Pin ?? "");
        int detached = 0;
        using var tx = _doc.Begin(name ?? Text.Get("p12.tx.replace.symbol"));
        foreach (var it in items) tx.Update(it.After!);
        foreach (var w in rubber) tx.Update(w);
        if (missing.Count > 0)
            foreach (var e in _doc.Entities.ToList())
                switch (e)
                {
                    case Terminal t when t.Levels.Any(l => Detach(l?.Symbol)):
                        detached += t.Levels.Count(l => Detach(l?.Symbol));
                        tx.Update(t with { Levels = t.Levels.Select(l => Detach(l?.Symbol) ? l! with { Symbol = null } : l!).ToValueList() });
                        break;
                    case CableCore k when Detach(k.From) || Detach(k.To):
                        detached += (Detach(k.From) ? 1 : 0) + (Detach(k.To) ? 1 : 0);
                        tx.Update(k with { From = Detach(k.From) ? null : k.From, To = Detach(k.To) ? null : k.To });
                        break;
                    case IoPoint p when Detach(p.Symbol):
                        detached++;
                        tx.Update(p with { Symbol = null });
                        break;
                }
        tx.Commit();
        return new ReplaceResult(items.Count, detached, lost);
    }
}

/// <summary>Rechercher et remplacer (spec P12 § 5.3) : plan pur, application en une transaction, plan périmé refusé.</summary>
public sealed class FindReplaceService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;

    public FindReplaceService(ProjectDocument doc, ISymbolCatalog catalog) { _doc = doc; _catalog = catalog; }

    /// <summary>Le contenu des folios générés (calques gen.*) n'est ni cherché ni remplacé : le modifier ferait refuser leur mise à jour.</summary>
    private List<Entity> Searchable() => _doc.Entities.Where(e => !LammeCAD.Domain.Reports.GeneratedContent.IsGenerated(e)).ToList();

    public Result<FindReplacePlan, string> Plan(FindQuery query, string? replacement) =>
        FindReplace.Plan(Searchable(), query, replacement, _catalog);

    /// <summary>
    /// Applique les lignes acceptées en une transaction « Rechercher et remplacer » (repères : toutes les représentations).
    /// Plan périmé → <see cref="InvalidOperationException"/> (recalcul demandé), rien n'est écrit. Retourne le nombre de lignes appliquées.
    /// </summary>
    public int Apply(FindReplacePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsStale(Searchable())) throw new InvalidOperationException(Text.Get("p12.find.stale"));
        if (plan.Edit.IsEmpty) return 0;
        using var tx = _doc.Begin(Text.Get("p12.tx.findreplace"));
        foreach (var c in plan.Edit.Changes)
            if (_doc.Get(c.Entity) is { } e) tx.Update(BulkEditPlan.Apply(e, c));
        tx.Commit();
        return plan.Accepted;
    }
}
