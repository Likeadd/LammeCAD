using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Articles;

/// <summary>Critère de choix d'un matériel. Le libellé affiché est la clé <c>equip.facet.&lt;nom en minuscules&gt;</c>.</summary>
public enum EquipmentFacet
{
    Manufacturer, Poles, Rating, Range, Curve, Sensitivity, RcdType, BreakingCapacity, Channels, CoilVoltage, Contacts, MotorPower, Voltage,
    InputVoltage, OutputVoltage, OutputCurrent, Phases, Kind, Conductors, PoleCount, Levels, SectionMax, Pitch, Connection, Color, Length,
    Width, Height, Depth, Material, Cover, Ip, Series,
}

/// <summary>Catégorie de matériel : identifiant (libellé <c>equip.cat.&lt;id&gt;</c>), groupe (<c>equip.group.&lt;id&gt;</c>) et critères proposés, dans l'ordre.</summary>
public sealed record EquipmentCategory(string Id, string Group, IReadOnlyList<EquipmentFacet> Facets);

/// <summary>Catégorie et nombre de pôles suggérés par l'élément sélectionné du schéma.</summary>
public sealed record EquipmentHint(string CategoryId, string? Poles = null);

/// <summary>
/// Classement du matériel en catégories (disjoncteur, relais, variateur, goulotte, câble…) et lecture de ses critères de choix. La catégorie vient
/// de la famille de l'article, sinon du début de sa désignation ; un article inclassable va dans « autre ». Une caractéristique illisible est
/// absente : elle n'est jamais devinée.
/// </summary>
public static partial class EquipmentCategories
{
    public const string Other = "other";
    private const EquipmentFacet Man = EquipmentFacet.Manufacturer;

