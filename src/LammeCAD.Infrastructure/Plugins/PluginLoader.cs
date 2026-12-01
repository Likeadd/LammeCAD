using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain.Plugins;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Infrastructure.Plugins;

public enum PluginState { Approved, PendingApproval, Changed, Invalid }

/// <summary>Export tabulaire d'extension : définition de rapport existante et écrivains autorisés.</summary>
public sealed record PluginExport(string Id, string Title, ReportDefinition Definition, IReadOnlyList<string> Formats);

public sealed record PluginDiagnostic(string Path, Severity Severity, string Message);

/// <summary>Extension lue. <see cref="Rules"/> et <see cref="Exports"/> ne sont renseignés que si <see cref="State"/> = <see cref="PluginState.Approved"/>.</summary>
public sealed record LoadedPlugin(string Id, string Name, string Version, string ContentSha256, RuleSet Rules,
    IReadOnlyList<PluginExport> Exports, PluginState State)
{
    /// <summary>Nombre de règles et d'exports déclarés (même si l'extension n'est pas approuvée).</summary>
    public int DeclaredRules { get; init; }
    public int DeclaredExports { get; init; }
    public string Description { get; init; } = "";
}

/// <summary>
/// Découverte des extensions déclaratives (ADR-0011 § 3) : un dossier = <c>plugin.json</c> + fichiers de données référencés.
/// <b>Aucun code n'est chargé ni exécuté</b> : les fichiers exécutables sont signalés et jamais ouverts. Entrées non fiables : tailles
/// bornées, noms de fichiers simples confinés au dossier, points d'analyse (liens, jonctions) refusés, JSON strict.
/// Seule une extension dont l'empreinte est enregistrée par l'utilisateur (<c>AppSettings.ApprovedPlugins</c>) fournit règles et exports.
/// </summary>
public static class PluginLoader
{
    public const string ManifestName = "plugin.json";
    public const long MaxRulesBytes = RuleSet.MaxBytes, MaxReportBytes = 256 * 1024;

    private static readonly string[] ExecutableExtensions = { ".dll", ".exe", ".ps1", ".bat", ".cmd", ".js", ".vbs", ".msi" };
    public const string ExecutableWarning = "fichier exécutable ignoré : LammeCAD ne charge aucun code d'extension";

    public static (IReadOnlyList<LoadedPlugin> Plugins, IReadOnlyList<PluginDiagnostic> Diagnostics) Discover(string root, IReadOnlyDictionary<string, string> approvedHashes)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(approvedHashes);
        var plugins = new List<LoadedPlugin>();
        var diags = new List<PluginDiagnostic>();
        try
        {
            if (!Directory.Exists(root)) return (plugins, diags);
            var rootFull = Path.GetFullPath(root);
            if (IsReparse(rootFull)) { diags.Add(new(root, Severity.Error, "dossier d'extensions refusé : point d'analyse (lien ou jonction)")); return (plugins, diags); }
            foreach (var dir in Directory.EnumerateDirectories(rootFull).OrderBy(d => d, StringComparer.Ordinal))
                plugins.Add(LoadOne(dir, approvedHashes, diags));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diags.Add(new(root, Severity.Error, $"dossier d'extensions illisible : {ex.Message}"));
        }
        // deux extensions déclarant le même identifiant (casse ignorée) : refusées l'une et l'autre
        foreach (var g in plugins.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            foreach (var p in g)
            {
                var i = plugins.IndexOf(p);
                plugins[i] = Invalid(p.Id, p.Id);
                diags.Add(new(p.Id, Severity.Error, $"identifiant « {p.Id} » déclaré par plusieurs extensions : refusées"));
            }
        return (plugins, diags);
    }

    private static LoadedPlugin Invalid(string id, string name) => new(id, name, "", "", RuleSet.Empty, Array.Empty<PluginExport>(), PluginState.Invalid);

    private static bool IsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static LoadedPlugin LoadOne(string dir, IReadOnlyDictionary<string, string> approved, List<PluginDiagnostic> diags)
    {
        var folder = Path.GetFileName(dir);
        void Diag(Severity s, string m) => diags.Add(new(folder, s, m));
        if (IsReparse(dir)) { Diag(Severity.Error, "dossier refusé : point d'analyse (lien ou jonction)"); return Invalid(folder, folder); }
        try
        {
            // 1. manifeste
            var manifestPath = Path.Combine(dir, ManifestName);
            var manifestBytes = ReadConfined(dir, ManifestName, PluginManifest.MaxBytes);
            PluginManifest manifest;
            try { manifest = PluginManifest.Parse(new UTF8Encoding(false, true).GetString(manifestBytes), folder); }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException)
            {
                Diag(Severity.Error, ex.Message);
                return Invalid(folder, folder);
            }

            // 2. fichiers référencés (lus, jamais exécutés)
            var referenced = manifest.ReferencedFiles();
            var contents = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) { [ManifestName] = manifestBytes };
            foreach (var name in referenced)
            {
                bool isReport = manifest.Exports.Any(e => e.Report == name) && !manifest.Rules.Contains(name);
                contents[name] = ReadConfined(dir, name, isReport ? MaxReportBytes : MaxRulesBytes);
            }

