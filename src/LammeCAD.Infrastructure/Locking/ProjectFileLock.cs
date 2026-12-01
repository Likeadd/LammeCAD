namespace LammeCAD.Infrastructure.Locking;

/// <summary>
/// Verrou de projet : fichier <c>.lock</c> voisin, ouvert en écriture exclusive pendant toute la session.
/// Le système libère le verrou à la mort du processus ; un <c>.lock</c> orphelin n'empêche donc pas l'ouverture.
/// </summary>
public sealed class ProjectFileLock : IDisposable
{
    private FileStream? _stream;

    private ProjectFileLock(FileStream s, string path) { _stream = s; LockPath = path; }

    public string LockPath { get; }

    public static string LockPathFor(string projectPath) => projectPath + ".lock";

    /// <summary>Prend le verrou ; <c>null</c> si un autre processus (ou une autre instance) le détient.</summary>
    public static ProjectFileLock? TryAcquire(string projectPath)
    {
        var path = LockPathFor(projectPath);
        FileStream? s = null;
        try
        {
            s = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1, FileOptions.DeleteOnClose);
            s.SetLength(0);
            var owner = System.Text.Encoding.UTF8.GetBytes($"{Environment.UserName}@{Environment.MachineName} pid={Environment.ProcessId} {DateTime.UtcNow:O}");
            s.Write(owner);
            s.Flush();
            return new ProjectFileLock(s, path);
        }
        catch (IOException) { s?.Dispose(); return null; }
        catch (UnauthorizedAccessException) { s?.Dispose(); return null; }
    }

    /// <summary>Description du détenteur (lecture seule), ou <c>null</c> si inconnu.</summary>
    public static string? ReadOwner(string projectPath)
    {
        try
        {
            using var f = new FileStream(LockPathFor(projectPath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(f);
            return r.ReadToEnd();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _stream = null;
    }
}