    public static IReadOnlyList<EquipmentCategory> All { get; } = new EquipmentCategory[]
    {
        new("breaker", "protection", [EquipmentFacet.Poles, EquipmentFacet.Rating, EquipmentFacet.Curve, EquipmentFacet.BreakingCapacity, Man]),
        new("motorbreaker", "protection", [EquipmentFacet.Range, EquipmentFacet.Poles, EquipmentFacet.MotorPower, Man]),
        new("rcbo", "protection", [EquipmentFacet.Poles, EquipmentFacet.Rating, EquipmentFacet.Curve, EquipmentFacet.Sensitivity, EquipmentFacet.RcdType, EquipmentFacet.BreakingCapacity, Man]),
        new("rccb", "protection", [EquipmentFacet.Poles, EquipmentFacet.Rating, EquipmentFacet.Sensitivity, EquipmentFacet.RcdType, Man]),
        new("electronicbreaker", "protection", [EquipmentFacet.Channels, EquipmentFacet.InputVoltage, EquipmentFacet.Range, EquipmentFacet.Rating, Man]),
        new("thermalrelay", "protection", [EquipmentFacet.Range, Man]),
        new("fuse", "protection", [EquipmentFacet.Poles, EquipmentFacet.Rating, EquipmentFacet.PoleCount, Man]),
        new("surge", "protection", [EquipmentFacet.Poles, EquipmentFacet.Voltage, Man]),
        new("switch", "protection", [EquipmentFacet.Poles, EquipmentFacet.Rating, Man]),
        new("contactor", "control", [EquipmentFacet.Rating, EquipmentFacet.Poles, EquipmentFacet.CoilVoltage, EquipmentFacet.Contacts, EquipmentFacet.MotorPower, Man]),
        new("auxcontact", "control", [EquipmentFacet.Contacts, Man]),
        new("relay", "control", [EquipmentFacet.CoilVoltage, EquipmentFacet.Contacts, EquipmentFacet.Rating, Man]),
        new("staticrelay", "control", [EquipmentFacet.CoilVoltage, EquipmentFacet.Rating, Man]),
        new("timerrelay", "control", [EquipmentFacet.CoilVoltage, EquipmentFacet.Contacts, EquipmentFacet.Rating, Man]),
        new("impulserelay", "control", [EquipmentFacet.CoilVoltage, EquipmentFacet.Contacts, EquipmentFacet.Rating, Man]),
        new("safetyrelay", "control", [EquipmentFacet.CoilVoltage, EquipmentFacet.Contacts, Man]),
        new("monitoring", "control", [Man, EquipmentFacet.Ip]),
        new("pushbutton", "control", [EquipmentFacet.Color, EquipmentFacet.Contacts, EquipmentFacet.Voltage, Man]),
        new("clock", "control", [Man, EquipmentFacet.Ip]),
        new("sensor", "control", [Man, EquipmentFacet.Ip]),
        new("drive", "power", [EquipmentFacet.MotorPower, EquipmentFacet.Voltage, Man]),
        new("psu", "power", [EquipmentFacet.OutputVoltage, EquipmentFacet.OutputCurrent, EquipmentFacet.Phases, EquipmentFacet.InputVoltage, EquipmentFacet.Series, Man]),
        new("transformer", "power", [EquipmentFacet.Voltage, Man]),
        new("plc", "automation", [Man, EquipmentFacet.InputVoltage]),
        new("network", "automation", [Man]),
        new("building", "automation", [Man, EquipmentFacet.Ip]),
        new("terminal", "wiring", [EquipmentFacet.Kind, EquipmentFacet.SectionMax, EquipmentFacet.Conductors, EquipmentFacet.Levels, EquipmentFacet.Connection, EquipmentFacet.Color, EquipmentFacet.PoleCount, Man]),
        new("terminalacc", "wiring", [EquipmentFacet.Color, Man]),
        new("connector", "wiring", [EquipmentFacet.PoleCount, EquipmentFacet.SectionMax, EquipmentFacet.Pitch, EquipmentFacet.Conductors, EquipmentFacet.Connection, EquipmentFacet.Color, Man]),
        new("busbar", "wiring", [EquipmentFacet.Rating, Man]),
        new("cable", "wiring", [EquipmentFacet.SectionMax, EquipmentFacet.PoleCount, EquipmentFacet.Length, EquipmentFacet.Color, Man]),
        new("duct", "wiring", [EquipmentFacet.Width, EquipmentFacet.Height, EquipmentFacet.Color, EquipmentFacet.Material, Man]),
        new("socket", "wiring", [EquipmentFacet.Rating, Man]),
        new("box", "enclosure", [EquipmentFacet.Width, EquipmentFacet.Height, EquipmentFacet.Depth, EquipmentFacet.Ip, EquipmentFacet.Material, EquipmentFacet.Cover, EquipmentFacet.Series, Man]),
        new("cabinet", "enclosure", [EquipmentFacet.Width, EquipmentFacet.Height, EquipmentFacet.Depth, EquipmentFacet.Ip, EquipmentFacet.Material, EquipmentFacet.Cover, EquipmentFacet.Series, Man]),
        new("boxacc", "enclosure", [EquipmentFacet.Series, EquipmentFacet.Material, EquipmentFacet.Ip, Man]),
        new("accessory", "other", [Man]),
        new(Other, "other", [Man]),
    };

    private static readonly Dictionary<string, EquipmentCategory> ById = All.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static EquipmentCategory? Find(string? id) => id == null ? null : ById.GetValueOrDefault(id);

