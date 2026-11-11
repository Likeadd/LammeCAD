using System.Text.Json;

namespace VoltCAD.Infrastructure.Settings;

/// <summary>Préférences utilisateur (JSON dans <c>%APPDATA%\VoltCAD</c>) : projets récents, surcharges de raccourcis.</summary>
public sealed class AppSettings
{
    public const int MaxRecent = 10;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public List<string> RecentProjects { get; set; } = new();

    /// <summary>Identifiant de commande vers raccourci (ex. <c>file.save</c> vers <c>Ctrl+S</c>).</summary>
    public Dictionary<string, string> ShortcutOverrides { get; set; } = new();

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoltCAD");

    /// <summary>Charge les préférences ; fichier absent ou illisible : valeurs par défaut (une préférence corrompue ne doit pas empêcher de démarrer).</summary>
    public static AppSettings Load(string? directory = null)
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath(directory)), Json);
            if (s == null) return new AppSettings();
            s.RecentProjects ??= new(); s.ShortcutOverrides ??= new();
            return s;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new AppSettings(); }
    }

    public void Save(string? directory = null)
    {
        var path = FilePath(directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    /// <summary>Place le projet en tête des récents (sans doublon, borné à <see cref="MaxRecent"/>).</summary>
    public void AddRecent(string projectPath)
    {
        var full = Path.GetFullPath(projectPath);
        RecentProjects.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, full);
        if (RecentProjects.Count > MaxRecent) RecentProjects.RemoveRange(MaxRecent, RecentProjects.Count - MaxRecent);
    }

    private static string FilePath(string? directory) => Path.Combine(directory ?? DefaultDirectory, "settings.json");
}
