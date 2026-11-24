namespace VoltCAD.Application.Appearance;

/// <summary>
/// Thème enregistrable (format <c>voltcad-theme/1</c>, ADR-0020) : nom, apparence d'interface et du folio. Aucune donnée du document ;
/// jamais interprété comme chemin, URI ou XAML.
/// </summary>
public sealed record ThemeFile(string Name, InterfaceAppearance Interface, FolioAppearance Folio)
{
    public const string FormatId = "voltcad-theme/1";

    /// <summary>Apparence complète que ce thème applique (interface et folio remplacés).</summary>
    public AppearanceSettings ToAppearance() => new AppearanceSettings(Interface, Folio).Validated();

    public static ThemeFile From(string name, AppearanceSettings appearance)
    {
        var v = appearance.Validated();
        return new ThemeFile(name, v.Interface, v.Folio);
    }
}

/// <summary>Règle violée par un fichier de thème (<see cref="Rule"/> : identifiant stable, clé de localisation <c>appearance.rule.&lt;Rule&gt;</c>) et propriété concernée.</summary>
public sealed record ThemeRefusal(string Rule, string Detail = "");

/// <summary>Résultat de lecture : soit un thème valide (avec avertissements de contraste), soit un refus intégral.</summary>
public sealed record ThemeParseResult(ThemeFile? Theme, ThemeRefusal? Refusal, IReadOnlyList<ContrastIssue> Warnings)
{
    public bool Ok => Theme != null;
    public static ThemeParseResult Refuse(string rule, string detail = "") => new(null, new ThemeRefusal(rule, detail), Array.Empty<ContrastIssue>());
}
