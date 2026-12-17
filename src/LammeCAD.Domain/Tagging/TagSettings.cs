using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Tagging;

/// <summary>Schéma de repérage des équipements.</summary>
public enum TagScheme
{
    /// <summary><c>{L}{N}</c> : K1, K2… par lettre sur tout le projet.</summary>
    Sequential,
    /// <summary><c>{L}{F}{N:2}</c> : K301, K302 sur le folio 3.</summary>
    PerFolio,
    /// <summary><c>{L}{F}{C:2}</c> : K305 (folio 3, colonne 5), puis K305.2.</summary>
    FolioColumn,
    /// <summary><c>=fonction+localisation-</c> + <c>{L}{N}</c>.</summary>
    Iec81346,
    /// <summary><c>{N}{L}</c> avec lettres traduites : 1CR, 2M.</summary>
    Ansi,
}

/// <summary>Réglages de repérage lus dans <see cref="ProjectInfo.Settings"/> (clés : spec phase 4).</summary>
public sealed record TagSettings
{
    public const string SchemeKey = "tag.scheme", TemplateKey = "tag.template", LetterPrefix = "tag.letter.",
        FunctionKey = "tag.function", LocationKey = "tag.location", FolioPrefix = "tag.folio.";

    /// <summary>
    /// Aspects IEC 81346 (V6) : ordre (<c>function,location</c> ou <c>location,function</c>). Les préfixes restent ceux de la norme (« = », « + »,
    /// « - ») : rapports, renvois, bornes et macros lisent les repères avec eux ; leurs clés ne sont acceptées qu'avec la valeur normalisée.
    /// </summary>
    public const string AspectOrderKey = "tag.aspect.order", FunctionSepKey = "tag.aspect.sep.function", LocationSepKey = "tag.aspect.sep.location",
        ProductSepKey = "tag.aspect.sep.product";

    /// <summary>Vrai : localisation avant fonction.</summary>
    public bool LocationFirst { get; init; }
    public string FunctionSeparator { get; init; } = "=";
    public string LocationSeparator { get; init; } = "+";
    public string ProductSeparator { get; init; } = "-";

    /// <summary>Préfixe d'aspects d'un repère : aspects non vides dans l'ordre réglé, puis préfixe produit.</summary>
    public string AspectPrefix(string function, string location)
    {
        string f = function.Length > 0 ? FunctionSeparator + function : "", l = location.Length > 0 ? LocationSeparator + location : "";
        return (LocationFirst ? l + f : f + l) + ProductSeparator;
    }

    /// <summary>
    /// Gabarit écrit dans un projet NEUF au schéma séquentiel (P20 / I1) : « -{L}{N} » (-Q1, -KM1, -X1), convention de désignation produit IEC 81346.
    /// Un projet existant sans clé <see cref="TemplateKey"/> garde le gabarit du schéma (« {L}{N} »).
    /// </summary>
    public const string NewProjectTemplate = "-{L}{N}";

    /// <summary>Champs de gabarit : lettre, folio, colonne, rangée, compteur.</summary>
    public static readonly IReadOnlyCollection<string> Fields = new[] { "L", "F", "C", "R", "N" };

    // Table d'usage NFPA 79 / JIC. À VALIDER par un électricien/BE avant usage réel.
    // source : usage courant des désignations NFPA 79 (annexe « device and component designations »), recréé.
    private static readonly Dictionary<string, string> AnsiLetters = new(StringComparer.Ordinal)
    {
        ["K"] = "CR", ["S"] = "PB", ["F"] = "FU", ["Q"] = "CB", ["M"] = "MTR", ["H"] = "LT", ["T"] = "T", ["B"] = "LS", ["Y"] = "SOL", ["X"] = "TB",
    };

    public TagScheme Scheme { get; init; } = TagScheme.Sequential;
    /// <summary>Gabarit remplaçant celui du schéma (en IEC 81346 : partie produit) ; nul = gabarit du schéma.</summary>
    public string? Template { get; init; }
    /// <summary>Réglages bruts (tables de lettres, aspects IEC 81346).</summary>
    public ValueMap Raw { get; init; } = ValueMap.Empty;

