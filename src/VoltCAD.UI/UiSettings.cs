using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoltCAD.Application.Appearance;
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

    /// <summary>
    /// Mode d'interface (miroir de <c>Appearance.Interface.Mode</c>). L'écriture passe par <see cref="Appearance"/> : le champ <c>Theme</c> du fichier
    /// reste écrit pour les anciennes versions.
    /// </summary>
    [JsonIgnore]
    public ThemeMode Theme
    {
        get => Appearance.Interface.Mode;
        set => Appearance = Appearance with { Interface = Appearance.Interface with { Mode = value } };
    }

    /// <summary>Langue choisie (<c>fr</c> ou <c>en</c>) ; nulle tant que l'utilisateur n'a pas choisi (défaut : culture du système).</summary>
    public string? Language { get; set; }

    /// <summary>États de vue (spec P12 § 4) : grille affichée, accrochage à la grille, règles graduées. Jamais dans le document ni l'annulation.</summary>
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;
    public bool ShowRulers { get; set; }

    /// <summary>Nom du dernier espace de travail chargé ou enregistré (spec 15 § 6) ; nul = disposition par défaut. Jamais dans le document.</summary>
    public string? Workspace { get; set; }

    // ---------- apparence (P16/L6-a) ----------

    private AppearanceSettings? _appearance;

    /// <summary>Version de l'objet <c>Appearance</c> (absente : fichier antérieur à P16 ; supérieure à <see cref="AppearanceSettings.Version"/> : version future conservée telle quelle).</summary>
    [JsonPropertyName("AppearanceVersion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AppearanceVersion { get; set; }

    /// <summary>Objet d'apparence tel qu'il est dans le fichier (conservé sans perte tant que l'utilisateur ne change rien).</summary>
    [JsonPropertyName("Appearance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? AppearanceRaw { get; set; }

    /// <summary>
    /// Apparence effective, toujours bornée : version 1 lue puis validée ; sinon migration depuis <c>Theme</c>/<c>DarkTheme</c> (comportement antérieur) ;
    /// objet illisible ou de version future : apparence par défaut dérivée de ce thème.
    /// </summary>
    [JsonIgnore]
    public AppearanceSettings Appearance
    {
        get => _appearance ??= ReadAppearance();
        set
        {
            var v = value.Validated();
            using var doc = JsonDocument.Parse(AppearanceJson.Serialize(v));
            AppearanceRaw = doc.RootElement.Clone();
            AppearanceVersion = AppearanceSettings.Version;
            ThemeChoice = LegacyMirror(v.Interface.Mode);
            DarkTheme = null;
            _appearance = v;
        }
    }

    private AppearanceSettings ReadAppearance()
    {
        if (AppearanceVersion == AppearanceSettings.Version && AppearanceRaw is { } raw && AppearanceJson.TryRead(raw, out var read)) return read.Validated();
        var legacy = ThemeChoice ?? (DarkTheme == true ? ThemeMode.Dark : ThemeMode.Light);
        return (AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Mode = legacy } }).Validated();
    }

    /// <summary>Valeur de <c>Theme</c> lisible par les versions antérieures (qui ignorent le noir et blanc : elles retombent sur le clair).</summary>
    private static ThemeMode LegacyMirror(ThemeMode mode) => mode == ThemeMode.Monochrome ? ThemeMode.Light : mode;

    /// <summary>Langue effective : valeur enregistrée si fr/en, français si inconnue, culture système si absente.</summary>
    public string EffectiveLanguage(CultureInfo? system = null) =>
        Language == null ? Text.DefaultLanguage(system ?? CultureInfo.InstalledUICulture)
        : Text.Languages.Contains(Language, StringComparer.OrdinalIgnoreCase) ? Language.ToLowerInvariant() : "fr";

    public static string FilePath(string? directory = null) => Path.Combine(directory ?? AppSettings.DefaultDirectory, "ui.json");

    /// <summary>Taille maximale lue de <c>ui.json</c> (au-delà : valeurs par défaut).</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>Fichier absent, trop gros ou illisible : valeurs par défaut (un réglage corrompu ne doit pas empêcher de démarrer).</summary>
    public static UiSettings Load(string? directory = null)
    {
        try
        {
            var path = FilePath(directory);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) return new UiSettings();
            return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path), Json) ?? new UiSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return new UiSettings();
        }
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
