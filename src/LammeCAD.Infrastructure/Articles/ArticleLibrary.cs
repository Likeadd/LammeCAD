using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Libraries;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>Import / export <c>lammecad-articles/1</c> et chargement de la base de démonstration. Entrée non fiable : toute erreur → <see cref="LibraryValidationException"/>, rien n'est écrit.</summary>
public static class ArticleLibrary
{
    /// <summary>Taille maximale d'un fichier JSON lu (32 Mi caractères en UTF-8 : 4 octets au plus par caractère).</summary>
    public const long MaxFileBytes = 4L * ArticleJson.MaxInputLength;

    /// <summary>Erreurs de devise, de validité de chaque article et de clés en double (liste vide = valide).</summary>
    public static List<string> Validate(string currency, IEnumerable<Article> articles)
    {
        var errors = new List<string>();
        if (currency == null || currency.Length > 8 || !currency.All(char.IsAsciiLetterUpper))
            errors.Add($"devise invalide (0 à 8 lettres majuscules) : {currency}");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        foreach (var a in articles)
        {
            i++;
            if (a == null) { errors.Add($"article {i} nul"); continue; }
            if (ArticleValidator.Error(a) is { } e) errors.Add($"article {i} ({a.Reference}) : {e}");
            else if (!keys.Add(a.Key)) errors.Add($"article {i} : référence en double « {a.Reference} » (clé pliée {a.Key})");
        }
        return errors;
    }

    /// <summary>Lit et valide un fichier <c>lammecad-articles/1</c>. JSON hostile, fichier trop gros ou illisible → <see cref="LibraryValidationException"/> (message nommant le fichier).</summary>
    public static ArticleFile ReadJsonFile(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("fichier trop volumineux");
            return ArticleJson.Parse(File.ReadAllText(path, new UTF8Encoding(false)));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            throw new LibraryValidationException([$"{name} : {ex.Message}"]);
        }
    }

    /// <summary>Écrit un fichier <c>lammecad-articles/1</c> (articles triés par clé) de façon atomique.</summary>
    public static void WriteJsonFile(string path, ArticleFile file)
    {
        var errors = Validate(file.Currency, file.Articles);
        if (errors.Count > 0) throw new LibraryValidationException(errors);
        var text = ArticleJson.Write(file);
        TableExport.AtomicWrite(path, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(false)));
    }

    /// <summary>
    /// Fusionne tous les <c>*.json</c> d'un dossier (assets/articles : base de démonstration fictive ; les profils <c>*.mapping.json</c> d'import sont ignorés) et écrit le <c>.vlib</c>
    /// (atomique). Une seule devise ; clé en double entre fichiers, fichier invalide → <see cref="LibraryValidationException"/> listant toutes les erreurs, rien n'est écrit.
    /// </summary>
    public static SqliteArticleCatalog BuildFromFolder(string folder, string vlibPath, TimeProvider? clock = null)
    {
        if (!Directory.Exists(folder)) throw new LibraryValidationException([$"dossier introuvable : {folder}"]);
        var errors = new List<string>();
        var all = new List<Article>();
        var origin = new Dictionary<string, string>(StringComparer.Ordinal);
        string currency = "";
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Where(f => !f.EndsWith(".mapping.json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            ArticleFile f;
            try { f = ReadJsonFile(file); }
            catch (LibraryValidationException ex) { errors.AddRange(ex.Errors); continue; }
            if (f.Currency.Length > 0)
            {
                if (currency.Length == 0) currency = f.Currency;
                else if (currency != f.Currency) errors.Add($"{name} : devise {f.Currency} différente de {currency}");
            }
            foreach (var a in f.Articles)
            {
                if (origin.TryGetValue(a.Key, out var first)) errors.Add($"[{a.Reference}] clé en double ({first} et {name})");
                else { origin[a.Key] = name; all.Add(a); }
            }
        }
        if (errors.Count > 0) throw new LibraryValidationException(errors);
        return SqliteArticleCatalog.Create(vlibPath, currency, all, clock);
    }
}
