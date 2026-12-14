using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Verification;

/// <summary>Nature d'une réparation proposée.</summary>
public enum RepairKind
{
    /// <summary>Lien vers un symbole absent (niveau de borne, voie d'automate, extrémité d'âme) : lien levé.</summary>
    MissingSymbolLink,
    /// <summary>Âme rattachée à un fil absent : rattachement levé.</summary>
    MissingWire,
}

/// <summary>Réparation : l'entité <see cref="Subject"/> est remplacée par <see cref="Updated"/>.</summary>
public sealed record RepairAction(RepairKind Kind, EntityId Subject, string Detail, Entity Updated);

/// <summary>
/// Réparation automatique d'un projet (lecture seule : un plan). Le document refuse déjà, à l'édition comme au chargement, un élément sans
/// folio, un symbole sans composant, un enfant sans parent et un fil invalide ; restent les liens « faibles » qu'il ne contrôle pas
/// (symbole supprimé ou remplacé hors de l'application, fichier ancien) : niveaux de borne, voies d'automate et âmes de câble qui
/// désignent un symbole ou un fil absent. Le lien est levé, jamais réattribué ; aucune donnée métier (repère, adresse, numéro) n'est touchée.
/// Fonction pure et déterministe (actions triées par nature puis identifiant).
/// </summary>
public static class ProjectRepair
{
    public static IReadOnlyList<RepairAction> Plan(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities) all[e.Id] = e;
        bool SymbolOk(SymbolLink? l) => l == null || all.GetValueOrDefault(l.Symbol) is SymbolInstance;
        bool WireOk(EntityId? w) => w is not { } id || all.GetValueOrDefault(id) is Wire;

        var actions = new List<RepairAction>();
        foreach (var e in all.Values)
        {
            switch (e)
            {
                case Terminal t when t.Levels.Any(l => !SymbolOk(l.Symbol)):
                    actions.Add(new RepairAction(RepairKind.MissingSymbolLink, t.Id, t.Number.Trim(),
                        t with { Levels = t.Levels.Select(l => SymbolOk(l.Symbol) ? l : l with { Symbol = null }).ToValueList() }));
                    break;
                case IoPoint p when !SymbolOk(p.Symbol):
                    actions.Add(new RepairAction(RepairKind.MissingSymbolLink, p.Id, p.Address.Trim(), p with { Symbol = null }));
                    break;
                case CableCore c when !SymbolOk(c.From) || !SymbolOk(c.To) || !WireOk(c.Wire):
                    actions.Add(new RepairAction(WireOk(c.Wire) ? RepairKind.MissingSymbolLink : RepairKind.MissingWire, c.Id, c.Color.Trim(), c with
                    {
                        From = SymbolOk(c.From) ? c.From : null,
                        To = SymbolOk(c.To) ? c.To : null,
                        Wire = WireOk(c.Wire) ? c.Wire : null,
                    }));
                    break;
            }
        }
        actions.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Subject.Value.CompareTo(b.Subject.Value));
        return actions;
    }
}
