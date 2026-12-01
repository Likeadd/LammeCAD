using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;

namespace LammeCAD.Application.Layers;

/// <summary>
/// Calques (spec P14 L4-e [CRITIQUE], ADR-0018 § 7). Plans purs (<see cref="LayerPlans"/>) + <see cref="Apply"/> : UNE transaction nommée par plan.
/// Plan refusé : <see cref="InvalidOperationException"/> ; périmé (<see cref="ProjectDocument.Revision"/>) : <see cref="StalePlanException"/> ; rien n'est écrit.
/// Aucun effet électrique : ce service ne touche que <see cref="LayerDefinition"/>, <see cref="FolioEntity.Layer"/> et <c>layers.current</c>.
/// </summary>
public sealed class LayerService
{
    private readonly ProjectDocument _doc;

    public LayerService(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    public LayerTable Table => LayerTable.Build(_doc.Entities);

    private IReadOnlyList<Entity> Snapshot() => _doc.Entities.ToList();
    private LayerPlan Stamp(LayerPlan p) => p with { Revision = _doc.Revision };

    public LayerPlan PlanDefine(string name, bool visible, bool locked, uint? color, string description) => Stamp(LayerPlans.Define(Snapshot(), name, visible, locked, color, description));
    public LayerPlan PlanUpdate(string name, bool? visible, bool? locked, uint? color, bool clearColor) => Stamp(LayerPlans.Update(Snapshot(), name, visible, locked, color, clearColor));
    public LayerPlan PlanRename(string from, string to) => Stamp(LayerPlans.Rename(Snapshot(), from, to));
    public LayerPlan PlanDelete(string name, string moveTo = LayerTable.Default) => Stamp(LayerPlans.Delete(Snapshot(), name, moveTo));
    public LayerPlan PlanAssign(IReadOnlyList<EntityId> ids, string name) => Stamp(LayerPlans.Assign(Snapshot(), ids, name));
    public LayerPlan PlanSetCurrent(string name) => Stamp(LayerPlans.SetCurrent(Snapshot(), name));

    /// <summary>Vrai si une modification a été écrite (plan identique à l'état : aucun ChangeSet, faux).</summary>
    public bool Apply(LayerPlan plan, string transactionName)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.Revision != _doc.Revision) throw new StalePlanException(plan.Changes.Count);
        if (plan.Changes.Count == 0) return false;
        // le plan doit encore correspondre à l'état courant, entité par entité
        var stale = plan.Changes.Count(c => !Equals(_doc.Get(c.Id), c.Before));
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(transactionName);
        foreach (var c in plan.Changes)
        {
            if (c.Before == null) tx.Add(c.After!);
            else if (c.After == null) tx.Remove(c.Id);
            else tx.Update(c.After);
        }
        tx.Commit();
        return true;
    }
}
