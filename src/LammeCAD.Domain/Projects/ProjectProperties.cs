using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Projects;

/// <summary>Clés de <see cref="ProjectInfo.Settings"/> écrites par le dialogue des propriétés (spec P14 L4-a) ; aucun champ nouveau sur <see cref="ProjectInfo"/>.</summary>
public static class ProjectKeys
{
    public const string Description = "project.description", Address = "project.address", Author = "project.author";
    public const string FolioWidth = "defaults.folio.width", FolioHeight = "defaults.folio.height", FolioGrid = "defaults.folio.grid",
                        FolioColumns = "defaults.folio.columns", FolioRows = "defaults.folio.rows";
    /// <summary>Numérotation du dossier : préfixe, nombre de chiffres, mode (<c>auto</c> : renumérotation continue ; <c>free</c> : numéros libres).</summary>
    public const string FolioNumPrefix = "folio.num.prefix", FolioNumDigits = "folio.num.digits", FolioNumAuto = "folio.num.mode";

    /// <summary>Référentiel proposé en saisie : simple étiquette, aucune conformité n'en est déduite.</summary>
    public static readonly ValueList<string> Standards = ValueList.Of("IEC", "ANSI", "JIC");
    public static readonly ValueList<string> Languages = ValueList.Of("fr", "en", "de", "es");

    internal static readonly string[] Texts = { Description, Address, Author };
    internal static readonly string[] All = { Description, Address, Author, FolioWidth, FolioHeight, FolioGrid, FolioColumns, FolioRows, FolioNumPrefix, FolioNumDigits, FolioNumAuto };
}

/// <summary>Propriétés souhaitées ; seules les clés de <see cref="ProjectKeys"/> de <see cref="Settings"/> sont prises en compte.</summary>
public sealed record ProjectProperties(string Name, string Client, string Job, string Standard, string Language, ValueMap Settings);

/// <summary>Plan pur (ADR-0017 § 1) : état avant/après ; <see cref="Revision"/> = révision du document au calcul (plan périmé si elle change).</summary>
public sealed record ProjectPropertiesPlan(ProjectInfo Before, ProjectInfo After, ValueList<string> Refusals)
{
    public bool IsRefused => Refusals.Count > 0;
    public bool IsEmpty => !IsRefused && Before == After;
    public long Revision { get; init; }
}

/// <summary>Règles de validation des propriétés du projet (A5, A6).</summary>
public static class ProjectPropertiesRules
{
    public const int MaxName = 256, MaxText = 256;
    public const double MinFolioSize = 50, MaxFolioSize = 5000, MinGrid = 0.5, MaxGrid = 50;
    public const int MinCount = 1, MaxCount = 100;

    public static ProjectPropertiesPlan Plan(ProjectInfo current, ProjectProperties wanted)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(wanted);
        var refusals = new List<string>();
        var name = (wanted.Name ?? "").Trim();
        if (name.Length is < 1 or > MaxName || name.Any(char.IsControl)) refusals.Add($"nom du projet invalide : 1 à {MaxName} caractères, sans caractère de contrôle");
        var client = Text("client", wanted.Client, refusals);
        var job = Text("affaire", wanted.Job, refusals);
        // Une valeur hors liste lue d'un fichier est conservée telle quelle (I16) ; seule une nouvelle saisie est contrôlée.
        var standard = wanted.Standard ?? "";
        if (standard != current.Standard && !ProjectKeys.Standards.Contains(standard)) refusals.Add($"référentiel inconnu : {standard}");
        var language = wanted.Language ?? "";
        if (language != current.Language && !ProjectKeys.Languages.Contains(language)) refusals.Add($"langue inconnue : {language}");

