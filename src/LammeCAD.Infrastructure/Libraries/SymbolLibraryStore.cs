using System.Text.Json;
using Microsoft.Data.Sqlite;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.Infrastructure.Libraries;

/// <summary>Bibliothèque refusée : erreurs de lecture, de validation ou clés en double.</summary>
public sealed class LibraryValidationException : Exception
{
    public LibraryValidationException(IReadOnlyList<string> errors)
        : base($"{errors.Count} erreur(s) :{Environment.NewLine}{string.Join(Environment.NewLine, errors.Take(50))}")
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Bibliothèque de symboles <c>.vlib</c> (SQLite : <c>symbols(key PK, standard, category, json)</c>).</summary>
public static class SymbolLibraryStore
{
    public const string FormatName = "lammecad-library";

    /// <summary>Lit des fichiers <c>lammecad-symbols/1</c>, valide chaque symbole et refuse les clés en double entre fichiers.</summary>
    public static IReadOnlyList<SymbolDefinition> ImportJsonFiles(IEnumerable<string> files)
    {
        var errors = new List<string>();
        var all = new List<SymbolDefinition>();
        var origin = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            SymbolJson.LibraryFile lib;
            try { lib = SymbolJson.ParseLibrary(ReadWithRetry(file)); }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                errors.Add($"{name} : {ex.Message}");
                continue;
            }
            foreach (var s in lib.Symbols)
            {
                if (origin.TryGetValue(s.Key, out var first)) errors.Add($"[{s.Key}] clé en double ({first} et {name})");
                else origin[s.Key] = name;
                errors.AddRange(SymbolValidator.Validate(s).Select(m => $"{name} {m}"));
                all.Add(s);
            }
        }
        if (errors.Count > 0) throw new LibraryValidationException(errors);
        return all;
    }

    /// <summary>Taille maximale d'un fichier de symboles importé (entrée non fiable).</summary>
    public const long MaxJsonFileBytes = 16 * 1024 * 1024;

    private static string ReadWithRetry(string file)
    {
        if (new FileInfo(file).Length > MaxJsonFileBytes) throw new InvalidDataException("fichier supérieur à 16 Mo refusé");
        try { return File.ReadAllText(file); }
        catch (IOException ex) when (ex is not FileNotFoundException) { Thread.Sleep(200); return File.ReadAllText(file); }
    }

    /// <summary>Écrit une bibliothèque (validée, clés uniques) de façon atomique.</summary>
    public static void Write(string path, IEnumerable<SymbolDefinition> symbols)
    {
        var list = symbols.ToList();
        var errors = SymbolValidator.ValidateLibrary(list);
        if (errors.Count > 0) throw new LibraryValidationException(errors.ToList());
        SqliteFile.AtomicWrite(path, c =>
        {
            SqliteFile.Exec(c, "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT)");
            SqliteFile.Exec(c, "CREATE TABLE symbols(key TEXT PRIMARY KEY, standard TEXT NOT NULL, category TEXT NOT NULL, json TEXT NOT NULL)");
            SqliteFile.Exec(c, "CREATE INDEX ix_symbols_category ON symbols(category)");
            using var tx = c.BeginTransaction();
            foreach (var s in list)
                SqliteFile.Exec(c, "INSERT INTO symbols(key, standard, category, json) VALUES($k,$s,$c,$j)",
                    ("$k", s.Key), ("$s", s.Standard.ToString()), ("$c", s.Category), ("$j", JsonSerializer.Serialize(s, SymbolJson.Options)));
            SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES('format', $f)", ("$f", FormatName));
            SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES('count', $n)", ("$n", list.Count.ToString()));
            tx.Commit();
        }, null);
    }

    public static IReadOnlyList<SymbolDefinition> ReadAll(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("bibliothèque introuvable", path);
        try
        {
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            SqliteFile.CheckIntegrity(c);
            if (!SqliteFile.IsTable(c, "meta") || !SqliteFile.IsTable(c, "symbols")
                || SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='format'") as string != FormatName)
                throw new ProjectCorruptedException($"{path} n'est pas une bibliothèque LammeCAD");
            var list = new List<SymbolDefinition>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT key, length(CAST(json AS BLOB)), json FROM symbols ORDER BY key";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var key = r.IsDBNull(0) ? "(clé nulle)" : r.GetString(0);
                    try
                    {
                        if (r.GetInt64(1) > ProjectStore.MaxEntityJsonBytes) throw new InvalidDataException("JSON supérieur à 16 Mo");
                        var s = JsonSerializer.Deserialize<SymbolDefinition>(r.GetString(2), SymbolJson.Options)
                            ?? throw new JsonException("symbole nul");
                        if (s.Key != key) throw new JsonException($"clé incohérente ({s.Key})");
                        list.Add(s);
                    }
                    catch (Exception ex) when (ProjectStore.IsCorruption(ex))
                    {
                        throw new ProjectCorruptedException($"symbole {key} illisible : {ex.Message}", ex);
                    }
                }
            }
            if (SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='count'") is string n && int.TryParse(n, out var count) && count != list.Count)
                throw new ProjectCorruptedException($"{path} : {list.Count} symboles lus sur {count} attendus");
            // Un .vlib échangé est une entrée non fiable : mêmes règles qu'à l'écriture (clés uniques, géométrie valide).
            var errors = SymbolValidator.ValidateLibrary(list);
            if (errors.Count > 0) throw new LibraryValidationException(errors.ToList());
            return list;
        }
        catch (Exception ex) when (ProjectStore.IsCorruption(ex) && ex is not LibraryValidationException)
        {
            throw new ProjectCorruptedException($"{path} : {ex.Message}", ex);
        }
    }
}

