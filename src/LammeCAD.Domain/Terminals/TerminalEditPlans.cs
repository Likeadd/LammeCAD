using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Terminals;

/// <summary>Modification d'une borne : état avant (pour détecter un plan périmé) et état après.</summary>
public sealed record TerminalEdit(EntityId Terminal, Terminal Before, Terminal After);

/// <summary>
/// Plan d'édition de bornes (ADR-0017, I7) : rien n'est écrit. <see cref="Issues"/> décrit l'état APRÈS application ;
/// <see cref="Refusals"/> non vide = aucun changement ne doit être appliqué ; <see cref="Notes"/> = effets annexes (ponts retirés).
/// </summary>
public sealed record TerminalEditPlan(ValueList<TerminalEdit> Edits, ValueList<TerminalIssue> Issues, ValueList<string> Refusals)
{
    public ValueList<string> Notes { get; init; } = ValueList<string>.Empty;
    /// <summary>Révision du document au calcul (rempli par le service, ADR-0017 § 1 + spec 14 I7) ; nul = plan pur, seules les entités visées sont comparées.</summary>
    public int? Revision { get; init; }
    public bool IsRefused => Refusals.Count > 0;
    public bool IsEmpty => Edits.Count == 0;
}

internal static class TerminalEditSupport
{
    public const int MaxLabel = 64;

    public static TerminalEditPlan Refuse(params string[] reasons) =>
        new(ValueList<TerminalEdit>.Empty, ValueList<TerminalIssue>.Empty, reasons.ToValueList());

    public static string? LabelError(string label) =>
        label.Length > MaxLabel || label.Any(char.IsControl) ? $"label invalide : {MaxLabel} caractères au plus, sans caractère de contrôle" : null;

    public static List<Terminal> OrderedOf(Dictionary<EntityId, Entity> idx, EntityId strip) =>
        TerminalNumbering.Ordered(idx, idx.Values.OfType<Terminal>().Where(t => t.StripId == strip));

    /// <summary>Plan fini : modifications triées par identifiant, anomalies de l'état après (+ ponts/cavaliers reliant des potentiels si fournis).</summary>
    public static TerminalEditPlan Finish(Dictionary<EntityId, Entity> idx, IEnumerable<TerminalEdit> edits, IEnumerable<string>? notes = null,
        ISymbolCatalog? catalog = null, PotentialResult? potentials = null)
    {
        var list = edits.Where(e => e.Before != e.After).OrderBy(e => e.Terminal.Value).ToList();
        var map = list.ToDictionary(e => e.Terminal, e => e.After);
        var after = idx.Values.Select(e => e is Terminal t && map.TryGetValue(t.Id, out var a) ? a : e).ToList();
        var issues = TerminalNumbering.Check(after).ToList();
        // le pont et le cavalier ne modifient pas les potentiels : ceux de l'état avant restent valides
        if (catalog != null && potentials != null)
            issues.AddRange(ConnectionLists.Build(after, catalog, potentials).Issues
                .Where(i => i.Kind is TerminalIssueKind.BridgeJoinsPotentials or TerminalIssueKind.JumperJoinsPotentials));
        TerminalNumbering.Sort(issues);
        return new TerminalEditPlan(list.ToValueList(), issues.ToValueList(), ValueList<string>.Empty)
        {
            Notes = (notes ?? Array.Empty<string>()).ToValueList(),
        };
    }

    /// <summary>Remplace le niveau (1-based) d'une borne.</summary>
    public static Terminal WithLevel(Terminal t, int level, Func<TerminalLevel, TerminalLevel> f) =>
        t with { Levels = t.Levels.SetItem(level - 1, f(t.Levels[level - 1])) };

    /// <summary>Retire un label (pont ou cavalier) sur tous les niveaux des bornes données ; rend les bornes modifiées.</summary>
    public static IEnumerable<Terminal> ClearLabel(IEnumerable<Terminal> terms, string label, bool jumper)
    {
        foreach (var t in terms)
        {
            var levels = t.Levels.Select(l => jumper
                ? (l.Jumper.Trim() == label ? l with { Jumper = "" } : l)
                : l.Bridges().Where(b => b.Label == label).Aggregate(l, (acc, b) => acc.WithBridge(b.Slot, ""))).ToValueList();
            if (!levels.SequenceEqual(t.Levels)) yield return t with { Levels = levels };
        }
    }

    public static string FreeLabel(IEnumerable<string> used, string first)
    {
        var set = used.ToHashSet(StringComparer.Ordinal);
        for (int k = 0; ; k++)
        {
            var c = TerminalNumbering.Increment(first, k);
            if (!set.Contains(c)) return c;
        }
    }
}

