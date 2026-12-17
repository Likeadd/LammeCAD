namespace LammeCAD.Domain.Entities;

/// <summary>
/// Lien faible d'un objet logique vers sa représentation dessinée (ADR-0006 § 2-3). <see cref="Pin"/> vide = toutes les broches ;
/// broche d'un <c>InternalLink</c> = les broches de ce lien ; sinon la broche seule.
/// </summary>
public sealed record SymbolLink(EntityId Symbol, string Pin = "");

public enum TerminalStripKind { TerminalBlock, Connector }

/// <summary>
/// Genre des contacts d'un connecteur : mâle, femelle, ou non précisé. Convention de désignation publique « mâle/femelle » des contacts,
/// sans référence à un connecteur du commerce (source : usage courant, ADR-0017). // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public enum ConnectorGender { None, Male, Female }

/// <summary>Bornier ou connecteur (repère « X1 », « -X2 »).</summary>
public sealed record TerminalStrip : Entity
{
    /// <summary>Repère complet (comme <see cref="Component.Tag"/>).</summary>
    public string Tag { get; init; } = "";
    public TerminalStripKind Kind { get; init; }
    /// <summary>Localisation (ex. « +CAB1 »).</summary>
    public string Location { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Premier numéro de la numérotation automatique, incrémenté (« 1 », « 01 », « A »).</summary>
    public string FirstNumber { get; init; } = "1";
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
    /// <summary>Genre des contacts (connecteur seulement ; <see cref="ConnectorGender.None"/> pour un bornier).</summary>
    public ConnectorGender Gender { get; init; }
    /// <summary>Connecteur apparié (association : la cible peut être absente, anomalie signalée par le contrôle, ADR-0017).</summary>
    public EntityId? MateId { get; init; }
    /// <summary>Nom du premier étage des bornes à plusieurs niveaux (« 1 », « A », « a »…), ADR-0023 § 4 ; vide = « 1 ».</summary>
    public string FirstLevel { get; init; } = "";
    /// <summary>Enchaînement des noms d'étages (ADR-0023 § 4).</summary>
    public LevelOrder LevelOrder { get; init; }
}

/// <summary>Enchaînement des noms d'étages d'un bornier (ADR-0023 § 4).</summary>
public enum LevelOrder
{
    /// <summary>Chaque borne recommence au premier nom (A B C, A B C).</summary>
    PerTerminal,
    /// <summary>La suite continue de borne en borne (A B C D, E F G H).</summary>
    AcrossTerminals,
    /// <summary>Tous les premiers étages se suivent, puis les deuxièmes, etc.</summary>
    ByLevel,
}

/// <summary>Côté d'un emplacement de pont : gauche (arrivée) ou droit (départ).</summary>
public enum BridgeSide { Left, Right }

/// <summary>Emplacements de pont d'un niveau de borne (ADR-0023 § 1) : <c>L1</c>…<c>L4</c>, <c>R1</c>…<c>R4</c> ; <c>L1</c> = <see cref="TerminalLevel.Bridge"/>.</summary>
public static class BridgeSlots
{
    public const int MaxRank = 4;
    public const string Default = "L1";

    /// <summary>Tous les emplacements, dans l'ordre de recherche d'un emplacement libre (L1, R1, L2, R2…).</summary>
    public static IReadOnlyList<string> All { get; } = Enumerable.Range(1, MaxRank).SelectMany(r => new[] { $"L{r}", $"R{r}" }).ToArray();

    public static string Key(BridgeSide side, int rank) =>
        rank is < 1 or > MaxRank ? throw new ArgumentOutOfRangeException(nameof(rank)) : (side == BridgeSide.Left ? "L" : "R") + rank.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool TryParse(string? key, out BridgeSide side, out int rank)
    {
        side = BridgeSide.Left; rank = 0;
        if (key is not { Length: 2 } || key[0] is not ('L' or 'R') || key[1] is < '1' or > '4') return false;
        side = key[0] == 'L' ? BridgeSide.Left : BridgeSide.Right;
        rank = key[1] - '0';
        return true;
    }

