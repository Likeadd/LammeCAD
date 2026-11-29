using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Application.SymbolEditing;

/// <summary>
/// Raccordement qui serait perdu si le symbole était mis à jour : broche raccordée absente du nouveau dessin, ou déplacée alors qu'un fil
/// y aboutit. <see cref="Wires"/> = fils dont une extrémité est sur la broche ; <see cref="Logical"/> = borne, âme ou voie d'E/S nommant la broche.
/// </summary>
public sealed record BrokenConnection(EntityId Symbol, string Folio, string Tag, string Pin, bool Removed, ValueList<Wire> Wires, bool Logical);

/// <summary>Effet d'une mise à jour de symbole sur le projet ouvert (aucune écriture).</summary>
public sealed record OccurrenceImpact(int Occurrences, ValueList<BrokenConnection> Broken)
{
    /// <summary>Vrai si aucune connexion n'est perdue : la mise à jour peut être proposée.</summary>
    public bool CanUpdate => Broken.Count == 0;
}

/// <summary>
/// Occurrences d'un symbole utilisateur dans le projet (spec 21 § 4) [CRITIQUE pour la connexion] : les occurrences suivent la clé, donc
/// enregistrer un nouveau dessin les met toutes à jour ; une broche raccordée (fil, borne, âme, voie d'E/S) doit rester, et une broche
/// où aboutit un fil doit rester au même endroit — sinon refus avec la liste. Jamais de déconnexion silencieuse.
/// </summary>
public static class SymbolOccurrences
{
    public static OccurrenceImpact Analyze(IEnumerable<Entity> entities, SymbolDefinition before, SymbolDefinition after)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var all = entities.ToList();
        var folios = all.OfType<Folio>().ToDictionary(f => f.Id);
        var components = all.OfType<Component>().ToDictionary(c => c.Id);
        var wires = all.OfType<Wire>().GroupBy(w => w.FolioId).ToDictionary(g => g.Key, g => g.ToList());
        var links = SymbolReplace.LinkedPins(all);
        var broken = new List<BrokenConnection>();
        int count = 0;
        foreach (var s in all.OfType<SymbolInstance>().Where(s => s.SymbolKey == before.Key).OrderBy(s => s.Id.Value))
        {
            count++;
            var folioWires = wires.GetValueOrDefault(s.FolioId) ?? new List<Wire>();
            var linked = links.GetValueOrDefault(s.Id);
            foreach (var pin in SymbolReplace.ConnectedPins(s, before, folioWires, linked))
            {
                var oldPin = before.Pin(pin);
                var newPin = after.Pin(pin);
                var at = oldPin == null ? (Domain.Geometry.Point2?)null : s.Transform.Apply(oldPin.Position);
                var touching = at is { } p
                    ? folioWires.Where(w => w.Points.Count >= 2 && (w.Points[0].Near(p) || w.Points[^1].Near(p))).OrderBy(w => w.Id.Value).ToValueList()
                    : ValueList<Wire>.Empty;
                bool logical = linked?.Contains(pin) == true;
                bool removed = newPin == null;
                bool moved = !removed && oldPin != null && !oldPin.Position.Near(newPin!.Position, 1e-9) && touching.Count > 0;
                if (!removed && !moved) continue;
                var tag = s.ComponentId is { } cid && components.TryGetValue(cid, out var comp) && comp.Tag.Length > 0 ? comp.Tag : s.Tag;
                broken.Add(new BrokenConnection(s.Id, folios.GetValueOrDefault(s.FolioId)?.Name ?? "", tag, pin, removed, touching, logical && removed));
            }
        }
        return new OccurrenceImpact(count, broken.ToValueList());
    }

    /// <summary>Nombre d'occurrences de la clé dans le projet.</summary>
    public static int Count(IEnumerable<Entity> entities, string key) => entities.OfType<SymbolInstance>().Count(s => s.SymbolKey == key);
}
