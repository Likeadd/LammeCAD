using System.Text;
using System.Text.Json;
using System.Globalization;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Infrastructure.Persistence;

/// <summary>Migration de schéma de la version <see cref="From"/> vers <c>From + 1</c> (exécutée dans une transaction).</summary>
public interface IMigration
{
    int From { get; }
    void Apply(SqliteConnection connection);
}

/// <summary>v0 (entités sans colonne folio_id ni meta) vers v1.</summary>
public sealed class MigrationV0ToV1 : IMigration
{
    public int From => 0;

    public void Apply(SqliteConnection c)
    {
        if (!SqliteFile.IsTable(c, "entities")) throw new ProjectCorruptedException("table entities absente");
        // Copie de migration issue d'un fichier non fiable : aucun déclencheur ne doit s'exécuter pendant les mises à jour.
        var triggers = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='trigger'";
            using var r = cmd.ExecuteReader();
            while (r.Read()) triggers.Add(r.GetString(0));
        }
        foreach (var t in triggers) SqliteFile.Exec(c, $"DROP TRIGGER \"{t.Replace("\"", "\"\"")}\"");
        bool hasFolio = false;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(entities)";
            using var r = cmd.ExecuteReader();
            while (r.Read()) hasFolio |= r.GetString(1) == "folio_id";
        }
        if (!hasFolio)
        {
            SqliteFile.Exec(c, "ALTER TABLE entities ADD COLUMN folio_id TEXT NULL");
            var rows = new List<(string Id, string Json)>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT id, length(CAST(json AS BLOB)), json FROM entities";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.GetInt64(1) > ProjectStore.MaxEntityJsonBytes) throw new ProjectCorruptedException($"entité {r.GetString(0)} : JSON supérieur à 16 Mo");
                    rows.Add((r.GetString(0), r.GetString(2)));
                }
            }
            foreach (var (id, json) in rows)
            {
                using var d = JsonDocument.Parse(json);
                if (d.RootElement.TryGetProperty("FolioId", out var f) && f.ValueKind == JsonValueKind.String)
                    SqliteFile.Exec(c, "UPDATE entities SET folio_id=$f WHERE id=$i", ("$f", f.GetString()), ("$i", id));
            }
        }
        ProjectStore.CreateSchemaObjects(c);
        SqliteFile.Exec(c, "INSERT OR REPLACE INTO meta(key,value) VALUES('format', 'lammecad-project')");
    }
}

/// <summary>v1 vers v2 : table des révisions (ADR-0011 § 2). Exécutée sur la copie temporaire : le fichier source n'est jamais migré en place.</summary>
public sealed class MigrationV1ToV2 : IMigration
{
    public int From => 1;

    public void Apply(SqliteConnection c) => ProjectStore.CreateRevisionsTable(c);
}

/// <summary>
/// v2 vers v3 : <b>aucun changement de schéma SQL</b>. La v3 marque le contenu JSON des entités : types ajoutés après la v2 (<c>embeddedSymbol</c>,
/// <c>imageAsset</c>, <c>projectMacro</c>, <c>networkSettings</c>, <c>titleBlockDefinition</c>, <c>layerDefinition</c>…) et membres ajoutés
/// (<c>Wire.Class</c>, <c>ProjectInfo.Revisions</c>…). Un lecteur v2 refuse un fichier v3 (« version plus récente ») au lieu de refuser une entité
/// inconnue ou, pire, d'ignorer un membre inconnu puis de l'effacer au réenregistrement. Un fichier v2 est lu tel quel.
/// </summary>
public sealed class MigrationV2ToV3 : IMigration
{
    public int From => 2;

    public void Apply(SqliteConnection c) { }
}

/// <summary>
/// v3 vers v4 : <b>aucun changement de schéma SQL</b>. La v4 marque le contenu JSON des entités : membre ajouté <c>LayoutView.Projection</c> (vues de côté et plan de
/// perçage de porte, P26 armoire), omis tant qu'il vaut la vue de face. Un lecteur v3 refuse un fichier v4 (« version plus récente ») au lieu d'ignorer le membre puis
/// de l'effacer au réenregistrement (ou de présenter une vue de côté comme une vue de face). Un fichier v3 est lu tel quel.
/// </summary>
public sealed class MigrationV3ToV4 : IMigration
{
    public int From => 3;

