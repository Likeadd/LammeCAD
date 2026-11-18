using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using VoltCAD.Application.Exchange;
using VoltCAD.Domain;
using VoltCAD.Domain.Articles;
using VoltCAD.Infrastructure.Libraries;
using VoltCAD.Infrastructure.Persistence;

namespace VoltCAD.Infrastructure.Articles;

/// <summary>
/// Catalogue d'articles persistant dans un <c>.vlib</c> SQLite : <c>articles(key PK, family, manufacturer, supplier, obsolete, json)</c>,
/// index sur famille / fabricant / fournisseur. Les articles sont chargés en mémoire à l'ouverture (<see cref="ArticleSearch"/> sert de
/// recherche) ; chaque <see cref="Upsert"/>/<see cref="Remove"/>/<see cref="Import"/> est écrit dans UNE transaction SQLite avant de
/// modifier la mémoire (un échec d'écriture laisse le catalogue inchangé). Non thread-safe (comme <see cref="InMemoryArticleCatalog"/>).
/// </summary>
public sealed class SqliteArticleCatalog : IArticleCatalogEditor
{
    public const string FormatName = "voltcad-articles-library";
    /// <summary>Taille maximale du JSON d'une ligne (entrée non fiable).</summary>
    public const int MaxRowBytes = 1024 * 1024;

    private readonly TimeProvider _clock;
    private readonly SortedDictionary<string, Article> _d;

