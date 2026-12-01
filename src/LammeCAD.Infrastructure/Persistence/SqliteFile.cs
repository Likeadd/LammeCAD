using Microsoft.Data.Sqlite;

namespace LammeCAD.Infrastructure.Persistence;

/// <summary>Le fichier n'est pas une base valide ou est endommagé.</summary>
public sealed class ProjectCorruptedException : Exception
{
    public ProjectCorruptedException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Le fichier a été écrit par une version plus récente de l'application.</summary>
public sealed class UnsupportedVersionException : Exception
{
    public UnsupportedVersionException(int found, int supported)
        : base($"fichier enregistré par une version plus récente de LammeCAD (format {found}, ce logiciel lit jusqu'au format {supported}) : mettre l'application à jour")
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

    /// <summary>
    /// Tests seulement (<c>InternalsVisibleTo</c>) : pas de synchronisation disque pour les connexions du flux asynchrone courant, quand un test
    /// vérifie un contenu et non la durabilité (des milliers d'écritures). Jamais posé en production.
    /// </summary>
    internal static readonly AsyncLocal<bool> SkipDiskSync = new();

    internal static void ApplyDurability(SqliteConnection c)
    {
        if (SkipDiskSync.Value) Exec(c, "PRAGMA synchronous=OFF");
    }

    public static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        // Fichier non fiable : les vues/déclencheurs du fichier ne peuvent appeler que des fonctions sans effet de bord.
        Exec(c, "PRAGMA trusted_schema=OFF");
        ApplyDurability(c);
        return c;
    }

    /// <summary>Vrai si <paramref name="name"/> est une table (et non une vue, potentiellement coûteuse ou récursive).</summary>
    public static bool IsTable(SqliteConnection c, string name)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        return cmd.ExecuteScalar() is long n && n > 0;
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
        bool replacing = false;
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
            replacing = true;
            ReplaceFile(tmp, full);
        }
        finally
        {
            // Une fois le remplacement entamé, le temporaire n'est supprimé que si la cible existe : sinon il est peut-être la seule copie restante.
            if (!replacing || File.Exists(full)) TryDelete(tmp);
            TryDelete(tmp + "-journal");
        }
    }

    /// <summary>
    /// Remplace <paramref name="target"/> par <paramref name="replacement"/> (même dossier). <c>File.Replace</c> avec copie de
    /// sauvegarde : si le remplacement échoue après avoir déplacé la cible (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2), la cible est
    /// reconstituée (nouvelle version, sinon ancienne) ; aucune copie n'est supprimée tant que la cible n'existe pas.
    /// Quelques tentatives espacées absorbent les verrous transitoires (antivirus, indexeur).
    /// <paramref name="replace"/> : point d'injection pour les tests (défaut <see cref="File.Replace(string, string, string?, bool)"/>).
    /// </summary>
    internal static void ReplaceFile(string replacement, string target, Action<string, string, string>? replace = null)
    {
        if (!File.Exists(target)) { File.Move(replacement, target); return; }
        replace ??= (r, t, b) => File.Replace(r, t, b, ignoreMetadataErrors: true);
        var bak = replacement + ".bak";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                replace(replacement, target, bak);
                TryDelete(bak);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(target))
                {
                    TryDelete(bak);
                    if (attempt < 3) { Thread.Sleep(150 * attempt); continue; }
                    throw;
                }
                if (TryMove(replacement, target)) { TryDelete(bak); return; }   // nouvelle version en place malgré l'erreur
                if (TryMove(bak, target)) throw new IOException($"remplacement de {target} impossible : version précédente restaurée", ex);
                throw new IOException($"remplacement de {target} impossible ; copies conservées : {replacement}, {bak}", ex);
            }
        }
    }

    private static bool TryMove(string from, string to)
    {
        if (!File.Exists(from)) return false;
        try { File.Move(from, to); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static void TryDelete(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
