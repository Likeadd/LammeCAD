using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;

namespace LammeCAD.Infrastructure.Plc;

public sealed record PlcTemplateLoadError(string File, string Message);

public sealed record PlcTemplateMatch(string File, PlcTemplateFile Template, PlcModuleTemplate Module);

/// <summary>
/// Modèles d'automate <c>lammecad-plc/1</c> d'un dossier (typiquement <c>assets/plc/</c> copié à côté de l'exécutable).
/// Un fichier invalide ou en cours d'écriture est signalé dans <see cref="Errors"/> sans bloquer les autres ; dossier absent ou vide = bibliothèque vide.
/// </summary>
public sealed class PlcTemplateLibrary
{
    public const long MaxFileBytes = 5L * 1024 * 1024;

    private PlcTemplateLibrary(List<(string File, PlcTemplateFile Template)> files, List<PlcTemplateLoadError> errors)
    {
        Files = files.Select(f => f.Template).ToList();
        Loaded = files;
        Errors = errors;
    }

    internal List<(string File, PlcTemplateFile Template)> Loaded { get; }
    public IReadOnlyList<PlcTemplateFile> Files { get; }
    public IReadOnlyList<PlcTemplateLoadError> Errors { get; }

    public static readonly PlcTemplateLibrary Empty = new([], []);

    /// <summary>Charge tous les <c>*.json</c> du dossier (récursif), triés par chemin.</summary>
    public static PlcTemplateLibrary Load(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var files = new List<(string, PlcTemplateFile)>();
        var errors = new List<PlcTemplateLoadError>();
        if (!Directory.Exists(directory)) return new PlcTemplateLibrary(files, errors);

        IEnumerable<string> paths;
        try { paths = Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add(new PlcTemplateLoadError(directory, $"dossier illisible : {ex.Message}"));
            return new PlcTemplateLibrary(files, errors);
        }
        foreach (var path in paths)
        {
            var name = Path.GetRelativePath(directory, path);
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > MaxFileBytes) throw new JsonException($"fichier de plus de {MaxFileBytes / 1024 / 1024} Mo");
                using var reader = new StreamReader(fs);
                files.Add((name, PlcTemplateJson.Parse(reader.ReadToEnd())));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                errors.Add(new PlcTemplateLoadError(name, ex.Message));
            }
        }
        return new PlcTemplateLibrary(files, errors);
    }

    /// <summary>Familles distinctes (ordre alphabétique ordinal).</summary>
    public IReadOnlyList<string> Families => Files.Select(f => f.Family).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>Premier modèle de la famille (sans casse) ; nul si absente.</summary>
    public PlcTemplateFile? FindFamily(string family) =>
        Files.FirstOrDefault(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cartes filtrées par famille (sans casse, nul = toutes) et par type de voie (carte ayant au moins un bloc de ce type, nul = tous).</summary>
    public IReadOnlyList<PlcTemplateMatch> Search(string? family = null, IoType? type = null) =>
        Loaded.Where(f => family == null || string.Equals(f.Template.Family, family, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => f.Template.Modules.Where(m => type == null || m.Blocks.Any(b => b.Type == type)).Select(m => new PlcTemplateMatch(f.File, f.Template, m)))
            .ToList();
}