    private SqliteArticleCatalog(string path, string currency, IEnumerable<Article> articles, TimeProvider? clock)
    {
        Path = path;
        Currency = currency;
        _clock = clock ?? TimeProvider.System;
        _d = new SortedDictionary<string, Article>(articles.ToDictionary(a => a.Key, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    public string Path { get; }
    public string Currency { get; private set; }
    public int Count => _d.Count;
    public IEnumerable<Article> All => _d.Values;
    public Article? Find(string? reference) => reference == null ? null : _d.GetValueOrDefault(CatalogText.Key(reference));
    public IReadOnlyList<Article> Search(ArticleQuery query) => ArticleSearch.Run(_d.Values, query);

    /// <summary>Crée (écriture atomique) ou remplace le fichier. Article invalide, clé en double, devise invalide → <see cref="LibraryValidationException"/>.</summary>
    public static SqliteArticleCatalog Create(string path, string currency = "", IEnumerable<Article>? articles = null, TimeProvider? clock = null)
    {
        var list = (articles ?? []).ToList();
        var errors = ArticleLibrary.Validate(currency, list);
        if (errors.Count > 0) throw new LibraryValidationException(errors);
        SqliteFile.AtomicWrite(path, c =>
        {
            SqliteFile.Exec(c, "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT)");
            SqliteFile.Exec(c, "CREATE TABLE articles(key TEXT PRIMARY KEY, family TEXT NOT NULL, manufacturer TEXT NOT NULL, supplier TEXT NOT NULL, obsolete INTEGER NOT NULL, json TEXT NOT NULL)");
            SqliteFile.Exec(c, "CREATE INDEX ix_articles_family ON articles(family)");
            SqliteFile.Exec(c, "CREATE INDEX ix_articles_manufacturer ON articles(manufacturer)");
            SqliteFile.Exec(c, "CREATE INDEX ix_articles_supplier ON articles(supplier)");
            using var tx = c.BeginTransaction();
            foreach (var a in list) Insert(c, a);
            SetMeta(c, "format", FormatName);
            SetMeta(c, "currency", currency);
            SetMeta(c, "count", list.Count.ToString(CultureInfo.InvariantCulture));
            tx.Commit();
        }, null);
        return new SqliteArticleCatalog(path, currency, list, clock);
    }

    /// <summary>Ouvre un <c>.vlib</c> d'articles : <c>PRAGMA integrity_check</c>, format, chaque ligne revalidée. Fichier illisible → <see cref="ProjectCorruptedException"/> ; contenu invalide → <see cref="LibraryValidationException"/>.</summary>
    public static SqliteArticleCatalog Open(string path, TimeProvider? clock = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("base d'articles introuvable", path);
        try
        {
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            SqliteFile.CheckIntegrity(c);
            if (!SqliteFile.IsTable(c, "meta") || !SqliteFile.IsTable(c, "articles")
                || SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='format'") as string != FormatName)
                throw new ProjectCorruptedException($"{path} n'est pas une base d'articles VoltCAD");
            var currency = SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='currency'") as string ?? "";
            var list = new List<Article>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT key, length(CAST(json AS BLOB)), json FROM articles ORDER BY key";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var key = r.IsDBNull(0) ? "(clé nulle)" : r.GetString(0);
                    try
                    {
                        if (r.IsDBNull(2) || r.GetInt64(1) > MaxRowBytes) throw new InvalidDataException("JSON absent ou supérieur à 1 Mo");
                        var a = JsonSerializer.Deserialize<Article>(r.GetString(2), ArticleJson.Options) ?? throw new JsonException("article nul");
                        if (a.Key != key) throw new JsonException($"clé incohérente ({a.Reference})");
                        list.Add(a);
                    }
                    catch (Exception ex) when (ProjectStore.IsCorruption(ex))
                    {
                        throw new ProjectCorruptedException($"article {key} illisible : {ex.Message}", ex);
                    }
                }
            }
            if (SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='count'") is string n && int.TryParse(n, out var count) && count != list.Count)
                throw new ProjectCorruptedException($"{path} : {list.Count} articles lus sur {count} attendus");
            var errors = ArticleLibrary.Validate(currency, list);
            if (errors.Count > 0) throw new LibraryValidationException(errors);
            return new SqliteArticleCatalog(path, currency, list, clock);
        }
        catch (Exception ex) when (ProjectStore.IsCorruption(ex) && ex is not (LibraryValidationException or ProjectCorruptedException))
        {
            throw new ProjectCorruptedException($"{path} : {ex.Message}", ex);
        }
    }

    /// <summary>Ajoute ou remplace l'article de même clé (même règle de date que <see cref="InMemoryArticleCatalog.Upsert"/>) ; article invalide → <see cref="ArgumentException"/>.</summary>
    public Article Upsert(Article article)
    {
        if (ArticleValidator.Error(article) is { } e) throw new ArgumentException($"article invalide ({article?.Reference}) : {e}");
        if (_d.TryGetValue(article.Key, out var ex) && ex with { Updated = null } == article with { Updated = null }) return ex;
        var stored = article with { Updated = _clock.GetUtcNow() };
        Write(c => Insert(c, stored), _d.ContainsKey(stored.Key) ? 0 : 1);
        _d[stored.Key] = stored;
        return stored;
    }

    /// <summary>Vrai si le fichier est en lecture seule (attribut) ou absent.</summary>
    public bool IsReadOnly => !File.Exists(Path) || new FileInfo(Path).IsReadOnly;

    /// <summary>
    /// Écrit plusieurs articles en UNE transaction SQLite, après une copie de sauvegarde atomique <c>&lt;fichier&gt;.bak</c> (écrasée à chaque import).
    /// <paramref name="before"/> = état attendu de chaque article (nul : absent), contrôlé dans la transaction contre le fichier :
    /// écart → <see cref="StaleCatalogException"/>, rien d'écrit. Lecture seule → <see cref="InvalidOperationException"/>.
    /// </summary>
    public void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before)
    {
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(before);
        if (articles.Count != before.Count) throw new ArgumentException("autant d'états attendus que d'articles", nameof(before));
        foreach (var a in articles)
            if (ArticleValidator.Error(a) is { } e) throw new ArgumentException($"article invalide ({a?.Reference}) : {e}");
        if (articles.Select(a => a.Key).Distinct(StringComparer.Ordinal).Count() != articles.Count) throw new ArgumentException("référence en double", nameof(articles));
        if (IsReadOnly) throw new InvalidOperationException("la base d'articles est en lecture seule");
        if (articles.Count == 0) return;
        Backup();
        var now = _clock.GetUtcNow();
        var stored = articles.Select(a => a with { Updated = now }).ToList();
        using (var c = SqliteFile.Connect(Path, SqliteOpenMode.ReadWrite))
        using (var tx = c.BeginTransaction())
        {
            int added = 0;
            for (int i = 0; i < stored.Count; i++)
            {
                object? json;
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT json FROM articles WHERE key=$k";
                    cmd.Parameters.AddWithValue("$k", stored[i].Key);
                    json = cmd.ExecuteScalar();
                }
                Article? current = json is string s ? JsonSerializer.Deserialize<Article>(s, ArticleJson.Options) : null;
                bool same = current == null ? before[i] == null : before[i] != null && current with { Updated = null } == before[i]! with { Updated = null };
                if (!same) throw new StaleCatalogException(stored[i].Reference);
                if (current == null) added++;
                Insert(c, stored[i]);
            }
            if (added != 0)
                SqliteFile.Exec(c, "UPDATE meta SET value = CAST(CAST(value AS INTEGER) + $d AS TEXT) WHERE key='count'", ("$d", added));
            tx.Commit();
        }
        foreach (var a in stored) _d[a.Key] = a;
    }

    private void Backup()
    {
        var full = System.IO.Path.GetFullPath(Path);
        var tmp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var src = SqliteFile.Connect(full, SqliteOpenMode.ReadOnly))
            using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tmp, Pooling = false }.ToString()))
            {
                dst.Open();
                src.BackupDatabase(dst);
            }
            File.Move(tmp, full + ".bak", overwrite: true);
        }
        finally { SqliteFile.TryDelete(tmp); SqliteFile.TryDelete(tmp + "-journal"); }
    }

    public bool Remove(string reference)
    {
        var key = CatalogText.Key(reference);
        if (!_d.ContainsKey(key)) return false;
        Write(c => SqliteFile.Exec(c, "DELETE FROM articles WHERE key=$k", ("$k", key)), -1);
        _d.Remove(key);
        return true;
    }

    /// <summary>
    /// Fusionne un fichier d'articles en UNE transaction : tout ou rien. Devises renseignées et différentes →
    /// <see cref="LibraryValidationException"/> ; un catalogue sans devise adopte celle du fichier. Retourne le nombre d'articles ajoutés ou modifiés.
    /// </summary>
    public int Import(ArticleFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Currency.Length > 0 && file.Currency.Length > 0 && Currency != file.Currency)
            throw new LibraryValidationException([$"devise du fichier ({file.Currency}) différente de celle de la base ({Currency})"]);
        var errors = ArticleLibrary.Validate(file.Currency, file.Articles);
        if (errors.Count > 0) throw new LibraryValidationException(errors);
        var now = _clock.GetUtcNow();
        var changed = new List<Article>();
        foreach (var a in file.Articles)
            if (!(_d.TryGetValue(a.Key, out var ex) && ex with { Updated = null } == a with { Updated = null }))
                changed.Add(a with { Updated = a.Updated ?? now });
        var currency = Currency.Length == 0 ? file.Currency : Currency;
        var added = changed.Count(a => !_d.ContainsKey(a.Key));
        Write(c =>
        {
            foreach (var a in changed) Insert(c, a);
            if (currency != Currency) SetMeta(c, "currency", currency);
        }, added);
        foreach (var a in changed) _d[a.Key] = a;
        Currency = currency;
        return changed.Count;
    }

    /// <summary>Contenu actuel au format d'échange <c>voltcad-articles/1</c> (trié par clé à l'écriture).</summary>
    public ArticleFile ToFile() => new() { Currency = Currency, Articles = _d.Values.ToValueList() };

    private void Write(Action<SqliteConnection> action, int countDelta)
    {
        using var c = SqliteFile.Connect(Path, SqliteOpenMode.ReadWrite);
        using var tx = c.BeginTransaction();
        action(c);
        if (countDelta != 0)
            SqliteFile.Exec(c, "UPDATE meta SET value = CAST(CAST(value AS INTEGER) + $d AS TEXT) WHERE key='count'", ("$d", countDelta));
        tx.Commit();
    }

    private static void Insert(SqliteConnection c, Article a) =>
        SqliteFile.Exec(c, "INSERT INTO articles(key, family, manufacturer, supplier, obsolete, json) VALUES($k,$f,$m,$s,$o,$j) "
            + "ON CONFLICT(key) DO UPDATE SET family=$f, manufacturer=$m, supplier=$s, obsolete=$o, json=$j",
            ("$k", a.Key), ("$f", CatalogText.Fold(a.Family)), ("$m", CatalogText.Fold(a.Manufacturer)), ("$s", CatalogText.Fold(a.Supplier)),
            ("$o", a.Obsolete ? 1 : 0), ("$j", JsonSerializer.Serialize(a, ArticleJson.Options)));

    private static void SetMeta(SqliteConnection c, string key, string value) =>
        SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
}
