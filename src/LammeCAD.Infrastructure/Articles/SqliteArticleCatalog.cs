using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>
/// Catalogue d'articles persistant dans un <c>.vlib</c> SQLite : <c>articles(key PK, family, manufacturer, supplier, obsolete, json)</c>,
/// index sur famille / fabricant / fournisseur. Les articles sont chargés en mémoire à l'ouverture (<see cref="ArticleSearch"/> sert de
/// recherche) ; chaque <see cref="Upsert"/>/<see cref="Remove"/>/<see cref="Import"/>/<see cref="UpsertMany(IReadOnlyList{Article}, IReadOnlyList{Article?}, CatalogVersionInfo, string)"/>/<see cref="Rollback"/>
/// est écrit dans UNE transaction SQLite avant de modifier la mémoire (un échec d'écriture laisse le catalogue inchangé). Chaque écriture
/// effective ajoute sa VERSION (<c>catalog_versions</c>) et ses lignes d'historique (<c>catalog_history</c>) dans cette même transaction
/// (ADR-0019 § 1). Non thread-safe (comme <see cref="InMemoryArticleCatalog"/>).
/// </summary>
public sealed class SqliteArticleCatalog : IArticleCatalogEditor
{
    public const string FormatName = "lammecad-articles-library";
    /// <summary>Taille maximale du JSON d'une ligne (entrée non fiable).</summary>
    public const int MaxRowBytes = 1024 * 1024;
    /// <summary>
    /// Version du schéma écrite par cette version : 1 = fichier sans méta « schema » (historique), 2 = méta présente. Migration : à la première
    /// écriture effective, le fichier passe à la version courante dans la même transaction, sans toucher aux articles ; un fichier plus récent est refusé.
    /// </summary>
    public const int CurrentSchema = 2;

    private const int MaxLabel = 500, MaxSource = 260, MaxProfile = 64;

    private readonly TimeProvider _clock;
    private readonly SortedDictionary<string, Article> _d;
    private readonly List<CatalogVersion> _versions;
    private string _historyError = "";

    private SqliteArticleCatalog(string path, string currency, IEnumerable<Article> articles, TimeProvider? clock, List<CatalogVersion>? versions = null, string historyError = "")
    {
        Path = path;
        Currency = currency;
        _clock = clock ?? TimeProvider.System;
        _d = new SortedDictionary<string, Article>(articles.ToDictionary(a => a.Key, StringComparer.Ordinal), StringComparer.Ordinal);
        _versions = versions ?? [];
        _historyError = historyError;
    }

    /// <summary>Version du schéma du fichier lu (1 si absente) ; égale à <see cref="CurrentSchema"/> après la première écriture.</summary>
    public int FileSchema { get; private set; } = CurrentSchema;

    /// <summary>
    /// Motif de la lecture seule (nul : écriture permise). Posé à l'ouverture si la méta « schema » est illisible, ou par une écriture qui découvre dans sa
    /// transaction une méta illisible ou plus récente (autre instance, version future) : toute écriture suivante est refusée (<see cref="ProjectCorruptedException"/>).
    /// </summary>
    public string? ReadOnlyReason { get; private set; }

    /// <summary>
    /// Version du schéma d'une méta « schema » : absente = 1 (fichier historique) ; sinon un TEXTE de 1 à 9 chiffres décimaux ASCII, sans signe ni espace, ≥ 1.
    /// Toute autre valeur (nombre décimal, signe, espace, BLOB, dépassement…) rend 0 et décrit le problème : elle n'est jamais prise pour un fichier historique.
    /// </summary>
    internal static int ParseSchema(object? raw, out string? problem)
    {
        problem = null;
        if (raw == null || raw is DBNull) return 1;
        if (raw is not string text) { problem = "valeur non textuelle"; return 0; }
        if (text.Length is 0 or > 9 || !text.All(char.IsAsciiDigit)) { problem = $"« {(text.Length > 20 ? text[..20] + "…" : text)} »"; return 0; }
        var v = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        if (v < 1) { problem = $"« {text} »"; return 0; }
        return v;
    }