    public void Apply(SqliteConnection c) { }
}

/// <summary>
/// v4 vers v5 : <b>aucun changement de schéma SQL</b>. La v5 marque le contenu JSON des borniers V6 (ADR-0023) : membres ajoutés
/// <c>TerminalStrip.FirstLevel</c>/<c>LevelOrder</c>, <c>TerminalLevel.ExtraBridges</c>, <c>Terminal.BridgeRanksLeft</c>/<c>BridgeRanksRight</c>/<c>MaxWiresPerSide</c>.
/// Un lecteur v4 (v0.3.1) refuse un fichier v5 (« version plus récente ») au lieu d'ignorer ces membres puis de les effacer au réenregistrement.
/// Un fichier v4 est lu tel quel.
/// </summary>
public sealed class MigrationV4ToV5 : IMigration
{
    public int From => 4;

    public void Apply(SqliteConnection c) { }
}

/// <summary>Projet ouvert : document, journal des révisions et avertissements (révisions corrompues…).</summary>
public sealed record ProjectFile(ProjectDocument Document, RevisionLog Revisions, IReadOnlyList<string> Warnings)
{
    /// <summary>Version de schéma du fichier tel qu'il est sur disque (avant migration éventuelle).</summary>
    public int SchemaVersion { get; init; }
}

/// <summary>Fichier projet <c>.vcad</c> (SQLite). Écriture atomique, contrôle d'intégrité, migrations ordonnées.</summary>
/// <remarks>
/// Versions (<c>PRAGMA user_version</c>) : 0 (sans meta), 1 (meta, folio_id), 2 (révisions nommées), 3 (contenu JSON postérieur à la v2, schéma SQL
/// identique), 4 (membre JSON ajouté <c>LayoutView.Projection</c>, schéma SQL identique), 5 (membres JSON des borniers V6, schéma SQL identique). L'écriture produit <b>toujours</b> <see cref="CurrentVersion"/> : une version « minimale selon le contenu » supposerait une liste
/// exhaustive des types et membres inconnus des anciens lecteurs, et tout oubli ferait perdre des données en silence à un ancien lecteur qui
/// réenregistre. Lecture : version inférieure = migrations sur une copie temporaire (fichier d'origine intact) ; version supérieure =
/// <see cref="UnsupportedVersionException"/> (« version plus récente »), rien n'est lu ni écrit.
/// </remarks>
public static class ProjectStore
{
    public const int CurrentVersion = 5;
    /// <summary>Entités au plus dans un fichier ouvert en lecture seule (CLI).</summary>
    public const int MaxReadOnlyEntities = 2_000_000;
    public const string FormatName = "lammecad-project";
    public const int MaxEntityJsonBytes = 16 * 1024 * 1024;

    public static IReadOnlyList<IMigration> DefaultMigrations { get; } = new IMigration[] { new MigrationV0ToV1(), new MigrationV1ToV2(), new MigrationV2ToV3(), new MigrationV3ToV4(), new MigrationV4ToV5() };

    internal static void CreateSchemaObjects(SqliteConnection c)
    {
        SqliteFile.Exec(c, "CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT)");
        SqliteFile.Exec(c, "CREATE INDEX IF NOT EXISTS ix_entities_kind ON entities(kind)");
        SqliteFile.Exec(c, "CREATE INDEX IF NOT EXISTS ix_entities_folio ON entities(folio_id)");
    }

    internal static void CreateRevisionsTable(SqliteConnection c) =>
        SqliteFile.Exec(c, "CREATE TABLE revisions(id TEXT PRIMARY KEY, name TEXT NOT NULL, note TEXT NOT NULL, created_utc TEXT NOT NULL, author TEXT NOT NULL, " +
            "entity_count INTEGER NOT NULL, content_sha256 TEXT NOT NULL, payload BLOB NOT NULL)");

