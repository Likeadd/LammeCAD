using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Cables;

/// <summary>Choix des âmes : première âme libre par indice, ou âme désignée.</summary>
public enum CoreChoice { FreeInIndexOrder, Explicit }

/// <summary>Changement d'une âme : <see cref="NewWire"/> nul = âme libérée. <see cref="Color"/> : couleur de l'âme (jamais modifiée).</summary>
public sealed record CoreAssignment(EntityId Core, EntityId? OldWire, EntityId? NewWire, string Color);

/// <summary>
/// Plan d'affectation. <see cref="Refusals"/> non vide = refus intégral (<see cref="Changes"/> vide). <see cref="NeedsConfirmation"/> :
/// le seul obstacle est un fil déjà affecté à un autre câble (rejouer avec la confirmation libère l'ancienne âme).
/// <see cref="Issues"/> : contrôle des câbles concernés sur l'état APRÈS application.
/// </summary>
public sealed record CableAssignmentPlan(EntityId Cable, ValueList<CoreAssignment> Changes, ValueList<CableIssue> Issues, ValueList<string> Refusals)
{
    public bool NeedsConfirmation { get; init; }
    /// <summary>Révision du document au calcul (rempli par le service, ADR-0017 § 1 + spec 14 I7) ; nul = plan pur, seules les entités visées sont comparées.</summary>
    public int? Revision { get; init; }
}

/// <summary>
/// Affectation de fils aux âmes d'un câble existant (spec P13 § 5). Fonctions pures, aucune écriture de potentiel ni de couleur.
/// Un potentiel = une âme ; PE → âme vert-jaune ; jamais d'âme vert-jaune pour un autre potentiel ; ordre des potentiels = ordre du schéma
/// (numéro de folio, colonne, rangée, Id du premier fil).
/// // À VALIDER par un électricien/BE avant usage réel (couleurs d'âmes : voir <see cref="CoreColors.Source"/>)
/// </summary>
public static class CableAssignment
{
    /// <summary>Plus grand nombre de fils d'une demande.</summary>
    public const int MaxWires = 1000;

    private sealed record Group(NodeRef Key, List<Wire> Wires, bool Pe, (int Folio, Guid FolioId, int Col, int Row, Guid Wire) Order);

    public static CableAssignmentPlan Plan(IReadOnlyList<Entity> all, PotentialResult potentials, EntityId cable, IReadOnlyList<EntityId> wires,
        bool wholePotential, IReadOnlyDictionary<EntityId, EntityId>? explicitCores = null, bool releaseOtherCables = false)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(potentials);
        ArgumentNullException.ThrowIfNull(wires);
        var index = Snapshot.Index(all);
        var refusals = new List<string>();
        CableAssignmentPlan Refuse(bool confirm = false) =>
            new(cable, ValueList<CoreAssignment>.Empty, ValueList<CableIssue>.Empty, refusals.ToValueList()) { NeedsConfirmation = confirm };

        if (index.GetValueOrDefault(cable) is not Cable cab) { refusals.Add("câble introuvable"); return Refuse(); }
        if (wires.Count > MaxWires) { refusals.Add($"trop de fils ({wires.Count} > {MaxWires})"); return Refuse(); }
        var allMine = index.Values.OfType<CableCore>().Where(k => k.CableId == cable).OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList();
        // revue m3 : seules les âmes 1…CoreCount (première âme de chaque indice) sont offertes, comme dans la liste des conducteurs
        var mine = allMine.Where(k => k.Index >= 1 && k.Index <= cab.CoreCount).GroupBy(k => k.Index).Select(g => g.First()).ToList();

        // 1. fils → potentiels
        var selected = new List<Wire>();
        foreach (var id in wires.Distinct())
        {
            if (index.GetValueOrDefault(id) is Wire w) selected.Add(w);
            else refusals.Add($"fil introuvable : {id}");
        }
        if (refusals.Count > 0) return Refuse();
        NodeRef KeyOf(EntityId w) => potentials.OfWire(w)?.Id ?? new NodeRef(w);
        var members = new List<Wire>(selected);
        if (wholePotential)
            foreach (var w in selected)
                if (potentials.OfWire(w.Id) is { } p)
                    foreach (var m in p.Members.Where(n => n.IsWire))
                        if (index.GetValueOrDefault(m.Entity) is Wire mw && members.All(x => x.Id != mw.Id)) members.Add(mw);

