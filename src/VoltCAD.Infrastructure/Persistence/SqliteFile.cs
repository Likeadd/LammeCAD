using Microsoft.Data.Sqlite;

namespace VoltCAD.Infrastructure.Persistence;

/// <summary>Le fichier n'est pas une base valide ou est endommagé.</summary>
public sealed class ProjectCorruptedException : Exception
{
    public ProjectCorruptedException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Le fichier a été écrit par une version plus récente de l'application.</summary>
public sealed class UnsupportedVersionException : Exception
{
    public UnsupportedVersionException(int found, int supported)
        : base($"version de fichier {found} non prise en charge (maximum {supported}) : mettre l'application à jour")
    {
        Found = found; Supported = supported;
    }

    public int Found { get; }
    public int Supported { get; }
}

/// <summary>Utilitaires SQLite partagés : connexion sans pool (le fichier reste remplaçable sous Windows) et écriture atomique.</summary>
internal static class SqliteFile
{
    public const long MaxFileBytes = 2L * 1024 * 1024 * 1024;

    public static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    public static void Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public static void CheckIntegrity(SqliteConnection c)
    {
        var r = Scalar(c, "PRAGMA integrity_check") as string;
        if (r != "ok") throw new ProjectCorruptedException($"contrôle d'intégrité échoué : {r}");
    }

    /// <summary>Écrit dans un fichier temporaire voisin, le contrôle, puis remplace la cible. En cas d'échec la cible est intacte et le temporaire supprimé.</summary>
    public static void AtomicWrite(string path, Action<SqliteConnection> fill, Action<string>? onTempWritten)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $"{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var c = Connect(tmp, SqliteOpenMode.ReadWriteCreate))
            {
                Exec(c, "PRAGMA journal_mode=DELETE");
                fill(c);
                CheckIntegrity(c);
            }
            if (new FileInfo(tmp).Length > MaxFileBytes) throw new InvalidDataException("fichier supérieur à 2 Go refusé");
            onTempWritten?.Invoke(tmp);
            if (File.Exists(full)) File.Replace(tmp, full, null);
            else File.Move(tmp, full);
        }
        finally
        {
            foreach (var f in new[] { tmp, tmp + "-journal" })
                try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
