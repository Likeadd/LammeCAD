using System.Globalization;
using System.Text.Json;
using VoltCAD.Application.Localization;
using VoltCAD.Infrastructure.Settings;

namespace VoltCAD.UI;

/// <summary>Réglages d'interface (thème…) dans <c>%APPDATA%\VoltCAD\ui.json</c>, séparés des préférences d'<see cref="AppSettings"/>.</summary>
public sealed class UiSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool DarkTheme { get; set; }

    /// <summary>Langue choisie (<c>fr</c> ou <c>en</c>) ; nulle tant que l'utilisateur n'a pas choisi (défaut : culture du système).</summary>
    public string? Language { get; set; }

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
