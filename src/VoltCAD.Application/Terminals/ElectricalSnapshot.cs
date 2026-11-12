using VoltCAD.Application.Documents;
using VoltCAD.Application.Potentials;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Application.Terminals;

/// <summary>Instantané du document et des potentiels calculés sur ce même état (entrée des rapports P5, calculés à la demande).</summary>
public sealed record ElectricalSnapshot(IReadOnlyList<Entity> Entities, PotentialResult Potentials)
{
    /// <summary>Pendant une transaction, le service de potentiels n'est pas à jour : le calcul est refait sur l'état courant.</summary>
    public static ElectricalSnapshot Take(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? service)
    {
        var entities = doc.Entities.ToList();
        var pots = !doc.InTransaction && service != null
            ? service.Result
            : new PotentialEngine(catalog).Compute(entities.OfType<FolioEntity>());
        return new ElectricalSnapshot(entities, pots);
    }
}

/// <summary>Application d'un plan de folios générés : UNE transaction, ordre Removed, Added, Updated (spec phase 5).</summary>
internal static class FolioPlanApplier
{
    public static int Apply(ProjectDocument doc, GeneratedFolioPlan plan, string name)
    {
        if (plan.IsEmpty) return 0;
        using var tx = doc.Begin(name);
        foreach (var id in plan.Removed) if (doc.Contains(id)) tx.Remove(id);
        foreach (var e in plan.Added) tx.Add(e);
        foreach (var e in plan.Updated) tx.Update(e);
        tx.Commit();
        return plan.Removed.Count + plan.Added.Count + plan.Updated.Count;
    }
}
