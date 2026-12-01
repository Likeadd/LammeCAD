using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.SymbolEditing;

/// <summary>
/// Raccordement qui serait perdu si le symbole était mis à jour : broche raccordée absente du nouveau dessin, ou déplacée alors qu'un fil
/// y aboutit. <see cref="Wires"/> = fils dont une extrémité est sur la broche ; <see cref="Logical"/> = borne, âme ou voie d'E/S nommant la broche.
/// </summary>
public sealed record BrokenConnection(EntityId Symbol, string Folio, string Tag, string Pin, bool Removed, ValueList<Wire> Wires, bool Logical);

/// <summary>Nature d'un changement électrique détecté par la comparaison des potentiels avant/après.</summary>
public enum PotentialChangeKind
{
    /// <summary>Un potentiel serait coupé en deux (broche superposée à une autre broche déplacée, broche retirée…).</summary>
    Split,
    /// <summary>Deux potentiels seraient réunis (broche posée sur l'extrémité d'un fil en attente…) : risque de court-circuit.</summary>
    Joined,
    /// <summary>Les noms forts d'un potentiel changeraient (PE, source…).</summary>
    Renamed,
    /// <summary>Le rôle du symbole changerait (terre, renvoi, bobine, contact…) : potentiels et renvois en dépendent.</summary>
    RoleChanged,
}

/// <summary>Changement électrique que provoquerait la mise à jour, localisé sur une broche d'occurrence (ou le premier membre touché).</summary>
public sealed record PotentialChange(EntityId Symbol, string Folio, string Tag, string Pin, PotentialChangeKind Kind);

/// <summary>Effet d'une mise à jour de symbole sur le projet ouvert (aucune écriture).</summary>
public sealed record OccurrenceImpact(int Occurrences, ValueList<BrokenConnection> Broken)
{
    /// <summary>Changements de potentiels ou de rôle (vide si la comparaison n'a pas été demandée).</summary>
    public ValueList<PotentialChange> Changes { get; init; } = ValueList<PotentialChange>.Empty;

    /// <summary>Vrai si aucune connexion n'est perdue ni créée et aucun rôle ne change : la mise à jour peut être proposée.</summary>
    public bool CanUpdate => Broken.Count == 0 && Changes.Count == 0;
}

/// <summary>
/// Occurrences d'un symbole utilisateur dans le projet (spec 21 § 4) [CRITIQUE pour la connexion] : les occurrences suivent la clé, donc
/// enregistrer un nouveau dessin les met toutes à jour ; une broche raccordée (fil, borne, âme, voie d'E/S) doit rester, et une broche
/// où aboutit un fil doit rester au même endroit — sinon refus avec la liste. Jamais de déconnexion silencieuse.
/// </summary>
public static class SymbolOccurrences
{
    /// <summary>
    /// Analyse complète : raccordements perdus (fils, liens logiques) puis, si <paramref name="catalog"/> est fourni, comparaison des
    /// potentiels calculés avec l'ancien et le nouveau dessin sur tout le projet (broches superposées, extrémités en attente, noms PE)
    /// et contrôle du rôle. Toute différence interdit la mise à jour.
    /// </summary>
    public static OccurrenceImpact Analyze(IEnumerable<Entity> entities, SymbolDefinition before, SymbolDefinition after, ISymbolCatalog? catalog)
    {
        var all = entities.ToList();
        var impact = Analyze(all, before, after);
        if (catalog == null || impact.Occurrences == 0) return impact;
        return impact with { Changes = Compare(all, catalog, before, after).ToValueList() };
    }

    private static List<PotentialChange> Compare(List<Entity> all, ISymbolCatalog catalog, SymbolDefinition before, SymbolDefinition after)
    {
        var folios = all.OfType<Folio>().ToDictionary(f => f.Id);
        var components = all.OfType<Component>().ToDictionary(c => c.Id);
        var symbols = all.OfType<SymbolInstance>().ToDictionary(s => s.Id);
        var occ = all.OfType<SymbolInstance>().Where(s => s.SymbolKey == before.Key).Select(s => s.Id).ToHashSet();
        var changes = new List<PotentialChange>();
        var seen = new HashSet<(EntityId, string, PotentialChangeKind)>();

        PotentialChange At(NodeRef n, PotentialChangeKind kind)
        {
            var s = symbols.GetValueOrDefault(n.Entity);
            var tag = s == null ? "" : s.ComponentId is { } cid && components.TryGetValue(cid, out var comp) && comp.Tag.Length > 0 ? comp.Tag : s.Tag;
            var folio = s != null ? folios.GetValueOrDefault(s.FolioId)?.Name ?? "" : "";
            return new PotentialChange(n.Entity, folio, tag, n.Pin, kind);
        }
        void Add(IEnumerable<NodeRef> members, PotentialChangeKind kind)
        {
            var list = members.ToList();
            var n = list.Where(m => occ.Contains(m.Entity) && !m.IsWire).DefaultIfEmpty(list.Min()).First();
            if (seen.Add((n.Entity, n.Pin, kind))) changes.Add(At(n, kind));
        }

        if (before.Role != after.Role)
            changes.Add(At(new NodeRef(occ.OrderBy(e => e.Value).First()), PotentialChangeKind.RoleChanged));

        var content = all.OfType<FolioEntity>().Where(e => e is Wire or SymbolInstance).ToList();
        var r0 = new PotentialEngine(new OverrideCatalog(catalog, before)).Compute(content);
        var r1 = new PotentialEngine(new OverrideCatalog(catalog, after)).Compute(content);

        foreach (var p0 in r0.Potentials)
        {
            var present = p0.Members.Where(m => r1.ByNode.ContainsKey(m)).ToList();
            bool lost = present.Count < p0.Members.Count && p0.Members.Count > 1;   // broche retirée d'un potentiel partagé
            if (lost || present.Select(m => r1.ByNode[m].Id).Distinct().Count() > 1) { Add(p0.Members, PotentialChangeKind.Split); continue; }
            if (present.Count > 0 && !r1.ByNode[present[0]].Names.ToHashSet().SetEquals(p0.Names)) Add(p0.Members, PotentialChangeKind.Renamed);
        }
        foreach (var p1 in r1.Potentials)
        {
            var known = p1.Members.Where(m => r0.ByNode.ContainsKey(m)).ToList();
            bool gained = known.Count < p1.Members.Count && p1.Members.Count > 1;   // broche ajoutée raccordée à quelque chose
            if (gained || known.Select(m => r0.ByNode[m].Id).Distinct().Count() > 1) Add(p1.Members, PotentialChangeKind.Joined);
        }
        return changes;
    }

    /// <summary>Catalogue où une clé est remplacée par une autre définition (comparaison avant/après sans toucher au catalogue réel).</summary>
    private sealed class OverrideCatalog(ISymbolCatalog inner, SymbolDefinition def) : ISymbolCatalog
    {
        public SymbolDefinition? Find(string key) => key == def.Key ? def : inner.Find(key);
        public IEnumerable<SymbolDefinition> All => inner.All.Where(d => d.Key != def.Key).Append(def);
    }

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
