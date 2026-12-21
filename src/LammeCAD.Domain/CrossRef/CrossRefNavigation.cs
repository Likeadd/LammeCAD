using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.CrossRef;

/// <summary>
/// Navigation par renvois (comme le saut contact ↔ bobine d'un logiciel de schéma) : d'un contact à sa bobine ; d'une bobine à ses contacts tour à tour
/// (dans l'ordre du tableau de contacts) ; d'un renvoi de potentiel à ses extrémités d'en face tour à tour. Fonction pure.
/// </summary>
public static class CrossRefNavigation
{
    /// <summary>
    /// Élément où aller depuis <paramref name="symbol"/>. <paramref name="previous"/> : dernière destination atteinte depuis ce même symbole
    /// (cycle bobine → contact suivant, renvoi → extrémité suivante) ; nul : la première. Nul si le symbole n'a aucun renvoi.
    /// </summary>
    public static EntityId? Next(CrossReferences refs, EntityId symbol, EntityId? previous = null)
    {
        ArgumentNullException.ThrowIfNull(refs);
        var opposite = refs.OppositeEnds(symbol);
        if (opposite.Count > 0) return Cycle(opposite.Select(e => e.Symbol).ToList(), previous);
        if (refs.ForSymbol(symbol) is not { } entry) return null;
        if (entry.Contacts.Any(c => c.Symbol == symbol)) return entry.Coil;
        return entry.Contacts.Count == 0 ? null : Cycle(entry.Contacts.Select(c => c.Symbol).ToList(), previous);
    }

    private static EntityId Cycle(List<EntityId> targets, EntityId? previous)
    {
        int i = previous is { } p ? targets.IndexOf(p) : -1;
        return targets[(i + 1) % targets.Count];
    }
}
