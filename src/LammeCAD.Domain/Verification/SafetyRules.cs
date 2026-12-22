using System.Globalization;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Simulation;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Wiring;

namespace LammeCAD.Domain.Verification;

/// <summary>
/// « Vérification et conformité », niveau 1 : contrôles logiques du schéma avant fabrication (bobine court-circuitée ou sans retour,
/// charge raccordée directement à la source, section de fil faible devant le calibre de la protection, masse sans PE, classe de fil
/// du PE). Lit les potentiels fournis, ne recalcule rien. Vérification logique : ne remplace ni un électricien ni la NF C 15-100 / IEC 60204-1.
/// Les contacts sans bobine, les contacts en surnombre, les courts-circuits entre potentiels nommés et les conflits de tension sont déjà
/// relevés par les règles <c>tag.*</c> et <c>potential.*</c>.
/// </summary>
internal static class SafetyRules
{
    public const string Module = "safety";

    public const string CoilShorted = "CoilShorted", CoilOpen = "CoilOpen", LoadUnprotected = "LoadUnprotected",
        SectionBelowProtection = "SectionBelowProtection", EarthPinUnconnected = "EarthPinUnconnected", PeClassMismatch = "PeClassMismatch";

    /// <summary>Attributs lus pour le calibre d'une protection (« 16 », « 16A », « 16 A »), sur l'équipement puis sur le symbole.</summary>
    public static readonly string[] RatingKeys = { "rating", "calibre", "in" };

    /// <summary>
    /// Section minimale (mm², cuivre) par calibre de protection (A), valeurs usuelles d'installation.
    /// Source : pratique courante d'après NF C 15-100 (correspondance simplifiée calibre / section, conducteurs cuivre isolés PVC, pose usuelle).
    /// À VALIDER par un électricien/BE avant usage réel : le choix réel dépend du mode de pose, de la température, du groupement et de la chute de tension.
    /// </summary>
    public static readonly IReadOnlyList<(double MaxRating, double MinSection)> SectionTable = new[]
    {
        (2.0, 0.5), (6.0, 0.75), (10.0, 1.0), (16.0, 1.5), (20.0, 2.5), (25.0, 4.0), (32.0, 6.0), (40.0, 10.0), (50.0, 10.0),
        (63.0, 16.0), (80.0, 25.0), (100.0, 35.0), (125.0, 50.0), (160.0, 70.0), (200.0, 95.0), (250.0, 120.0),
    };

    public const string TableSource = "Correspondance usuelle calibre / section, cuivre PVC (pratique NF C 15-100, simplifiée)";

    private static readonly (string Kind, Severity Severity, string Title)[] Kinds =
    {
        (CoilShorted, Severity.Error, "Bobine court-circuitée (ses deux bornes au même potentiel)"),
        (CoilOpen, Severity.Warning, "Bobine sans retour (une borne non raccordée)"),
        (LoadUnprotected, Severity.Warning, "Charge raccordée directement à la source, sans organe de protection ni de commande"),
        (SectionBelowProtection, Severity.Warning, "Section de fil faible pour le calibre de la protection"),
        (EarthPinUnconnected, Severity.Error, "Borne de masse sans conducteur de protection (PE)"),
        (PeClassMismatch, Severity.Warning, "Classe de fil incohérente avec le PE"),
    };

    public static IReadOnlyDictionary<string, string> Titles { get; } =
        Kinds.ToDictionary(k => BuiltInAdapters.RuleId(Module, k.Kind), k => k.Title, StringComparer.Ordinal);

    public static IReadOnlyList<RuleGroup> Groups { get; } = new[]
    {
        new RuleGroup("safety", Kinds.Select(k => BuiltInAdapters.Spec(Module, k.Kind, k.Severity, needsPotentials: true)).ToList(), Run),
    };

    public static string Disclaimer =>
        "Vérification logique du schéma : elle ne remplace ni la vérification par un électricien qualifié ni l'application de la NF C 15-100 ou de l'IEC 60204-1.";