            // 3. autres fichiers : ignorés et listés, jamais ouverts
            foreach (var path in Directory.EnumerateFileSystemEntries(dir).OrderBy(p => p, StringComparer.Ordinal))
            {
                var fname = Path.GetFileName(path);
                if (contents.ContainsKey(fname)) continue;
                var ext = Path.GetExtension(fname).ToLowerInvariant();
                if (ExecutableExtensions.Contains(ext)) diags.Add(new($"{folder}/{fname}", Severity.Warning, ExecutableWarning));
                else diags.Add(new($"{folder}/{fname}", Severity.Info, "fichier ignoré : non référencé par plugin.json"));
            }

            // 4. données : un seul jeu invalide rend toute l'extension invalide
            var sets = new List<RuleSet>();
            foreach (var name in manifest.Rules) sets.Add(RuleSet.Parse(Utf8(contents[name])));
            var rules = RuleSet.Merge(sets);
            var exports = new List<PluginExport>();
            foreach (var e in manifest.Exports)
            {
                var def = ReportJson.Parse(Utf8(contents[e.Report]));
                exports.Add(new PluginExport(e.Id, e.Title, def, e.Formats.ToList()));
            }

            var hash = Hash(contents);
            var state = approved.TryGetValue(manifest.Id, out var known)
                ? (string.Equals(known, hash, StringComparison.Ordinal) ? PluginState.Approved : PluginState.Changed)
                : PluginState.PendingApproval;
            if (manifest.Rules.Count == 0 && manifest.Exports.Count == 0) Diag(Severity.Info, "extension sans règles ni exports");
            if (state == PluginState.Changed) Diag(Severity.Warning, "extension modifiée depuis son approbation : désactivée jusqu'à nouvel accord");
            if (state == PluginState.PendingApproval) Diag(Severity.Info, "extension non approuvée : aucune règle ni export fourni");
            var ok = state == PluginState.Approved;
            return new LoadedPlugin(manifest.Id, manifest.Name, manifest.Version, hash, ok ? rules : RuleSet.Empty, ok ? exports : Array.Empty<PluginExport>(), state)
            {
                DeclaredRules = rules.Rules.Count, DeclaredExports = exports.Count, Description = manifest.Description,
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        {
            Diag(Severity.Error, ex.Message);
            return Invalid(folder, folder);
        }
    }

    /// <summary>Empreinte : SHA-256 de la concaténation, dans l'ordre ordinal des noms, de « nom\n » puis des octets du fichier.</summary>
    public static string Hash(IReadOnlyDictionary<string, byte[]> files)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, bytes) in files.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            h.AppendData(Encoding.UTF8.GetBytes(name + "\n"));
            h.AppendData(BitConverter.GetBytes((long)bytes.Length));   // délimitation : un fichier ne peut pas en « contenir » un autre
            h.AppendData(bytes);
        }
        return Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
    }

    private static string Utf8(byte[] bytes) => new UTF8Encoding(false, true).GetString(bytes);

    /// <summary>
    /// Lit un fichier de données : nom simple, résolu puis confiné au dossier (<c>GetFullPath</c> + préfixe), ni lien ni jonction,
    /// taille vérifiée avant lecture. Violation : <see cref="InvalidDataException"/>.
    /// </summary>
    private static byte[] ReadConfined(string dir, string name, long maxBytes)
    {
        if (!PluginManifest.IsSafeFileName(name) && name != ManifestName) throw new InvalidDataException($"nom de fichier refusé : {PluginManifest.Short(name)}");
        var dirFull = Path.GetFullPath(dir);
        var full = Path.GetFullPath(Path.Combine(dirFull, name));
        var prefix = dirFull.EndsWith(Path.DirectorySeparatorChar) ? dirFull : dirFull + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || full.IndexOf(Path.DirectorySeparatorChar, prefix.Length) >= 0)
            throw new InvalidDataException($"fichier hors du dossier de l'extension : {PluginManifest.Short(name)}");
        if (!File.Exists(full)) throw new InvalidDataException($"fichier référencé introuvable : {name}");
        if (IsReparse(full)) throw new InvalidDataException($"fichier refusé (point d'analyse) : {name}");
        var info = new FileInfo(full);
        if (info.Length > maxBytes) throw new InvalidDataException($"{name} : fichier de plus de {maxBytes / 1024} Kio");
        using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buf = new byte[fs.Length];
        fs.ReadExactly(buf);
        return buf;
    }
}