        (int, Guid) FolioKey(Wire w) => (index.GetValueOrDefault(w.FolioId) is Folio f ? f.Number : int.MaxValue, w.FolioId.Value);
        var groups = members.GroupBy(w => KeyOf(w.Id)).Select(g =>
        {
            var ordered = g.OrderBy(w => FolioKey(w).Item1).ThenBy(w => FolioKey(w).Item2).ThenBy(w => w.Id.Value).ToList();
            var order = g.Select(w => Position(index, w)).Min();
            return new Group(g.Key, ordered, potentials.OfWire(g.First().Id)?.Names.Contains(PotentialEngine.EarthName) == true, order);
        }).OrderBy(g => g.Order).ThenBy(g => g.Key).ToList();

        // 2. déjà sur ce câble (idempotence) / sur un autre câble
        var otherCores = index.Values.OfType<CableCore>().Where(k => k.CableId != cable && k.Wire != null).ToList();
        var releases = new List<CoreAssignment>();
        int conflicts = 0;
        var todo = new List<Group>();
        foreach (var g in groups)
        {
            if (allMine.Any(k => k.Wire is { } kw && index.GetValueOrDefault(kw) is Wire && KeyOf(kw) == g.Key)) continue;
            var ids = g.Wires.Select(w => w.Id).ToHashSet();
            foreach (var oc in otherCores.Where(k => ids.Contains(k.Wire!.Value)).OrderBy(k => k.Id.Value))
            {
                var tag = (index.GetValueOrDefault(oc.CableId) as Cable)?.Tag ?? oc.CableId.ToString();
                if (releaseOtherCables) { releases.Add(new CoreAssignment(oc.Id, oc.Wire, null, oc.Color)); continue; }
                refusals.Add($"le fil {WireName(index.GetValueOrDefault(oc.Wire!.Value) as Wire, oc.Wire!.Value, potentials)} est déjà affecté à l'âme {tag}.{oc.Index}");
                conflicts++;
            }
            todo.Add(g);
        }

        // 3. choix des âmes
        bool Free(CableCore k) => k.Wire == null || index.GetValueOrDefault(k.Wire.Value) is not Wire;
        var free = mine.Where(Free).ToList();
        var chosen = new Dictionary<NodeRef, CableCore>();
        var used = new HashSet<EntityId>();
        if (explicitCores != null)
            foreach (var (wid, cid) in explicitCores.OrderBy(p => p.Key.Value))
            {
                var g = todo.FirstOrDefault(x => x.Wires.Any(w => w.Id == wid));
                if (g == null)
                {
                    if (!groups.Any(x => x.Wires.Any(w => w.Id == wid))) refusals.Add($"âme explicite pour un fil non sélectionné : {wid}");
                    continue;
                }
                var core = index.GetValueOrDefault(cid) as CableCore;
                if (core == null || core.CableId != cable) { refusals.Add($"l'âme {cid} n'appartient pas au câble {cab.Tag}"); continue; }
                if (mine.All(k => k.Id != core.Id)) { refusals.Add($"l'âme {cab.Tag}.{core.Index} est hors de 1…{cab.CoreCount} ou en double"); continue; }
                if (!Free(core)) { refusals.Add($"l'âme {cab.Tag}.{core.Index} est déjà occupée"); continue; }
                if (!used.Add(core.Id) || chosen.ContainsKey(g.Key)) { refusals.Add($"l'âme {cab.Tag}.{core.Index} est désignée plusieurs fois"); continue; }
                if (!g.Pe && CoreColors.IsProtective(core.Color)) { refusals.Add($"l'âme {cab.Tag}.{core.Index} est vert-jaune : réservée au potentiel PE"); continue; }
                if (g.Pe && !CoreColors.IsProtective(core.Color)) { refusals.Add($"l'âme {cab.Tag}.{core.Index} n'est pas vert-jaune : le potentiel PE exige une âme vert-jaune"); continue; }
                chosen[g.Key] = core;
            }
        var auto = todo.Where(g => !chosen.ContainsKey(g.Key)).ToList();
        int available = free.Count(k => !used.Contains(k.Id));
        if (refusals.Count == conflicts && auto.Count > available)
            refusals.Add($"âmes libres insuffisantes sur {cab.Tag} : {auto.Count} nécessaire(s) / {available} libre(s)");
        if (refusals.Count == conflicts)
            foreach (var g in auto)
            {
                var core = free.FirstOrDefault(k => !used.Contains(k.Id) && CoreColors.IsProtective(k.Color) == g.Pe);
                if (core == null)
                {
                    refusals.Add(g.Pe ? $"aucune âme vert-jaune libre sur {cab.Tag} pour le potentiel PE"
                        : $"aucune âme libre non vert-jaune sur {cab.Tag} (vert-jaune réservé au PE)");
                    break;
                }
                used.Add(core.Id);
                chosen[g.Key] = core;
            }
        if (refusals.Count > 0) return Refuse(conflicts > 0 && refusals.Count == conflicts);

