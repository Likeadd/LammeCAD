using System.Globalization;
using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Table des diamètres extérieurs de conducteur par section (mm² → mm), lue de <c>assets/wires/conductor-outer-diameters.json</c> (ressource
/// embarquée) avec son champ <see cref="Source"/>. Valeurs indicatives, jamais présentées comme conformes à une norme.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public sealed class ConductorDiameterTable
{
    private readonly (double Section, double Diameter)[] _entries;

    private ConductorDiameterTable(string source, string validation, (double, double)[] entries)
    {
        Source = source;
        Validation = validation;
        _entries = entries;
    }

    /// <summary>Origine des valeurs (champ <c>source</c> du fichier).</summary>
    public string Source { get; }

    /// <summary>Réserve de validation (champ <c>validation</c> du fichier).</summary>
    public string Validation { get; }

    public IReadOnlyList<(double Section, double Diameter)> Entries => _entries;

    private static ConductorDiameterTable? _default;

    /// <summary>Table embarquée dans l'assembly (lue une fois).</summary>
    public static ConductorDiameterTable Default => _default ??= LoadEmbedded();

    private static ConductorDiameterTable LoadEmbedded()
    {
        using var stream = typeof(ConductorDiameterTable).Assembly.GetManifestResourceStream("LammeCAD.Domain.conductor-outer-diameters.json")
            ?? throw new InvalidOperationException("table des diamètres de conducteur absente de l'assembly");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Lit une table (JSON <c>lammecad-conductor-diameters/1</c>) ; champ <c>source</c> absent, entrée invalide ou section en double → <see cref="FormatException"/>.</summary>
    public static ConductorDiameterTable Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("table des diamètres : objet attendu");
            if (!root.TryGetProperty("format", out var f) || f.GetString() != "lammecad-conductor-diameters/1") throw new FormatException("table des diamètres : format inconnu");
            var source = root.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()!.Trim() : "";
            if (source.Length == 0) throw new FormatException("table des diamètres : champ « source » obligatoire");
            var validation = root.TryGetProperty("validation", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            if (!root.TryGetProperty("entries", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new FormatException("table des diamètres : « entries » attendu");
            var list = new List<(double, double)>();
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("section", out var sec) || !e.TryGetProperty("outerDiameter", out var dia)
                    || sec.ValueKind != JsonValueKind.Number || dia.ValueKind != JsonValueKind.Number)
                    throw new FormatException("table des diamètres : entrée illisible");
                double section = sec.GetDouble(), diameter = dia.GetDouble();
                if (!double.IsFinite(section) || section <= 0 || !double.IsFinite(diameter) || diameter <= 0 || diameter > 100)
                    throw new FormatException($"table des diamètres : valeur hors bornes ({section} mm², {diameter} mm)");
                list.Add((section, diameter));
            }
            if (list.Count == 0) throw new FormatException("table des diamètres : aucune entrée");
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            for (int i = 1; i < list.Count; i++)
                if (list[i].Item1 == list[i - 1].Item1) throw new FormatException($"table des diamètres : section {list[i].Item1} en double");
            return new ConductorDiameterTable(source, validation, list.ToArray());
        }
        catch (JsonException ex)
        {
            throw new FormatException("table des diamètres illisible : " + ex.Message, ex);
        }
    }

    /// <summary>
    /// Diamètre extérieur (mm) de la section tabulée égale à <paramref name="section"/>, sinon de la section tabulée immédiatement supérieure
    /// (choix prudent) ; nul si la section est nulle, négative, non finie ou supérieure à la dernière entrée (jamais d'extrapolation).
    /// </summary>
    public double? OuterDiameter(double section)
    {
        if (!double.IsFinite(section) || section <= 0) return null;
        foreach (var (s, d) in _entries)
            if (s >= section - 1e-9) return d;
        return null;
    }
}

/// <summary>Rattachement par identifiant de liaison (« @ ») d'une goulotte dont la liaison n'existe plus.</summary>
public sealed record DuctOrphan(EntityId Duct, EntityId Enclosure, string Key);

/// <summary>
/// Réglages projet du taux de remplissage des goulottes (<see cref="ProjectInfo.Settings"/>) : seuil en % (<see cref="MaxKey"/>) et section
/// supposée d'un fil dont la section n'est pas connue (<see cref="SectionKey"/>, mm²). Défauts : 70 % et 1,5 mm², valeurs usuelles
/// sans source normative. // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public sealed record DuctFillSettings(double MaxPercent = DuctFillSettings.DefaultMaxPercent, double DefaultSection = DuctFillSettings.DefaultWireSection)
{
    public const string MaxKey = "duct.fill.max", SectionKey = "duct.fill.section";
    public const double DefaultMaxPercent = 70, DefaultWireSection = 1.5;

    /// <summary>Réglages lus ; absents = défauts ; illisibles ou hors bornes (seuil ]0, 100], section ]0, 1000]) → <see cref="FormatException"/>.</summary>
    public static DuctFillSettings FromSettings(ValueMap settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double max = Read(settings, MaxKey, DefaultMaxPercent, 100);
        double section = Read(settings, SectionKey, DefaultWireSection, 1000);
        return new DuctFillSettings(max, section);
    }

    private static double Read(ValueMap settings, string key, double fallback, double upper)
    {
        if (!settings.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return fallback;
        return TryParse(raw, upper, out var v) ? v : throw new FormatException($"{key} : valeur invalide « {raw} » (attendu : nombre de 0 exclu à {upper})");
    }

    /// <summary>Nombre fini dans ]0, <paramref name="upper"/>] (virgule ou point décimal).</summary>
    public static bool TryParse(string? raw, double upper, out double value)
    {
        value = 0;
        if (raw == null || raw.Length > 32) return false;
        return double.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value > 0 && value <= upper;
    }
}

/// <summary>
/// Remplissage d'une goulotte. <see cref="Wires"/> : fils traversants ; <see cref="AssumedSection"/> : parmi eux, fils dont la section
/// n'est pas connue (section supposée des réglages) ; <see cref="Area"/> : Σ π·d²/4 (mm²) ; <see cref="Capacity"/> : hauteur × profondeur de la goulotte (mm²,
/// parois ignorées) ; <see cref="Ratio"/> : Area / Capacity (0 à n, 1 = 100 %).
/// </summary>
public sealed record DuctFillRow(EntityId Duct, EntityId Enclosure, LayoutFace Face, int Sheet, int Wires, int AssumedSection, double Area, double Capacity, double Ratio, bool Exceeded);

/// <summary>
/// Résultat (jamais stocké) du calcul de remplissage des goulottes. <see cref="Unrouted"/> : fils sans goulotte traversée ;
/// <see cref="UnknownDiameter"/> : fils ignorés faute de diamètre (section hors table) ; <see cref="Source"/> : origine de la table de diamètres.
/// </summary>
public sealed record DuctFillReport(ValueList<DuctFillRow> Ducts, double MaxRatio, double DefaultSection, int Routed, int Unrouted, int UnknownDiameter, string Source,
    ValueList<DuctOrphan>? Orphans = null)
{
    public DuctFillRow? Of(EntityId duct) => Ducts.FirstOrDefault(d => d.Duct == duct);

    public const string Disclaimer = "Taux de remplissage indicatif : fils routés par un chemin orthogonal simple, diamètres de table non normative — à valider par un électricien/BE.";
}

/// <summary>
/// Taux de remplissage des goulottes. Rattachement des fils : pour chaque liaison entre deux éléments d'implantation de même armoire, même face
/// et même plaque/porte, chemin orthogonal en L entre les centres d'emprise (deux variantes : horizontal puis vertical, vertical puis horizontal ;
/// celle qui traverse le plus de goulottes est retenue, à égalité la première) ; toute goulotte dont l'emprise est coupée par le chemin porte le fil.
/// Section du fil : celle de la ligne de raccordement, sinon la section supposée des réglages. Diamètre : <see cref="ConductorDiameterTable"/>.
/// Fonction pure et déterministe. Hypothèses LammeCAD sans source normative. // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class DuctFill
{
    public const string Source = "Hypothèses LammeCAD (aucune source normative) : chemin orthogonal en L entre centres d'emprise, aire de goulotte = hauteur × profondeur, parois ignorées";

    public static DuctFillReport Compute(LayoutContext layout, ConnectionReport connections, DuctFillSettings settings, ConductorDiameterTable? table = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(settings);
        table ??= ConductorDiameterTable.Default;
        double maxRatio = settings.MaxPercent / 100;

        var index = DuctIndex.Build(layout);
        var area = new Dictionary<EntityId, (int Wires, int Assumed, double Area)>();
        foreach (var it in index.All) area[it.Id] = (0, 0, 0);

        var stripOfSymbol = new Dictionary<EntityId, EntityId>();
        foreach (var t in layout.Entities.Values.OfType<Terminal>().OrderBy(t => t.Id.Value))
            foreach (var lv in t.Levels)
                if (lv?.Symbol is { } link && layout.Entities.ContainsKey(t.StripId)) stripOfSymbol.TryAdd(link.Symbol, t.StripId);
        var placements = new Dictionary<EntityId, List<LayoutItem>>();
        foreach (var i in layout.Items)
            if (layout.Target(i) is { Valid: true, DeviceId: { } key })
            {
                if (!placements.TryGetValue(key, out var l)) placements[key] = l = new List<LayoutItem>();
                l.Add(i);
            }

        int routed = 0, unrouted = 0, unknown = 0;
        var knownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<(Potentials.NodeRef, Potentials.NodeRef)>();
        foreach (var r in connections.Strips.Concat(connections.Components).SelectMany(l => l.Rows))
        {
            if (r.Source is not { } a || r.Target is not { } b) continue;
            if (!done.Add(a.CompareTo(b) <= 0 ? (a, b) : (b, a))) continue;
            knownKeys.Add(DuctWires.KeyOf(r.WireNumber, a, b));
            var ia = End(a);
            var ib = End(b);
            if (ia == null || ib == null || ia.EnclosureId != ib.EnclosureId || ia.Face != ib.Face || ia.Sheet != ib.Sheet) continue;   // non localisable : ni rattaché ni compté
            bool assumed = !(r.Section > 0);
            var diameter = table.OuterDiameter(assumed ? settings.DefaultSection : r.Section);
            if (diameter is not { } dia) { unknown++; continue; }
            var ca = LayoutSizes.Footprint(ia, LayoutSizes.Resolve(ia, layout)).Center;
            var cb = LayoutSizes.Footprint(ib, LayoutSizes.Resolve(ib, layout)).Center;
            var hit = index.Route(ia, ca, cb, DuctWires.KeyOf(r.WireNumber, a, b), out _).Select(h => h.Item.Id).ToList();
            if (hit.Count == 0) { unrouted++; continue; }
            routed++;
            double wireArea = Math.PI * dia * dia / 4;
            foreach (var id in hit)
            {
                var cur = area[id];
                area[id] = (cur.Wires + 1, cur.Assumed + (assumed ? 1 : 0), cur.Area + wireArea);
            }
        }

        var rows = new List<DuctFillRow>();
        foreach (var it in index.All)
        {
            var size = LayoutSizes.Resolve(it, layout);
            double capacity = size.Height * size.Depth;
            var (wires, assumedCount, sum) = area[it.Id];
            double ratio = capacity > 0 ? sum / capacity : 0;
            rows.Add(new DuctFillRow(it.Id, it.EnclosureId, it.Face, it.Sheet, wires, assumedCount, sum, capacity, ratio, ratio > maxRatio + 1e-9));
        }
        rows.Sort((x, y) => x.Duct.Value.CompareTo(y.Duct.Value));
        // rattachements par identifiant de liaison (« @ ») qui ne correspondent plus à aucune liaison du projet : signalés (la clé change quand le fil reçoit un numéro)
        var orphans = new List<DuctOrphan>();
        foreach (var it in index.All)
            foreach (var n in DuctWires.Attached(it).Where(DuctWires.IsId).Where(n => !knownKeys.Contains(n)))
                orphans.Add(new DuctOrphan(it.Id, it.EnclosureId, n));
        orphans.Sort((x, y) => x.Duct.Value.CompareTo(y.Duct.Value) is var c and not 0 ? c : string.CompareOrdinal(x.Key, y.Key));
        return new DuctFillReport(rows.ToValueList(), maxRatio, settings.DefaultSection, routed, unrouted, unknown, table.Source, orphans.ToValueList());

        LayoutItem? End(Potentials.NodeRef n)
        {
            EntityId? key = stripOfSymbol.TryGetValue(n.Entity, out var s) ? s : layout.Report.Devices.DeviceOf(n.Entity)?.Id;
            if (key == null || !placements.TryGetValue(key.Value, out var items) || items.Count != 1) return null;
            return LayoutSizes.Resolve(items[0], layout).IsKnown ? items[0] : null;
        }
    }

    /// <summary>Goulottes coupées par le chemin retenu (la variante qui en traverse le plus ; à égalité horizontal puis vertical).</summary>
    internal static List<EntityId> Cross(Point2 a, Point2 b, List<(LayoutItem Item, Rect2 Rect)> ducts)
    {
        var viaX = new List<EntityId>();     // horizontal à Y de a, puis vertical à X de b
        var viaY = new List<EntityId>();     // vertical à X de a, puis horizontal à Y de b
        foreach (var (item, rect) in ducts.OrderBy(d => d.Item.Id.Value))
        {
            if (Hits(rect, a, new Point2(b.X, a.Y)) || Hits(rect, new Point2(b.X, a.Y), b)) viaX.Add(item.Id);
            if (Hits(rect, a, new Point2(a.X, b.Y)) || Hits(rect, new Point2(a.X, b.Y), b)) viaY.Add(item.Id);
        }
        return viaY.Count > viaX.Count ? viaY : viaX;
    }

    /// <summary>Vrai si le segment orthogonal [p, q] coupe (ou touche) le rectangle.</summary>
    private static bool Hits(Rect2 r, Point2 p, Point2 q)
    {
        const double eps = LayoutChecker.Eps;
        double x0 = Math.Min(p.X, q.X), x1 = Math.Max(p.X, q.X), y0 = Math.Min(p.Y, q.Y), y1 = Math.Max(p.Y, q.Y);
        return x1 >= r.X - eps && x0 <= r.Right + eps && y1 >= r.Y - eps && y0 <= r.Bottom + eps;
    }
}
