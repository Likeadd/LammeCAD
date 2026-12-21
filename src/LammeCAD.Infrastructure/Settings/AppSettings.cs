using System.Text.Json;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.Infrastructure.Settings;

/// <summary>Préférences utilisateur (JSON dans <c>%APPDATA%\LammeCAD</c>) : projets récents, surcharges de raccourcis.</summary>
public sealed class AppSettings
{
    public const int MaxRecent = 10;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public List<string> RecentProjects { get; set; } = new();

    /// <summary>Base d'articles courante (.vlib) et refus de la base de démonstration (ne plus la proposer).</summary>
    public string ArticleCatalogPath { get; set; } = "";
    public bool ArticleDemoDeclined { get; set; }
    /// <summary>Version du catalogue de matériel livré déjà ajoutée à la base de l'utilisateur (0 : jamais) : ajouté une seule fois, un article supprimé ne revient pas.</summary>
    public int ShippedCatalogVersion { get; set; }

    /// <summary>Identifiant de commande vers raccourci (ex. <c>file.save</c> vers <c>Ctrl+S</c>).</summary>
    public Dictionary<string, string> ShortcutOverrides { get; set; } = new();

    /// <summary>Extensions approuvées : identifiant vers empreinte SHA-256 de leur contenu (ADR-0011 § 3). Toute modification désactive l'extension.</summary>
    public Dictionary<string, string> ApprovedPlugins { get; set; } = new();

    /// <summary>Dossiers des bases de symboles partagées (réseau compris), base où vont les nouveaux symboles, et bases actives des nouveaux projets (vide : toutes).</summary>
    public List<string> SymbolBaseFolders { get; set; } = new();
    public string SymbolBaseCurrent { get; set; } = "";
    public string SymbolBasesDefault { get; set; } = "";

    public const int MinAutosaveSeconds = 30, MaxAutosaveSeconds = 1800, DefaultAutosaveSeconds = 60, DefaultBackupKeep = 10;

    /// <summary>Enregistrement automatique (copie de récupération) : bascule et intervalle en secondes (bornés à [30, 1 800]).</summary>
    public bool AutosaveEnabled { get; set; } = true;
    public int AutosaveIntervalSeconds { get; set; } = DefaultAutosaveSeconds;

    /// <summary>Assistant de cohérence : vérification du projet relancée en arrière-plan après chaque modification.</summary>
    public bool LiveCheckEnabled { get; set; } = true;

    /// <summary>Nombre de sauvegardes de secours conservées par projet (bornées à [1, 100]).</summary>
    public int BackupKeep { get; set; } = DefaultBackupKeep;

    /// <summary>Compte en ligne (serveur de développement, sans base de données) : adresse du serveur, jeton de session et adresse du compte.</summary>
    public string CloudUrl { get; set; } = "";
    public string CloudToken { get; set; } = "";
    public string CloudEmail { get; set; } = "";

    public static int ClampAutosaveSeconds(int seconds) => Math.Clamp(seconds, MinAutosaveSeconds, MaxAutosaveSeconds);

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD");

    /// <summary>Charge les préférences ; fichier absent ou illisible : valeurs par défaut (une préférence corrompue ne doit pas empêcher de démarrer).</summary>
    public static AppSettings Load(string? directory = null)
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath(directory)), Json);
            if (s == null) return new AppSettings();
            s.AutosaveIntervalSeconds = ClampAutosaveSeconds(s.AutosaveIntervalSeconds);
            s.BackupKeep = Math.Clamp(s.BackupKeep, 1, 100);
            s.RecentProjects = (s.RecentProjects ?? new()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            s.SymbolBaseFolders = (s.SymbolBaseFolders ?? new()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            s.SymbolBaseCurrent ??= "";
            s.SymbolBasesDefault ??= "";
            s.CloudUrl ??= "";
            s.CloudToken ??= "";
            s.CloudEmail ??= "";
            s.ShortcutOverrides = (s.ShortcutOverrides ?? new()).Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value);
            s.ApprovedPlugins = (s.ApprovedPlugins ?? new()).Where(kv => !string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            return s;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new AppSettings(); }
    }

    public void Save(string? directory = null)
    {
        var path = FilePath(directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Temporaire unique : deux instances qui enregistrent en même temps ne se marchent pas dessus.
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        bool replacing = false;
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            replacing = true;
            SqliteFile.ReplaceFile(tmp, path);
        }
        finally
        {
            if (!replacing || File.Exists(path)) SqliteFile.TryDelete(tmp);
        }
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