    /// <summary>Mots-clés (texte plié) par ordre de priorité : le premier trouvé décide (« disjoncteur moteur » avant « disjoncteur »).</summary>
    private static readonly (string Id, Regex Rx)[] Rules = new (string, string)[]
    {
        ("terminalacc", @"^ACCESSOIRE.*BORNE|^PLAQUE D'EXTREMITE|PONTAGE"),
        ("boxacc", @"^ACCESSOIRE.*(COFFRET|ARMOIRE)|PRESSE-ETOUPE"),
        ("accessory", @"^(ACCESSOIRE|OPTION|LOGICIEL|DOCUMENTATION)"),
        ("motorbreaker", @"DISJONCTEUR.*MOTEUR|MOTOR (PROTECTION|CIRCUIT)|MOTORSCHUTZ"),
        ("rcbo", @"DISJONCTEUR.*DIFFERENTIEL|\bRCBO\b"),
        ("rccb", @"INTERRUPTEUR.*DIFFERENTIEL|\bRCCB\b|FEHLERSTROM"),
        ("electronicbreaker", @"DISJONCTEUR.*ELECTRONIQUE"),
        ("monitoring", @"CONTROLEUR|RELAIS DE MESURE|COURANT DIFFERENTIEL"),
        ("terminal", @"^BORNE"),
        ("fuse", @"FUSIBLE|COUPE-CIRCUIT|\bFUSE\b"),
        ("breaker", @"DISJONCTEUR|CIRCUIT BREAKER|LEITUNGSSCHUTZ"),
        ("thermalrelay", @"RELAIS (DE PROTECTION )?THERMIQUE|OVERLOAD RELAY"),
        ("surge", @"PARAFOUDRE|SURTENSION|SURGE"),
        ("switch", @"SECTIONNEUR|SWITCH DISCONNECTOR"),
        ("auxcontact", @"CONTACTS? AUXILIAIRE"),
        ("contactor", @"CONTACTEUR|\bCONTACTOR"),
        ("safetyrelay", @"SECURITE|SAFETY RELAY"),
        ("staticrelay", @"OPTOCOUPLEUR|RELAIS.*STATIQUE|SOLID STATE"),
        ("timerrelay", @"TEMPORIS|MINUTERIE|TIMER"),
        ("impulserelay", @"TELERUPTEUR"),
        ("relay", @"RELAIS|\bRELAY"),
        ("drive", @"VARIATEUR|DEMARREUR|\bDRIVE\b|FREQUENCY (INVERTER|CONVERTER)"),
        ("pushbutton", @"BOUTON|VOYANT|SELECTEUR|ARRET D'URGENCE|COMMUTATEUR MODULAIRE|COLONNE LUMINEUSE|BUZZER|COMMUTATEUR A CLE"),
        ("clock", @"HORLOGE|CREPUSCULAIRE"),
        ("sensor", @"CAPTEUR|DETECTEUR|FIN DE COURSE|CONTACT DE PORTE|FLOTTEUR|CELLULE"),
        ("psu", @"ALIMENTATION|CONVERTISSEUR DC|POWER SUPPLY|\bASC\b"),
        ("transformer", @"TRANSFORMATEUR|TRANSFORMER"),
        ("plc", @"AUTOMATE|\bPLC\b|MODULE (D')?(ENTREE|SORTIE)"),
        ("network", @"RESEAU|ETHERNET|ROUTEUR"),
        ("building", @"DOMOTIQUE"),
        ("duct", @"GOULOTTE|CHEMIN DE CABLE|CANIVEAU|WIRING DUCT|TRUNKING"),
        ("cable", @"\bCABLE|\bFIL\b|CONDUCTEUR(?! )|\bWIRE\b"),
        ("busbar", @"REPARTITEUR MODULAIRE|REPARTITEUR(?!.*CAPTEUR)|PEIGNE|JEU DE BARRES|BUSBAR"),
        ("connector", @"CONNECTEUR|CONNECTOR|REPARTITEUR.*CAPTEUR"),
        ("terminal", @"\bBORNE|BORNIER|TERMINAL BLOCK"),
        ("socket", @"PRISE"),
        ("cabinet", @"ARMOIRE|CELLULE"),
        ("box", @"COFFRET|BOITIER|ENCLOSURE"),
    }.Select(r => (r.Item1, new Regex(r.Item2, RegexOptions.CultureInvariant | RegexOptions.Compiled))).ToArray();

    /// <summary>Catégorie d'un article (famille, sinon début de la désignation) ; jamais nulle (« autre » à défaut).</summary>
    public static string Of(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return Match(CatalogText.Fold(a.Family)) ?? Match(CatalogText.Fold(a.Designation.Split(';')[0])) ?? Other;
    }

    private static string? Match(string folded)
    {
        if (folded.Length == 0) return null;
        foreach (var (id, rx) in Rules)
            if (rx.IsMatch(folded)) return id;
        return null;
    }

