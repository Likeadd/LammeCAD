using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using VoltCAD.Application.Documents;
using VoltCAD.Domain.Entities;

namespace VoltCAD.Infrastructure.Persistence;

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
        SqliteFile.Exec(c, "INSERT OR REPLACE INTO meta(key,value) VALUES('format', 'voltcad-project')");
    }
}

/// <summary>Fichier projet <c>.vcad</c> (SQLite). Écriture atomique, contrôle d'intégrité, migrations ordonnées.</summary>
public static class ProjectStore
{
    public const int CurrentVersion = 1;
    public const string FormatName = "voltcad-project";
    public const int MaxEntityJsonBytes = 16 * 1024 * 1024;

    public static IReadOnlyList<IMigration> DefaultMigrations { get; } = new IMigration[] { new MigrationV0ToV1() };

    internal static void CreateSchemaObjects(SqliteConnection c)
    {
        SqliteFile.Exec(c, "CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT)");
        SqliteFile.Exec(c, "CREATE INDEX IF NOT EXISTS ix_entities_kind ON entities(kind)");
        SqliteFile.Exec(c, "CREATE INDEX IF NOT EXISTS ix_entities_folio ON entities(folio_id)");
    }

    public static void Save(ProjectDocument doc, string path) => Save(doc, path, null);

    /// <summary>Enregistre le projet. <paramref name="onTempWritten"/> (diagnostic/tests) est appelé une fois le temporaire validé, avant le remplacement.</summary>
    public static void Save(ProjectDocument doc, string path, Action<string>? onTempWritten)
    {
        // L'état courant contient des changements non validés : l'écrire puis le déclarer « enregistré » mentirait après un rollback.
        if (doc.InTransaction) throw new InvalidOperationException("enregistrement impossible pendant une opération en cours");
        WriteAtomic(doc.Entities.ToList(), path, null, onTempWritten);
        doc.MarkSaved();
    }

    /// <summary>Écriture sans toucher à l'état « enregistré » du document (copie de récupération).</summary>
    internal static void WriteAtomic(IReadOnlyCollection<Entity> entities, string path, IReadOnlyDictionary<string, string>? extraMeta, Action<string>? onTempWritten)
    {
        SqliteFile.AtomicWrite(path, c =>
        {
            SqliteFile.Exec(c, "CREATE TABLE entities(id TEXT PRIMARY KEY, kind TEXT NOT NULL, folio_id TEXT NULL, json TEXT NOT NULL)");
            CreateSchemaObjects(c);
            using var tx = c.BeginTransaction();
            foreach (var e in entities)
            {
                var json = DomainJson.Serialize(e);
                if (Encoding.UTF8.GetByteCount(json) > MaxEntityJsonBytes)
                    throw new InvalidDataException($"entité {e.Id} : JSON supérieur à 16 Mo refusé");
                SqliteFile.Exec(c, "INSERT INTO entities(id, kind, folio_id, json) VALUES($i,$k,$f,$j)",
                    ("$i", e.Id.ToString()), ("$k", KindOf(json)), ("$f", (e as FolioEntity)?.FolioId.ToString()), ("$j", json));
            }
            void Meta(string k, string v) => SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES($k,$v)", ("$k", k), ("$v", v));
            Meta("format", FormatName);
            Meta("app_version", typeof(ProjectStore).Assembly.GetName().Version?.ToString() ?? "0");
            Meta("saved_utc", DateTime.UtcNow.ToString("O"));
            Meta("entity_count", entities.Count.ToString());
            if (extraMeta != null) foreach (var kv in extraMeta) Meta(kv.Key, kv.Value);
            tx.Commit();
            SqliteFile.Exec(c, $"PRAGMA user_version = {CurrentVersion}");
        }, onTempWritten);
    }

    private static string KindOf(string json)
    {
        using var d = JsonDocument.Parse(json);
        return d.RootElement.GetProperty("$kind").GetString()!;
    }

    public static ProjectDocument Open(string path) => Open(path, DefaultMigrations, CurrentVersion);

    /// <summary>Ouvre un projet. Si des migrations sont nécessaires elles sont appliquées à une copie temporaire : le fichier d'origine n'est modifié qu'au prochain Save.</summary>
    public static ProjectDocument Open(string path, IEnumerable<IMigration> migrations, int targetVersion)
    {
        var doc = new ProjectDocument();
        try { doc.Load(ReadEntities(path, migrations, targetVersion)); }
        catch (InvalidDataException ex) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
        return doc;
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

    private static List<Entity> ReadEntities(string path, IEnumerable<IMigration> migrations, int target)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("projet introuvable", path);
        if (new FileInfo(path).Length > SqliteFile.MaxFileBytes) throw new InvalidDataException("fichier supérieur à 2 Go refusé");
        string? temp = null;
        try
        {
            var source = path;
            var version = ReadVersion(path);
            if (version > target) throw new UnsupportedVersionException(version, target);
            if (version < target)
            {
                temp = Path.Combine(Path.GetTempPath(), $"voltcad-migrate-{Guid.NewGuid():N}.vcad");
                File.Copy(path, temp);
                Migrate(temp, version, target, migrations.ToDictionary(m => m.From));
                source = temp;
            }
            return Read(source, path);
        }
        catch (Exception ex) when (IsCorruption(ex)) { throw new ProjectCorruptedException($"{path} : {ex.Message}", ex); }
        finally
        {
            if (temp != null)
                foreach (var f in new[] { temp, temp + "-journal", temp + "-wal", temp + "-shm" })
                    try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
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

    private static List<Entity> Read(string file, string displayPath)
    {
        using var c = SqliteFile.Connect(file, SqliteOpenMode.ReadOnly);
        if (!SqliteFile.IsTable(c, "meta") || !SqliteFile.IsTable(c, "entities"))
            throw new ProjectCorruptedException($"{displayPath} n'est pas un projet VoltCAD (tables meta/entities absentes)");
        var meta = new Dictionary<string, string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM meta";
            using var r = cmd.ExecuteReader();
            while (r.Read()) meta[r.GetString(0)] = r.GetString(1);
        }
        if (!meta.TryGetValue("format", out var fmt) || fmt != FormatName)
            throw new ProjectCorruptedException($"{displayPath} n'est pas un projet VoltCAD");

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
        return list;
    }
}
