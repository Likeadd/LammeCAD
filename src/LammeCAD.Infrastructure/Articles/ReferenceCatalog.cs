using System.Globalization;
using System.Text.Json;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>Bilan de construction d'une base de référence : articles écrits, rejetés (invalides ou en double) et premiers motifs.</summary>
public sealed record ReferenceBuildResult(int Written, int Rejected, IReadOnlyList<string> Reasons);

/// <summary>
/// Grande base d'articles de référence (<c>.vref</c>, SQLite en lecture seule) : jamais chargée en mémoire. Index plein texte FTS5 sur la référence, le
/// fabricant, la famille, la désignation et les caractéristiques (texte plié : casse et accents ignorés) ; un article n'est lu (JSON) qu'à la demande.
/// Sert de réservoir : les articles réellement utilisés sont copiés dans la base de travail (<see cref="SqliteArticleCatalog"/>), qui reste petite.
/// Construction en flux et écriture atomique (fichier temporaire puis remplacement) ; contenu d'entrée non fiable (chaque article revalidé).
/// </summary>
public sealed class ReferenceCatalog : IDisposable
{
    public const string FormatName = "lammecad-articles-reference", Extension = ".vref";
    public const int MaxRejectReasons = 50;

    private readonly SqliteConnection _c;
    private readonly Dictionary<string, Article?> _cache = new(StringComparer.Ordinal);

    private ReferenceCatalog(string path, SqliteConnection c, int count)
    {
        Path = path;
        _c = c;
        Count = count;
    }

    public string Path { get; }
    public int Count { get; }

    /// <summary>
    /// Construit (ou remplace) la base de référence à partir d'articles lus en flux. Article invalide ou clé déjà écrite : rejeté et compté, jamais
    /// bloquant. <paramref name="progress"/> reçoit le nombre d'articles traités (tous les 5 000).
    /// </summary>
    public static ReferenceBuildResult Build(string path, IEnumerable<Article> articles, IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(articles);
        int written = 0, rejected = 0, seen = 0;
        var reasons = new List<string>();
        void Reject(string why)
        {
            rejected++;
            if (reasons.Count < MaxRejectReasons) reasons.Add(why);
        }
        SqliteFile.AtomicWrite(path, c =>
        {
            SqliteFile.Exec(c, "PRAGMA journal_mode=OFF");
            SqliteFile.Exec(c, "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT)");
            SqliteFile.Exec(c, "CREATE TABLE articles(key TEXT PRIMARY KEY, family TEXT NOT NULL, manufacturer TEXT NOT NULL, json TEXT NOT NULL) WITHOUT ROWID");
            SqliteFile.Exec(c, "CREATE VIRTUAL TABLE search USING fts5(key UNINDEXED, text, tokenize = 'unicode61 remove_diacritics 2')");
            using var tx = c.BeginTransaction();
            using var ins = c.CreateCommand();
            ins.CommandText = "INSERT OR IGNORE INTO articles(key, family, manufacturer, json) VALUES ($k, $f, $m, $j)";
            var pk = ins.Parameters.Add("$k", SqliteType.Text);
            var pf = ins.Parameters.Add("$f", SqliteType.Text);
            var pm = ins.Parameters.Add("$m", SqliteType.Text);
            var pj = ins.Parameters.Add("$j", SqliteType.Text);
            using var fts = c.CreateCommand();
            fts.CommandText = "INSERT INTO search(key, text) VALUES ($k, $t)";
            var fk = fts.Parameters.Add("$k", SqliteType.Text);
            var ft = fts.Parameters.Add("$t", SqliteType.Text);
            foreach (var a in articles)
            {
                if (++seen % 5000 == 0) progress?.Report(seen);
                if (a == null) { Reject("article nul"); continue; }
                if (ArticleValidator.Error(a) is { } err) { Reject($"{a.Reference} : {err}"); continue; }
                pk.Value = a.Key;
                pf.Value = CatalogText.Fold(a.Family);
                pm.Value = CatalogText.Fold(a.Manufacturer);
                pj.Value = JsonSerializer.Serialize(a with { Updated = null }, ArticleJson.Options);
                if (ins.ExecuteNonQuery() == 0) { Reject($"{a.Reference} : référence en double"); continue; }
                fk.Value = a.Key;
                ft.Value = SearchText(a);
                fts.ExecuteNonQuery();
                written++;
            }
            SqliteFile.Exec(c, "INSERT INTO meta(key, value) VALUES ('format', $v)", ("$v", FormatName));
            SqliteFile.Exec(c, "INSERT INTO meta(key, value) VALUES ('count', $v)", ("$v", written.ToString(CultureInfo.InvariantCulture)));
            tx.Commit();
            SqliteFile.Exec(c, "INSERT INTO search(search) VALUES ('optimize')");
        }, null);
        progress?.Report(seen);
        return new ReferenceBuildResult(written, rejected, reasons);
    }

