using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;

namespace LammeCAD.Application.Projects;

/// <summary>
/// Propriétés du projet (spec P14 L4-a [CRITIQUE], ADR-0018 § 3). <see cref="Plan"/> est pur ; <see cref="Apply"/> écrit en UNE transaction
/// « Propriétés du projet ». Plan refusé : <see cref="InvalidOperationException"/> ; périmé : <see cref="StalePlanException"/> ; rien n'est écrit.
/// </summary>
public sealed class ProjectPropertiesService
{
    public const string TransactionName = "Propriétés du projet";
    private readonly ProjectDocument _doc;

    public ProjectPropertiesService(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    public ProjectPropertiesPlan Plan(ProjectProperties wanted)
    {
        var info = _doc.Info ?? throw new InvalidOperationException("le document ne contient pas de ProjectInfo");
        return ProjectPropertiesRules.Plan(info, wanted) with { Revision = _doc.Revision };
    }

    /// <summary>Vrai si une modification a été écrite (plan identique à l'état : aucun ChangeSet, faux).</summary>
    public bool Apply(ProjectPropertiesPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.Revision != _doc.Revision || _doc.Info != plan.Before) throw new StalePlanException(1);
        if (plan.Before == plan.After) return false;
        using var tx = _doc.Begin(TransactionName);
        tx.Update(plan.After);
        tx.Commit();
        return true;
    }
}
