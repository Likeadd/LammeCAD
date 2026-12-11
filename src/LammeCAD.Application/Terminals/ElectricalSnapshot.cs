using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Terminals;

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

    /// <summary>Instantané des listes et rapports : réduit à la variante active du projet s'il y en a une, sinon identique à <see cref="Take"/>.</summary>
    public static ElectricalSnapshot TakeOutput(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? service) =>
        VariantProjection.Potentials(doc, catalog) is { } pots
            ? new ElectricalSnapshot(VariantProjection.Current(doc).Entities.ToList(), pots) : Take(doc, catalog, service);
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