    /// <summary>
    /// Ouvre une base de référence en lecture seule : <c>PRAGMA quick_check</c> (vérification structurelle en un passage : le contrôle complet d'un fichier de
    /// plusieurs centaines de Mo prendrait trop de temps à chaque démarrage), format et nombre d'articles. Fichier illisible → <see cref="ProjectCorruptedException"/>.
    /// </summary>
    public static ReferenceCatalog Open(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("base de référence introuvable", path);
        var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        try
        {
            if (SqliteFile.Scalar(c, "PRAGMA quick_check") as string != "ok") throw new ProjectCorruptedException($"{path} : fichier endommagé");
            if (!SqliteFile.IsTable(c, "meta") || !SqliteFile.IsTable(c, "articles")
                || SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='format'") as string != FormatName)
                throw new ProjectCorruptedException($"{path} n'est pas une base de référence LammeCAD");
            int count = SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='count'") is string n && int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 0;
            return new ReferenceCatalog(path, c, count);
        }
        catch (Exception ex)
        {
            c.Dispose();
            if (ex is ProjectCorruptedException) throw;
            if (ProjectStore.IsCorruption(ex)) throw new ProjectCorruptedException($"{path} : {ex.Message}", ex);
            throw;
        }
    }

    /// <summary>Article de la référence (clé pliée), sinon nul. Lecture à la demande, mémorisée (petit cache).</summary>
    public Article? Find(string? reference)
    {
        var key = CatalogText.Key(reference);
        if (key.Length == 0) return null;
        if (_cache.TryGetValue(key, out var hit)) return hit;
        using var cmd = _c.CreateCommand();
        cmd.CommandText = "SELECT json FROM articles WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var a = cmd.ExecuteScalar() is string json ? Read(json, key) : null;
        if (_cache.Count > 512) _cache.Clear();
        _cache[key] = a;
        return a;
    }

    /// <summary>
    /// Recherche plein texte : chaque mot (plié) doit apparaître, en début de mot (« contact 24 » trouve « contacteur 24 V »). Filtres famille et fabricant
    /// (pliés, égalité). Résultats : référence exacte, puis préfixe de référence, puis pertinence (bm25) ; au plus <see cref="ArticleQuery.Limit"/>.
    /// </summary>
    public IReadOnlyList<Article> Search(ArticleQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        // découpage identique au tokenizer unicode61 : tout séparateur non alphanumérique coupe le mot
        var words = new string(CatalogText.Fold(query.Text).Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(12).ToList();
        int limit = Math.Clamp(query.Limit, 1, 1000);
        using var cmd = _c.CreateCommand();
        var where = new List<string>();
        if (words.Count > 0)
        {
            cmd.Parameters.AddWithValue("$q", string.Join(" AND ", words.Select(w => $"\"{w}\"*")));
            where.Add("a.key IN (SELECT key FROM search WHERE search MATCH $q)");
        }
        if (CatalogText.Fold(query.Family) is { Length: > 0 } fam) { where.Add("a.family = $f"); cmd.Parameters.AddWithValue("$f", fam); }
        if (CatalogText.Fold(query.Manufacturer) is { Length: > 0 } man) { where.Add("a.manufacturer = $m"); cmd.Parameters.AddWithValue("$m", man); }
        var exact = CatalogText.Key(query.Text);
        cmd.Parameters.AddWithValue("$e", exact);
        cmd.Parameters.AddWithValue("$p", exact + "%");
        cmd.Parameters.AddWithValue("$n", limit * 4);
        // classement : exacte, préfixe, puis clé ; le filtre de texte reste dans FTS5 (aucun balayage complet)
        cmd.CommandText = "SELECT a.key, a.json FROM articles a"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
            + " ORDER BY CASE WHEN a.key = $e THEN 0 WHEN a.key LIKE $p THEN 1 ELSE 2 END, a.key LIMIT $n";
        var list = new List<Article>();
        using var r = cmd.ExecuteReader();
        while (r.Read() && list.Count < limit)
            if (Read(r.GetString(1), r.GetString(0)) is { } a && (query.IncludeObsolete || !a.Obsolete)) list.Add(a);
        return list;
    }

    /// <summary>Texte indexé : référence, référence fournisseur, fabricant, famille, désignation, valeurs des caractéristiques (plié).</summary>
    internal static string SearchText(Article a) =>
        CatalogText.Fold(string.Join(' ', new[] { a.Reference, a.SupplierReference, a.Manufacturer, a.Family, a.Designation }.Concat(a.Characteristics.Select(kv => kv.Value))));

    private static Article? Read(string json, string key)
    {
        try
        {
            var a = JsonSerializer.Deserialize<Article>(json, ArticleJson.Options);
            return a != null && a.Key == key && ArticleValidator.Error(a) == null ? a : null;
        }
        catch (JsonException) { return null; }   // ligne illisible : ignorée (base de référence en lecture seule, jamais réécrite)
    }

    public void Dispose() => _c.Dispose();
}