    /// <remarks>Le gabarit des projets neufs (<see cref="NewProjectTemplate"/>) ne vaut que pour le schéma séquentiel : un autre schéma choisi ensuite reprend son gabarit.</remarks>
    public string EffectiveTemplate => (Template == NewProjectTemplate && Scheme != TagScheme.Sequential ? null : Template) ?? Scheme switch
    {
        TagScheme.PerFolio => "{L}{F}{N:2}",
        TagScheme.FolioColumn => "{L}{F}{C:2}",
        TagScheme.Ansi => "{N}{L}",
        _ => "{L}{N}",
    };

    /// <summary><c>tag.letter.X</c>, sinon table ANSI (schéma Ansi), sinon la lettre.</summary>
    public string MapLetter(string letter) =>
        Raw.TryGetValue(LetterPrefix + letter, out var p) && p.Trim().Length > 0 ? p.Trim()
        : Scheme == TagScheme.Ansi && AnsiLetters.TryGetValue(letter, out var a) ? a
        : letter;

    /// <summary>Aspects IEC 81346 d'un folio, à défaut ceux du projet.</summary>
    public (string Function, string Location) FolioAspects(EntityId folio) =>
        (FolioGet(folio, "function") ?? Get(FunctionKey) ?? "", FolioGet(folio, "location") ?? Get(LocationKey) ?? "");

    /// <summary>Localisation saisie sur le folio lui-même (sans repli sur le projet), ou nul.</summary>
    public string? FolioLocation(EntityId folio) => FolioGet(folio, "location");

    private string? Get(string key) => Raw.TryGetValue(key, out var v) && v.Trim().Length > 0 ? v.Trim() : null;

    /// <summary><c>tag.folio.&lt;GUID&gt;.&lt;aspect&gt;</c> : clé canonique (format « N »), sinon tout format de GUID accepté par <see cref="Guid.TryParse(string?, out Guid)"/>.</summary>
    private string? FolioGet(EntityId folio, string aspect)
    {
        if (Get(FolioPrefix + folio + "." + aspect) is { } v) return v;
        var suffix = "." + aspect;
        // ponytail: balayage linéaire des réglages (quelques dizaines de clés) ; index si le nombre de clés explose
        foreach (var (k, raw) in Raw)
            if (k.StartsWith(FolioPrefix, StringComparison.Ordinal) && k.EndsWith(suffix, StringComparison.Ordinal)
                && Guid.TryParse(k.AsSpan(FolioPrefix.Length, k.Length - FolioPrefix.Length - suffix.Length), out var g)
                && g == folio.Value && raw.Trim().Length > 0)
                return raw.Trim();
        return null;
    }

    /// <summary>Lit les réglages ; <see cref="FormatException"/> (clé nommée) si le schéma ou le gabarit est invalide.</summary>
    public static TagSettings FromSettings(ValueMap settings)
    {
        var s = new TagSettings
        {
            Scheme = ParseEnum<TagScheme>(settings, SchemeKey),
            Template = settings.TryGetValue(TemplateKey, out var t) && t.Trim().Length > 0 ? t.Trim() : null,
            Raw = settings,
            LocationFirst = ParseOrder(settings),
            FunctionSeparator = Separator(settings, FunctionSepKey, "="),
            LocationSeparator = Separator(settings, LocationSepKey, "+"),
            ProductSeparator = Separator(settings, ProductSepKey, "-"),
        };
        if (new[] { s.FunctionSeparator, s.LocationSeparator, s.ProductSeparator }.Distinct(StringComparer.Ordinal).Count() < 3)
            throw new FormatException($"{FunctionSepKey} : les préfixes de fonction, de localisation et de produit doivent être différents");
        Validate(s.EffectiveTemplate, Fields, TemplateKey);
        return s;
    }

