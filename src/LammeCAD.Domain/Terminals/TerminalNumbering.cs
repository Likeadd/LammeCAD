using System.Globalization;
using System.Numerics;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Terminals;

public enum TerminalIssueKind
{
    /// <summary>Borne dont le bornier est absent (ignorée).</summary>
    MissingStrip,
    /// <summary>≥ 2 borniers de même repère non blanc.</summary>
    DuplicateStripTag,
    /// <summary>Même numéro non blanc deux fois dans un bornier.</summary>
    DuplicateNumber,
    Unnumbered,
    /// <summary>Pont sur une seule borne, entre niveaux, PE / non PE, ou chevauchant un autre pont.</summary>
    InvalidBridge,
    /// <summary>Lien vers un symbole absent, inconnu du catalogue ou une broche inconnue.</summary>
    MissingSymbol,
    WrongSymbolRole,
    /// <summary>Broche déjà désignée par un autre objet.</summary>
    SymbolLinkedTwice,
    ReservedTerminalWired,
    /// <summary>Niveaux pontés sur des potentiels différents : le schéma ne montre pas le pont.</summary>
    BridgeJoinsPotentials,
    /// <summary>Deux niveaux d'une borne portent le même nom (désignations confondues).</summary>
    DuplicateLevelName,
    /// <summary>Extrémité du fil d'une âme raccordée à aucune broche (liste de câble : extrémité « »).</summary>
    CoreEndOpen,
    /// <summary>Cavalier sur un seul niveau, ou mêlant PE et non PE (ADR-0017).</summary>
    InvalidJumper,
    /// <summary>Niveaux reliés par un cavalier sur des potentiels différents : le schéma ne montre pas le cavalier.</summary>
    JumperJoinsPotentials,
    /// <summary>Symbole de rôle borne (hors contenu généré) désigné par aucun niveau de borne.</summary>
    UnmanagedTerminalSymbol,
    /// <summary>Borne de protection sur un potentiel non PE, ou potentiel PE traversant une borne non protectrice (À VALIDER).</summary>
    ProtectiveTerminalMismatch,
    /// <summary>Repère affiché d'un symbole lié différent du repère du bornier (affichage périmé).</summary>
    SymbolTagMismatch,
    /// <summary>Côté de borne recevant plus de fils que <see cref="Terminal.MaxWiresPerSide"/> (ADR-0023 § 8).</summary>
    TooManyWires,
}

public sealed record TerminalIssue(TerminalIssueKind Kind, EntityId Subject, string Detail);

public sealed record TerminalNumberChange(EntityId Terminal, string OldNumber, string NewNumber);

/// <summary>Plan de numérotation : rien n'est écrit ; l'Application l'applique en une transaction.</summary>
public sealed record TerminalNumberPlan(ValueList<TerminalNumberChange> Changes, ValueList<TerminalIssue> Issues)
{
    public bool IsEmpty => Changes.Count == 0;

    public static Terminal Apply(Terminal t, TerminalNumberChange c) =>
        t.Id == c.Terminal ? t with { Number = c.NewNumber } : throw new ArgumentException($"le changement vise {c.Terminal}, pas {t.Id}", nameof(c));

    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Changes.ToDictionary(c => c.Terminal);
        return entities.Select(e => e is Terminal t && map.TryGetValue(t.Id, out var c) ? Apply(t, c) : e);
    }
}