        // 4. plan et état après
        var changes = new List<CoreAssignment>();
        foreach (var g in todo)
        {
            var core = chosen[g.Key];
            changes.Add(new CoreAssignment(core.Id, core.Wire, g.Wires[0].Id, core.Color));
        }
        changes.AddRange(releases);
        return new CableAssignmentPlan(cable, changes.ToValueList(), After(all, potentials, changes, cable), ValueList<string>.Empty);
    }

    /// <summary>Libère les âmes désignées du câble (celles qui n'ont pas de fil sont ignorées) ; âme d'un autre câble ou inconnue : refus intégral.</summary>
    public static CableAssignmentPlan Unassign(IReadOnlyList<Entity> all, EntityId cable, IReadOnlyList<EntityId> cores)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(cores);
        var index = Snapshot.Index(all);
        var refusals = new List<string>();
        if (index.GetValueOrDefault(cable) is not Cable) refusals.Add("câble introuvable");
        else if (cores.Count > MaxWires) refusals.Add($"trop d'âmes ({cores.Count} > {MaxWires})");
        else
            foreach (var id in cores.Distinct())
                if (index.GetValueOrDefault(id) is not CableCore k) refusals.Add($"âme introuvable : {id}");
                else if (k.CableId != cable) refusals.Add($"l'âme {k.Index} n'appartient pas au câble");
        if (refusals.Count > 0) return new(cable, ValueList<CoreAssignment>.Empty, ValueList<CableIssue>.Empty, refusals.ToValueList());
        var changes = cores.Distinct().Select(id => (CableCore)index[id]).Where(k => k.Wire != null).OrderBy(k => k.Index).ThenBy(k => k.Id.Value)
            .Select(k => new CoreAssignment(k.Id, k.Wire, null, k.Color)).ToList();
        return new CableAssignmentPlan(cable, changes.ToValueList(), ValueList<CableIssue>.Empty, ValueList<string>.Empty);
    }

    /// <summary>Position de lecture du schéma : (numéro de folio, colonne, rangée de la grille du folio, Id) — coin haut-gauche du fil.</summary>
    private static (int Folio, Guid FolioId, int Col, int Row, Guid Wire) Position(Dictionary<EntityId, Entity> index, Wire w)
    {
        var folio = index.GetValueOrDefault(w.FolioId) as Folio;
        double minX = w.Points.Count == 0 ? 0 : w.Points.Min(p => p.X), minY = w.Points.Count == 0 ? 0 : w.Points.Min(p => p.Y);
        int Cell(double v, double size, int count) => size > 0 && count > 0 && double.IsFinite(v) ? (int)Math.Clamp(Math.Floor(v / (size / count)), 0, count - 1) : 0;
        return (folio?.Number ?? int.MaxValue, w.FolioId.Value, Cell(minX, folio?.Width ?? 0, folio?.Columns ?? 0), Cell(minY, folio?.Height ?? 0, folio?.Rows ?? 0), w.Id.Value);
    }

    private static string WireName(Wire? w, EntityId id, PotentialResult pots) =>
        w?.Number?.Trim() is { Length: > 0 } n ? n : pots.OfWire(id)?.Number is { Length: > 0 } pn ? pn : id.ToString();

    private static ValueList<CableIssue> After(IReadOnlyList<Entity> all, PotentialResult potentials, IReadOnlyList<CoreAssignment> changes, EntityId cable)
    {
        var byCore = changes.ToDictionary(c => c.Core);
        var after = all.Select(e => e is CableCore k && byCore.TryGetValue(k.Id, out var c) ? k with { Wire = c.NewWire } : e).ToList();
        var touched = after.OfType<CableCore>().Where(k => byCore.ContainsKey(k.Id)).Select(k => k.CableId).Append(cable).ToHashSet();
        var cores = after.OfType<CableCore>().Where(k => touched.Contains(k.CableId)).Select(k => k.Id).ToHashSet();
        return CableCheck.Run(after, potentials).Where(i => touched.Contains(i.Subject) || cores.Contains(i.Subject)).ToValueList();
    }
}
