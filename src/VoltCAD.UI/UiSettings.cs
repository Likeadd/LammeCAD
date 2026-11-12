using System.Text.Json;
using VoltCAD.Infrastructure.Settings;

namespace VoltCAD.UI;

/// <summary>Réglages d'interface (thème…) dans <c>%APPDATA%\VoltCAD\ui.json</c>, séparés des préférences d'<see cref="AppSettings"/>.</summary>
public sealed class UiSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool DarkTheme { get; set; }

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