/// <summary>Catalogue en lecture seule chargé en mémoire depuis un <c>.vlib</c>.</summary>
public sealed class SqliteSymbolCatalog : ISymbolCatalog
{
    private readonly Dictionary<string, SymbolDefinition> _byKey;

    public SqliteSymbolCatalog(string vlibPath)
    {
        _byKey = SymbolLibraryStore.ReadAll(vlibPath).ToDictionary(s => s.Key, StringComparer.Ordinal);
    }

    public SymbolDefinition? Find(string key) => _byKey.TryGetValue(key, out var s) ? s : null;
    public IEnumerable<SymbolDefinition> All => _byKey.Values;
    public int Count => _byKey.Count;
    public IReadOnlyList<string> Categories => _byKey.Values.Select(s => s.Category).Distinct().Order(StringComparer.CurrentCulture).ToList();

    /// <summary>Recherche (insensible à la casse et aux accents) dans clé, nom, catégorie, lettre de fonction et mots-clés ; filtres optionnels de catégorie et de norme.</summary>
    public IReadOnlyList<SymbolDefinition> Search(string? text = null, string? category = null, SymbolStandard? standard = null)
    {
        var terms = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return _byKey.Values
            .Where(s => standard == null || s.Standard == standard)
            .Where(s => string.IsNullOrEmpty(category) || Same(s.Category, category))
            .Where(s => terms.All(t => Matches(s, t)))
            .OrderBy(s => s.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static bool Same(string a, string b) =>
        string.Compare(a, b, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) == 0;

    private static bool Matches(SymbolDefinition s, string t)
    {
        bool Has(string v) => System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            v, t, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        return Has(s.Key) || Has(s.Name) || Has(s.Category) || Has(s.FunctionLetter) || s.Keywords.Any(Has);
    }
}

/// <summary>Construit un <c>.vlib</c> depuis <c>assets/symbols/**/*.json</c>.</summary>
public static class LibraryBuilder
{
    /// <summary>
    /// <paramref name="assetsDir"/> : dossier <c>assets</c> (ou directement le dossier des symboles). Les fichiers dont le nom
    /// commence par <c>_</c> sont ignorés, sauf <c>_reference.json</c>. Retourne le nombre de symboles écrits.
    /// </summary>
    public static int Build(string assetsDir, string outputVlib)
    {
        var root = Path.Combine(assetsDir, "symbols");
        if (!Directory.Exists(root)) root = assetsDir;
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"dossier de symboles introuvable : {root}");
        var files = Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
            .Where(f =>
            {
                var n = Path.GetFileName(f);
                return !n.StartsWith('_') || n.Equals("_reference.json", StringComparison.OrdinalIgnoreCase);
            })
            .Order(StringComparer.Ordinal)
            .ToList();
        var symbols = SymbolLibraryStore.ImportJsonFiles(files);
        SymbolLibraryStore.Write(outputVlib, symbols);
        return symbols.Count;
    }
}