    // ---------- élément du schéma → catégorie ----------

    private static readonly (string Id, Regex Rx)[] SymbolRules = new (string, string)[]
    {
        ("motorbreaker", @"breaker_motor|mcp_3p|starter_combo"),
        ("rcbo", @"\.rcbo"),
        ("rccb", @"\.rcd\d|gfci"),
        ("thermalrelay", @"thermal_relay|overload"),
        ("switch", @"disconnector|disconnect_|source_changeover"),
        ("breaker", @"breaker"),
        ("fuse", @"\.fuse|term\.fuse"),
        ("surge", @"surge"),
        ("monitoring", @"insulation_monitor|residual_ct|coil_measuring"),
        ("safetyrelay", @"coil_safety|relay_safety|safety_relay|safety_2no|safety_no"),
        ("auxcontact", @"aux_block"),
        ("contactor", @"contactor|contact_power|power3p|coil_m$|starter_dol"),
        ("timerrelay", @"coil_delay|contact_\w*(delay|timed)|coil_timer|coil_tr$"),
        ("impulserelay", @"coil_impulse|contact_\w*impulse|coil_latching"),
        ("staticrelay", @"static"),
        ("sensor", @"\.sens?\.|limit|float|pressostat|thermostat|prox|photo|door_switch"),
        ("drive", @"vfd|soft_starter|servo_drive|plc_drive|electrovariator|inverter"),
        ("psu", @"smps|psu|dc_power_supply|dc_dc_converter|\.ups$"),
        ("transformer", @"transformer"),
        ("network", @"switch_ethernet|gateway|comm_ethernet"),
        ("plc", @"\.plc_|\.plc\."),
        ("clock", @"ctrl\.clock"),
        ("pushbutton", @"ctrl\.(pb|estop|sel|key|switch|rotary|lamp|led|beacon|horn|siren|buzzer|bell|reset|enable|foot|button)|signal\.lamp|\.pilot_|control\.pushbutton|ctl\.(pb|estop|sel|key)"),
        ("relay", @"\.relay\.|coil_relay|coil_cr|contact\.(no|nc)$|relay_ctrl"),
        ("cable", @"cable|shielded_conductor|twisted_pair|coax"),
        ("connector", @"\.plug|\.socket_\dp$|term\.(plug|socket|receptacle|m12)|connector"),
        ("socket", @"outlet|socket"),
        ("terminal", @"\.term\.|terminal"),
    }.Select(r => (r.Item1, new Regex(r.Item2, RegexOptions.CultureInvariant | RegexOptions.Compiled))).ToArray();

    /// <summary>Catégorie et pôles suggérés par un symbole (<c>iec.prot.breaker3p</c> → disjoncteur, 3P) ; nul si le symbole ne désigne aucun matériel du catalogue.</summary>
    public static EquipmentHint? ForSymbol(string? symbolKey)
    {
        if (string.IsNullOrEmpty(symbolKey)) return null;
        foreach (var (id, rx) in SymbolRules)
        {
            if (!rx.IsMatch(symbolKey)) continue;
            var m = SymbolPolesRx().Match(symbolKey);
            return new EquipmentHint(id, m.Success ? m.Groups[1].Value + "P" + (m.Groups[2].Value.Length > 0 ? "+N" : "") : null);
        }
        return null;
    }

    /// <summary>Catégorie suggérée pour toute entité pouvant porter une référence (symbole, borne, câble, automate, enveloppe).</summary>
    public static EquipmentHint? ForEntity(Entity? e) => e switch
    {
        SymbolInstance s => ForSymbol(s.SymbolKey),
        Terminal or TerminalStrip => new EquipmentHint("terminal"),
        Cable => new EquipmentHint("cable"),
        PlcDevice => new EquipmentHint("plc"),
        Enclosure => new EquipmentHint("cabinet"),
        _ => null,
    };

    // ---------- lecture des critères ----------

