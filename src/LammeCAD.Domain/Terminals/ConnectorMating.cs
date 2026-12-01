using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Anomalies de connecteurs (spec 14 § 4.3, ADR-0017 § 6). Un connecteur est un <see cref="TerminalStrip"/> de type
/// <see cref="TerminalStripKind.Connector"/> ; une broche est un <see cref="Terminal"/> dont <see cref="Terminal.Number"/> est le nom.
/// </summary>
public enum ConnectorIssueKind
{
    /// <summary><c>MateId</c> désigne une entité absente (association, I8 : jamais d'exception de document).</summary>
    MateMissing,
    /// <summary><c>MateId</c> désigne une entité qui n'est pas un connecteur.</summary>
    MateNotConnector,
    /// <summary>A désigne B mais B ne désigne pas A.</summary>
    MateAsymmetric,
    /// <summary>Deux connecteurs appariés de même genre (mâle/mâle ou femelle/femelle) ; À VALIDER.</summary>
    SameGender,
    PinWithoutCounterpart,
    /// <summary>Nombres de broches différents (information).</summary>
    PinCountMismatch,
    /// <summary>Broches homologues toutes deux raccordées avec des numéros de fil différents (À VALIDER).</summary>
    MatedPinPotentialMismatch,
    UnnamedPin,
    DuplicatePin,
}

public sealed record ConnectorIssue(ConnectorIssueKind Kind, EntityId Subject, string Detail);

/// <summary>Une ligne de paire : broche homologue (nom normalisé), identifiants de broche, cibles et fils de chaque côté (« ; » si plusieurs).</summary>
public sealed record MatedPin(string Pin, EntityId? PinA, EntityId? PinB, string TargetA, string TargetB, string WireA, string WireB);

/// <summary>Paire de connecteurs appariés (symétrique). A = mâle ; sinon l'autre que la femelle ; sinon l'Id le plus petit.</summary>
public sealed record MatedPair(EntityId ConnectorA, EntityId ConnectorB, ValueList<MatedPin> Pins);

/// <summary>Connecteur listé seul (non apparié, ou appariement incohérent) ; seul le côté A des lignes est renseigné.</summary>
public sealed record UnmatedConnector(EntityId Connector, ValueList<MatedPin> Pins);

/// <summary>Ligne de la liste de connexions, alignée sur <see cref="ConnectorConnectionList.Columns"/>.</summary>
public sealed record ConnectorListRow(string ConnectorA, string Pin, string TargetA, string WireA, string ConnectorB, string TargetB, string WireB)
{
    public IReadOnlyList<string> Cells() => new[] { ConnectorA, Pin, TargetA, WireA, ConnectorB, TargetB, WireB };
}

/// <summary>Modification d'un connecteur : état avant (détection d'un plan périmé) et état après.</summary>
public sealed record StripEdit(EntityId Strip, TerminalStrip Before, TerminalStrip After);

/// <summary>
/// Plan d'appariement (ADR-0017, I7) : rien n'est écrit. <see cref="Issues"/> décrit l'état APRÈS application ;
/// <see cref="Refusals"/> non vide = aucun changement ; <see cref="Notes"/> = partenaires libérés.
/// </summary>
public sealed record StripEditPlan(ValueList<StripEdit> Edits, ValueList<ConnectorIssue> Issues, ValueList<string> Refusals)
{
    public ValueList<string> Notes { get; init; } = ValueList<string>.Empty;
    /// <summary>Révision du document au calcul (rempli par le service, I7 ; revue L3-b M1) ; nul = plan pur.</summary>
    public int? Revision { get; init; }
    public bool IsRefused => Refusals.Count > 0;
    public bool IsEmpty => Edits.Count == 0;
}

/// <summary>
/// Liste de connexions des connecteurs (spec 14 § 4.3) : une ligne par broche de chaque paire (cibles et fils tirés de
/// <see cref="ConnectionReport.ForStrip"/>), connecteurs non appariés listés seuls à la fin. Une paire appariée ne joint PAS les potentiels.
/// </summary>
public sealed class ConnectorConnectionList
{
    public static readonly ValueList<string> Columns = new[] { "Connecteur A", "Broche", "Cible A", "Fil A", "Connecteur B", "Cible B", "Fil B" }.ToValueList();

    internal ConnectorConnectionList(List<MatedPair> pairs, List<UnmatedConnector> unmated, List<ConnectorIssue> issues, List<ConnectorListRow> rows)
    {
        Pairs = pairs.AsReadOnly();
        Unmated = unmated.AsReadOnly();
        Issues = issues.AsReadOnly();
        Rows = rows.AsReadOnly();
    }