/// <summary>Ponts (ADR-0006 § 5, ADR-0017) : ajout et retrait, règles de la spec 14 § 3.3.</summary>
public static class BridgePlan
{
    public static TerminalEditPlan Add(IReadOnlyList<Entity> all, IReadOnlyList<EntityId> terminals, int level, string? label = null,
        ISymbolCatalog? catalog = null, PotentialResult? potentials = null, string slot = BridgeSlots.Default)
    {
        if (!BridgeSlots.TryParse(slot, out _, out _)) return TerminalEditSupport.Refuse($"emplacement de pont inconnu : {slot}");
        var idx = Snapshot.Index(all);
        var ids = terminals.Distinct().ToList();
        if (ids.Count < 2) return TerminalEditSupport.Refuse("un pont relie au moins deux bornes");
        var terms = new List<Terminal>();
        foreach (var id in ids)
        {
            if (idx.GetValueOrDefault(id) is not Terminal t) return TerminalEditSupport.Refuse("borne introuvable");
            terms.Add(t);
        }
        if (terms.Select(t => t.StripId).Distinct().Count() > 1) return TerminalEditSupport.Refuse("les bornes d'un pont appartiennent au même bornier");
        if (idx.GetValueOrDefault(terms[0].StripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        if (terms.Any(t => level < 1 || level > t.Levels.Count)) return TerminalEditSupport.Refuse($"niveau {level} absent d'une des bornes");
        if (terms.Any(t => t.Reserved)) return TerminalEditSupport.Refuse("une borne de réserve ne peut pas être pontée");
        if (terms.Select(t => t.Kind == TerminalKind.Protective).Distinct().Count() > 1) return TerminalEditSupport.Refuse("pont mêlant bornes PE et non PE");
        if (terms.FirstOrDefault(t => !t.HasSlot(slot)) is { } small)
            return TerminalEditSupport.Refuse($"la borne {small.Number.Trim()} n'a pas l'emplacement {BridgeSlots.Describe(slot)} (rangs de pont : {small.BridgeRanksLeft} à gauche, {small.BridgeRanksRight} à droite)");
        if (terms.FirstOrDefault(t => t.Levels[level - 1].BridgeAt(slot).Length > 0) is { } bridged)
            return TerminalEditSupport.Refuse($"la borne {bridged.Id} est déjà dans le pont « {bridged.Levels[level - 1].BridgeAt(slot)} » à ce niveau et à cet emplacement");
        var existing = TerminalNumbering.Bridges(TerminalEditSupport.OrderedOf(idx, terms[0].StripId)).Keys;
        var name = label?.Trim() ?? "";
        if (name.Length == 0) name = TerminalEditSupport.FreeLabel(existing, "P1");
        else
        {
            if (TerminalEditSupport.LabelError(name) is { } bad) return TerminalEditSupport.Refuse(bad);
            if (existing.Contains(name, StringComparer.Ordinal)) return TerminalEditSupport.Refuse($"le pont « {name} » existe déjà dans ce bornier");
        }
        var plan = TerminalEditSupport.Finish(idx,
            terms.Select(t => new TerminalEdit(t.Id, t, TerminalEditSupport.WithLevel(t, level, l => l.WithBridge(slot, name)))), null, catalog, potentials);
        // revue M1 : seules les anomalies du bornier visé comptent (Issues porte tout le projet)
        var inStrip = idx.Values.OfType<Terminal>().Where(t => t.StripId == terms[0].StripId).Select(t => t.Id).Append(terms[0].StripId).ToHashSet();
        var invalid = plan.Issues.Where(i => i.Kind == TerminalIssueKind.InvalidBridge && inStrip.Contains(i.Subject) && i.Detail.Contains($"« {name} »", StringComparison.Ordinal))
            .Select(i => i.Detail).Distinct().ToList();
        return invalid.Count > 0 ? TerminalEditSupport.Refuse(invalid.ToArray()) : plan;
    }

    public static TerminalEditPlan Remove(IReadOnlyList<Entity> all, EntityId stripId, string label)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        label = label?.Trim() ?? "";
        var terms = idx.Values.OfType<Terminal>().Where(t => t.StripId == stripId);
        var edits = TerminalEditSupport.ClearLabel(terms, label, jumper: false).Select(a => new TerminalEdit(a.Id, (Terminal)idx[a.Id], a)).ToList();
        return edits.Count == 0 || label.Length == 0 ? TerminalEditSupport.Refuse($"pont « {label} » introuvable") : TerminalEditSupport.Finish(idx, edits);
    }
}

/// <summary>Cavaliers (ADR-0017) : liaison filaire documentée entre niveaux quelconques d'un bornier ; ne joint pas les potentiels.</summary>
public static class JumperPlan
{
    public static TerminalEditPlan Add(IReadOnlyList<Entity> all, IReadOnlyList<(EntityId Terminal, int Level)> members, string? label = null,
        ISymbolCatalog? catalog = null, PotentialResult? potentials = null)
    {
        var idx = Snapshot.Index(all);
        var pairs = members.Distinct().ToList();
        if (pairs.Count < 2) return TerminalEditSupport.Refuse("un cavalier relie au moins deux niveaux");
        var terms = new Dictionary<EntityId, Terminal>();
        foreach (var (id, level) in pairs)
        {
            if (idx.GetValueOrDefault(id) is not Terminal t) return TerminalEditSupport.Refuse("borne introuvable");
            if (level < 1 || level > t.Levels.Count) return TerminalEditSupport.Refuse($"niveau {level} absent de la borne {id}");
            if (t.Levels[level - 1].Jumper.Trim().Length > 0)
                return TerminalEditSupport.Refuse($"le niveau {level} de la borne {id} porte déjà le cavalier « {t.Levels[level - 1].Jumper.Trim()} »");
            terms[id] = t;
        }
        var stripId = terms.Values.First().StripId;
        if (terms.Values.Any(t => t.StripId != stripId)) return TerminalEditSupport.Refuse("les membres d'un cavalier appartiennent au même bornier");
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        if (terms.Values.Select(t => t.Kind == TerminalKind.Protective).Distinct().Count() > 1) return TerminalEditSupport.Refuse("cavalier mêlant bornes PE et non PE");
        var existing = TerminalNumbering.Jumpers(TerminalEditSupport.OrderedOf(idx, stripId)).Keys;
        var name = label?.Trim() ?? "";
        if (name.Length == 0) name = TerminalEditSupport.FreeLabel(existing, "C1");
        else
        {
            if (TerminalEditSupport.LabelError(name) is { } bad) return TerminalEditSupport.Refuse(bad);
            if (existing.Contains(name, StringComparer.Ordinal)) return TerminalEditSupport.Refuse($"le cavalier « {name} » existe déjà dans ce bornier");
        }
        var edits = pairs.GroupBy(p => p.Terminal).Select(g =>
        {
            var before = terms[g.Key];
            var after = before;
            foreach (var (_, lv) in g) after = TerminalEditSupport.WithLevel(after, lv, l => l with { Jumper = name });
            return new TerminalEdit(before.Id, before, after);
        }).ToList();
        return TerminalEditSupport.Finish(idx, edits, null, catalog, potentials);
    }