    private sealed record PinOf(SymbolInstance Symbol, SymbolDefinition Def, ConnectionPoint Point);

    private static IEnumerable<Finding> Run(VerificationContext ctx, ISet<string> active)
    {
        var pot = ctx.Potentials!;
        var symbols = ctx.Report.All.Values.OfType<SymbolInstance>().Where(s => !ctx.Report.GeneratedIds.Contains(s.Id)).OrderBy(s => s.Id.Value).ToList();
        var defs = new Dictionary<EntityId, SymbolDefinition>();
        foreach (var s in symbols) if (ctx.Symbols.Find(s.SymbolKey) is { } d) defs[s.Id] = d;
        bool On(string kind) => active.Contains(BuiltInAdapters.RuleId(Module, kind));
        Finding Make(string kind, EntityId subject, string detail, IEnumerable<EntityId>? related = null, Severity? sev = null) =>
            BuiltInAdapters.Make(ctx, Module, kind, subject, detail, related, null, sev ?? Kinds.First(k => k.Kind == kind).Severity);

        // autres membres que le symbole lui-même : une broche « seule » n'est raccordée à rien
        bool Connected(SymbolInstance s, string pin) => pot.OfPin(s.Id, pin) is { } p && p.Members.Any(m => m.Entity != s.Id);
        string Name(SymbolInstance s) => s.Tag.Trim().Length > 0 ? s.Tag.Trim() : ctx.Describe(s.Id);

        // sorties de protection : un potentiel nommé alimenté par l'une d'elles est déjà protégé
        var protectedOutputs = new HashSet<NodeRef>();
        foreach (var s in symbols)
            if (defs.TryGetValue(s.Id, out var d) && d.Role == SymbolRole.Protection)
                foreach (var pole in ControlSimulator.Poles(d)) protectedOutputs.Add(new NodeRef(s.Id, pole.Out));

        foreach (var s in symbols)
        {
            if (!defs.TryGetValue(s.Id, out var def)) continue;
            var pins = def.ConnectionPoints.Select(c => c.Id).ToList();
            switch (def.Role)
            {
                case SymbolRole.Coil when pins.Count >= 2:
                {
                    var ps = pins.Select(p => pot.OfPin(s.Id, p)?.Id).ToList();
                    if (On(CoilShorted) && ps[0] is { } first && ps.Skip(1).All(x => x == first) && Connected(s, pins[0]))
                        yield return Make(CoilShorted, s.Id, Name(s));
                    else if (On(CoilOpen))
                    {
                        int wired = pins.Count(p => Connected(s, p));
                        if (wired > 0 && wired < pins.Count) yield return Make(CoilOpen, s.Id, Name(s) + " : " + string.Join(", ", pins.Where(p => !Connected(s, p))));
                    }
                    break;
                }
                case SymbolRole.Load or SymbolRole.Motor when On(LoadUnprotected):
                {
                    // la charge partage un potentiel avec une borne de source, ou un potentiel nommé comme une source (renvoi L1, +24 V…) sans
                    // sortie de protection : rien (protection, contacteur, interrupteur) entre les deux
                    var sources = new SortedSet<string>(StringComparer.Ordinal);
                    var related = new List<EntityId>();
                    foreach (var p in pins)
                        if (pot.OfPin(s.Id, p) is { } potential)
                        {
                            if (!potential.Members.Any(protectedOutputs.Contains))
                                foreach (var name in potential.Names.Append(potential.Number ?? "").Where(ControlSimulator.IsSupplyName)) sources.Add(name.Trim());
                            foreach (var m in potential.Members.Where(m => !m.IsWire && m.Entity != s.Id))
                                if (defs.TryGetValue(m.Entity, out var od) && od.Role == SymbolRole.Source && ctx.Report.All.GetValueOrDefault(m.Entity) is SymbolInstance src)
                                {
                                    sources.Add(Name(src));
                                    related.Add(src.Id);
                                }
                        }
                    if (sources.Count > 0) yield return Make(LoadUnprotected, s.Id, Name(s) + " ← " + string.Join(", ", sources), related);
                    break;
                }
                case SymbolRole.Protection when On(SectionBelowProtection) && Rating(ctx, s) is { } rating:
                {
                    double min = MinSection(rating);
                    var seen = new HashSet<EntityId>();
                    foreach (var p in pins)
                        if (pot.OfPin(s.Id, p) is { } potential)
                            foreach (var m in potential.Members.Where(m => m.IsWire && seen.Add(m.Entity)))
                                if (ctx.Report.All.GetValueOrDefault(m.Entity) is Wire w && CableCheck.WireSection(w.WireType) is { } sec && sec + 1e-9 < min)
                                    yield return Make(SectionBelowProtection, w.Id,
                                        string.Format(CultureInfo.InvariantCulture, "{0} : {1} A, fil {2} mm² < {3} mm² ({4})", Name(s), N(rating), N(sec), N(min), TableSource), new[] { s.Id });
                    break;
                }
            }
            if (On(EarthPinUnconnected) && def.Role is not (SymbolRole.Earth or SymbolRole.Terminal or SymbolRole.Connector or SymbolRole.OffPageIn or SymbolRole.OffPageOut))
                foreach (var cp in def.ConnectionPoints.Where(c => c.Type == PinType.Earth))
                    if (!Connected(s, cp.Id)) yield return Make(EarthPinUnconnected, s.Id, Name(s) + " : " + (cp.Label.Length > 0 ? cp.Label : cp.Id));
        }

        if (On(PeClassMismatch))
        {
            var classes = WireClasses.Of(ctx.Info);
            foreach (var w in ctx.Report.All.Values.OfType<Wire>().Where(w => w.Class.Length > 0 && !ctx.Report.GeneratedIds.Contains(w.Id)).OrderBy(w => w.Id.Value))
            {
                if (WireClasses.Find(classes, w.Class) is not { } cls || pot.OfWire(w.Id) is not { } p) continue;
                bool isPe = p.Names.Contains(PotentialEngine.EarthName, StringComparer.Ordinal);
                bool peClass = cls.Kind == WireKind.ProtectiveEarth;
                if (isPe && !peClass) yield return Make(PeClassMismatch, w.Id, $"{ctx.Describe(w.Id)} : potentiel PE, classe « {cls.Name} »");
                else if (!isPe && peClass && p.Names.Count > 0)
                    yield return Make(PeClassMismatch, w.Id, $"{ctx.Describe(w.Id)} : classe PE sur le potentiel {string.Join(", ", p.Names)}", null, Severity.Error);
            }
        }
    }

    /// <summary>Calibre (A) lu sur l'équipement puis le symbole ; nul si absent ou illisible.</summary>
    internal static double? Rating(VerificationContext ctx, SymbolInstance s)
    {
        var component = s.ComponentId is { } cid ? ctx.Report.All.GetValueOrDefault(cid) as Component : null;
        foreach (var attrs in new[] { component?.Attributes, s.Attributes })
            foreach (var key in RatingKeys)
                if (attrs is { } a && a.TryGetValue(key, out var v) && ParseRating(v) is { } r) return r;
        return null;
    }

    /// <summary>« 16 », « 16A », « 16 A », « 2,5 » → valeur en ampères ; nul si illisible ou non positif.</summary>
    public static double? ParseRating(string? text)
    {
        var t = (text ?? "").Trim().TrimEnd('A', 'a').Trim().Replace(',', '.');
        return double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v > 0 && double.IsFinite(v) ? v : null;
    }

    /// <summary>Section minimale du tableau pour un calibre ; au-delà du tableau, la dernière ligne.</summary>
    public static double MinSection(double rating) =>
        SectionTable.FirstOrDefault(r => rating <= r.MaxRating + 1e-9) is { MinSection: > 0 } row ? row.MinSection : SectionTable[^1].MinSection;

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
