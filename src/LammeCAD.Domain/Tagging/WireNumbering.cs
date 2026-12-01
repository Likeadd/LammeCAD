using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;

namespace LammeCAD.Domain.Tagging;

public sealed record WireNumberChange(EntityId Wire, string? OldNumber, string NewNumber);

/// <summary>Plan de numérotation des fils : rien n'est écrit ; l'Application l'applique en une transaction.</summary>
public sealed record WireNumberPlan(ValueList<WireNumberChange> Changes, ValueList<TagIssue> Issues)
{
    public bool IsEmpty => Changes.Count == 0;

    public static Wire Apply(Wire w, WireNumberChange c) =>
        w.Id == c.Wire ? w with { Number = c.NewNumber } : throw new ArgumentException($"le changement vise {c.Wire}, pas {w.Id}", nameof(c));

    /// <summary>Toutes les entités, avec les changements appliqués.</summary>
    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Changes.ToDictionary(c => c.Wire);
        return entities.Select(e => e is Wire w && map.TryGetValue(w.Id, out var c) ? Apply(w, c) : e);
    }
}

/// <summary>Numérotation des fils par potentiel (spec phase 4, ADR-0005). Fonction pure, sans état.</summary>
public static class WireNumbering
{
    /// <summary>Classe (égalité par référence) : un potentiel par groupe.</summary>
    private sealed class Group(Potential potential, List<Wire> wires, (GridLocation Loc, double Y, double X, Guid Id) anchor)
    {
        public Potential Potential { get; } = potential;
        public List<Wire> Wires { get; } = wires;
        public (GridLocation Loc, double Y, double X, Guid Id) Anchor { get; } = anchor;
    }

    /// <param name="entities">Tout le document (seuls ProjectInfo, Folio, Wire sont lus).</param>
    /// <param name="potentials">Calculé sur le même instantané ; les fils absents de <paramref name="entities"/> sont ignorés.</param>
    /// <param name="settings">Nul : lus dans <see cref="ProjectInfo.Settings"/>.</param>
    /// <param name="renumberExisting">Faux : un potentiel dont tous les fils portent déjà le même numéro libre le garde.</param>
    public static WireNumberPlan Plan(IEnumerable<Entity> entities, PotentialResult potentials, WireNumberSettings? settings = null, bool renumberExisting = true)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(potentials);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities)
            if (!all.TryAdd(e.Id, e)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));
        var info = all.Values.OfType<ProjectInfo>().MinBy(p => p.Id.Value);
        settings ??= info is { } i ? WireNumberSettings.FromSettings(i.Settings) : new WireNumberSettings();
        var template = TagSettings.Validate(settings.EffectiveTemplate, WireNumberSettings.Fields, WireNumberSettings.TemplateKey);
        var origin = TagTemplate.Parse("{S}", WireNumberSettings.Fields);
        var folios = all.Values.OfType<Folio>().ToDictionary(f => f.Id);

        var groups = new List<Group>();
        foreach (var p in potentials.Potentials)
        {
            var wires = p.Members.Where(m => m.IsWire).Select(m => all.GetValueOrDefault(m.Entity)).OfType<Wire>().ToList();
            if (wires.Count == 0) continue;
            groups.Add(new Group(p, wires, wires.Select(w => AnchorOf(w, folios)).Min()));
        }
        groups.Sort((a, b) => a.Anchor.CompareTo(b.Anchor));

        var issues = new List<TagIssue>();
        var alloc = new NumberAllocator();
        var final = new Dictionary<Group, string>();
        var lockedOwners = new Dictionary<string, List<Group>>(StringComparer.Ordinal);
        var conflicted = new HashSet<Group>();
        foreach (var g in groups)
        {
            var locked = g.Wires.Where(IsLocked).Select(w => w.Number!.Trim())
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (locked.Count > 1)
            {
                issues.Add(new TagIssue(TagIssueKind.WireNumberConflict, SmallestWire(g), string.Join(" / ", locked)));
                conflicted.Add(g);
                // groupe laissé intact : tous ses numéros (verrouillés ou non) restent réservés
                foreach (var w in g.Wires) if (w.Number?.Trim() is { Length: > 0 } n) alloc.TryTake(n);
            }
            else if (locked.Count == 1)
            {
                final[g] = locked[0];
                alloc.TryTake(locked[0]);
            }
            foreach (var n in locked)
            {
                if (!lockedOwners.TryGetValue(n, out var l)) lockedOwners[n] = l = new List<Group>();
                l.Add(g);
            }
        }
        foreach (var (n, owners) in lockedOwners.Where(kv => kv.Value.Count > 1))
            foreach (var g in owners) issues.Add(new TagIssue(TagIssueKind.WireNumberDuplicate, SmallestWire(g), n));

        var open = groups.Where(g => !conflicted.Contains(g) && !final.ContainsKey(g)).ToList();
        if (!renumberExisting)
            foreach (var g in open)
                if (g.Wires.Select(w => w.Number?.Trim() ?? "").Distinct(StringComparer.Ordinal).ToList() is [{ Length: > 0 } n] && alloc.TryTake(n))
                    final[g] = n;

        foreach (var g in open.Where(g => !final.ContainsKey(g)))
        {
            var loc = g.Anchor.Loc;
            var name = g.Potential.Names.Count > 0 ? g.Potential.Names[0] : "";
            var type = g.Wires.Select(w => w.WireType?.Trim() ?? "").Where(t => t.Length > 0).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
            string Value(string f) => f switch
            {
                "F" => loc.FolioNumber.ToString(CultureInfo.InvariantCulture),
                "C" => loc.Column.ToString(CultureInfo.InvariantCulture),
                "R" => loc.RowLetter,
                "T" => type.Length > 0 ? settings.TypePrefix(type) : "",
                _ => name, // "S"
            };
            final[g] = alloc.Allocate("", settings.Scheme == WireNumberScheme.Origin && name.Length > 0 ? origin : template, Value);
        }

        var changes = new List<WireNumberChange>();
        foreach (var (g, n) in final)
            foreach (var w in g.Wires)
                if (!IsLocked(w) && w.Number != n) changes.Add(new WireNumberChange(w.Id, w.Number, n));
        changes.Sort((x, y) => x.Wire.Value.CompareTo(y.Wire.Value));
        DeviceModel.SortIssues(issues);
        return new WireNumberPlan(changes.ToValueList(), issues.ToValueList());
    }

    /// <summary>Verrou effectif : <c>NumberLocked</c> avec un numéro non blanc (un verrou sur un numéro vide ne verrouille rien, comme dans le moteur de potentiels).</summary>
    private static bool IsLocked(Wire w) => w.NumberLocked && !string.IsNullOrWhiteSpace(w.Number);

    private static EntityId SmallestWire(Group g) => g.Wires.Select(w => w.Id).MinBy(i => i.Value);

    /// <summary>Plus petit point du fil (X puis Y), indépendant du sens de tracé.</summary>
    private static (GridLocation, double, double, Guid) AnchorOf(Wire w, Dictionary<EntityId, Folio> folios)
    {
        var p = w.Points.Count == 0 ? Point2.Origin : w.Points.MinBy(q => (q.X, q.Y));
        return (FolioGrid.Locate(folios.GetValueOrDefault(w.FolioId), w.FolioId, p), p.Y, p.X, w.Id.Value);
    }
}