    public static TerminalEditPlan Remove(IReadOnlyList<Entity> all, EntityId stripId, string label)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        label = label?.Trim() ?? "";
        var terms = idx.Values.OfType<Terminal>().Where(t => t.StripId == stripId);
        var edits = TerminalEditSupport.ClearLabel(terms, label, jumper: true).Select(a => new TerminalEdit(a.Id, (Terminal)idx[a.Id], a)).ToList();
        return edits.Count == 0 || label.Length == 0 ? TerminalEditSupport.Refuse($"cavalier « {label} » introuvable") : TerminalEditSupport.Finish(idx, edits);
    }

    /// <summary>
    /// Convertit des cavaliers en ponts mécaniques (ADR-0023 § 3). <paramref name="labels"/> nul = tous les cavaliers du bornier ;
    /// un cavalier non convertible (niveaux différents, une seule borne, aucun emplacement libre) est laissé et motivé dans <see cref="TerminalEditPlan.Notes"/>.
    /// Aucun convertible : refus.
    /// </summary>
    public static TerminalEditPlan ToBridges(IReadOnlyList<Entity> all, EntityId stripId, IReadOnlyCollection<string>? labels = null)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        var ordered = TerminalEditSupport.OrderedOf(idx, stripId);
        var jumpers = TerminalNumbering.Jumpers(ordered);
        var wanted = labels?.Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
        var current = ordered.ToDictionary(t => t.Id);
        var notes = new List<string>();
        int converted = 0;
        foreach (var (jumper, ms) in jumpers.OrderBy(j => j.Key, StringComparer.Ordinal))
        {
            if (wanted != null && !wanted.Contains(jumper)) continue;
            if (ms.Select(m => m.Level).Distinct().Count() > 1) { notes.Add($"cavalier « {jumper} » laissé : niveaux différents"); continue; }
            if (ms.Select(m => m.T.Id).Distinct().Count() < 2) { notes.Add($"cavalier « {jumper} » laissé : une seule borne"); continue; }
            // revue lot 1 M1 : mêmes règles que BridgePlan.Add
            if (ms.Any(m => m.T.Reserved)) { notes.Add($"cavalier « {jumper} » laissé : borne de réserve"); continue; }
            if (ms.Select(m => m.T.Kind == TerminalKind.Protective).Distinct().Count() > 1) { notes.Add($"cavalier « {jumper} » laissé : bornes PE et non PE"); continue; }
            int level = ms[0].Level, min = ms.Min(m => m.Pos), max = ms.Max(m => m.Pos);
            var after = ordered.Select(t => current[t.Id]).ToList();
            var spans = TerminalNumbering.BridgeSpans(after);
            var members = ms.Select(m => m.T.Id).Distinct().Select(id => current[id]).ToList();
            var slot = BridgeSlots.All.FirstOrDefault(s =>
                members.All(t => t.HasSlot(s) && t.Levels[level - 1].BridgeAt(s).Length == 0)
                && !spans.Any(sp => sp.Level == level && sp.Slot == s && sp.Min <= max && min <= sp.Max));
            if (slot == null) { notes.Add($"cavalier « {jumper} » laissé : aucun emplacement de pont libre"); continue; }
            var name = TerminalEditSupport.FreeLabel(TerminalNumbering.Bridges(after).Keys, "P1");
            foreach (var t in members)
                current[t.Id] = TerminalEditSupport.WithLevel(t, level, l => l.WithBridge(slot, name) with { Jumper = "" });
            notes.Add($"cavalier « {jumper} » → pont « {name} » ({BridgeSlots.Describe(slot)})");
            converted++;
        }
        if (converted == 0) return TerminalEditSupport.Refuse(notes.Count > 0 ? notes.ToArray() : new[] { "aucun cavalier à convertir" });
        return TerminalEditSupport.Finish(idx, current.Values.Select(t => new TerminalEdit(t.Id, (Terminal)idx[t.Id], t)), notes);
    }
}