    /// <summary>Libellé lisible : « gauche 1 », « droite 3 ».</summary>
    public static string Describe(string key) => TryParse(key, out var side, out var rank) ? $"{(side == BridgeSide.Left ? "gauche" : "droite")} {rank}" : key;
}

public enum TerminalKind { Feedthrough, Protective, Neutral, Fuse, Disconnect, Diode, Sensor, Other }

/// <summary>Niveau (étage) d'une borne. <see cref="Name"/> vide = nom incrémenté depuis le niveau précédent.</summary>
public sealed record TerminalLevel
{
    public string Name { get; init; } = "";
    /// <summary>Label de pont : les niveaux de même label, même indice et même bornier sont pontés.</summary>
    public string Bridge { get; init; } = "";
    /// <summary>
    /// Label de cavalier (liaison filaire documentée entre niveaux quelconques du même bornier, ADR-0017) ; un niveau porte un seul label.
    /// Comme le pont, il ne joint pas les potentiels.
    /// </summary>
    public string Jumper { get; init; } = "";
    public SymbolLink? Symbol { get; init; }
    /// <summary>Ponts des emplacements autres que <c>L1</c> (clé d'emplacement → label), ADR-0023 § 1.</summary>
    public ValueMap ExtraBridges { get; init; } = ValueMap.Empty;

    /// <summary>Label du pont de l'emplacement (vide si aucun).</summary>
    public string BridgeAt(string slot) =>
        slot == BridgeSlots.Default ? (Bridge ?? "").Trim() : ExtraBridges.TryGetValue(slot, out var v) ? (v ?? "").Trim() : "";

    /// <summary>Niveau avec le pont de l'emplacement remplacé (label vide = retiré).</summary>
    public TerminalLevel WithBridge(string slot, string label)
    {
        if (!BridgeSlots.TryParse(slot, out _, out _)) throw new ArgumentException($"emplacement de pont inconnu : {slot}", nameof(slot));
        label = label?.Trim() ?? "";
        if (slot == BridgeSlots.Default) return this with { Bridge = label };
        return this with { ExtraBridges = label.Length == 0 ? ExtraBridges.Without(slot) : ExtraBridges.With(slot, label) };
    }

