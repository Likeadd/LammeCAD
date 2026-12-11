using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Symbols;

/// <summary>Broche commune à l'ancien et au nouveau symbole dont la position monde change.</summary>
public sealed record PinMove(string Pin, Point2 Before, Point2 After);

/// <summary>
/// Occurrence d'un remplacement : symbole modifié (<see cref="After"/>, seule la clé change), broches raccordées absentes du nouveau
/// symbole (<see cref="MissingPins"/> : refus, ou liens détachés si forcé), broches déplacées (fils élastiques), refus éventuel.
/// </summary>
public sealed record SymbolReplaceItem(EntityId Symbol, SymbolInstance? After, ValueList<string> MissingPins, ValueList<PinMove> Moves, string? Refusal);

/// <summary>Plan de remplacement (aucune écriture) ; jamais appliqué partiellement en silence : les refus sont listés.</summary>
public sealed record SymbolReplacePlan(string NewKey, bool Force, ValueList<SymbolReplaceItem> Items)
{
    public IEnumerable<SymbolReplaceItem> Accepted => Items.Where(i => i.Refusal == null);
    public IEnumerable<SymbolReplaceItem> Refused => Items.Where(i => i.Refusal != null);
}

/// <summary>
/// Remplacement de symbole (spec P12 § 5.1-5.2), fonction pure. Conserve Id, position, rotation, miroir, repère, composant, calque,
/// ZOrder et attributs ; seule <see cref="SymbolInstance.SymbolKey"/> change, donc les <see cref="SymbolLink"/> restent valides par Id.
/// Correspondance des broches par nom.
/// </summary>
public static class SymbolReplace
{
    /// <summary>Broches raccordées (fil ou lien logique) d'un symbole posé : un remplaçant doit toutes les avoir.</summary>
    public static IReadOnlySet<string> ConnectedPins(IEnumerable<Entity> entities, ISymbolCatalog catalog, SymbolInstance symbol)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(symbol);
        var all = entities.ToList();
        return ConnectedPins(symbol, catalog.Find(symbol.SymbolKey), all.OfType<Wire>().Where(w => w.FolioId == symbol.FolioId).ToList(), LinkedPins(all).GetValueOrDefault(symbol.Id)).ToHashSet(StringComparer.Ordinal);
    }

    public static SymbolReplacePlan Plan(IEnumerable<Entity> entities, ISymbolCatalog catalog, IEnumerable<EntityId> symbols, string newKey, bool force)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(symbols);
        var all = entities.ToList();
        var byId = all.ToDictionary(e => e.Id);
        var wires = all.OfType<Wire>().GroupBy(w => w.FolioId).ToDictionary(g => g.Key, g => g.ToList());
        var links = LinkedPins(all);
        var newDef = catalog.Find(newKey ?? "");
        var items = new List<SymbolReplaceItem>();
        foreach (var id in symbols.Distinct().OrderBy(i => i.Value))
        {
            SymbolReplaceItem Refuse(string why) => new(id, null, ValueList<string>.Empty, ValueList<PinMove>.Empty, why);
            if (byId.GetValueOrDefault(id) is not SymbolInstance s) { items.Add(Refuse("pas un symbole")); continue; }
            if (GeneratedContent.IsGenerated(s)) { items.Add(Refuse("contenu généré")); continue; }
            if (newDef == null) { items.Add(Refuse($"symbole inconnu : {newKey}")); continue; }
            if (s.SymbolKey == newDef.Key) { items.Add(Refuse("même symbole")); continue; }
            var oldDef = catalog.Find(s.SymbolKey);
            if (s.ComponentId != null && DeviceModel.IsDeviceRole(oldDef?.Role ?? SymbolRole.Generic) != DeviceModel.IsDeviceRole(newDef.Role))
            {
                items.Add(Refuse("famille de rôle différente (équipement / borne, renvoi, terre)"));
                continue;
            }
            var connected = ConnectedPins(s, oldDef, wires.GetValueOrDefault(s.FolioId), links.GetValueOrDefault(s.Id));
            var missing = connected.Where(p => newDef.Pin(p) == null).OrderBy(p => p, StringComparer.Ordinal).ToValueList();
            if (missing.Count > 0 && !force)
            {
                items.Add(new SymbolReplaceItem(id, null, missing, ValueList<PinMove>.Empty, "broches raccordées absentes du nouveau symbole : " + string.Join(", ", missing)));
                continue;
            }
            var moves = new List<PinMove>();
            if (oldDef != null)
                foreach (var op in oldDef.ConnectionPoints)
                    if (newDef.Pin(op.Id) is { } np)
                    {
                        Point2 a = s.Transform.Apply(op.Position), b = s.Transform.Apply(np.Position);
                        if (!a.Near(b)) moves.Add(new PinMove(op.Id, a, b));
                    }
            items.Add(new SymbolReplaceItem(id, s with { SymbolKey = newDef.Key }, missing, moves.ToValueList(), null));
        }
        return new SymbolReplacePlan(newKey ?? "", force, items.ToValueList());
    }

    /// <summary>Symboles d'une clé dans une portée (remplacement de composant, § 5.2).</summary>
    public static IReadOnlyList<EntityId> Occurrences(IEnumerable<Entity> scope, string oldKey) =>
        scope.OfType<SymbolInstance>().Where(s => s.SymbolKey == oldKey).Select(s => s.Id).OrderBy(i => i.Value).ToList();

    /// <summary>Broches raccordées : extrémité de fil posée sur la broche (même folio), ou lien de borne, d'âme ou de voie d'E/S nommant la broche.</summary>
    public static IReadOnlyList<string> ConnectedPins(SymbolInstance s, SymbolDefinition? def, IReadOnlyList<Wire>? folioWires, IReadOnlyCollection<string>? linkedPins)
    {
        ArgumentNullException.ThrowIfNull(s);
        var set = new SortedSet<string>(StringComparer.Ordinal);
        if (linkedPins != null) foreach (var p in linkedPins) if (p.Length > 0) set.Add(p);
        if (def != null && folioWires != null)
            foreach (var cp in def.ConnectionPoints)
            {
                var at = s.Transform.Apply(cp.Position);
                if (folioWires.Any(w => w.Points.Count >= 2 && (w.Points[0].Near(at) || w.Points[^1].Near(at)))) set.Add(cp.Id);
            }
        return set.ToList();
    }

    /// <summary>Broches nommées par les liens logiques (bornes, âmes, voies d'E/S), par symbole.</summary>
    public static Dictionary<EntityId, HashSet<string>> LinkedPins(IEnumerable<Entity> entities)
    {
        var map = new Dictionary<EntityId, HashSet<string>>();
        void Add(SymbolLink? l)
        {
            if (l == null) return;
            if (!map.TryGetValue(l.Symbol, out var set)) map[l.Symbol] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(l.Pin ?? "");
        }
        foreach (var e in entities)
            switch (e)
            {
                case Terminal t: foreach (var l in t.Levels) Add(l?.Symbol); break;
                case CableCore k: Add(k.From); Add(k.To); break;
                case IoPoint p: Add(p.Symbol); break;
            }
        return map;
    }
}