/// <summary>
/// Réordonnancement (ADR-0017) : réécrit <c>Order</c> de TOUTES les bornes du bornier à 10 × (rang + 1) (décision utilisateur : pas de 10) ;
/// l'ordre est alors figé et ne suit plus le schéma. Numéros inchangés.
/// </summary>
public static class TerminalOrderPlan
{
    public const int Step = 10;

    // targetIndex : rang d'insertion des bornes déplacées dans la liste des bornes NON déplacées, [0, nombre de bornes restantes].
    public static TerminalEditPlan Move(IReadOnlyList<Entity> all, EntityId stripId, IReadOnlyList<EntityId> moved, int targetIndex, bool dropBrokenBridges)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip) return TerminalEditSupport.Refuse("bornier introuvable");
        var ordered = TerminalEditSupport.OrderedOf(idx, stripId);
        var movedSet = moved.Distinct().ToHashSet();
        if (movedSet.Count == 0) return TerminalEditSupport.Refuse("aucune borne à déplacer");
        if (movedSet.Any(id => ordered.All(t => t.Id != id))) return TerminalEditSupport.Refuse("une borne à déplacer n'appartient pas au bornier");
        var block = ordered.Where(t => movedSet.Contains(t.Id)).ToList();
        var rest = ordered.Where(t => !movedSet.Contains(t.Id)).ToList();
        if (targetIndex < 0 || targetIndex > rest.Count) return TerminalEditSupport.Refuse($"rang hors [0, {rest.Count}] : {targetIndex}");
        rest.InsertRange(targetIndex, block);

        var after = new List<Terminal>();
        for (int i = 0; i < rest.Count; i++) after.Add(rest[i] with { Order = Step * (i + 1) });
        var before = Broken(ordered);
        var broken = Broken(after).Where(l => !before.Contains(l)).OrderBy(l => l, StringComparer.Ordinal).ToList();
        if (broken.Count > 0 && !dropBrokenBridges)
            return TerminalEditSupport.Refuse(broken.Select(l => $"le réordonnancement rompt le pont « {l} »").ToArray());
        var notes = new List<string>();
        foreach (var label in broken)
        {
            after = after.Select(t => TerminalEditSupport.ClearLabel(new[] { t }, label, jumper: false).FirstOrDefault() ?? t).ToList();
            notes.Add($"pont « {label} » retiré");
        }
        var edits = after.Select(a => new TerminalEdit(a.Id, (Terminal)idx[a.Id], a)).ToList();
        return TerminalEditSupport.Finish(idx, edits, notes);
    }

    /// <summary>Labels de ponts valides dont l'étendue chevauche un autre pont du même niveau et du même emplacement.</summary>
    private static HashSet<string> Broken(List<Terminal> ordered)
    {
        var spans = TerminalNumbering.BridgeSpans(ordered);
        var res = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < spans.Count; i++)
            for (int j = 0; j < spans.Count; j++)
                if (i != j && spans[i].Level == spans[j].Level && spans[i].Slot == spans[j].Slot && spans[i].Min <= spans[j].Max && spans[j].Min <= spans[i].Max)
                    res.Add(spans[i].Label);
        return res;
    }
}
