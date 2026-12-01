using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.Infrastructure.Projects;

/// <summary>
/// Modèles de projet utilisateur <c>.vcadt</c> (spec P14 L4-a [CRITIQUE], ADR-0018 § 2). Même schéma SQLite que <c>.vcad</c> (méta
/// <c>kind = template</c>), écriture atomique par <see cref="ProjectStore"/>, lecture <b>uniquement</b> par <see cref="ProjectStore.OpenReadOnly"/>
/// (taille bornée avant ouverture, <c>integrity_check</c>, validation du document). Les fichiers sont hostiles par hypothèse : un fichier
/// illisible est omis de <see cref="List"/> (raison dans <see cref="Warnings"/>), jamais d'exception brute ; <see cref="Load"/> refuse par
/// <see cref="InvalidDataException"/> avec un message ; aucun fichier n'est jamais modifié par une lecture.
/// </summary>
public sealed partial class ProjectTemplateStore
{
    public const string Extension = ".vcadt";
    public const string KindValue = "template";
    public const int MaxNameLength = ProjectTemplates.MaxNameLength, MaxDescriptionLength = 1024, MaxIdLength = 48, MaxListed = 500;

    private readonly string _dir;

    public ProjectTemplateStore(string? directory = null) =>
        _dir = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "templates");

    /// <summary>Taille maximale d'un fichier modèle, vérifiée avant ouverture (modifiable pour les tests).</summary>
    public long MaxFileBytes { get; init; } = SqliteFile.MaxFileBytes;

    /// <summary>Fichiers omis par le dernier <see cref="List"/> (chemin et raison) : journal pour l'appelant.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public string FolderPath => _dir;

    [GeneratedRegex("^[a-z0-9-]{1,48}$")]
    private static partial Regex IdPattern();

    private static bool IsId(string id) => id != null && IdPattern().IsMatch(id);

    private string PathOf(string id) => Path.Combine(_dir, id + Extension);

    private static bool BadText(string s, int max) => s.Length > max || s.Any(char.IsControl);

    /// <summary>Modèles utilisateur lisibles, triés par nom (ordinal insensible à la casse) puis identifiant.</summary>
    public IReadOnlyList<TemplateInfo> List()
    {
        var warnings = new List<string>();
        var result = new List<TemplateInfo>();
        if (System.IO.Directory.Exists(_dir))
        {
            IEnumerable<string> files;
            try { files = System.IO.Directory.EnumerateFiles(_dir, "*" + Extension).Where(f => f.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal).Take(MaxListed).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add($"{_dir} : {ex.Message}"); files = Array.Empty<string>(); }
            foreach (var f in files)
            {
                var id = Path.GetFileNameWithoutExtension(f);
                try
                {
                    if (!IsId(id)) throw new InvalidDataException("nom de fichier non conforme");
                    result.Add(Read(id, f).Info);
                }
                catch (InvalidDataException ex) { warnings.Add($"{f} : {ex.Message}"); }
            }
        }
        Warnings = warnings;
        return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Entités du modèle <paramref name="id"/>. <see cref="InvalidDataException"/> (message) si introuvable, trop gros, illisible ou non-modèle.</summary>
    public IReadOnlyList<Entity> Load(string id)
    {
        if (!IsId(id)) throw new InvalidDataException("identifiant de modèle invalide");
        var path = PathOf(id);
        return Read(id, path).Entities;
    }

    private (TemplateInfo Info, IReadOnlyList<Entity> Entities) Read(string id, string path)
    {
        try
        {
            if (!File.Exists(path)) throw new InvalidDataException($"modèle introuvable : {id}");
            if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("fichier de modèle trop volumineux");
            var file = ProjectStore.OpenReadOnly(path, withRevisions: false);
            var meta = ProjectStore.ReadMeta(path);
            if (!meta.TryGetValue("kind", out var kind) || kind != KindValue) throw new InvalidDataException("ce fichier n'est pas un modèle de projet");
            var name = meta.TryGetValue("template_name", out var n) ? n : "";
            var desc = meta.TryGetValue("template_description", out var d) ? d : "";
            if (name.Trim().Length == 0 || BadText(name, MaxNameLength)) throw new InvalidDataException("nom de modèle invalide");
            if (BadText(desc, MaxDescriptionLength)) throw new InvalidDataException("description de modèle invalide");
            var entities = file.Document.Entities.ToList();
            if (entities.Count(e => e is ProjectInfo) != 1) throw new InvalidDataException("le modèle doit contenir un seul ProjectInfo");
            return (new TemplateInfo(id, name, desc, false, ""), entities);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException($"modèle illisible : {ex.Message}", ex);
        }
    }

    /// <summary>Identifiant du modèle utilisateur de ce nom (ordinal, insensible à la casse), ou nul.</summary>
    public string? FindByName(string name)
    {
        name = (name ?? "").Trim();
        return List().FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>
    /// Enregistre l'état courant comme modèle (le document n'est ni modifié ni marqué « enregistré »). Refus : transaction ouverte, nom invalide
    /// (1-64 caractères sans contrôle), nom déjà pris sans <paramref name="overwrite"/>. Rend l'identifiant (nom de fichier).
    /// </summary>
    public string Save(ProjectDocument doc, string name, string description, bool keepFolioContent, bool overwrite = false, Action<string>? onTempWritten = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.InTransaction) throw new InvalidOperationException("enregistrement du modèle impossible pendant une opération en cours");
        name = (name ?? "").Trim();
        description = (description ?? "").Trim();
        if (name.Length is < 1 or > MaxNameLength || name.Any(char.IsControl)) throw new ArgumentException($"nom de modèle invalide : 1 à {MaxNameLength} caractères, sans caractère de contrôle", nameof(name));
        if (BadText(description, MaxDescriptionLength)) throw new ArgumentException($"description invalide : {MaxDescriptionLength} caractères au plus, sans caractère de contrôle", nameof(description));
        var existing = FindByName(name);
        if (existing != null && !overwrite) throw new InvalidOperationException($"un modèle nommé « {name} » existe déjà");
        var entities = ProjectTemplates.Strip(doc.Entities.ToList(), keepFolioContent);
        ProjectDocument.ValidateWhole(entities);
        var id = existing ?? NewId(name);
        var meta = new Dictionary<string, string> { ["kind"] = KindValue, ["template_name"] = name, ["template_description"] = description };
        ProjectStore.WriteAtomic(entities.ToList(), PathOf(id), meta, onTempWritten);
        return id;
    }

    /// <summary>Supprime un modèle utilisateur (par chemin explicite) ; absent : sans effet.</summary>
    public void Delete(string id)
    {
        if (!IsId(id)) throw new ArgumentException("identifiant de modèle invalide", nameof(id));
        var path = PathOf(id);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Identifiant ASCII <c>[a-z0-9-]</c> (≤ 48) dérivé du nom, suffixé si le fichier existe ou si l'identifiant est celui d'un modèle intégré.</summary>
    private string NewId(string name)
    {
        var decomposed = name.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = char.ToLowerInvariant(ch);
            sb.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-');
        }
        var baseId = Regex.Replace(sb.ToString(), "-{2,}", "-").Trim('-');
        if (baseId.Length == 0) baseId = "modele";
        if (baseId.Length > MaxIdLength) baseId = baseId[..MaxIdLength].TrimEnd('-');
        var id = baseId;
        for (int n = 2; Taken(id); n++)
        {
            var suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
            id = (baseId.Length + suffix.Length > MaxIdLength ? baseId[..(MaxIdLength - suffix.Length)].TrimEnd('-') : baseId) + suffix;
        }
        return id;
    }

    private bool Taken(string id) => File.Exists(PathOf(id)) || ProjectTemplates.BuiltIn.Any(b => b.Info.Id == id);
}
