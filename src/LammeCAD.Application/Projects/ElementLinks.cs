namespace LammeCAD.Application.Projects;

/// <summary>
/// Lien posé sur un élément du folio : adresse web ou document (chemin absolu, ou relatif au dossier du projet). Un projet reçu n'est pas fiable :
/// seules les adresses http(s) et les extensions de documents connues s'ouvrent, jamais un programme ni un script.
/// </summary>
public static class ElementLinks
{
    public const string Attribute = "link";
    public const int MaxLength = 1024;

    public static IReadOnlySet<string> Extensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".txt", ".csv", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".dxf", ".dwg", ".vcad",
    };

    public static bool IsWeb(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.UserInfo.Length == 0;

    /// <summary>Vrai si le lien est enregistrable et ouvrable.</summary>
    public static bool IsValid(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > MaxLength || target.Any(char.IsControl)) return false;
        if (IsWeb(target)) return true;
        if (target.Contains("://", StringComparison.Ordinal) || target.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        // « : » n'est admis que pour la lettre de lecteur (pas de flux alternatif ni de protocole)
        int colon = target.LastIndexOf(':');
        return colon is -1 or 1 && Extensions.Contains(Path.GetExtension(target));
    }

    /// <summary>Cible à ouvrir : l'adresse web, ou le chemin complet (relatif au projet). Nul si le lien est invalide ou si le projet n'a pas encore de dossier.</summary>
    public static string? Resolve(string target, string? projectDirectory)
    {
        if (!IsValid(target)) return null;
        if (IsWeb(target) || Path.IsPathFullyQualified(target)) return target;
        return projectDirectory == null ? null : Path.GetFullPath(Path.Combine(projectDirectory, target));
    }

    /// <summary>Chemin enregistré : relatif si le document est dans le dossier du projet (le dossier complet reste déplaçable), sinon inchangé.</summary>
    public static string Shorten(string path, string? projectDirectory)
    {
        if (projectDirectory == null || IsWeb(path) || !Path.IsPathFullyQualified(path)) return path;
        var relative = Path.GetRelativePath(projectDirectory, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }
}