        var settings = current.Settings;
        foreach (var key in ProjectKeys.All)
        {
            var value = wanted.Settings.TryGetValue(key, out var v) ? (v ?? "").Trim() : "";
            if (value.Length > 0) Check(key, value, refusals);
            settings = value.Length == 0 ? settings.Without(key) : settings.With(key, value);
        }
        if (refusals.Count > 0) return new ProjectPropertiesPlan(current, current, new ValueList<string>(refusals));
        var after = current with { Name = name, Client = client, Job = job, Standard = standard, Language = language, Settings = settings };
        return new ProjectPropertiesPlan(current, after, ValueList<string>.Empty);
    }

    private static string Text(string what, string? value, List<string> refusals)
    {
        value = (value ?? "").Trim();
        if (value.Length > MaxText || value.Any(char.IsControl)) refusals.Add($"{what} invalide : {MaxText} caractères au plus, sans caractère de contrôle");
        return value;
    }

    private static void Check(string key, string value, List<string> refusals)
    {
        if (value.Any(char.IsControl) || value.Length > MaxText) { refusals.Add($"{key} invalide : {MaxText} caractères au plus, sans caractère de contrôle"); return; }
        switch (key)
        {
            case ProjectKeys.FolioWidth or ProjectKeys.FolioHeight:
                if (!TryNumber(value, MinFolioSize, MaxFolioSize, out _)) refusals.Add($"{key} : nombre entre {MinFolioSize} et {MaxFolioSize} mm attendu");
                break;
            case ProjectKeys.FolioGrid:
                if (!TryNumber(value, MinGrid, MaxGrid, out _)) refusals.Add($"{key} : nombre entre {MinGrid} et {MaxGrid} mm attendu");
                break;
            case ProjectKeys.FolioColumns or ProjectKeys.FolioRows:
                if (!TryCount(value, out _)) refusals.Add($"{key} : entier entre {MinCount} et {MaxCount} attendu");
                break;
            case ProjectKeys.FolioNumPrefix:
                if (LammeCAD.Domain.Dossier.FolioNumbering.Check(value, "", "") is { } badPrefix) refusals.Add(badPrefix);
                break;
            case ProjectKeys.FolioNumDigits:
                if (LammeCAD.Domain.Dossier.FolioNumbering.Check("", value, "") is { } badDigits) refusals.Add(badDigits);
                break;
            case ProjectKeys.FolioNumAuto:
                if (LammeCAD.Domain.Dossier.FolioNumbering.Check("", "", value) is { } badMode) refusals.Add(badMode);
                break;
        }
    }

    /// <summary>Nombre décimal en culture invariante (point), fini et borné ; ni exposant ni séparateur de milliers.</summary>
    internal static bool TryNumber(string text, double min, double max, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && value >= min && value <= max;

    internal static bool TryCount(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && value is >= MinCount and <= MaxCount;
}

/// <summary>Réglages par défaut du projet appliqués aux folios créés (A7) ; valeur absente ou illisible → défaut de <see cref="Folio"/>.</summary>
public static class ProjectDefaults
{
    public static Folio NewFolio(ProjectInfo? info, EntityId id, string name, int number)
    {
        var f = new Folio { Id = id, Name = name, Number = number };
        if (info == null) return f;
        double Num(string key, double min, double max, double fallback) =>
            info.Settings.TryGetValue(key, out var v) && ProjectPropertiesRules.TryNumber(v, min, max, out var d) ? d : fallback;
        int Count(string key, int fallback) =>
            info.Settings.TryGetValue(key, out var v) && ProjectPropertiesRules.TryCount(v, out var n) ? n : fallback;
        return f with
        {
            Width = Num(ProjectKeys.FolioWidth, ProjectPropertiesRules.MinFolioSize, ProjectPropertiesRules.MaxFolioSize, f.Width),
            Height = Num(ProjectKeys.FolioHeight, ProjectPropertiesRules.MinFolioSize, ProjectPropertiesRules.MaxFolioSize, f.Height),
            GridSpacing = Num(ProjectKeys.FolioGrid, ProjectPropertiesRules.MinGrid, ProjectPropertiesRules.MaxGrid, f.GridSpacing),
            Columns = Count(ProjectKeys.FolioColumns, f.Columns),
            Rows = Count(ProjectKeys.FolioRows, f.Rows),
        };
    }
}
