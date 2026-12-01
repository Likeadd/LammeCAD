using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Cables;

/// <summary>
/// Codes couleur des âmes (IEC 60757) et séquences par défaut (HD 308 S2).
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class CoreColors
{
    public const string Source = "IEC 60757:1983 (codes couleur) ; IEC 60445:2021 § 6.2 (vert-jaune réservé au conducteur de protection) ; CENELEC HD 308 S2:2001 (identification des âmes)";

    public const string Protective = "GNYE";

    // À VALIDER par un électricien/BE avant usage réel
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["BK"] = "noir", ["BN"] = "brun", ["RD"] = "rouge", ["OG"] = "orange", ["YE"] = "jaune", ["GN"] = "vert", ["BU"] = "bleu",
        ["VT"] = "violet", ["GY"] = "gris", ["WH"] = "blanc", ["PK"] = "rose", ["GD"] = "or", ["TQ"] = "turquoise", ["SR"] = "argent",
    }.AsReadOnly();

    /// <summary>Code normalisé (majuscules, sans séparateur), « » pour une couleur blanche, nul si invalide.</summary>
    public static string? Normalize(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return "";
        var c = new string(color.Where(ch => ch is not (' ' or '/' or '-' or '_' or '+')).ToArray()).ToUpperInvariant();
        if (c.Length == 2 && Names.ContainsKey(c)) return c;
        if (c.Length == 4 && Names.ContainsKey(c[..2]) && Names.ContainsKey(c[2..]) && c[..2] != c[2..]) return c;
        return null;
    }

    /// <summary>Forme canonique pour comparer deux couleurs : « YEGN » ≡ « GNYE ».</summary>
    public static string Canonical(string normalized) => normalized == "YEGN" ? Protective : normalized;

    public static bool IsProtective(string? color) => Normalize(color) is "GNYE" or "YEGN";

    // À VALIDER par un électricien/BE avant usage réel (HD 308 S2:2001, tableaux 1 et 2)
    private static readonly Dictionary<int, string[]> WithPe = new()
    {
        [3] = new[] { "GNYE", "BU", "BN" }, [4] = new[] { "GNYE", "BN", "BK", "GY" }, [5] = new[] { "GNYE", "BU", "BN", "BK", "GY" },
    };

    private static readonly Dictionary<int, string[]> WithoutPe = new()
    {
        [2] = new[] { "BU", "BN" }, [3] = new[] { "BN", "BK", "GY" }, [4] = new[] { "BU", "BN", "BK", "GY" }, [5] = new[] { "BU", "BN", "BK", "GY", "BK" },
    };

    /// <summary>Couleurs par défaut des âmes 1…n ; hors table : BK (âmes numérotées), GNYE en tête si protection.</summary>
    public static IReadOnlyList<string> DefaultSequence(int cores, bool protective)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cores, 1);
        if ((protective ? WithPe : WithoutPe).TryGetValue(cores, out var seq)) return seq;
        return Enumerable.Range(0, cores).Select(i => protective && i == 0 ? Protective : "BK").ToArray();
    }
}

public enum CableIssueKind
{
    MissingCable,
    /// <summary>Âme sans fil ni extrémité.</summary>
    CoreUnassigned,
    /// <summary>≥ 2 âmes sur le même fil.</summary>
    CoreAssignedTwice,
    CoreIndexDuplicate,
    CoreIndexOutOfRange,
    MissingWire,
    SectionMismatch,
    /// <summary>Origine ou destination absente ou ne désignant ni bornier, ni composant, ni automate.</summary>
    CableWithoutEnds,
    InvalidColor,
    /// <summary>Âme vert-jaune hors potentiel PE.</summary>
    ProtectiveColorMisuse,
    /// <summary>Câble « G » sans âme vert-jaune, ou potentiel PE sur une âme non vert-jaune.</summary>
    ProtectiveCoreMissing,
    DuplicateCableTag,
    /// <summary>Moins d'âmes (indices 1…CoreCount distincts) que <see cref="Cable.CoreCount"/> : information.</summary>
    CoresMissing,
    /// <summary>Extrémité d'âme liée à une borne d'un bornier différent de l'origine/destination du câble (bornier) : avertissement.</summary>
    CoreEndStripMismatch,
    /// <summary>Couleur du fil différente de celle de l'âme affectée (codes IEC 60757 normalisés ; à valider) : avertissement.</summary>
    WireColorMismatch,
}

