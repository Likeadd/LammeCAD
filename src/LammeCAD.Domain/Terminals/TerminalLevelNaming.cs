using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Noms d'étages et « renuméroter à partir d'ici » (ADR-0023 § 4-5). Plans purs : rien n'est écrit ; l'Application les applique en une transaction.
/// Seules les bornes à plusieurs niveaux reçoivent des noms d'étages.
/// </summary>
public static class TerminalLevelNaming
{
    /// <summary>Premier nom d'étage effectif du bornier (« 1 » par défaut).</summary>
    public static string FirstOf(TerminalStrip strip) => string.IsNullOrWhiteSpace(strip.FirstLevel) ? "1" : strip.FirstLevel.Trim();

    /// <summary>Noms d'étages des bornes données (ordre du bornier), selon l'enchaînement, à partir de <paramref name="first"/>.</summary>
    public static Dictionary<EntityId, string[]> Names(IReadOnlyList<Terminal> ordered, LevelOrder order, string first)
    {
        var multi = ordered.Where(t => t.Levels.Count > 1).ToList();
        var res = multi.ToDictionary(t => t.Id, t => new string[t.Levels.Count]);
        int k = 0;
        switch (order)
        {
            case LevelOrder.PerTerminal:
                foreach (var t in multi)
                    for (int l = 0; l < t.Levels.Count; l++) res[t.Id][l] = TerminalNumbering.Increment(first, l);
                break;
            case LevelOrder.AcrossTerminals:
                foreach (var t in multi)
                    for (int l = 0; l < t.Levels.Count; l++) res[t.Id][l] = TerminalNumbering.Increment(first, k++);
                break;
            case LevelOrder.ByLevel:
                int depth = multi.Select(t => t.Levels.Count).DefaultIfEmpty(0).Max();
                for (int l = 0; l < depth; l++)
                    foreach (var t in multi.Where(t => l < t.Levels.Count)) res[t.Id][l] = TerminalNumbering.Increment(first, k++);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(order));
        }
        return res;
    }

    /// <summary>Renomme les étages de toutes les bornes du bornier selon ses réglages (<see cref="TerminalStrip.FirstLevel"/>, <see cref="TerminalStrip.LevelOrder"/>).</summary>
    public static TerminalEditPlan PlanLevels(IReadOnlyList<Entity> all, EntityId stripId)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip strip) return TerminalEditSupport.Refuse("bornier introuvable");
        if (!Enum.IsDefined(strip.LevelOrder)) return TerminalEditSupport.Refuse($"enchaînement d'étages inconnu : {(int)strip.LevelOrder}");
        var first = FirstOf(strip);
        if (TerminalEditSupport.LabelError(first) is { } bad) return TerminalEditSupport.Refuse(bad);
        var ordered = TerminalEditSupport.OrderedOf(idx, stripId);
        var names = Names(ordered, strip.LevelOrder, first);
        return TerminalEditSupport.Finish(idx, ordered.Where(t => names.ContainsKey(t.Id)).Select(t => new TerminalEdit(t.Id, t, Rename(t, names[t.Id]))));
    }

    /// <summary>
    /// À partir de <paramref name="fromTerminal"/> (comprise), les bornes du bornier reçoivent <paramref name="firstNumber"/>, puis les numéros suivants,
    /// et sont verrouillées. <paramref name="firstLevel"/> non blanc : leurs étages sont renommés à partir de ce nom, selon l'enchaînement du bornier.
    /// Numéro en double dans le bornier : refus.
    /// </summary>
    public static TerminalEditPlan RenumberFrom(IReadOnlyList<Entity> all, EntityId fromTerminal, string firstNumber, string? firstLevel = null)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(fromTerminal) is not Terminal start) return TerminalEditSupport.Refuse("borne introuvable");
        if (idx.GetValueOrDefault(start.StripId) is not TerminalStrip strip) return TerminalEditSupport.Refuse("bornier introuvable");
        var number = firstNumber?.Trim() ?? "";
        if (number.Length == 0) return TerminalEditSupport.Refuse("premier numéro vide");
        if (TerminalEditSupport.LabelError(number) is { } badNumber) return TerminalEditSupport.Refuse(badNumber);
        var level = firstLevel?.Trim() ?? "";
        if (level.Length > 0 && TerminalEditSupport.LabelError(level) is { } badLevel) return TerminalEditSupport.Refuse(badLevel);

        var ordered = TerminalEditSupport.OrderedOf(idx, start.StripId);
        var tail = ordered.Skip(ordered.FindIndex(t => t.Id == start.Id)).ToList();
        var names = level.Length > 0 ? Names(tail, strip.LevelOrder, level) : new Dictionary<EntityId, string[]>();
        var edits = new List<TerminalEdit>();
        for (int i = 0; i < tail.Count; i++)
        {
            var t = tail[i];
            var after = t with { Number = TerminalNumbering.Increment(number, i), NumberLocked = true };
            if (names.TryGetValue(t.Id, out var n)) after = Rename(after, n);
            edits.Add(new TerminalEdit(t.Id, t, after));
        }
        var plan = TerminalEditSupport.Finish(idx, edits);
        var inStrip = ordered.Select(t => t.Id).ToHashSet();
        var dup = plan.Issues.Where(i => i.Kind == TerminalIssueKind.DuplicateNumber && inStrip.Contains(i.Subject)).Select(i => i.Detail).Distinct().ToList();
        return dup.Count > 0 ? TerminalEditSupport.Refuse(dup.Select(d => $"numéro en double : {d}").ToArray()) : plan;
    }

    private static Terminal Rename(Terminal t, string[] names) =>
        t with { Levels = t.Levels.Select((l, i) => l with { Name = names[i] }).ToValueList() };
}
