using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.Infrastructure.Import;

/// <summary>
/// Profils de correspondance de colonnes de l'utilisateur (ADR-0019 § 3, spec P15 § 4.3) : un fichier <c>&lt;id-ascii&gt;.mapping.json</c> par profil dans
/// <c>%APPDATA%\LammeCAD\import-mappings</c>, hors projet. Fichiers NON fiables : taille bornée avant lecture, <see cref="ImportMappingCodec.TryDecode"/>,
/// fichier illisible omis et journalisé. Écriture atomique (temporaire puis remplacement) ; une erreur d'E/S est un message, jamais une exception.
/// </summary>
public sealed class ImportMappingStore
{
    public const string Suffix = ".mapping.json";
    public const int MaxFiles = 500;

    private readonly Action<string> _log;

    public ImportMappingStore(string? directory = null, Action<string>? log = null)
    {
        Directory = directory ?? DefaultDirectory;
        _log = log ?? (_ => { });
    }

    public string Directory { get; }

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "import-mappings");

    /// <summary>Nom de fichier du profil : slug ASCII du nom + empreinte du nom plié (deux noms qui ne diffèrent que par la casse ou les accents partagent le fichier).</summary>
    public static string FileNameOf(string name)
    {
        var slug = new StringBuilder();
        foreach (var ch in CatalogText.Fold(name))
        {
            if (slug.Length >= 24) break;
            slug.Append(char.IsAsciiLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
        }
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CatalogText.Fold(name))))[..10].ToLowerInvariant();
        return (slug.Length == 0 ? "profil" : slug.ToString().Trim('-')) + "-" + hash + Suffix;
    }

    /// <summary>Profils valides triés par nom (au plus <see cref="MaxFiles"/> fichiers examinés). Fichier trop gros, illisible ou invalide : omis et journalisé.</summary>
    public IReadOnlyList<ImportMapping> List()
    {
        var result = new List<ImportMapping>();
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return result;
            var files = System.IO.Directory.EnumerateFiles(Directory).Where(p => p.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Take(MaxFiles);
            foreach (var path in files)
            {
                var r = Read(path);
                if (r.IsOk) result.Add(r.Value!);
                else _log($"{Path.GetFileName(path)} : {r.Error}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("dossier des profils illisible : " + ex.Message);
        }
        return result.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Profil de ce nom (comparaison pliée), sinon refus.</summary>
    public Result<ImportMapping, string> Load(string name)
    {
        var path = Path.Combine(Directory, FileNameOf(name ?? ""));
        if (ImportMappingCodec.CheckName(name) is { } e) return Result<ImportMapping, string>.Fail(e);
        if (!File.Exists(path)) return Result<ImportMapping, string>.Fail($"profil « {name} » introuvable");
        var r = Read(path);
        return r.IsOk && !string.Equals(r.Value!.Name, name, StringComparison.OrdinalIgnoreCase)
            ? Result<ImportMapping, string>.Fail($"profil « {name} » : le fichier contient un profil de nom différent")
            : r;
    }

    /// <summary>Écrit (remplace) le profil ; nom ou contenu invalide, erreur d'E/S → message, rien d'écrit.</summary>
    public Result<string, string> Save(ImportMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        if (ImportMappingCodec.CheckName(mapping.Name) is { } e) return Result<string, string>.Fail(e);
        var bytes = ImportMappingCodec.Encode(mapping);
        var check = ImportMappingCodec.TryDecode(bytes);
        if (!check.IsOk) return Result<string, string>.Fail(check.Error!);
        var path = Path.Combine(Directory, FileNameOf(mapping.Name));
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            TableExport.AtomicWrite(path, tmp => File.WriteAllBytes(tmp, bytes));
            return Result<string, string>.Ok(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<string, string>.Fail("écriture du profil impossible : " + ex.Message);
        }
    }

    /// <summary>Supprime le profil ; faux s'il n'existe pas ou si la suppression échoue.</summary>
    public bool Delete(string name)
    {
        if (ImportMappingCodec.CheckName(name) != null) return false;
        var path = Path.Combine(Directory, FileNameOf(name));
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("suppression du profil impossible : " + ex.Message);
            return false;
        }
    }

    /// <summary>Lecture d'un fichier de profil : taille vérifiée AVANT lecture.</summary>
    public static Result<ImportMapping, string> Read(string path)
    {
        try
        {
            var len = new FileInfo(path).Length;
            if (len > ImportMappingCodec.MaxBytes) return Result<ImportMapping, string>.Fail($"profil de plus de {ImportMappingCodec.MaxBytes / 1024} Kio refusé");
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buf = new byte[ImportMappingCodec.MaxBytes + 1];
            int n = 0, r;
            while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
            return ImportMappingCodec.TryDecode(buf.AsSpan(0, n));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<ImportMapping, string>.Fail("lecture impossible : " + ex.Message);
        }
    }
}