    /// <summary>Valeurs lisibles des critères d'un article, sous une forme normalisée commune à tous les fabricants (« 16 A », « 24 V DC », « 1 NO + 1 NC »).</summary>
    public static IReadOnlyDictionary<EquipmentFacet, string> Read(Article a, string categoryId)
    {
        ArgumentNullException.ThrowIfNull(a);
        var d = new Dictionary<EquipmentFacet, string>();
        if (ById.GetValueOrDefault(categoryId) is not { } cat) return d;
        foreach (var f in cat.Facets)
            if (Value(a, f, categoryId) is { Length: > 0 } v) d[f] = v;
        return d;
    }

    private static string? Value(Article a, EquipmentFacet f, string cat)
    {
        string? C(params string[] keys)
        {
            foreach (var k in keys)
                if (a.Characteristics.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v)) return v.Trim();
            return null;
        }
        bool modular = cat == "breaker";
        string text = a.Designation + " " + (modular ? C("Type") : null);
        return f switch
        {
            EquipmentFacet.Manufacturer => a.Manufacturer.Trim().ToUpperInvariant(),
            EquipmentFacet.Poles => BreakerSelector.NormalizePoles(C("Pôles")) ?? (modular ? BreakerSelector.PolesFromText(text) : null),
            EquipmentFacet.Rating => Amps(C("Calibre")) ?? Amps(C("Courant AC-3")) ?? Amps(C("In")) ?? (modular && BreakerSelector.RatingFromText(text) is { } r ? Number(r) + " A" : null),
            EquipmentFacet.Range => Range(C("Plage de réglage")) ?? (cat == "motorbreaker" ? Amps(C("In", "Calibre")) : null),
            EquipmentFacet.Curve => BreakerSelector.NormalizeCurve(C("Courbe")) ?? (modular ? BreakerSelector.CurveFromText(text) : null),
            EquipmentFacet.Sensitivity => C("Sensibilité"),
            EquipmentFacet.RcdType => C("Type") is { } t && RcdRx().IsMatch(t) ? t : null,
            EquipmentFacet.BreakingCapacity => Capacity(C("Pouvoir de coupure")),
            EquipmentFacet.Channels => C("Canaux"),
            EquipmentFacet.CoilVoltage => Volts(C("Tension bobine")),
            EquipmentFacet.Contacts => Contacts(C("Contacts", "Contacts auxiliaires")),
            EquipmentFacet.MotorPower => Power(C("Puissance moteur", "Puissance AC-3 400 V")),
            EquipmentFacet.Voltage => Volts(C("Tension", "Ue")),
            EquipmentFacet.InputVoltage => Volts(C("Tension d'entrée", "Alimentation")),
            EquipmentFacet.OutputVoltage => Volts(C("Tension de sortie")),
            EquipmentFacet.OutputCurrent => Amps(C("Courant de sortie")),
            EquipmentFacet.Phases => C("Phases"),
            EquipmentFacet.Kind => C("Type"),
            EquipmentFacet.Conductors => C("Conducteurs"),
            EquipmentFacet.PoleCount => C("Nombre de pôles"),
            EquipmentFacet.Levels => C("Étages"),
            EquipmentFacet.SectionMax => C("Section max", "Section nominale", "Section"),
            EquipmentFacet.Pitch => C("Pas"),
            EquipmentFacet.Connection => C("Raccordement"),
            EquipmentFacet.Color => C("Couleur")?.ToLowerInvariant(),
            EquipmentFacet.Length => C("Longueur"),
            EquipmentFacet.Width => C("Largeur") ?? Millimetres(a.Size?.Width),
            EquipmentFacet.Height => C("Hauteur") ?? Millimetres(a.Size?.Height),
            EquipmentFacet.Depth => C("Profondeur") ?? Millimetres(a.Size?.Depth),
            EquipmentFacet.Material => C("Matériau"),
            EquipmentFacet.Cover => C("Couvercle"),
            EquipmentFacet.Ip => C("IP"),
            EquipmentFacet.Series => C("Gamme"),
            _ => null,
        };
    }

    private static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture).Replace('.', ',');
    private static string? Millimetres(double? v) => v is > 0 ? Number(v.Value) + " mm" : null;
    private static string? Amps(string? s) => BreakerSelector.ParseAmps(s) is { } v ? Number(v) + " A" : null;

    /// <summary>« 0,16..0,25A » → « 0,16…0,25 A ».</summary>
    private static string? Range(string? s)
    {
        var m = RangeRx().Match(s ?? "");
        return m.Success ? $"{m.Groups[1].Value.Replace('.', ',')}…{m.Groups[2].Value.Replace('.', ',')} A" : null;
    }

    /// <summary>« 230Vca », « 230 V AC » → « 230 V AC » ; « 24VCC », « DC 24 V » → « 24 V DC » ; sinon le texte d'origine.</summary>
    private static string? Volts(string? s)
    {
        if (s == null) return null;
        var m = VoltsRx().Match(s);
        if (!m.Success) return s;
        var kind = (m.Groups[1].Value + m.Groups[3].Value).ToUpperInvariant() switch
        {
            "CA" or "AC" => " AC", "CC" or "DC" => " DC", "AC/DC" or "UC" => " AC/DC", _ => "",
        };
        return m.Groups[2].Value.Replace("...", "…").Replace('.', ',') + " V" + kind;
    }

    /// <summary>Première valeur en kA : « 6000A/50kA » → « 6 kA », « 4500 A/6 kA » → « 4,5 kA ».</summary>
    private static string? Capacity(string? s)
    {
        var m = CapacityRx().Match(s ?? "");
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return Number(m.Groups[2].Value.Length > 0 ? v : v / 1000) + " kA";
    }

    private static string? Power(string? s)
    {
        var m = PowerRx().Match(s ?? "");
        return m.Success ? m.Groups[1].Value.Replace('.', ',') + " kW" : null;
    }

    /// <summary>« 1F+1O », « 1 NO + 1 NF » → « 1 NO + 1 NC » ; texte d'origine si un terme n'est pas reconnu.</summary>
    private static string? Contacts(string? s)
    {
        if (s == null) return null;
        var parts = new List<string>();
        foreach (var t in s.Split('+'))
        {
            var m = ContactRx().Match(t.Trim().ToUpperInvariant());
            if (!m.Success) return s;
            parts.Add($"{(m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "1")} {m.Groups[2].Value switch { "NO" or "F" => "NO", "NC" or "NF" or "O" => "NC", _ => "CO" }}");
        }
        return string.Join(" + ", parts.OrderBy(p => p.EndsWith("NO", StringComparison.Ordinal) ? 0 : p.EndsWith("NC", StringComparison.Ordinal) ? 1 : 2));
    }

    [GeneratedRegex(@"(?:breaker|rcbo|rcd|disconnector|fuse|fuse_switch|fuse_holder|surge_arrester|disconnect_|breaker_|breaker_motor|contactor_|contact_power_|power)([1-4])p(n?)$", RegexOptions.CultureInvariant)]
    private static partial Regex SymbolPolesRx();
    [GeneratedRegex(@"^(AC|A|B\+?|F)$", RegexOptions.CultureInvariant)]
    private static partial Regex RcdRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(?:\.{2,3}|…|-)\s*(\d+(?:[.,]\d+)?)\s*A$", RegexOptions.CultureInvariant)]
    private static partial Regex RangeRx();
    [GeneratedRegex(@"^(AC/DC|AC|DC)?\s*(\d+(?:[.,]\d+)?(?:(?:\.{3}|…|/)\d+)?)\s*V\s*(AC/DC|AC|DC|CA|CC|UC)?(?:\s*(?:TRI|MONO))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex VoltsRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(k?)A", RegexOptions.CultureInvariant)]
    private static partial Regex CapacityRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*kW$", RegexOptions.CultureInvariant)]
    private static partial Regex PowerRx();
    [GeneratedRegex(@"^(\d*)\s*(NO|NC|NF|F|O|CO)$", RegexOptions.CultureInvariant)]
    private static partial Regex ContactRx();
}
