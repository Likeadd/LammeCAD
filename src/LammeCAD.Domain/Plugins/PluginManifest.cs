using System.Text.Json;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Domain.Plugins;

/// <summary>Export tabulaire d'extension : définition <c>lammecad-report/1</c> (fichier <see cref="Report"/>) et écrivains autorisés.</summary>
public sealed record PluginExportDef(string Id, string Title, string Report, ValueList<string> Formats);

/// <summary>Manifeste <c>plugin.json</c> (<c>lammecad-plugin/1</c>) : données uniquement, aucun code.</summary>
public sealed record PluginManifest(string Id, string Name, string Version, string Description, ValueList<string> Rules, ValueList<PluginExportDef> Exports)
{
    public const string FormatName = "lammecad-plugin/1";
    public const int MaxBytes = 64 * 1024;
    public const int MaxDepth = 16;
    public const int MaxFiles = 32;
    public static readonly IReadOnlyList<string> AllowedFormats = new[] { "csv", "xlsx", "pdf", "json" };

    private static readonly Regex FileNamePattern = new(@"^[A-Za-z0-9._-]{1,64}\.json$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ExportIdPattern = new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex VersionPattern = new(@"^[0-9A-Za-z.+-]{1,32}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Nom de fichier simple admis (ni séparateur de chemin, ni lecteur, ni « .. » : la regex n'admet que lettres, chiffres, point, tiret).</summary>
    public static bool IsSafeFileName(string? name) => name != null && FileNamePattern.IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>Fichiers référencés (règles puis rapports d'exports), sans doublon, triés.</summary>
    public IReadOnlyList<string> ReferencedFiles() =>
        Rules.Concat(Exports.Select(e => e.Report)).Distinct(StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Lecture d'un manifeste non fiable. <paramref name="folderName"/> : nom du dossier, qui doit être égal à l'identifiant.
    /// Violation : <see cref="InvalidDataException"/> en français.
    /// </summary>
    public static PluginManifest Parse(string json, string folderName)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException($"plugin.json : plus de {MaxBytes / 1024} Kio");
        try
        {
            StrictJson.CheckUniqueKeys(json, MaxDepth);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("plugin.json : objet attendu");
            Known(root, "plugin.json", "format", "id", "name", "version", "description", "rules", "exports");
            if (Str(root, "format", true) != FormatName) throw new InvalidDataException($"plugin.json : format inconnu (attendu {FormatName})");
            var id = Str(root, "id", true);
            if (id.Length > 64 || !RuleDescriptor.IsValidId(id)) throw new InvalidDataException($"plugin.json : identifiant invalide « {Short(id)} » (a-z 0-9 . -, 64 caractères au plus, au moins un point)");
            if (!string.Equals(id, folderName, StringComparison.Ordinal)) throw new InvalidDataException($"plugin.json : l'identifiant « {id} » diffère du nom du dossier « {Short(folderName)} »");
            var name = Str(root, "name", true);
            if (name.Length is < 1 or > 100 || name.Any(char.IsControl)) throw new InvalidDataException("plugin.json : nom invalide (1 à 100 caractères)");
            var version = Str(root, "version", true);
            if (!VersionPattern.IsMatch(version)) throw new InvalidDataException("plugin.json : version invalide (1 à 32 caractères alphanumériques . + -)");
            var description = Str(root, "description", false);
            if (description.Length > 500 || description.Any(c => char.IsControl(c) && c != '\n')) throw new InvalidDataException("plugin.json : description invalide (500 caractères au plus)");
            var rules = new List<string>();
            if (root.TryGetProperty("rules", out var ra))
            {
                if (ra.ValueKind != JsonValueKind.Array) throw new InvalidDataException("plugin.json : « rules » doit être un tableau");
                foreach (var f in ra.EnumerateArray())
                    rules.Add(f.ValueKind == JsonValueKind.String && IsSafeFileName(f.GetString()) ? f.GetString()! : throw new InvalidDataException($"plugin.json : nom de fichier de règles invalide « {Short(f.ToString())} » (nom simple en .json, sans chemin)"));
            }
            var exports = new List<PluginExportDef>();
            if (root.TryGetProperty("exports", out var ea))
            {
                if (ea.ValueKind != JsonValueKind.Array) throw new InvalidDataException("plugin.json : « exports » doit être un tableau");
                foreach (var e in ea.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException("plugin.json : export : objet attendu");
                    Known(e, "export", "id", "title", "report", "formats");
                    var eid = Str(e, "id", true);
                    if (eid.Length > 64 || !ExportIdPattern.IsMatch(eid)) throw new InvalidDataException($"plugin.json : identifiant d'export invalide « {Short(eid)} »");
                    var title = Str(e, "title", true);
                    if (title.Length is < 1 or > 100 || title.Any(char.IsControl)) throw new InvalidDataException($"plugin.json : titre d'export invalide ({eid})");
                    var report = Str(e, "report", true);
                    if (!IsSafeFileName(report)) throw new InvalidDataException($"plugin.json : fichier de rapport invalide « {Short(report)} » (export {eid})");
                    if (!e.TryGetProperty("formats", out var fa) || fa.ValueKind != JsonValueKind.Array || fa.GetArrayLength() == 0)
                        throw new InvalidDataException($"plugin.json : « formats » absent ou vide (export {eid})");
                    var formats = new List<string>();
                    foreach (var fm in fa.EnumerateArray())
                    {
                        var s = fm.ValueKind == JsonValueKind.String ? fm.GetString() : null;
                        if (s == null || !AllowedFormats.Contains(s)) throw new InvalidDataException($"plugin.json : format d'export inconnu « {Short(fm.ToString())} » (csv, xlsx, pdf, json)");
                        if (!formats.Contains(s)) formats.Add(s);
                    }
                    if (exports.Any(x => x.Id == eid)) throw new InvalidDataException($"plugin.json : export en double « {eid} »");
                    exports.Add(new PluginExportDef(eid, title, report, formats.ToValueList()));
                }
            }
            var m = new PluginManifest(id, name, version, description, rules.Distinct(StringComparer.Ordinal).ToValueList(), exports.ToValueList());
            if (m.ReferencedFiles().Count > MaxFiles) throw new InvalidDataException($"plugin.json : plus de {MaxFiles} fichiers référencés");
            return m;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new InvalidDataException($"plugin.json illisible : {e.Message}", e);
        }
    }

    public static string Short(string? s) => s == null ? "" : s.Length > 40 ? string.Concat(s.AsSpan(0, 40), "…") : s;

    private static string Str(JsonElement o, string name, bool required)
    {
        if (!o.TryGetProperty(name, out var v))
            return required ? throw new InvalidDataException($"propriété « {name} » absente") : "";
        return v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidDataException($"propriété « {name} » : texte attendu");
    }

    private static void Known(JsonElement o, string where, params string[] names)
    {
        foreach (var p in o.EnumerateObject())
            if (!names.Contains(p.Name, StringComparer.Ordinal)) throw new InvalidDataException($"{where} : propriété inconnue « {Short(p.Name)} »");
    }
}