    private static string Newer(string path, int schema) =>
        $"{path} a été créé par une version plus récente de LammeCAD (schéma {schema}, pris en charge : {CurrentSchema})";

    // ------------------------------------------------------------------ modèle ETIM importé (table additive, sans changement de schéma)

    /// <summary>
    /// Modèle ETIM importé par l'utilisateur (vide : aucun). Stocké dans les tables facultatives <c>etim_classes</c> et méta <c>etim_*</c> : un fichier sans ces
    /// tables reste valide, un lecteur qui les ignore aussi ; le schéma (<see cref="CurrentSchema"/>) et l'historique des articles ne changent pas.
    /// </summary>
    public EtimModel Etim { get; private set; } = EtimModel.Empty;

    /// <summary>Lignes ETIM illisibles à l'ouverture (ignorées) : motif, sinon vide. Le catalogue d'articles reste utilisable.</summary>
    public string EtimWarning { get; private set; } = "";

    /// <summary>
    /// Remplace le modèle ETIM du fichier par <paramref name="model"/> (UNE transaction ; modèle vide : tables vidées). Aucun article n'est touché, aucune version
    /// n'est journalisée. Lecture seule → <see cref="InvalidOperationException"/> ; schéma illisible ou plus récent → <see cref="ProjectCorruptedException"/>.
    /// </summary>
    public void SetEtimModel(EtimModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Classes.Count > EtimModel.MaxClasses) throw new ArgumentException($"plus de {EtimModel.MaxClasses} classes", nameof(model));
        foreach (var (code, info) in model.Classes)
        {
            if (EtimModel.NormalizeCode(code) != code || info.Code != code) throw new ArgumentException($"classe ETIM invalide : « {code} »", nameof(model));
            if (EtimModel.LabelError(info.Label) is { } why) throw new ArgumentException($"classe ETIM {code} : {why}", nameof(model));
        }
        if (IsReadOnly) throw new InvalidOperationException(ReadOnlyReason ?? "la base d'articles est en lecture seule");
        using var c = SqliteFile.Connect(Path, SqliteOpenMode.ReadWrite);
        InTransaction(c, () =>
        {
            var schema = ParseSchema(SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='schema'"), out var problem);
            if (problem != null) throw new ProjectCorruptedException($"{Path} : version du schéma illisible ({problem}) ; rien n'a été écrit");
            if (schema > CurrentSchema) throw new ProjectCorruptedException(Newer(Path, schema) + " ; rien n'a été écrit");
            SqliteFile.Exec(c, "CREATE TABLE IF NOT EXISTS etim_classes(code TEXT PRIMARY KEY, label TEXT NOT NULL)");
            SqliteFile.Exec(c, "DELETE FROM etim_classes");
            foreach (var (code, info) in model.Classes)
                SqliteFile.Exec(c, "INSERT INTO etim_classes(code, label) VALUES($c,$l)", ("$c", code), ("$l", info.Label));
            SetMeta(c, "etim", "1");
            SetMeta(c, "etim_source", Cut(FileNameOnly(model.Source), MaxSource));
            SetMeta(c, "etim_count", model.Classes.Count.ToString(CultureInfo.InvariantCulture));
        });
        Etim = new EtimModel(Cut(FileNameOnly(model.Source), MaxSource), new SortedDictionary<string, EtimClassInfo>(model.Classes.ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal));
        EtimWarning = "";
    }

