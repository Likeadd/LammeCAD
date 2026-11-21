using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoltCAD.Application.Localization;
using VoltCAD.Infrastructure.Settings;

namespace VoltCAD.UI;

/// <summary>Réglages d'interface (thème…) dans <c>%APPDATA%\VoltCAD\ui.json</c>, séparés des préférences d'<see cref="AppSettings"/>.</summary>
public sealed class UiSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Thème choisi (nul tant que rien n'est enregistré : l'ancien booléen <see cref="DarkTheme"/> est alors lu).</summary>
    [JsonPropertyName("Theme")]
    public ThemeMode? ThemeChoice { get; set; }

    /// <summary>Ancien réglage (avant P11/L3), lu mais plus écrit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DarkTheme { get; set; }

    /// <summary>Thème effectif du réglage : choix enregistré, sinon ancien booléen, sinon clair.</summary>
    [JsonIgnore]
    public ThemeMode Theme
    {
        get => ThemeChoice ?? (DarkTheme == true ? ThemeMode.Dark : ThemeMode.Light);
        set { ThemeChoice = value; DarkTheme = null; }
    }

    /// <summary>Langue choisie (<c>fr</c> ou <c>en</c>) ; nulle tant que l'utilisateur n'a pas choisi (défaut : culture du système).</summary>
    public string? Language { get; set; }

    /// <summary>États de vue (spec P12 § 4) : grille affichée, accrochage à la grille, règles graduées. Jamais dans le document ni l'annulation.</summary>
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;
    public bool ShowRulers { get; set; }

    /// <summary>Nom du dernier espace de travail chargé ou enregistré (spec 15 § 6) ; nul = disposition par défaut. Jamais dans le document.</summary>
    public string? Workspace { get; set; }

    /// <summary>Langue effective : valeur enregistrée si fr/en, français si inconnue, culture système si absente.</summary>
    public string EffectiveLanguage(CultureInfo? system = null) =>
        Language == null ? Text.DefaultLanguage(system ?? CultureInfo.InstalledUICulture)
        : Text.Languages.Contains(Language, StringComparer.OrdinalIgnoreCase) ? Language.ToLowerInvariant() : "fr";

    public static string FilePath(string? directory = null) => Path.Combine(directory ?? AppSettings.DefaultDirectory, "ui.json");

    /// <summary>Fichier absent ou illisible : valeurs par défaut (un réglage corrompu ne doit pas empêcher de démarrer).</summary>
    public static UiSettings Load(string? directory = null)
    {
        try { return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(FilePath(directory)), Json) ?? new UiSettings(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new UiSettings(); }
    }

    /// <summary>Écriture atomique : fichier temporaire unique puis remplacement.</summary>
    public void Save(string? directory = null)
    {
        var path = FilePath(directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