    public IReadOnlyList<MatedPair> Pairs { get; }
    public IReadOnlyList<UnmatedConnector> Unmated { get; }
    public IReadOnlyList<ConnectorIssue> Issues { get; }
    public IReadOnlyList<ConnectorListRow> Rows { get; }

    public static ConnectorConnectionList Build(IReadOnlyList<Entity> all, ConnectionReport connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return ConnectorMating.Analyze(Snapshot.Index(all), connections);
    }
}

/// <summary>
/// Appariement de connecteurs (spec 14 L3-b [CRITIQUE]). Invariant : après toute commande, <c>A.MateId = B ⇔ B.MateId = A</c> pour deux
/// connecteurs présents ; <see cref="Mate"/> et <see cref="Unmate"/> écrivent tous les côtés concernés dans UN plan. Une cible supprimée
/// laisse un <c>MateId</c> pendant, signalé <see cref="ConnectorIssueKind.MateMissing"/> (association, ADR-0006 § 2).
/// Convention de genre : désignation publique « mâle/femelle » des contacts. // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class ConnectorMating
{
    private static StripEditPlan Refuse(string reason) =>
        new(ValueList<StripEdit>.Empty, ValueList<ConnectorIssue>.Empty, new[] { reason }.ToValueList());

    private static TerminalStrip? Connector(Dictionary<EntityId, Entity> idx, EntityId id) =>
        idx.GetValueOrDefault(id) is TerminalStrip { Kind: TerminalStripKind.Connector } s ? s : null;

    /// <summary>
    /// Apparie A et B (écrit les DEUX connecteurs). Tout connecteur qui désignait A ou B (ancien partenaire, pointeur pendant ou
    /// asymétrique) est libéré dans le même plan et listé dans <see cref="StripEditPlan.Notes"/>. Refus : A = B, entité absente ou non connecteur,
    /// genres identiques non <see cref="ConnectorGender.None"/> (l'appariement None/Male ou None/Female est autorisé : décision utilisateur).
    /// Déjà appariés l'un à l'autre : plan vide.
    /// </summary>
    public static StripEditPlan Mate(IReadOnlyList<Entity> all, EntityId a, EntityId b)
    {
        var idx = Snapshot.Index(all);
        if (a == b) return Refuse("un connecteur ne peut pas être apparié à lui-même");
        foreach (var id in new[] { a, b })
        {
            if (!idx.TryGetValue(id, out var e) || e is not TerminalStrip) return Refuse($"connecteur introuvable : {id}");
            if (Connector(idx, id) == null) return Refuse($"« {((TerminalStrip)e).Tag} » n'est pas un connecteur");
        }
        var ca = Connector(idx, a)!;
        var cb = Connector(idx, b)!;
        if (ca.Gender != ConnectorGender.None && ca.Gender == cb.Gender)
            return Refuse($"genres identiques ({ca.Gender}) : « {ca.Tag} » et « {cb.Tag} » ne peuvent pas être appariés");

        var after = new Dictionary<EntityId, TerminalStrip> { [a] = ca with { MateId = b }, [b] = cb with { MateId = a } };
        var notes = new List<string>();
        foreach (var x in idx.Values.OfType<TerminalStrip>().Where(s => s.Id != a && s.Id != b && s.MateId is { } m && (m == a || m == b)).OrderBy(s => s.Id.Value))
        {
            after[x.Id] = x with { MateId = null };
            notes.Add($"« {x.Tag} » libéré (était apparié à « {(idx[x.MateId!.Value] as TerminalStrip)?.Tag} »)");
        }
        return Finish(idx, after, notes);
    }

    /// <summary>Désapparie A : libère A et tout connecteur qui le désignait. Déjà libre : plan vide. Entité absente ou non connecteur : refus.</summary>
    public static StripEditPlan Unmate(IReadOnlyList<Entity> all, EntityId a)
    {
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(a) is not TerminalStrip s) return Refuse($"connecteur introuvable : {a}");
        if (s.Kind != TerminalStripKind.Connector && s.MateId == null) return Refuse($"« {s.Tag} » n'est pas un connecteur");
        var after = new Dictionary<EntityId, TerminalStrip>();
        if (s.MateId != null) after[a] = s with { MateId = null };
        foreach (var x in idx.Values.OfType<TerminalStrip>().Where(x => x.Id != a && x.MateId == a).OrderBy(x => x.Id.Value))
            after[x.Id] = x with { MateId = null };
        return Finish(idx, after, Array.Empty<string>());
    }

    private static StripEditPlan Finish(Dictionary<EntityId, Entity> idx, Dictionary<EntityId, TerminalStrip> after, IEnumerable<string> notes)
    {
        var edits = after.Where(kv => (TerminalStrip)idx[kv.Key] != kv.Value)
            .Select(kv => new StripEdit(kv.Key, (TerminalStrip)idx[kv.Key], kv.Value)).OrderBy(e => e.Strip.Value).ToList();
        var state = idx.Values.Select(e => e is TerminalStrip s && after.TryGetValue(s.Id, out var n) ? n : e).ToList();
        return new StripEditPlan(edits.ToValueList(), Check(state).ToValueList(), ValueList<string>.Empty) { Notes = notes.ToValueList() };
    }

    /// <summary>Contrôle structurel (sans potentiels) : appariements, genres, broches. Trié (genre d'anomalie, sujet, détail).</summary>
    public static IReadOnlyList<ConnectorIssue> Check(IReadOnlyList<Entity> all) => Analyze(Snapshot.Index(all), null).Issues;

    private static string Name(Terminal t) => t.Number.Trim();

    internal static ConnectorConnectionList Analyze(Dictionary<EntityId, Entity> idx, ConnectionReport? report)
    {
        var issues = new List<ConnectorIssue>();
        var connectors = idx.Values.OfType<TerminalStrip>().Where(s => s.Kind == TerminalStripKind.Connector)
            .OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value).ToList();
        var pins = connectors.ToDictionary(c => c.Id, c => TerminalEditSupport.OrderedOf(idx, c.Id));

        // appariements : cible absente, non connecteur, asymétrique ; paires symétriques (une seule fois)
        var pairs = new List<(TerminalStrip A, TerminalStrip B)>();
        var paired = new HashSet<EntityId>();
        foreach (var s in connectors.Where(s => s.MateId != null).OrderBy(s => s.Id.Value))
        {
            var m = s.MateId!.Value;
            if (!idx.TryGetValue(m, out var target)) { issues.Add(new(ConnectorIssueKind.MateMissing, s.Id, $"{s.Tag} : {m}")); continue; }
            if (target is not TerminalStrip { Kind: TerminalStripKind.Connector } t)
            {
                issues.Add(new(ConnectorIssueKind.MateNotConnector, s.Id, $"{s.Tag} : {Describe(target)}"));
                continue;
            }
            if (t.MateId != s.Id) { issues.Add(new(ConnectorIssueKind.MateAsymmetric, s.Id, $"{s.Tag} → {t.Tag}")); continue; }
            if (s.Id.Value.CompareTo(t.Id.Value) > 0) continue;
            if (s.Gender != ConnectorGender.None && s.Gender == t.Gender) issues.Add(new(ConnectorIssueKind.SameGender, s.Id, $"{s.Tag} ↔ {t.Tag} : {s.Gender}"));
            pairs.Add(Orient(s, t));
            paired.Add(s.Id);
            paired.Add(t.Id);
        }

        // MateId sur un bornier non connecteur (fichier importé ou édité) : signalé, effaçable par Unmate
        foreach (var s in idx.Values.OfType<TerminalStrip>().Where(s => s.Kind != TerminalStripKind.Connector && s.MateId != null).OrderBy(s => s.Id.Value))
            issues.Add(new(ConnectorIssueKind.MateNotConnector, s.Id, $"{s.Tag} : n'est pas un connecteur"));

        // broches sans nom, doublons
        foreach (var c in connectors)
        {
            var counts = pins[c.Id].Select(Name).Where(n => n.Length > 0).GroupBy(n => n, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
            foreach (var t in pins[c.Id])
            {
                var n = Name(t);
                if (n.Length == 0) issues.Add(new(ConnectorIssueKind.UnnamedPin, t.Id, $"{c.Tag} : broche sans nom (rang {t.Order})"));
                else if (counts[n] > 1) issues.Add(new(ConnectorIssueKind.DuplicatePin, t.Id, $"{c.Tag}:{n}"));   // toutes les occurrences (comme DuplicateNumber)
            }
        }

        // paires de broches
        var outPairs = new List<MatedPair>();
        var rows = new List<ConnectorListRow>();
        foreach (var (a, b) in pairs.OrderBy(p => p.A.Tag, StringComparer.Ordinal).ThenBy(p => p.A.Id.Value))
        {
            var list = new List<MatedPin>();
            foreach (var (name, pa, pb) in PairPins(pins[a.Id], pins[b.Id]))
            {
                var (ta, wa) = Side(report, pa);
                var (tb, wb) = Side(report, pb);
                list.Add(new MatedPin(name, pa?.Id, pb?.Id, ta, tb, wa, wb));
                rows.Add(new ConnectorListRow(a.Tag, name, ta, wa, b.Tag, tb, wb));
                if (pa == null || pb == null)
                {
                    if (name.Length > 0)
                        issues.Add(new(ConnectorIssueKind.PinWithoutCounterpart, (pa ?? pb)!.Id, $"{(pa == null ? b : a).Tag}:{name} ↔ {(pa == null ? a : b).Tag}"));
                }
                else if (report != null && ta.Length > 0 && tb.Length > 0 && wa.Length > 0 && wb.Length > 0 && !Numbers(wa).SetEquals(Numbers(wb)))
                    issues.Add(new(ConnectorIssueKind.MatedPinPotentialMismatch, pa.Id, $"{a.Tag}:{name} ↔ {b.Tag}:{name} : {wa} ≠ {wb}"));
            }
            if (pins[a.Id].Count != pins[b.Id].Count)
                issues.Add(new(ConnectorIssueKind.PinCountMismatch, a.Id, $"{a.Tag} ({pins[a.Id].Count}) ↔ {b.Tag} ({pins[b.Id].Count})"));
            outPairs.Add(new MatedPair(a.Id, b.Id, list.ToValueList()));
        }

        // connecteurs seuls, à la fin
        var unmated = new List<UnmatedConnector>();
        foreach (var c in connectors.Where(c => !paired.Contains(c.Id)))
        {
            var list = new List<MatedPin>();
            foreach (var t in pins[c.Id])
            {
                var (target, wire) = Side(report, t);
                list.Add(new MatedPin(Name(t), t.Id, null, target, "", wire, ""));
                rows.Add(new ConnectorListRow(c.Tag, Name(t), target, wire, "", "", ""));
            }
            unmated.Add(new UnmatedConnector(c.Id, list.ToValueList()));
        }

        issues.Sort((x, y) =>
        {
            int c = x.Kind.CompareTo(y.Kind);
            if (c != 0) return c;
            c = x.Subject.Value.CompareTo(y.Subject.Value);
            return c != 0 ? c : string.CompareOrdinal(x.Detail, y.Detail);
        });
        return new ConnectorConnectionList(outPairs, unmated, issues, rows);
    }

    private static string Describe(Entity e) => e is TerminalStrip s ? $"{s.Tag} (bornier)" : e.GetType().Name;

    private static HashSet<string> Numbers(string joined) => joined.Split("; ", StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    /// <summary>x.Id &lt; y.Id : le mâle est A ; sinon l'autre que la femelle ; sinon l'Id le plus petit.</summary>
    private static (TerminalStrip A, TerminalStrip B) Orient(TerminalStrip x, TerminalStrip y)
    {
        bool xMale = x.Gender == ConnectorGender.Male, yMale = y.Gender == ConnectorGender.Male;
        if (xMale != yMale) return xMale ? (x, y) : (y, x);
        bool xFemale = x.Gender == ConnectorGender.Female, yFemale = y.Gender == ConnectorGender.Female;
        if (xFemale != yFemale) return xFemale ? (y, x) : (x, y);
        return (x, y);
    }

    /// <summary>Appariement par nom normalisé (Trim, ordinal) et par rang d'occurrence ; broches sans nom seules ; ordre : A puis B seules.</summary>
    private static List<(string Name, Terminal? A, Terminal? B)> PairPins(List<Terminal> a, List<Terminal> b)
    {
        var result = new List<(string, Terminal?, Terminal?)>();
        var bByKey = new Dictionary<(string, int), Terminal>();
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in b)
        {
            var n = Name(t);
            if (n.Length == 0) continue;
            int k = count.GetValueOrDefault(n);
            count[n] = k + 1;
            bByKey[(n, k)] = t;
        }
        var used = new HashSet<EntityId>();
        count.Clear();
        foreach (var t in a)
        {
            var n = Name(t);
            Terminal? match = null;
            if (n.Length > 0)
            {
                int k = count.GetValueOrDefault(n);
                count[n] = k + 1;
                if (bByKey.TryGetValue((n, k), out var m)) { match = m; used.Add(m.Id); }
            }
            result.Add((n, t, match));
        }
        foreach (var t in b.Where(t => !used.Contains(t.Id))) result.Add((Name(t), null, t));
        return result;
    }

    /// <summary>Cibles et numéros de fil (distincts, ordre du rapport) d'une broche, tirés de <see cref="ConnectionReport.ForStrip"/>.</summary>
    private static (string Targets, string Wires) Side(ConnectionReport? report, Terminal? pin)
    {
        if (report == null || pin == null) return ("", "");
        var rows = report.ForStrip(pin.StripId)?.Rows.Where(r => r.Item == pin.Id && r.To.Length > 0).ToList();
        if (rows == null || rows.Count == 0) return ("", "");
        static string Join(IEnumerable<string> v) => string.Join("; ", v.Where(x => x.Length > 0).Distinct(StringComparer.Ordinal));
        return (Join(rows.Select(r => r.To)), Join(rows.Select(r => r.WireNumber)));
    }
}