/// <summary>Numérotation et contrôle des bornes (spec phase 5, ADR-0006). Fonctions pures.</summary>
public static class TerminalNumbering
{
    /// <summary><paramref name="strips"/> non nul : seuls ces borniers sont numérotés (≡ plan complet restreint à leurs bornes).</summary>
    public static TerminalNumberPlan Plan(IEnumerable<Entity> entities, bool renumberExisting = true, IReadOnlySet<EntityId>? strips = null)
    {
        var all = Snapshot.Index(entities);
        var changes = new List<TerminalNumberChange>();
        foreach (var (strip, terms) in Strips(all))
        {
            if (strips != null && !strips.Contains(strip.Id)) continue;
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in terms) if (Locked(t)) taken.Add(t.Number.Trim());
            var final = new Dictionary<EntityId, string>();
            if (!renumberExisting)
                foreach (var t in terms)
                    if (!Locked(t) && t.Number.Trim() is { Length: > 0 } n && taken.Add(n)) final[t.Id] = n;
            var first = string.IsNullOrWhiteSpace(strip.FirstNumber) ? "1" : strip.FirstNumber.Trim();
            int k = 0;
            foreach (var t in terms)
            {
                if (Locked(t) || final.ContainsKey(t.Id)) continue;
                string c;
                do c = Increment(first, k++); while (!taken.Add(c));
                final[t.Id] = c;
            }
            foreach (var (id, n) in final)
                if (((Terminal)all[id]).Number is var old && old != n) changes.Add(new TerminalNumberChange(id, old, n));
        }
        changes.Sort((a, b) => a.Terminal.Value.CompareTo(b.Terminal.Value));
        var plan = new TerminalNumberPlan(changes.ToValueList(), ValueList<TerminalIssue>.Empty);
        return plan with { Issues = Check(Snapshot.Index(plan.ApplyTo(all.Values))).ToValueList() };
    }

    public static IReadOnlyList<TerminalIssue> Check(IEnumerable<Entity> entities) => Check(Snapshot.Index(entities)).AsReadOnly();

    /// <summary>Bornes d'un bornier dans l'ordre déterministe (Order, emplacement schéma du premier niveau dessiné, non dessinées, Id).</summary>
    public static IReadOnlyList<Terminal> Ordered(IEnumerable<Entity> entities, EntityId stripId)
    {
        var all = Snapshot.Index(entities);
        return Ordered(all, all.Values.OfType<Terminal>().Where(t => t.StripId == stripId)).AsReadOnly();
    }

    /// <summary>
    /// Incrémente un nom : suffixe numérique (largeur conservée), sinon suffixe de lettres ASCII (base 26 bijective, casse
    /// du dernier caractère), sinon nom + (by + 1). Nom blanc ≡ « 1 ». <c>Increment(n, 0)</c> = n (Trim).
    /// </summary>
    public static string Increment(string? name, int by)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(by);
        var s = string.IsNullOrWhiteSpace(name) ? "1" : name.Trim();
        if (by == 0) return s;
        int i = s.Length;
        while (i > 0 && char.IsAsciiDigit(s[i - 1])) i--;
        if (i < s.Length)
        {
            var digits = s[i..];
            var v = BigInteger.Parse(digits, CultureInfo.InvariantCulture) + by;
            return s[..i] + v.ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
        }
        i = s.Length;
        while (i > 0 && char.IsAsciiLetter(s[i - 1])) i--;
        if (i < s.Length)
        {
            var letters = s[i..];
            bool lower = char.IsAsciiLetterLower(letters[^1]);
            BigInteger v = 0;
            foreach (var ch in letters) v = (v * 26) + (char.ToUpperInvariant(ch) - 'A' + 1);
            v += by;
            var sb = new List<char>();
            while (v > 0) { v--; sb.Add((char)((lower ? 'a' : 'A') + (int)(v % 26))); v /= 26; }
            sb.Reverse();
            return s[..i] + new string(sb.ToArray());
        }
        return s + (by + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Nom du niveau <paramref name="level"/> (1-based) : nom explicite, sinon incrément du niveau précédent (niveau 1 : « 1 »).</summary>
    public static string LevelName(Terminal t, int level)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (level < 1 || level > t.Levels.Count) throw new ArgumentOutOfRangeException(nameof(level));
        string name = "";
        for (int i = 0; i < level; i++)
        {
            var explicitName = t.Levels[i]?.Name?.Trim() ?? "";
            name = explicitName.Length > 0 ? explicitName : i == 0 ? "1" : Increment(name, 1);
        }
        return name;
    }

    /// <summary>« X1:5 », ou « X1:5.2 » pour une borne à plusieurs niveaux ; repère ou numéro blanc : « ? ».</summary>
    public static string Designation(TerminalStrip? strip, Terminal t, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(t);
        var tag = strip?.Tag?.Trim() is { Length: > 0 } s ? s : "?";
        var num = t.Number?.Trim() is { Length: > 0 } n ? n : "?";
        return t.Levels.Count > 1 ? $"{tag}:{num}.{LevelName(t, level)}" : $"{tag}:{num}";
    }

    internal static bool Locked(Terminal t) => t.NumberLocked && t.Number.Trim().Length > 0;

    /// <summary>Borniers présents (ordre : repère ordinal, Id) avec leurs bornes ordonnées.</summary>
    internal static List<(TerminalStrip Strip, List<Terminal> Terminals)> Strips(Dictionary<EntityId, Entity> all)
    {
        var byStrip = all.Values.OfType<Terminal>().GroupBy(t => t.StripId).ToDictionary(g => g.Key, g => g.ToList());
        return all.Values.OfType<TerminalStrip>()
            .OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value)
            .Select(s => (s, Ordered(all, byStrip.GetValueOrDefault(s.Id) ?? new List<Terminal>())))
            .ToList();
    }

    internal static List<Terminal> Ordered(Dictionary<EntityId, Entity> all, IEnumerable<Terminal> terminals)
    {
        var keyed = terminals.Select(t => (T: t, A: Anchor(all, t))).ToList();
        keyed.Sort((x, y) =>
        {
            int c = x.T.Order.CompareTo(y.T.Order);
            if (c != 0) return c;
            if (x.A is null != y.A is null) return x.A is null ? 1 : -1;
            if (x.A is { } a && y.A is { } b)
            {
                c = a.L.CompareTo(b.L);
                if (c == 0) c = a.Y.CompareTo(b.Y);
                if (c == 0) c = a.X.CompareTo(b.X);
                if (c == 0) c = a.S.CompareTo(b.S);
                if (c != 0) return c;
            }
            return x.T.Id.Value.CompareTo(y.T.Id.Value);
        });
        return keyed.Select(k => k.T).ToList();
    }

    private static (GridLocation L, double Y, double X, Guid S)? Anchor(Dictionary<EntityId, Entity> all, Terminal t)
    {
        foreach (var l in t.Levels)
        {
            if (l?.Symbol is not { } link || all.GetValueOrDefault(link.Symbol) is not SymbolInstance s) continue;
            var loc = FolioGrid.Locate(all.GetValueOrDefault(s.FolioId) as Folio, s.FolioId, s.Position);
            return (loc, s.Position.Y, s.Position.X, s.Id.Value);
        }
        return null;
    }

    internal static List<TerminalIssue> Check(Dictionary<EntityId, Entity> all)
    {
        var issues = new List<TerminalIssue>();
        foreach (var t in all.Values.OfType<Terminal>())
            if (all.GetValueOrDefault(t.StripId) is not TerminalStrip) issues.Add(new(TerminalIssueKind.MissingStrip, t.Id, t.StripId.ToString()));
        foreach (var g in all.Values.OfType<TerminalStrip>().Where(s => s.Tag.Trim().Length > 0).GroupBy(s => s.Tag.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var s in g) issues.Add(new(TerminalIssueKind.DuplicateStripTag, s.Id, g.Key));
        foreach (var (strip, terms) in Strips(all))
        {
            foreach (var t in terms.Where(t => t.Number.Trim().Length == 0)) issues.Add(new(TerminalIssueKind.Unnumbered, t.Id, Designation(strip, t)));
            foreach (var g in terms.Where(t => t.Number.Trim().Length > 0).GroupBy(t => t.Number.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
                foreach (var t in g) issues.Add(new(TerminalIssueKind.DuplicateNumber, t.Id, Designation(strip, t)));
            foreach (var t in terms.Where(t => t.Levels.Count > 1))
            {
                var names = Enumerable.Range(1, t.Levels.Count).Select(lv => LevelName(t, lv)).ToList();
                foreach (var g in names.Select((n, i) => (n, Level: i + 1)).GroupBy(x => x.n, StringComparer.Ordinal).Where(g => g.Count() > 1))
                    issues.Add(new(TerminalIssueKind.DuplicateLevelName, t.Id, Designation(strip, t, g.First().Level)));
            }
            CheckBridges(strip, terms, issues);
            CheckJumpers(strip, terms, issues);
        }
        Sort(issues);
        return issues;
    }

    /// <summary>Membres des ponts d'un bornier : label → (position dans l'ordre, borne, niveau 1-based, emplacement), ADR-0023 § 1.</summary>
    internal static Dictionary<string, List<(int Pos, Terminal T, int Level, string Slot)>> Bridges(IReadOnlyList<Terminal> ordered)
    {
        var d = new Dictionary<string, List<(int, Terminal, int, string)>>(StringComparer.Ordinal);
        for (int i = 0; i < ordered.Count; i++)
            for (int l = 0; l < ordered[i].Levels.Count; l++)
                if (ordered[i].Levels[l] is { } level)
                    foreach (var (slot, label) in level.Bridges())
                    {
                        if (!d.TryGetValue(label, out var list)) d[label] = list = new();
                        list.Add((i, ordered[i], l + 1, slot));
                    }
        return d;
    }

    /// <summary>Étendues des ponts valides (≥ 2 bornes, un niveau, un emplacement) : label, niveau, emplacement, positions min et max.</summary>
    internal static List<(string Label, int Level, string Slot, int Min, int Max)> BridgeSpans(IReadOnlyList<Terminal> ordered)
    {
        var spans = new List<(string, int, string, int, int)>();
        foreach (var (label, ms) in Bridges(ordered))
            if (ms.Select(m => m.T.Id).Distinct().Count() >= 2 && ms.Select(m => (m.Level, m.Slot)).Distinct().Count() == 1)
                spans.Add((label, ms[0].Level, ms[0].Slot, ms.Min(m => m.Pos), ms.Max(m => m.Pos)));
        return spans;
    }

    /// <summary>Membres des cavaliers d'un bornier : label → (position dans l'ordre, borne, niveau 1-based).</summary>
    internal static Dictionary<string, List<(int Pos, Terminal T, int Level)>> Jumpers(List<Terminal> ordered)
    {
        var d = new Dictionary<string, List<(int, Terminal, int)>>(StringComparer.Ordinal);
        for (int i = 0; i < ordered.Count; i++)
            for (int l = 0; l < ordered[i].Levels.Count; l++)
                if (ordered[i].Levels[l]?.Jumper?.Trim() is { Length: > 0 } label)
                {
                    if (!d.TryGetValue(label, out var list)) d[label] = list = new();
                    list.Add((i, ordered[i], l + 1));
                }
        return d;
    }

    private static void CheckJumpers(TerminalStrip strip, List<Terminal> terms, List<TerminalIssue> issues)
    {
        var tag = strip.Tag.Trim();
        foreach (var (label, ms) in Jumpers(terms))
        {
            var subject = ms.Select(m => m.T.Id).MinBy(id => id.Value);
            if (ms.Count < 2) issues.Add(new(TerminalIssueKind.InvalidJumper, subject, $"{tag} « {label} » : un seul niveau"));
            else if (ms.Select(m => m.T.Kind == TerminalKind.Protective).Distinct().Count() > 1)
                issues.Add(new(TerminalIssueKind.InvalidJumper, subject, $"{tag} « {label} » : PE et non PE"));
        }
    }

    private static void CheckBridges(TerminalStrip strip, List<Terminal> terms, List<TerminalIssue> issues)
    {
        var tag = strip.Tag.Trim();
        var spans = new List<(string Label, int Level, string Slot, int Min, int Max, EntityId Subject)>();
        foreach (var (label, ms) in Bridges(terms))
        {
            var subject = ms.Select(m => m.T.Id).MinBy(id => id.Value);
            void Bad(string why) => issues.Add(new(TerminalIssueKind.InvalidBridge, subject, $"{tag} « {label} » : {why}"));
            if (ms.Select(m => m.T.Id).Distinct().Count() < 2) { Bad("une seule borne"); continue; }
            if (ms.Select(m => m.Level).Distinct().Count() > 1) { Bad("niveaux différents"); continue; }
            if (ms.Select(m => m.Slot).Distinct().Count() > 1) { Bad("emplacements différents"); continue; }
            if (ms.Select(m => m.T.Kind == TerminalKind.Protective).Distinct().Count() > 1) Bad("PE et non PE");
            if (ms.FirstOrDefault(m => !m.T.HasSlot(m.Slot)) is { T: { } over }) Bad($"emplacement {BridgeSlots.Describe(ms[0].Slot)} absent de la borne {over.Number.Trim()}");
            spans.Add((label, ms[0].Level, ms[0].Slot, ms.Min(m => m.Pos), ms.Max(m => m.Pos), subject));
        }
        // ponytail: O(ponts²) par bornier (quelques dizaines de ponts au plus) ; chevauchement = même niveau ET même emplacement (ADR-0023)
        for (int i = 0; i < spans.Count; i++)
            for (int j = 0; j < spans.Count; j++)
                if (i != j && spans[i].Level == spans[j].Level && spans[i].Slot == spans[j].Slot && spans[i].Min <= spans[j].Max && spans[j].Min <= spans[i].Max)
                    issues.Add(new(TerminalIssueKind.InvalidBridge, spans[i].Subject, $"{tag} « {spans[i].Label} » : chevauche « {spans[j].Label} »"));
    }

    internal static void Sort(List<TerminalIssue> issues) => issues.Sort((a, b) =>
    {
        int c = a.Kind.CompareTo(b.Kind);
        if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
        return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
    });
}