    private static bool ParseOrder(ValueMap settings)
    {
        if (!settings.TryGetValue(AspectOrderKey, out var v) || v.Trim().Length == 0) return false;
        var parts = v.Split(',', StringSplitOptions.TrimEntries).Select(p => p.ToLowerInvariant()).ToArray();
        return parts switch
        {
            ["function", "location"] => false,
            ["location", "function"] => true,
            _ => throw new FormatException($"{AspectOrderKey} : « function,location » ou « location,function » attendu"),
        };
    }

    /// <summary>Préfixe d'aspect : seule la valeur normalisée est acceptée (revue lot 3 M2 : les analyses de repères en dépendent).</summary>
    // À VALIDER par un électricien/BE avant usage réel : la norme IEC 81346-1 fixe « = », « + », « - ».
    private static string Separator(ValueMap settings, string key, string standard)
    {
        if (!settings.TryGetValue(key, out var v) || v.Trim().Length == 0 || v.Trim() == standard) return standard;
        throw new FormatException($"{key} : seul le préfixe normalisé IEC 81346 « {standard} » est accepté");
    }

    internal static TagTemplate Validate(string template, IReadOnlyCollection<string> fields, string key)
    {
        try { return TagTemplate.Parse(template, fields); }
        catch (FormatException e) { throw new FormatException($"{key} : {e.Message}", e); }
    }

    internal static T ParseEnum<T>(ValueMap settings, string key) where T : struct, Enum
    {
        if (!settings.TryGetValue(key, out var v) || v.Trim().Length == 0) return default;
        var name = v.Trim();
        if (char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit) && Enum.TryParse<T>(name, ignoreCase: true, out var r)) return r;
        throw new FormatException($"{key} : valeur inconnue « {v} » (permis : {string.Join(", ", Enum.GetNames<T>())})");
    }
}

/// <summary>Schéma de numérotation des fils.</summary>
public enum WireNumberScheme
{
    /// <summary><c>{N}</c> : 1, 2, 3…</summary>
    Sequential,
    /// <summary><c>{F}{C:2}</c> : 305 (folio 3, colonne 5), puis 305.2.</summary>
    FolioColumn,
    /// <summary><c>{S}</c> (nom du potentiel : L1, 24V…) si le potentiel est nommé, sinon <c>{N}</c>.</summary>
    Origin,
    /// <summary><c>{T}{N}</c> : préfixe du type de fil (tension), compteur par type.</summary>
    VoltageType,
}

/// <summary>Réglages de numérotation des fils lus dans <see cref="ProjectInfo.Settings"/>.</summary>
public sealed record WireNumberSettings
{
    public const string SchemeKey = "wire.scheme", TemplateKey = "wire.template", TypePrefixKey = "wire.typePrefix.";

    /// <summary>Champs : folio, colonne, rangée, compteur, préfixe de type, nom du potentiel d'origine.</summary>
    public static readonly IReadOnlyCollection<string> Fields = new[] { "F", "C", "R", "N", "T", "S" };

    public WireNumberScheme Scheme { get; init; } = WireNumberScheme.Sequential;
    /// <summary>Gabarit remplaçant celui du schéma (en Origin : celui des potentiels sans nom).</summary>
    public string? Template { get; init; }
    public ValueMap Raw { get; init; } = ValueMap.Empty;

    public string EffectiveTemplate => Template ?? Scheme switch
    {
        WireNumberScheme.FolioColumn => "{F}{C:2}",
        WireNumberScheme.VoltageType => "{T}{N}",
        _ => "{N}",
    };

    /// <summary><c>wire.typePrefix.&lt;type&gt;</c>, sinon le type lui-même.</summary>
    public string TypePrefix(string wireType) =>
        Raw.TryGetValue(TypePrefixKey + wireType, out var p) && p.Trim().Length > 0 ? p.Trim() : wireType;

    public static WireNumberSettings FromSettings(ValueMap settings)
    {
        var s = new WireNumberSettings
        {
            Scheme = TagSettings.ParseEnum<WireNumberScheme>(settings, SchemeKey),
            Template = settings.TryGetValue(TemplateKey, out var t) && t.Trim().Length > 0 ? t.Trim() : null,
            Raw = settings,
        };
        TagSettings.Validate(s.EffectiveTemplate, Fields, TemplateKey);
        return s;
    }
}