public sealed record CableIssue(CableIssueKind Kind, EntityId Subject, string Detail);

/// <summary>Contrôles des câbles et âmes (spec phase 5 § Contrôle des câbles). Fonction pure.</summary>
public static partial class CableCheck
{
    private const double Eps = 1e-9;

    public static IReadOnlyList<CableIssue> Run(IEnumerable<Entity> entities, PotentialResult potentials)
    {
        ArgumentNullException.ThrowIfNull(potentials);
        var all = Snapshot.Index(entities);
        var issues = new List<CableIssue>();
        var cables = all.Values.OfType<Cable>().ToList();
        var cores = all.Values.OfType<CableCore>().ToList();
        foreach (var g in cables.Where(c => c.Tag.Trim().Length > 0).GroupBy(c => c.Tag.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var c in g) issues.Add(new(CableIssueKind.DuplicateCableTag, c.Id, g.Key));
        var byCable = cores.GroupBy(k => k.CableId).ToDictionary(g => g.Key, g => g.ToList());
        var byWire = cores.Where(k => k.Wire != null).GroupBy(k => k.Wire!.Value).ToDictionary(g => g.Key, g => g.Count());

        foreach (var c in cables)
        {
            var mine = byCable.GetValueOrDefault(c.Id) ?? new List<CableCore>();
            bool End(EntityId? id) => id is { } x && all.GetValueOrDefault(x) is TerminalStrip or Component or PlcDevice;
            if (!End(c.From)) issues.Add(new(CableIssueKind.CableWithoutEnds, c.Id, $"{c.Tag} : origine"));
            if (!End(c.To)) issues.Add(new(CableIssueKind.CableWithoutEnds, c.Id, $"{c.Tag} : destination"));
            if (c.HasProtectiveCore && !mine.Any(k => CoreColors.IsProtective(k.Color)))
                issues.Add(new(CableIssueKind.ProtectiveCoreMissing, c.Id, $"{c.Tag} : aucune âme vert-jaune"));
            foreach (var g in mine.GroupBy(k => k.Index).Where(g => g.Count() > 1))
                foreach (var k in g) issues.Add(new(CableIssueKind.CoreIndexDuplicate, k.Id, $"{c.Tag}.{k.Index}"));
            foreach (var k in mine.Where(k => k.Index > c.CoreCount))
                issues.Add(new(CableIssueKind.CoreIndexOutOfRange, k.Id, $"{c.Tag}.{k.Index} > {c.CoreCount}"));
            var present = mine.Select(k => k.Index).ToHashSet();
            var absent = Enumerable.Range(1, Math.Clamp(c.CoreCount, 0, 1000)).Where(i => !present.Contains(i)).ToList();
            if (absent.Count > 0)
                issues.Add(new(CableIssueKind.CoresMissing, c.Id,
                    $"{c.Tag} : âme{(absent.Count > 1 ? "s" : "")} {string.Join(", ", absent.Take(20))}{(absent.Count > 20 ? "…" : "")} absente{(absent.Count > 1 ? "s" : "")}"));
        }

        var stripOfSymbol = new Dictionary<EntityId, EntityId>();
        foreach (var t in all.Values.OfType<Terminal>().OrderBy(t => t.Id.Value))
            foreach (var lv in t.Levels)
                if (lv?.Symbol is { } sl) stripOfSymbol.TryAdd(sl.Symbol, t.StripId);

        foreach (var k in cores)
        {
            if (all.GetValueOrDefault(k.CableId) is not Cable c) { issues.Add(new(CableIssueKind.MissingCable, k.Id, k.CableId.ToString())); continue; }
            var name = $"{c.Tag}.{k.Index}";
            if (CoreColors.Normalize(k.Color) == null) issues.Add(new(CableIssueKind.InvalidColor, k.Id, $"{name} : {k.Color}"));
            if (k.Wire == null && k.From == null && k.To == null) issues.Add(new(CableIssueKind.CoreUnassigned, k.Id, name));
            if (k.CrossSection > 0 && c.CrossSection > 0 && Math.Abs(k.CrossSection - c.CrossSection) > Eps)
                issues.Add(new(CableIssueKind.SectionMismatch, k.Id, $"{name} : âme {Mm(k.CrossSection)} / câble {Mm(c.CrossSection)}"));
            foreach (var (end, cableEnd, label) in new[] { (k.From, c.From, "origine"), (k.To, c.To, "destination") })
                if (end != null && cableEnd is { } ce && all.GetValueOrDefault(ce) is TerminalStrip expected
                    && stripOfSymbol.TryGetValue(end.Symbol, out var actual) && actual != ce)
                    issues.Add(new(CableIssueKind.CoreEndStripMismatch, k.Id,
                        $"{name} : {label} {(all.GetValueOrDefault(actual) as TerminalStrip)?.Tag ?? actual.ToString()} / câble {expected.Tag}"));
            if (k.Wire is not { } wid) continue;
            if (all.GetValueOrDefault(wid) is not Wire w) { issues.Add(new(CableIssueKind.MissingWire, k.Id, $"{name} : {wid}")); continue; }
            if (!string.IsNullOrWhiteSpace(w.Color) && !string.IsNullOrWhiteSpace(k.Color)
                && CoreColors.Normalize(w.Color) is { } wc && CoreColors.Normalize(k.Color) is { } kc
                && !string.Equals(CoreColors.Canonical(wc), CoreColors.Canonical(kc), StringComparison.Ordinal))
                issues.Add(new(CableIssueKind.WireColorMismatch, k.Id, $"{name} : fil {w.Color} / âme {k.Color}"));
            if (byWire[wid] > 1) issues.Add(new(CableIssueKind.CoreAssignedTwice, k.Id, $"{name} : fil {w.Number ?? wid.ToString()}"));
            double eff = EffectiveSection(c, k);
            if (WireSection(w.WireType) is { } ws && eff > 0 && Math.Abs(ws - eff) > Eps)
                issues.Add(new(CableIssueKind.SectionMismatch, k.Id, $"{name} : fil {Mm(ws)} / âme {Mm(eff)}"));
            bool pe = potentials.OfWire(wid)?.Names.Contains(PotentialEngine.EarthName) == true;
            bool gnye = CoreColors.IsProtective(k.Color);
            if (gnye && !pe) issues.Add(new(CableIssueKind.ProtectiveColorMisuse, k.Id, $"{name} : vert-jaune hors PE"));
            if (!gnye && pe) issues.Add(new(CableIssueKind.ProtectiveCoreMissing, k.Id, $"{name} : PE sur âme {k.Color}"));
        }
        issues.Sort((a, b) =>
        {
            int x = a.Kind.CompareTo(b.Kind);
            if (x == 0) x = a.Subject.Value.CompareTo(b.Subject.Value);
            return x != 0 ? x : string.CompareOrdinal(a.Detail, b.Detail);
        });
        return issues.AsReadOnly();
    }

    /// <summary>Section de l'âme si explicite, sinon celle du câble (mm²).</summary>
    public static double EffectiveSection(Cable cable, CableCore core) => core.CrossSection > 0 ? core.CrossSection : cable.CrossSection;

    /// <summary>Désignation usuelle : « 4G2,5 » (avec vert-jaune), « 3x1,5 » ; section nulle omise.</summary>
    public static string Designation(Cable c) =>
        $"{c.CoreCount}{(c.HasProtectiveCore ? "G" : "x")}{(c.CrossSection > 0 ? Mm(c.CrossSection) : "")}";

    /// <summary>Section lue dans un type de fil (« 1,5 mm² », « H07V-K 2.5mm2 ») ; nulle si absente.</summary>
    public static double? WireSection(string? wireType)
    {
        if (string.IsNullOrEmpty(wireType)) return null;
        var m = SectionRx().Match(wireType);
        return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    internal static string Mm(double v) => v.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');

    // nombre entier (pas de chiffre ni de séparateur décimal juste avant, pas de chiffre juste après) : « 1.5555 » ou « 12345 » rejetés
    [GeneratedRegex(@"(?<![\d.,])(\d{1,4}(?:[.,]\d{1,3})?)(?![\d.,]?\d)\s*mm(?:²|2)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex SectionRx();
}