    private static (EtimModel Model, string Warning) ReadEtim(SqliteConnection c)
    {
        if (!SqliteFile.IsTable(c, "etim_classes")) return (EtimModel.Empty, "");
        var map = new SortedDictionary<string, EtimClassInfo>(StringComparer.Ordinal);
        int bad = 0;
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT code, label FROM etim_classes ORDER BY code LIMIT $n";
            cmd.Parameters.AddWithValue("$n", EtimModel.MaxClasses + 1);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var code = r.IsDBNull(0) ? null : EtimModel.NormalizeCode(r.GetString(0));
                var label = r.IsDBNull(1) ? null : r.GetString(1);
                if (code == null || r.GetString(0) != code || EtimModel.LabelError(label) != null || map.Count >= EtimModel.MaxClasses) { bad++; continue; }
                map[code] = new EtimClassInfo(code, label!);
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidCastException)
        {
            return (EtimModel.Empty, "table ETIM illisible : " + ex.Message);
        }
        var source = SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='etim_source'") as string ?? "";
        return (new EtimModel(Cut(source, MaxSource), map), bad > 0 ? $"{bad} ligne(s) ETIM illisible(s) ignorée(s)" : "");
    }

    public IReadOnlyList<CatalogVersion> Versions => _versions.AsReadOnly();
    public bool HistoryUsable => _historyError.Length == 0;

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
        CatalogVersion? created = null;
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
            SetMeta(c, "schema", CurrentSchema.ToString(CultureInfo.InvariantCulture));
            SetMeta(c, "count", list.Count.ToString(CultureInfo.InvariantCulture));
            EnsureHistoryTables(c);
            var now = (clock ?? TimeProvider.System).GetUtcNow();
            created = new CatalogVersion(InsertVersion(c, new CatalogVersionInfo(CatalogChangeKind.Create, "Création du catalogue"), now, list.Count, 0, 0, 0),
                now, CatalogChangeKind.Create, "Création du catalogue", "", "", list.Count, 0, 0, 0);
            tx.Commit();
        }, null);
        return new SqliteArticleCatalog(path, currency, list, clock, [created!]);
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
                throw new ProjectCorruptedException($"{path} n'est pas une base d'articles LammeCAD");
            var currency = SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='currency'") as string ?? "";
            var schema = ParseSchema(SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='schema'"), out var schemaProblem);
            if (schema > CurrentSchema)
                throw new ProjectCorruptedException(Newer(path, schema));
            string? readOnly = schemaProblem == null ? null : $"{path} : version du schéma illisible ({schemaProblem}) ; base ouverte en lecture seule, aucune écriture";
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
            var (versions, historyError) = ReadHistory(c);
            var (etim, etimWarning) = ReadEtim(c);
            return new SqliteArticleCatalog(path, currency, list, clock, versions, historyError) { FileSchema = schema, ReadOnlyReason = readOnly, Etim = etim, EtimWarning = etimWarning };
        }
        catch (Exception ex) when (ProjectStore.IsCorruption(ex) && ex is not (LibraryValidationException or ProjectCorruptedException))
        {
            throw new ProjectCorruptedException($"{path} : {ex.Message}", ex);
        }
    }

    /// <summary>Ajoute ou remplace l'article de même clé (même règle de date que <see cref="InMemoryArticleCatalog.Upsert"/>) ; article invalide → <see cref="ArgumentException"/>. Une version <see cref="CatalogChangeKind.Edit"/> si le contenu change.</summary>
    public Article Upsert(Article article)
    {
        if (ArticleValidator.Error(article) is { } e) throw new ArgumentException($"article invalide ({article?.Reference}) : {e}");
        if (_d.TryGetValue(article.Key, out var ex) && ex with { Updated = null } == article with { Updated = null }) return ex;
        var stored = article with { Updated = _clock.GetUtcNow() };
        var label = _d.ContainsKey(stored.Key) ? $"Modification de l'article {stored.Reference}" : $"Ajout de l'article {stored.Reference}";
        Commit(new CatalogVersionInfo(CatalogChangeKind.Edit, label), [(stored.Key, stored)], null, null);
        return _d.TryGetValue(stored.Key, out var current) ? current : stored;
    }

    /// <summary>Vrai si le fichier est en lecture seule (attribut), absent, ou si une méta de schéma illisible ou plus récente interdit l'écriture (<see cref="ReadOnlyReason"/>).</summary>
    public bool IsReadOnly => ReadOnlyReason != null || !File.Exists(Path) || new FileInfo(Path).IsReadOnly;

    /// <summary>Surcharge historique de <see cref="UpsertMany(IReadOnlyList{Article}, IReadOnlyList{Article?}, CatalogVersionInfo, string)"/> : version <see cref="CatalogChangeKind.ImportTable"/>.</summary>
    public void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before) =>
        UpsertMany(articles, before, new CatalogVersionInfo(CatalogChangeKind.ImportTable, "Import de tableur"));

    /// <summary>
    /// Écrit plusieurs articles et leur version en UNE transaction SQLite, après une copie de sauvegarde atomique <c>&lt;fichier&gt;.bak</c> (écrasée à chaque import).
    /// <paramref name="before"/> = état attendu de chaque article (nul : absent), contrôlé dans la transaction contre le fichier :
    /// écart → <see cref="StaleCatalogException"/>, rien d'écrit. Lecture seule → <see cref="InvalidOperationException"/>.
    /// <paramref name="currency"/> non vide : devise adoptée si le catalogue n'en a pas, sinon identique (<see cref="LibraryValidationException"/>).
    /// </summary>
    public void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before, CatalogVersionInfo info, string currency = "")
    {
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(info);
        if (articles.Count != before.Count) throw new ArgumentException("autant d'états attendus que d'articles", nameof(before));
        foreach (var a in articles)
            if (ArticleValidator.Error(a) is { } e) throw new ArgumentException($"article invalide ({a?.Reference}) : {e}");
        if (articles.Select(a => a.Key).Distinct(StringComparer.Ordinal).Count() != articles.Count) throw new ArgumentException("référence en double", nameof(articles));
        if (IsReadOnly) throw new InvalidOperationException(ReadOnlyReason ?? "la base d'articles est en lecture seule");
        if (currency.Length > 0 && Currency.Length > 0 && currency != Currency)
            throw new LibraryValidationException([$"devise du fichier ({currency}) différente de celle de la base ({Currency})"]);
        if (articles.Count == 0) return;
        Backup();
        var now = _clock.GetUtcNow();
        Commit(info, articles.Select(a => (a.Key, (Article?)(a with { Updated = now }))).ToList(), before, currency.Length > 0 && Currency.Length == 0 ? currency : null);
    }

    /// <summary>
    /// Applique un plan de retour arrière : état attendu contrôlé dans la transaction (<see cref="StaleCatalogException"/>), articles rétablis À L'IDENTIQUE
    /// (date comprise), nouvelle version <see cref="CatalogChangeKind.Rollback"/> (le retour est lui-même réversible). Plan vide : aucune version.
    /// Plan refusé, historique illisible ou lecture seule → <see cref="InvalidOperationException"/>.
    /// </summary>
    public void Rollback(CatalogRollbackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsRefused) throw new InvalidOperationException(plan.Refusals[0]);
        if (!HistoryUsable) throw new InvalidOperationException("l'historique du catalogue est illisible : retour arrière impossible");
        if (IsReadOnly) throw new InvalidOperationException(ReadOnlyReason ?? "la base d'articles est en lecture seule");
        if (plan.Expected.Count != plan.Upserts.Count + plan.Deletes.Count) throw new ArgumentException("états attendus incohérents avec le plan", nameof(plan));
        if (plan.Upserts.Count + plan.Deletes.Count == 0) return;
        foreach (var a in plan.Upserts)
            if (ArticleValidator.Error(a) is { } e) throw new InvalidOperationException($"retour arrière refusé : article invalide dans l'historique ({a?.Reference}) : {e}");
        var changes = plan.Upserts.Select(a => (a.Key, (Article?)a)).Concat(plan.Deletes.Select(k => (k, (Article?)null))).ToList();
        Backup();
        Commit(new CatalogVersionInfo(CatalogChangeKind.Rollback, $"Retour à la version {plan.Target}"), changes, plan.Expected, null);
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
                SqliteFile.ApplyDurability(dst);
                src.BackupDatabase(dst);
            }
            File.Move(tmp, full + ".bak", overwrite: true);
        }
        finally { SqliteFile.TryDelete(tmp); SqliteFile.TryDelete(tmp + "-journal"); }
    }

    public bool Remove(string reference)
    {
        var key = CatalogText.Key(reference);
        if (!_d.TryGetValue(key, out var ex)) return false;
        Commit(new CatalogVersionInfo(CatalogChangeKind.Delete, $"Suppression de l'article {ex.Reference}"), [(key, null)], null, null);
        return true;
    }

    /// <summary>
    /// Fusionne un fichier d'articles en UNE transaction : tout ou rien, version <see cref="CatalogChangeKind.ImportJson"/>. Devises renseignées et différentes →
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
        if (changed.Count > 0) Backup();
        Commit(new CatalogVersionInfo(CatalogChangeKind.ImportJson, "Import JSON"), changed.Select(a => (a.Key, (Article?)a)).ToList(), null, currency != Currency ? currency : null);
        return changed.Count;
    }

    /// <summary>Contenu actuel au format d'échange <c>lammecad-articles/1</c> (trié par clé à l'écriture).</summary>
    public ArticleFile ToFile() => new() { Currency = Currency, Articles = _d.Values.ToValueList() };

    // ------------------------------------------------------------------ journal de versions (ADR-0019 § 1)

    /// <summary>
    /// Cœur de toute écriture : UNE transaction (<c>BEGIN IMMEDIATE</c>) qui relit l'état réel de chaque clé dans le fichier, contrôle l'état attendu
    /// (<paramref name="expected"/>, parallèle à <paramref name="changes"/> ; écart → <see cref="StaleCatalogException"/>), n'écrit que les changements
    /// EFFECTIFS, puis la version, les lignes d'historique, le compteur et la rétention. Aucun changement effectif : aucune version.
    /// La mémoire n'est modifiée qu'après le <c>COMMIT</c>.
    /// </summary>
    private void Commit(CatalogVersionInfo info, IReadOnlyList<(string Key, Article? After)> changes, IReadOnlyList<Article?>? expected, string? newCurrency)
    {
        var applied = new List<(string Key, Article? Before, Article? After)>();
        var observed = new List<(string Key, Article? Current)>();
        CatalogVersion? version = null;
        if (ReadOnlyReason != null) throw new ProjectCorruptedException(ReadOnlyReason);
        int fileSchema = 0;
        try
        {
            using var c = SqliteFile.Connect(Path, SqliteOpenMode.ReadWrite);
            InTransaction(c, () =>
            {
                // la méta est relue sous le verrou d'écriture : une autre instance ou une version future a pu monter le schéma depuis l'ouverture
                fileSchema = ParseSchema(SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='schema'"), out var problem);
                if (problem != null) throw new SchemaRefusal($"{Path} : version du schéma illisible ({problem}) ; base passée en lecture seule, rien n'a été écrit");
                if (fileSchema > CurrentSchema) throw new SchemaRefusal(Newer(Path, fileSchema) + " ; base passée en lecture seule, rien n'a été écrit");
                for (int i = 0; i < changes.Count; i++)
                {
                    var (key, after) = changes[i];
                    var before = ReadRow(c, key);
                    if (expected != null && !CatalogRollback.Same(before, expected[i])) throw new StaleCatalogException(after?.Reference ?? before?.Reference ?? key);
                    if (!CatalogRollback.Same(before, after)) applied.Add((key, before, after));
                    else observed.Add((key, before));
                }
                if (applied.Count == 0) return;
                if (newCurrency != null) SetMeta(c, "currency", newCurrency);
                if (fileSchema < CurrentSchema) SetMeta(c, "schema", CurrentSchema.ToString(CultureInfo.InvariantCulture));   // montée seulement, jamais de rétrogradation
                EnsureHistoryTables(c);
                int added = applied.Count(x => x.Before == null), removed = applied.Count(x => x.After == null);
                int obsoleted = applied.Count(x => x.Before is { Obsolete: false } && x.After is { Obsolete: true });
                int changed = applied.Count - added - removed - obsoleted;
                var now = _clock.GetUtcNow();
                var id = InsertVersion(c, info, now, added, changed, obsoleted, removed);
                version = new CatalogVersion(id, now, info.Kind, Cut(info.Label, MaxLabel), Cut(FileNameOnly(info.Source), MaxSource), Cut(info.Profile, MaxProfile), added, changed, obsoleted, removed);
                foreach (var (key, before, after) in applied)
                {
                    if (after != null) Insert(c, after);
                    else SqliteFile.Exec(c, "DELETE FROM articles WHERE key=$k", ("$k", key));
                    SqliteFile.Exec(c, "INSERT INTO catalog_history(version, key, before_json, after_json) VALUES($v,$k,$b,$a)", ("$v", id), ("$k", key),
                        ("$b", before == null ? null : JsonSerializer.Serialize(before, ArticleJson.Options)), ("$a", after == null ? null : JsonSerializer.Serialize(after, ArticleJson.Options)));
                }
                if (added != removed)
                    SqliteFile.Exec(c, "UPDATE meta SET value = CAST(CAST(value AS INTEGER) + $d AS TEXT) WHERE key='count'", ("$d", added - removed));
                SqliteFile.Exec(c, "DELETE FROM catalog_versions WHERE id NOT IN (SELECT id FROM catalog_versions ORDER BY id DESC LIMIT $n)", ("$n", CatalogRollback.MaxVersions));
                SqliteFile.Exec(c, "DELETE FROM catalog_history WHERE version NOT IN (SELECT id FROM catalog_versions)");
            });
        }
        catch (SchemaRefusal ex)
        {
            ReadOnlyReason = ex.Message;
            throw new ProjectCorruptedException(ex.Message);
        }
        foreach (var (key, _, after) in applied)
            if (after != null) _d[key] = after; else _d.Remove(key);
        // le fichier fait foi : une clé déjà dans l'état voulu (autre instance) est recalée en mémoire
        foreach (var (key, current) in observed)
            if (current != null) _d[key] = current; else _d.Remove(key);
        if (newCurrency != null && applied.Count > 0) Currency = newCurrency;
        if (applied.Count > 0) FileSchema = Math.Max(fileSchema, CurrentSchema);
        if (version != null)
        {
            _versions.Add(version);
            if (_versions.Count > CatalogRollback.MaxVersions) _versions.RemoveRange(0, _versions.Count - CatalogRollback.MaxVersions);
        }
    }

    /// <summary>Refus d'écriture levé dans la transaction (annulée) quand la méta « schema » relue est illisible ou plus récente.</summary>
    private sealed class SchemaRefusal(string message) : Exception(message);

    private static void InTransaction(SqliteConnection c, Action body)
    {
        SqliteFile.Exec(c, "BEGIN IMMEDIATE");
        try
        {
            body();
            SqliteFile.Exec(c, "COMMIT");
        }
        catch
        {
            try { SqliteFile.Exec(c, "ROLLBACK"); } catch (SqliteException) { /* SQLite a déjà annulé la transaction */ }
            throw;
        }
    }

    private static Article? ReadRow(SqliteConnection c, string key)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT json FROM articles WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        if (cmd.ExecuteScalar() is not string json) return null;
        try { return JsonSerializer.Deserialize<Article>(json, ArticleJson.Options); }
        catch (JsonException ex) { throw new ProjectCorruptedException($"article {key} illisible : {ex.Message}", ex); }
    }

    private static void EnsureHistoryTables(SqliteConnection c)
    {
        SqliteFile.Exec(c, "CREATE TABLE IF NOT EXISTS catalog_versions(id INTEGER PRIMARY KEY, created_utc TEXT NOT NULL, kind TEXT NOT NULL, label TEXT NOT NULL, source TEXT NOT NULL, profile TEXT NOT NULL, added INTEGER NOT NULL, changed INTEGER NOT NULL, obsoleted INTEGER NOT NULL, removed INTEGER NOT NULL)");
        SqliteFile.Exec(c, "CREATE TABLE IF NOT EXISTS catalog_history(version INTEGER NOT NULL, key TEXT NOT NULL, before_json TEXT, after_json TEXT, PRIMARY KEY(version, key))");
        SetMeta(c, "history", "1");
    }

    private static long InsertVersion(SqliteConnection c, CatalogVersionInfo info, DateTimeOffset now, int added, int changed, int obsoleted, int removed)
    {
        SqliteFile.Exec(c, "INSERT INTO catalog_versions(created_utc, kind, label, source, profile, added, changed, obsoleted, removed) VALUES($t,$k,$l,$s,$p,$a,$c,$o,$r)",
            ("$t", now.ToString("O", CultureInfo.InvariantCulture)), ("$k", info.Kind.ToString()), ("$l", Cut(info.Label, MaxLabel)),
            ("$s", Cut(FileNameOnly(info.Source), MaxSource)), ("$p", Cut(info.Profile, MaxProfile)), ("$a", added), ("$c", changed), ("$o", obsoleted), ("$r", removed));
        return (long)SqliteFile.Scalar(c, "SELECT last_insert_rowid()")!;
    }

    /// <summary>Nom de fichier seul : jamais de chemin complet dans le catalogue (séparateurs des deux plates-formes).</summary>
    private static string FileNameOnly(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var i = s.LastIndexOfAny(['\\', '/']);
        return i >= 0 ? s[(i + 1)..] : s;
    }

    private static string Cut(string? s, int max) => s == null ? "" : s.Length > max ? s[..max] : s;

    /// <summary>Lit le journal. Toute anomalie (ids non croissants, nature ou date illisible, ligne d'historique invalide) → historique inutilisable, jamais d'exception.</summary>
    private static (List<CatalogVersion> Versions, string Error) ReadHistory(SqliteConnection c)
    {
        var versions = new List<CatalogVersion>();
        try
        {
            if (!SqliteFile.IsTable(c, "catalog_versions")) return (versions, SqliteFile.IsTable(c, "catalog_history") ? "table des versions absente" : "");
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT id, created_utc, kind, label, source, profile, added, changed, obsoleted, removed FROM catalog_versions ORDER BY id";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    long id = r.GetInt64(0);
                    if (versions.Count > 0 && id <= versions[^1].Id) return (versions, "numéros de version non croissants");
                    if (!DateTimeOffset.TryParseExact(r.GetString(1), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created)) return (versions, $"date illisible (version {id})");
                    if (!Enum.TryParse<CatalogChangeKind>(r.GetString(2), out var kind) || !Enum.IsDefined(kind)) return (versions, $"nature inconnue (version {id})");
                    int a = r.GetInt32(6), ch = r.GetInt32(7), o = r.GetInt32(8), rm = r.GetInt32(9);
                    if (a < 0 || ch < 0 || o < 0 || rm < 0) return (versions, $"compteur négatif (version {id})");
                    versions.Add(new CatalogVersion(id, created, kind, Cut(r.GetString(3), MaxLabel), Cut(r.GetString(4), MaxSource), Cut(r.GetString(5), MaxProfile), a, ch, o, rm));
                }
            }
            if (!SqliteFile.IsTable(c, "catalog_history")) return (versions, versions.Count > 0 ? "table d'historique absente" : "");
            var ids = versions.Select(v => v.Id).ToHashSet();
            using var h = c.CreateCommand();
            h.CommandText = "SELECT version, key, length(CAST(before_json AS BLOB)), length(CAST(after_json AS BLOB)), before_json IS NULL, after_json IS NULL, "
                + "CASE WHEN before_json IS NULL THEN 1 ELSE json_valid(before_json) END, CASE WHEN after_json IS NULL THEN 1 ELSE json_valid(after_json) END FROM catalog_history";
            using var hr = h.ExecuteReader();
            while (hr.Read())
            {
                long v = hr.GetInt64(0);
                var key = hr.GetString(1);
                if (!ids.Contains(v)) return (versions, $"ligne d'historique orpheline (version {v})");
                if (key.Length == 0 || CatalogText.Key(key) != key) return (versions, $"clé non pliée « {Cut(key, 40)} » (version {v})");
                if (hr.GetInt64(4) != 0 && hr.GetInt64(5) != 0) return (versions, $"ligne d'historique vide (version {v})");
                if ((!hr.IsDBNull(2) && hr.GetInt64(2) > MaxRowBytes) || (!hr.IsDBNull(3) && hr.GetInt64(3) > MaxRowBytes)) return (versions, $"ligne d'historique trop grosse (version {v})");
                if (hr.GetInt64(6) == 0 || hr.GetInt64(7) == 0) return (versions, $"JSON invalide dans l'historique (version {v})");
            }
            return (versions, "");
        }
        catch (Exception ex) when (ex is SqliteException or InvalidCastException or FormatException or OverflowException or InvalidOperationException)
        {
            return (versions, "journal illisible : " + ex.Message);
        }
    }

    /// <summary>Changements des versions &gt; <paramref name="target"/>, triés (version, clé). Ligne illisible → historique marqué inutilisable et <see cref="CatalogHistoryException"/>.</summary>
    public IReadOnlyList<CatalogChange> ChangesAfter(long target) => ReadChanges("version > $v", target);

    /// <summary>Changements de la seule version <paramref name="version"/>.</summary>
    public IReadOnlyList<CatalogChange> ChangesOf(long version) => ReadChanges("version = $v", version);

    private IReadOnlyList<CatalogChange> ReadChanges(string where, long v)
    {
        if (!HistoryUsable) throw new CatalogHistoryException("historique du catalogue illisible : " + _historyError);
        var list = new List<CatalogChange>();
        try
        {
            using var c = SqliteFile.Connect(Path, SqliteOpenMode.ReadOnly);
            if (!SqliteFile.IsTable(c, "catalog_history")) return list;
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT version, key, before_json, after_json, length(CAST(before_json AS BLOB)), length(CAST(after_json AS BLOB)) FROM catalog_history WHERE {where} ORDER BY version, key";
            cmd.Parameters.AddWithValue("$v", v);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = r.GetString(1);
                if ((!r.IsDBNull(4) && r.GetInt64(4) > MaxRowBytes) || (!r.IsDBNull(5) && r.GetInt64(5) > MaxRowBytes)) throw new InvalidDataException("ligne d'historique trop grosse");
                var before = r.IsDBNull(2) ? null : JsonSerializer.Deserialize<Article>(r.GetString(2), ArticleJson.Options) ?? throw new JsonException("article nul");
                var after = r.IsDBNull(3) ? null : JsonSerializer.Deserialize<Article>(r.GetString(3), ArticleJson.Options) ?? throw new JsonException("article nul");
                if ((before != null && before.Key != key) || (after != null && after.Key != key)) throw new InvalidDataException($"clé incohérente « {key} »");
                if (before != null && ArticleValidator.Error(before) is { } be) throw new InvalidDataException($"article invalide ({key}) : {be}");
                if (after != null && ArticleValidator.Error(after) is { } ae) throw new InvalidDataException($"article invalide ({key}) : {ae}");
                list.Add(new CatalogChange(r.GetInt64(0), key, before, after));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or SqliteException or InvalidCastException or ArgumentException)
        {
            _historyError = ex.Message;
            throw new CatalogHistoryException("historique du catalogue illisible : " + ex.Message, ex);
        }
        return list;
    }

    private static void Insert(SqliteConnection c, Article a) =>
        SqliteFile.Exec(c, "INSERT INTO articles(key, family, manufacturer, supplier, obsolete, json) VALUES($k,$f,$m,$s,$o,$j) "
            + "ON CONFLICT(key) DO UPDATE SET family=$f, manufacturer=$m, supplier=$s, obsolete=$o, json=$j",
            ("$k", a.Key), ("$f", CatalogText.Fold(a.Family)), ("$m", CatalogText.Fold(a.Manufacturer)), ("$s", CatalogText.Fold(a.Supplier)),
            ("$o", a.Obsolete ? 1 : 0), ("$j", JsonSerializer.Serialize(a, ArticleJson.Options)));

    private static void SetMeta(SqliteConnection c, string key, string value) =>
        SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
}