    /// <summary>
    /// Enregistre le projet. Les révisions déjà présentes dans le fichier de destination (s'il est lisible) sont <b>recopiées</b> : cette
    /// surcharge ne perd jamais de révision silencieusement. Pour modifier le journal, utiliser <see cref="Save(ProjectDocument, RevisionLog, string, Action{string}?)"/>.
    /// </summary>
    public static void Save(ProjectDocument doc, string path) => Save(doc, path, null);

    /// <summary>Enregistre le projet. <paramref name="onTempWritten"/> (diagnostic/tests) est appelé une fois le temporaire validé, avant le remplacement.</summary>
    public static void Save(ProjectDocument doc, string path, Action<string>? onTempWritten)
    {
        // L'état courant contient des changements non validés : l'écrire puis le déclarer « enregistré » mentirait après un rollback.
        if (doc.InTransaction) throw new InvalidOperationException("enregistrement impossible pendant une opération en cours");
        WriteAtomic(doc.Entities.ToList(), path, null, onTempWritten, ExistingRevisionRows(path));
        doc.MarkSaved();
    }

    /// <summary>Enregistre le projet et son journal de révisions ; marque document et journal « enregistrés ».</summary>
    public static void Save(ProjectDocument doc, RevisionLog revisions, string path, Action<string>? onTempWritten = null)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        if (doc.InTransaction) throw new InvalidOperationException("enregistrement impossible pendant une opération en cours");
        var rows = RowsOf(revisions, out var encoded);
        WriteAtomic(doc.Entities.ToList(), path, null, onTempWritten, rows);
        doc.MarkSaved();
        // contenus en mémoire remplacés par leur forme enregistrée (empreinte inchangée) ; le journal n'est plus « à enregistrer »
        foreach (var (id, row) in encoded) revisions.Rebind(id, new StoredRevisionContent(row, null), row.Payload.LongLength);
        revisions.MarkSaved();
    }

    /// <summary>
    /// Écrit l'état courant et le journal dans <paramref name="path"/> (atomique) <b>sans</b> rien déclarer « enregistré » : ni
    /// <see cref="ProjectDocument.MarkSaved"/>, ni <see cref="RevisionLog.MarkSaved"/>, ni <see cref="RevisionLog.Rebind"/>.
    /// Refusé pendant une transaction. Échec : destination inchangée, temporaire supprimé.
    /// </summary>
    public static void SaveCopy(ProjectDocument doc, RevisionLog revisions, string path, Action<string>? onTempWritten = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(revisions);
        if (doc.InTransaction) throw new InvalidOperationException("copie impossible pendant une opération en cours");
        WriteAtomic(doc.Entities.ToList(), path, null, onTempWritten, RowsOf(revisions, out _));
    }

    private sealed record EncodedPayload(byte[] Payload, string Sha256);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IRevisionContent, EncodedPayload> EncodedCache = new();

    /// <summary>Lignes à écrire pour un journal : charges utiles enregistrées réutilisées telles quelles ; révisions en mémoire encodées.</summary>
    internal static List<RevisionRow> RowsOf(RevisionLog revisions, out List<(Guid Id, RevisionRow Row)> encoded)
    {
        encoded = new List<(Guid, RevisionRow)>();
        var rows = new List<RevisionRow>();
        long total = 0;
        foreach (var e in revisions.Entries)
        {
            var i = e.Info;
            RevisionRow row;
            if (e.Content is StoredRevisionContent stored)
                row = stored.Row with { Id = i.Id.ToString("D"), Name = i.Name, Note = i.Note, Author = i.Author };
            else
            {
                if (i.Corrupted) throw new InvalidDataException($"révision « {i.Name} » corrompue sans contenu");
                // encodage mis en cache par contenu : la copie de récupération périodique ne recompresse pas les révisions inchangées
                if (!EncodedCache.TryGetValue(e.Content, out var cached))
                {
                    var (p, h) = RevisionCodec.Encode(e.Content.Load());
                    EncodedCache.Add(e.Content, cached = new EncodedPayload(p, h));
                }
                var (payload, sha) = (cached.Payload, cached.Sha256);
                if (!string.Equals(sha, i.ContentSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"révision « {i.Name} » : empreinte incohérente");
                row = new RevisionRow(i.Id.ToString("D"), i.Name, i.Note, i.CreatedUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), i.Author,
                    i.EntityCount, sha, payload);
                encoded.Add((i.Id, row));
            }
            if (row.Payload.LongLength > RevisionCodec.MaxCompressedBytes)
                throw new InvalidDataException($"révision « {i.Name} » : charge utile de plus de 256 Mio, supprimez des révisions");
            total += row.Payload.LongLength;
            rows.Add(row);
        }
        if (total > RevisionService.MaxTotalBytes) throw new InvalidDataException("volume des révisions supérieur à 1 Gio : supprimez des révisions");
        return rows;
    }

    /// <summary>
    /// Révisions du fichier de destination s'il existe et est lisible (sinon aucune) : recopiées à l'enregistrement. Une table hors limites
    /// est <b>refusée</b> plutôt qu'écrasée en silence ; les identifiants en double sont rendus uniques.
    /// </summary>
    private static List<RevisionRow> ExistingRevisionRows(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > SqliteFile.MaxFileBytes) return new List<RevisionRow>();
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            if (!SqliteFile.IsTable(c, "revisions")) return new List<RevisionRow>();
            CheckRevisionLimits(c, path);
            return UniqueIds(ReadRows(c), out _);
        }
        catch (ProjectCorruptedException ex) { throw new InvalidDataException($"enregistrement refusé : {ex.Message}", ex); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new List<RevisionRow>(); }
    }

    /// <summary>Écriture sans toucher à l'état « enregistré » du document (copie de récupération).</summary>
    internal static void WriteAtomic(IReadOnlyCollection<Entity> entities, string path, IReadOnlyDictionary<string, string>? extraMeta, Action<string>? onTempWritten,
        IReadOnlyList<RevisionRow>? revisions = null)
    {
        SqliteFile.AtomicWrite(path, c =>
        {
            SqliteFile.Exec(c, "CREATE TABLE entities(id TEXT PRIMARY KEY, kind TEXT NOT NULL, folio_id TEXT NULL, json TEXT NOT NULL)");
            CreateRevisionsTable(c);
            // fichier temporaire neuf : cache de pages large (64 Mio au plus) pour les insertions en masse
            SqliteFile.Exec(c, "PRAGMA cache_size = -65536");
            using var tx = c.BeginTransaction();
            // une seule requête préparée pour toutes les entités (l'analyse SQL par ligne dominait l'enregistrement des grands projets)
            using (var insert = c.CreateCommand())
            {
                insert.CommandText = "INSERT INTO entities(id, kind, folio_id, json) VALUES($i,$k,$f,$j)";
                var pi = insert.Parameters.Add("$i", SqliteType.Text);
                var pk = insert.Parameters.Add("$k", SqliteType.Text);
                var pf = insert.Parameters.Add("$f", SqliteType.Text);
                var pj = insert.Parameters.Add("$j", SqliteType.Text);
                insert.Prepare();
                foreach (var e in entities)
                {
                    var json = DomainJson.Serialize(e);
                    if (Encoding.UTF8.GetByteCount(json) > MaxEntityJsonBytes)
                        throw new InvalidDataException($"entité {e.Id} : JSON supérieur à 16 Mo refusé");
                    pi.Value = e.Id.ToString();
                    pk.Value = KindOf(json);
                    pf.Value = (object?)(e as FolioEntity)?.FolioId.ToString() ?? DBNull.Value;
                    pj.Value = json;
                    insert.ExecuteNonQuery();
                }
            }
            // index secondaires construits une fois les lignes écrites (un seul tri) plutôt que tenus à jour à chaque insertion ; même schéma
            CreateSchemaObjects(c);
            void Meta(string k, string v) => SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES($k,$v)", ("$k", k), ("$v", v));
            Meta("format", FormatName);
            Meta("app_version", typeof(ProjectStore).Assembly.GetName().Version?.ToString() ?? "0");
            Meta("saved_utc", DateTime.UtcNow.ToString("O"));
            Meta("entity_count", entities.Count.ToString());
            foreach (var r in revisions ?? Array.Empty<RevisionRow>())
                SqliteFile.Exec(c, "INSERT INTO revisions(id, name, note, created_utc, author, entity_count, content_sha256, payload) VALUES($i,$n,$o,$d,$a,$c,$h,$p)",
                    ("$i", r.Id), ("$n", r.Name), ("$o", r.Note), ("$d", r.CreatedUtc), ("$a", r.Author), ("$c", r.EntityCount), ("$h", r.Sha256), ("$p", r.Payload));
            if (extraMeta != null) foreach (var kv in extraMeta) Meta(kv.Key, kv.Value);
            tx.Commit();
            SqliteFile.Exec(c, $"PRAGMA user_version = {CurrentVersion}");
        }, onTempWritten);
    }

    /// <summary>
    /// Discriminant « $kind » du JSON d'une entité. System.Text.Json l'écrit en première propriété : lu sans analyser le reste
    /// (sinon, analyse complète, comme avant).
    /// </summary>
    internal static string KindOf(string json)
    {
        var r = new Utf8JsonReader(Encoding.UTF8.GetBytes(json.Length > 512 ? json[..512] : json), isFinalBlock: false, state: default);
        if (r.Read() && r.TokenType == JsonTokenType.StartObject && r.Read() && r.TokenType == JsonTokenType.PropertyName && r.ValueTextEquals("$kind")
            && r.Read() && r.TokenType == JsonTokenType.String)
            return r.GetString()!;
        using var d = JsonDocument.Parse(json);
        return d.RootElement.GetProperty("$kind").GetString()!;
    }

    public static ProjectDocument Open(string path) => Open(path, DefaultMigrations, CurrentVersion);

    /// <summary>Ouvre un projet. Si des migrations sont nécessaires elles sont appliquées à une copie temporaire : le fichier d'origine n'est modifié qu'au prochain Save.</summary>
    public static ProjectDocument Open(string path, IEnumerable<IMigration> migrations, int targetVersion)
    {
        var doc = new ProjectDocument();
        try { doc.Load(ReadAll(path, migrations, targetVersion, false, int.MaxValue).Entities); }
        catch (InvalidDataException ex) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
        return doc;
    }

    /// <summary>Ouvre un projet avec son journal de révisions (une révision illisible est marquée corrompue et signalée ; le projet s'ouvre).</summary>
    public static ProjectFile OpenProject(string path) => OpenProject(path, DefaultMigrations, CurrentVersion, true, int.MaxValue);

    /// <summary>
    /// Ouverture <b>en lecture seule</b> (CLI) : connexion SQLite en lecture seule, aucun verrou pris, aucun fichier créé à côté du projet
    /// (un fichier déclarant le mode WAL est lu sur une copie temporaire, hors de son dossier). Au plus <see cref="MaxReadOnlyEntities"/> entités.
    /// </summary>
    /// <param name="path">Fichier .vcad.</param>
    /// <param name="withRevisions">Faux : les révisions ne sont pas lues (journal vide).</param>
    public static ProjectFile OpenReadOnly(string path, bool withRevisions = true) =>
        OpenProject(path, DefaultMigrations, CurrentVersion, withRevisions, MaxReadOnlyEntities, snapshot: true);

    internal static ProjectFile OpenProject(string path, IEnumerable<IMigration> migrations, int targetVersion, bool withRevisions, int maxEntities, bool snapshot = false)
    {
        var doc = new ProjectDocument();
        ReadResult r;
        try
        {
            r = ReadAll(path, migrations, targetVersion, withRevisions, maxEntities, snapshot);
            doc.Load(r.Entities);
        }
        catch (InvalidDataException ex) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
        return new ProjectFile(doc, new RevisionLog(r.Revisions), r.Warnings) { SchemaVersion = r.SchemaVersion };
    }

    /// <summary>Métadonnées (clé/valeur) d'un fichier projet, sans charger les entités.</summary>
    public static IReadOnlyDictionary<string, string> ReadMeta(string path)
    {
        try
        {
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            var d = new Dictionary<string, string>();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM meta";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (!r.IsDBNull(0) && !r.IsDBNull(1)) d[r.GetString(0)] = r.GetString(1);
            return d;
        }
        catch (Exception ex) when (IsCorruption(ex)) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
    }

    private sealed record ReadResult(List<Entity> Entities, List<RevisionEntry> Revisions, List<string> Warnings, int SchemaVersion);

    private static ReadResult ReadAll(string path, IEnumerable<IMigration> migrations, int target, bool withRevisions, int maxEntities, bool snapshot = false)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("projet introuvable", path);
        if (new FileInfo(path).Length > SqliteFile.MaxFileBytes) throw new InvalidDataException("fichier supérieur à 2 Go refusé");
        string? temp = null;
        try
        {
            var source = path;
            // lecture sur une copie (aucun verrou sur le projet : l'interface peut l'enregistrer pendant l'analyse) ; un journal chaud
            // à côté du fichier n'est pas copié : la lecture directe le signale (base en cours d'écriture) au lieu de lire un état incohérent
            if (IsWalFile(path) || (snapshot && !File.Exists(path + "-journal"))) { temp = CopyToTemp(path); source = temp; }
            var version = ReadVersion(source);
            if (version > target) throw new UnsupportedVersionException(version, target);
            if (version < target)
            {
                var migrated = Path.Combine(Path.GetTempPath(), $"lammecad-migrate-{Guid.NewGuid():N}.vcad");
                File.Copy(source, migrated);
                var previous = temp;
                temp = migrated;
                if (previous != null) TryDeleteWithSidecars(previous);
                Migrate(migrated, version, target, migrations.ToDictionary(m => m.From));
                source = migrated;
            }
            return Read(source, path, withRevisions, maxEntities, version);
        }
        catch (Exception ex) when (IsCorruption(ex)) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
        finally
        {
            if (temp != null) TryDeleteWithSidecars(temp);
        }
    }

    private static void TryDeleteWithSidecars(string temp)
    {
        foreach (var f in new[] { temp, temp + "-journal", temp + "-wal", temp + "-shm" })
            try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>En-tête SQLite : octets 18 et 19 = 2 pour le mode WAL (lecture directe possible seulement si le fichier peut créer -wal/-shm).</summary>
    private static bool IsWalFile(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var h = new byte[20];
            return f.Read(h, 0, 20) == 20 && (h[18] == 2 || h[19] == 2);
        }
        catch (IOException) { return false; }
    }

    private static string CopyToTemp(string path)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"lammecad-read-{Guid.NewGuid():N}.vcad");
        using (var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            src.CopyTo(dst);
        return temp;
    }

    /// <summary>
    /// Toute exception levée en lisant un fichier non fiable (SQLite, JSON, colonne NULL, cast…) signale un fichier corrompu,
    /// sauf les erreurs d'accès au disque et les exceptions déjà typées.
    /// </summary>
    internal static bool IsCorruption(Exception ex) =>
        ex is not (ProjectCorruptedException or UnsupportedVersionException or IOException or UnauthorizedAccessException or OutOfMemoryException);

    private static int ReadVersion(string path)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        SqliteFile.CheckIntegrity(c);
        return Convert.ToInt32(SqliteFile.Scalar(c, "PRAGMA user_version"));
    }

    private static void Migrate(string file, int from, int target, Dictionary<int, IMigration> byFrom)
    {
        using var c = SqliteFile.Connect(file, SqliteOpenMode.ReadWrite);
        for (int v = from; v < target; v++)
        {
            if (!byFrom.TryGetValue(v, out var m)) throw new ProjectCorruptedException($"aucune migration depuis la version {v}");
            using var tx = c.BeginTransaction();
            m.Apply(c);
            SqliteFile.Exec(c, $"PRAGMA user_version = {v + 1}");
            tx.Commit();
        }
    }

    private static ReadResult Read(string file, string displayPath, bool withRevisions, int maxEntities, int schemaVersion)
    {
        ReadHook?.Invoke(file);
        using var c = SqliteFile.Connect(file, SqliteOpenMode.ReadOnly);
        if (!SqliteFile.IsTable(c, "meta") || !SqliteFile.IsTable(c, "entities"))
            throw new ProjectCorruptedException($"{displayPath} n'est pas un projet LammeCAD (tables meta/entities absentes)");
        var meta = new Dictionary<string, string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM meta";
            using var r = cmd.ExecuteReader();
            while (r.Read()) meta[r.GetString(0)] = r.GetString(1);
        }
        if (!meta.TryGetValue("format", out var fmt) || fmt != FormatName)
            throw new ProjectCorruptedException($"{displayPath} n'est pas un projet LammeCAD");
        if (maxEntities != int.MaxValue && SqliteFile.Scalar(c, "SELECT count(*) FROM entities") is long total && total > maxEntities)
            throw new InvalidDataException($"plus de {maxEntities} entités : fichier trop volumineux");

        var list = new List<Entity>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, kind, length(CAST(json AS BLOB)), json FROM entities";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetString(0);
                if (r.GetInt64(2) > MaxEntityJsonBytes) throw new ProjectCorruptedException($"entité {id} : JSON supérieur à 16 Mo");
                try
                {
                    var e = DomainJson.Deserialize(r.GetString(3));
                    if (e.Id.ToString() != id) throw new JsonException("identifiant incohérent");
                    list.Add(e);
                }
                catch (Exception ex) when (IsCorruption(ex))
                {
                    throw new ProjectCorruptedException($"entité {id} illisible : {ex.Message}", ex);
                }
            }
        }
        if (meta.TryGetValue("entity_count", out var n) && int.TryParse(n, out var count) && count != list.Count)
            throw new ProjectCorruptedException($"{list.Count} entités lues sur {count} attendues");

        var revisions = new List<RevisionEntry>();
        var warnings = new List<string>();
        // clés d'identité de macro (P26b) invalides (ex. position de pose hors bornes écrite par une version antérieure) : écartées, le projet s'ouvre
        list = ProjectDocument.WithoutInvalidIdentityKeys(list, out var droppedKeys);
        if (droppedKeys > 0) warnings.Add(Text.Format("p26b.read.identitydropped", droppedKeys));
        if (withRevisions && schemaVersion >= 2 && SqliteFile.IsTable(c, "revisions"))
        {
            // limites appliquées avant toute lecture de charge utile (hors du try : un fichier hors limites est refusé, pas dégradé en avertissement)
            CheckRevisionLimits(c, displayPath);
            try
            {
                long budget = OpenVerifyBudgetBytes;
                var rows = UniqueIds(ReadRows(c), out var duplicates);
                for (int i = 0; i < rows.Count; i++) revisions.Add(ToEntry(rows[i], duplicates.Contains(i), ref budget, warnings));
            }
            catch (Exception ex) when (IsCorruption(ex))
            {
                warnings.Add($"table des révisions illisible : {ex.Message}");
            }
        }
        return new ReadResult(list, revisions, warnings, schemaVersion);
    }

    /// <summary>Hook de diagnostic/tests : fichier réellement lu (copie ou original).</summary>
    internal static Action<string>? ReadHook;
    /// <summary>Limites de la table des révisions (modifiables par les tests : collection non parallèle).</summary>
    internal static int MaxRevisionRows = RevisionService.MaxRevisions;
    internal static long MaxRevisionRowBytes = RevisionCodec.MaxCompressedBytes;
    internal static long MaxRevisionTotalBytes = RevisionService.MaxTotalBytes;
    /// <summary>Budget global de décompression de la vérification d'empreinte à l'ouverture ; au-delà, vérifiée à l'emploi.</summary>
    internal static long OpenVerifyBudgetBytes = 256L * 1024 * 1024;

    /// <summary>Refuse une table de plus de 200 lignes, de plus de 256 Mio par charge utile ou de plus de 1 Gio au total (lu avant les charges utiles).</summary>
    private static void CheckRevisionLimits(SqliteConnection c, string displayPath)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*), coalesce(sum(length(payload)), 0), coalesce(max(length(payload)), 0) FROM revisions";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return;
        long count = r.GetInt64(0), total = r.GetInt64(1), max = r.GetInt64(2);
        if (count > MaxRevisionRows) throw new ProjectCorruptedException($"{displayPath} : {count} révisions (limite {MaxRevisionRows}) : table des révisions refusée");
        if (max > MaxRevisionRowBytes) throw new ProjectCorruptedException($"{displayPath} : une révision dépasse 256 Mio : table des révisions refusée");
        if (total > MaxRevisionTotalBytes) throw new ProjectCorruptedException($"{displayPath} : volume des révisions supérieur à 1 Gio : table des révisions refusée");
    }

    /// <summary>Lit la table des révisions (octets de charge utile compris) ; les limites ont été vérifiées par <see cref="CheckRevisionLimits"/>.</summary>
    private static List<RevisionRow> ReadRows(SqliteConnection c)
    {
        var rows = new List<RevisionRow>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, note, created_utc, author, entity_count, content_sha256, payload FROM revisions ORDER BY created_utc, rowid";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string S(int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "";
            var payload = r.IsDBNull(7) || r.GetValue(7) is not byte[] b ? Array.Empty<byte>() : b;
            long count = r.IsDBNull(5) ? 0 : r.GetInt64(5);
            rows.Add(new RevisionRow(S(0), S(1), S(2), S(3), S(4), count, S(6), payload));
        }
        return rows;
    }

    /// <summary>
    /// Identifiants uniques (comparés comme GUID : casse et mise en forme ignorées ; identifiant illisible comparé tel quel).
    /// Une ligne dont l'identifiant a déjà été vu reçoit un identifiant neuf ; son indice est rendu dans <paramref name="duplicates"/>.
    /// </summary>
    private static List<RevisionRow> UniqueIds(List<RevisionRow> rows, out HashSet<int> duplicates)
    {
        duplicates = new HashSet<int>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            var key = Guid.TryParse(rows[i].Id, out var g) ? g.ToString("D") : rows[i].Id;
            if (seen.Add(key)) continue;
            duplicates.Add(i);
            string fresh;
            do fresh = Guid.NewGuid().ToString("D"); while (!seen.Add(fresh));
            rows[i] = rows[i] with { Id = fresh };
        }
        return rows;
    }

    /// <summary>
    /// Métadonnées validées ; décompression bornée et empreinte vérifiées dès l'ouverture dans la limite d'un budget global
    /// (<paramref name="budget"/>) ; au-delà, l'empreinte est vérifiée à l'emploi (<see cref="StoredRevisionContent.Load"/>).
    /// </summary>
    private static RevisionEntry ToEntry(RevisionRow row, bool duplicate, ref long budget, List<string> warnings)
    {
        string? reason = null;
        Guid id = Guid.Empty;
        DateTimeOffset created = default;
        if (duplicate) { reason = "identifiant en double"; Guid.TryParse(row.Id, out id); }
        else if (!Guid.TryParse(row.Id, out id)) reason = "identifiant illisible";
        else if (!DateTimeOffset.TryParseExact(row.CreatedUtc, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created)) reason = "date illisible";
        else if (row.Name.Trim().Length is < 1 or > RevisionService.MaxNameLength || row.Name.Any(char.IsControl)) reason = "nom invalide";
        else if (row.Note.Length > RevisionService.MaxNoteLength) reason = "note trop longue";
        else if (row.Payload.Length == 0) reason = "charge utile absente";
        else if (budget > 0)
        {
            try { budget -= RevisionCodec.DecodeVerified(row.Payload, row.Sha256, Math.Min(RevisionCodec.MaxDecompressedBytes, budget)).LongLength; }
            catch (DecompressionBudgetException) { budget = 0; }   // vérifiée à l'emploi
            catch (InvalidDataException ex) { reason = ex.Message; }
        }
        // identifiant illisible : identifiant neuf (réécrit à l'enregistrement, jamais deux révisions de même identifiant)
        if (id == Guid.Empty) id = Guid.NewGuid();
        var info = new RevisionInfo(id, row.Name, row.Note, created, row.Author, (int)Math.Clamp(row.EntityCount, 0, int.MaxValue),
            row.Sha256, reason != null, reason, row.Payload.LongLength);
        if (reason != null) warnings.Add($"révision « {row.Name} » corrompue : {reason}");
        return new RevisionEntry(info, new StoredRevisionContent(row, reason));
    }
}