    /// <summary>Ponts du niveau (emplacement, label non blanc), dans l'ordre de <see cref="BridgeSlots.All"/>.</summary>
    public IEnumerable<(string Slot, string Label)> Bridges()
    {
        foreach (var slot in BridgeSlots.All)
            if (BridgeAt(slot) is { Length: > 0 } label) yield return (slot, label);
    }
}

/// <summary>Borne physique d'un bornier (1 à 16 niveaux).</summary>
public sealed record Terminal : Entity
{
    public required EntityId StripId { get; init; }
    public string Number { get; init; } = "";
    public bool NumberLocked { get; init; }
    /// <summary>Position imposée dans le bornier (croissante) ; à égalité, ordre du schéma.</summary>
    public int Order { get; init; }
    public TerminalKind Kind { get; init; }
    public ValueList<TerminalLevel> Levels { get; init; } = ValueList.Of(new TerminalLevel());
    /// <summary>Borne de réserve : numérotée, ne doit pas être raccordée.</summary>
    public bool Reserved { get; init; }
    public string? ArticleRef { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
    /// <summary>Rangs de pont disponibles à gauche et à droite (1 à <see cref="BridgeSlots.MaxRank"/>), ADR-0023 § 2.</summary>
    public int BridgeRanksLeft { get; init; } = 1;
    public int BridgeRanksRight { get; init; } = 1;
    /// <summary>Fils au plus par côté de borne (0 = sans limite, au plus 50), ADR-0023 § 8.</summary>
    public int MaxWiresPerSide { get; init; }

    public const int MaxWiresLimit = 50;

    /// <summary>Vrai si l'emplacement existe sur cette borne (rang ≤ capacité du côté).</summary>
    public bool HasSlot(string slot) =>
        BridgeSlots.TryParse(slot, out var side, out var rank) && rank <= (side == BridgeSide.Left ? BridgeRanksLeft : BridgeRanksRight);
}

/// <summary>Câble. <see cref="CrossSection"/> en mm², <see cref="Length"/> en m. <see cref="From"/>/<see cref="To"/> : bornier, composant ou automate.</summary>
public sealed record Cable : Entity
{
    public string Tag { get; init; } = "";
    /// <summary>Référence article.</summary>
    public string Reference { get; init; } = "";
    /// <summary>Type de câble (ex. « H07RN-F »).</summary>
    public string Type { get; init; } = "";
    public int CoreCount { get; init; } = 1;
    public double CrossSection { get; init; } = 1.5;
    /// <summary>Âme vert-jaune de protection (notation « G ») ; sinon « x ».</summary>
    public bool HasProtectiveCore { get; init; }
    public double Length { get; init; }
    public EntityId? From { get; init; }
    public EntityId? To { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
}

/// <summary>Âme d'un câble. <see cref="CrossSection"/> 0 = section du câble.</summary>
public sealed record CableCore : Entity
{
    public required EntityId CableId { get; init; }
    /// <summary>Numéro d'âme (1-based).</summary>
    public int Index { get; init; } = 1;
    /// <summary>Code couleur IEC 60757 (« BK », « GNYE ») ; vide si âme numérotée.</summary>
    public string Color { get; init; } = "";
    public string Marking { get; init; } = "";
    public double CrossSection { get; init; }
    public EntityId? Wire { get; init; }
    public SymbolLink? From { get; init; }
    public SymbolLink? To { get; init; }
}

public enum IoType { DI, DO, AI, AO }

/// <summary>Bloc de voies d'une carte d'E/S.</summary>
public sealed record IoBlock(IoType Type, int Count);

/// <summary>
/// Format d'adresse d'E/S : gabarits par type (<c>{B}</c> octet, <c>{b}</c> bit, <c>{N}</c> index linéaire), bits par octet,
/// octets par voie analogique. Notations publiques (IEC 61131-3 § 2.4.1.1 et usages courants), aucune donnée de constructeur.
/// </summary>
public sealed record PlcAddressFormat(
    string DigitalInput = "%IX{B}.{b}", string DigitalOutput = "%QX{B}.{b}",
    string AnalogInput = "%IW{B}", string AnalogOutput = "%QW{B}",
    int BitsPerByte = 8, int AnalogBytes = 2)
{
    public static readonly PlcAddressFormat Iec61131 = new();
    public static readonly PlcAddressFormat Simple = new("I{B}.{b}", "Q{B}.{b}", "IW{B}", "QW{B}");
    /// <summary>Adresse par position physique (rack, carte, voie) ; le préfixe littéral est le numéro de station.</summary>
    public static readonly PlcAddressFormat Position = ByPosition("1");

    /// <summary>Adressage « station : rack : carte : voie », identique pour les quatre types de voie.</summary>
    public static PlcAddressFormat ByPosition(string station)
    {
        var p = station + " : {R} : {M} : {C}";
        return new(p, p, p, p);
    }

    /// <summary>Vrai si l'adresse décrit la position de la voie (<c>{M}</c> carte et <c>{C}</c> voie, <c>{R}</c> rack facultatif) et non une zone d'octets.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPositional => Enum.GetValues<IoType>().All(t => Pattern(t) is { } p && p.Contains("{M}", StringComparison.Ordinal) && p.Contains("{C}", StringComparison.Ordinal));

    public static readonly PlcAddressFormat German = new("E{B}.{b}", "A{B}.{b}", "EW{B}", "AW{B}");

    public string Pattern(IoType t) => t switch
    {
        IoType.DI => DigitalInput,
        IoType.DO => DigitalOutput,
        IoType.AI => AnalogInput,
        IoType.AO => AnalogOutput,
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    public static bool IsDigital(IoType t) => t is IoType.DI or IoType.DO;
    public static bool IsInput(IoType t) => t is IoType.DI or IoType.AI;

    /// <summary>Message d'erreur, ou nul si le format est valide (règles : spec phase 5 § Format de fichier).</summary>
    public string? Error()
    {
        if (BitsPerByte is < 1 or > 64) return $"bits par octet hors [1, 64] : {BitsPerByte}";
        if (AnalogBytes is < 1 or > 64) return $"octets par voie analogique hors [1, 64] : {AnalogBytes}";
        var all = new[] { DigitalInput, DigitalOutput, AnalogInput, AnalogOutput };
        foreach (var t in Enum.GetValues<IoType>())
        {
            var p = Pattern(t);
            if (p == null || p.Length is < 1 or > 64) return $"gabarit {t} vide ou trop long";
            var rest = p.Replace("{B}", "", StringComparison.Ordinal).Replace("{b}", "", StringComparison.Ordinal).Replace("{N}", "", StringComparison.Ordinal);
            bool positional = IsPositional;
            if (positional) rest = rest.Replace("{R}", "", StringComparison.Ordinal).Replace("{M}", "", StringComparison.Ordinal).Replace("{C}", "", StringComparison.Ordinal);
            if (positional && (p.Contains("{B}") || p.Contains("{b}") || p.Contains("{N}"))) return $"gabarit {t} : {{R}}, {{M}}, {{C}} ne se mélangent pas avec {{B}}, {{b}}, {{N}} ({p})";
            if (rest.Contains('{') || rest.Contains('}')) return $"gabarit {t} : seuls {{B}}, {{b}}, {{N}}, ou {{R}}, {{M}} et {{C}} ensemble, sont admis ({p})";
            bool ok = positional || (IsDigital(t) ? p.Contains("{N}") || (p.Contains("{B}") && p.Contains("{b}")) : p.Contains("{B}") || p.Contains("{N}"));
            if (!ok) return $"gabarit {t} incomplet : {p}";
            if (p.Trim().Length != p.Length || p.Any(char.IsControl)) return $"gabarit {t} : espace en tête/fin ou caractère de contrôle";
            var parts = Split(p);
            for (int i = 2; i + 1 < parts.Count; i += 2)
                if (!parts[i].Any(ch => !char.IsAsciiDigit(ch)))
                    return $"gabarit {t} : deux champs numériques sans séparateur non numérique ({p})";
        }
        // la position (carte, voie) suffit à distinguer deux voies : les quatre gabarits peuvent être identiques
        if (IsPositional) return null;
        if (all.Distinct(StringComparer.Ordinal).Count() != all.Length) return "les quatre gabarits doivent être distincts";
        // préfixes littéraux : distincts, et aucun n'est le début d'un autre suivi d'un chiffre (« I{N} » / « I1{N} »)
        var prefixes = all.Select(p => Split(p)[0]).ToArray();
        for (int i = 0; i < prefixes.Length; i++)
            for (int j = 0; j < prefixes.Length; j++)
                if (i != j && prefixes[j].StartsWith(prefixes[i], StringComparison.Ordinal)
                    && (prefixes[j].Length == prefixes[i].Length || char.IsAsciiDigit(prefixes[j][prefixes[i].Length])))
                    return $"préfixes littéraux ambigus : « {prefixes[i]} » / « {prefixes[j]} »";
        return null;
    }

    /// <summary>Découpe un gabarit : littéraux aux indices pairs, champs aux indices impairs (« %IX{B}.{b} » → %IX, {B}, ., {b}, « »).</summary>
    private static List<string> Split(string p)
    {
        var parts = new List<string>();
        int last = 0;
        for (int i = 0; i + 3 <= p.Length; i++)
        {
            if (p[i] != '{' || p[i + 2] != '}' || p[i + 1] is not ('B' or 'b' or 'N' or 'R' or 'M' or 'C')) continue;
            parts.Add(p[last..i]);
            parts.Add(p.Substring(i, 3));
            last = i + 3;
            i += 2;
        }
        parts.Add(p[last..]);
        return parts;
    }
}

/// <summary>Automate (unité centrale). Les cartes (<see cref="IoModule"/>) y sont rattachées.</summary>
public sealed record PlcDevice : Entity
{
    public string Tag { get; init; } = "";
    public string Family { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public PlcAddressFormat Addressing { get; init; } = PlcAddressFormat.Iec61131;
    /// <summary>Premier octet de la zone d'entrée / de sortie.</summary>
    public int InputStart { get; init; }
    public int OutputStart { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
}

/// <summary>Carte d'E/S. <see cref="Blocks"/> vide = capacité déduite des voies. Débuts imposés : nul = automatique.</summary>
public sealed record IoModule : Entity
{
    public required EntityId PlcId { get; init; }
    public int Rack { get; init; }
    public int Slot { get; init; }
    public string Tag { get; init; } = "";
    public string TemplateKey { get; init; } = "";
    public string Designation { get; init; } = "";
    public ValueList<IoBlock> Blocks { get; init; }
    public int? InputStart { get; init; }
    public int? OutputStart { get; init; }
    /// <summary>Référence commerciale de la carte (configurateur d'automate). Absente d'un fichier ancien, non écrite quand nulle (octets inchangés).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ArticleRef { get; init; }
}

/// <summary>Voie d'E/S. <see cref="Channel"/> est numéroté par type sur la carte (DI 0…15).</summary>
public sealed record IoPoint : Entity
{
    public required EntityId ModuleId { get; init; }
    public IoType Type { get; init; }
    public int Channel { get; init; }
    public string Address { get; init; } = "";
    public bool AddressLocked { get; init; }
    public string Signal { get; init; } = "";
    public string Comment { get; init; } = "";
    public SymbolLink? Symbol { get; init; }
}
