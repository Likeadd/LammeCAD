using System.Security.Cryptography;
using System.Text;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.Infrastructure.Recovery;

/// <summary>Copie de récupération détectée au démarrage. <see cref="SourcePath"/> est vide pour un document jamais enregistré.</summary>
public sealed record RecoveryEntry(string AutosavePath, string SourcePath, DateTime SavedUtc)
{
    /// <summary>Nombre d'entités de la copie (méta <c>entity_count</c>) ; 0 si absent.</summary>
    public int EntityCount { get; init; }
}

/// <summary>
/// Copies périodiques dans <c>%LOCALAPPDATA%\LammeCAD\autosave</c> ; ne modifie jamais l'état « enregistré » du document.
/// Une instance (= une session d'application) possède les copies qu'elle écrit : un fichier <c>.owner</c> voisin est tenu ouvert
/// en exclusivité jusqu'à <see cref="Discard"/> ou <see cref="Dispose"/> (le système le libère si le processus meurt).
/// Les copies possédées par une autre instance vivante ne sont ni proposées ni supprimées.
/// Un document jamais enregistré a une copie propre à la session (deux instances ne s'écrasent pas).
/// </summary>
public sealed class AutosaveManager : IDisposable
{
    private const string SourceKey = "source_path";
    /// <summary>Heure de l'instantané (et non de la fin d'écriture) : c'est elle qu'on compare à la date du fichier d'origine.</summary>
    private const string SnapshotKey = "snapshot_utc";
    private readonly string _dir;
    private readonly string _session = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, FileStream> _owned = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Copies orphelines de documents sans fichier effectivement <b>ouvertes</b> par l'utilisateur (<see cref="Adopt"/>) : <c>Discard(null)</c> les retire aussi. Une copie seulement listée n'est jamais adoptée.</summary>
    private readonly HashSet<string> _adoptedUntitled = new(StringComparer.OrdinalIgnoreCase);
    // toutes les opérations sur les fichiers de copie passent par ce verrou ; _generation change à chaque suppression (écriture en retard abandonnée)
    private readonly object _gate = new();
    private long _generation;
    private int _writing;

    public AutosaveManager(string? directory = null)
    {
        _dir = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD", "autosave");
    }

    private string FileFor(string? projectPath)
    {
        var key = projectPath == null ? "untitled:" + _session : Path.GetFullPath(projectPath).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(_dir, hash + ".autosave.vcad");
    }

    private static string OwnerFile(string autosave) => autosave + ".owner";

    /// <summary>Écrit la copie de récupération (atomique). <paramref name="projectPath"/> nul = document jamais enregistré.</summary>
    /// <exception cref="IOException">La copie de ce projet appartient à une autre instance vivante.</exception>
    public string Write(ProjectDocument doc, string? projectPath) => Write(doc, null, projectPath);

    /// <summary>Copie de récupération avec le journal des révisions (une récupération après plantage ne les perd pas). Ni le document ni le journal ne sont marqués « enregistrés ».</summary>
    public string Write(ProjectDocument doc, RevisionLog? revisions, string? projectPath)
    {
        var snapshot = Snapshot(doc, revisions, projectPath);
        lock (_gate) return WriteLocked(snapshot);
    }

    /// <summary>
    /// Même copie, écrite <b>hors du fil de l'interface</b> : l'instantané (entités immuables, révisions) est pris tout de suite, sur le fil appelant ;
    /// la sérialisation et l'écriture se font en arrière-plan. Une écriture déjà en cours : rien n'est relancé (tâche nulle, la prochaine échéance réessaiera).
    /// <see cref="Discard"/>, <see cref="DiscardEntry"/> et <see cref="Dispose"/> attendent la fin d'une écriture en cours : une copie supprimée
    /// n'est jamais recréée par une écriture en retard (elle serait proposée à tort au prochain démarrage).
    /// </summary>
    public Task<string>? WriteInBackground(ProjectDocument doc, RevisionLog? revisions, string? projectPath)
    {
        if (Interlocked.CompareExchange(ref _writing, 1, 0) != 0) return null;
        try
        {
            var snapshot = Snapshot(doc, revisions, projectPath);
            long generation = Volatile.Read(ref _generation);
            return Task.Run(() =>
            {
                try
                {
                    lock (_gate)
                        // un Discard passé entre l'instantané et l'écriture : la copie n'a plus lieu d'être
                        return generation == _generation ? WriteLocked(snapshot) : snapshot.File;
                }
                finally { Volatile.Write(ref _writing, 0); }
            });
        }
        catch
        {
            Volatile.Write(ref _writing, 0);
            throw;
        }
    }

    private sealed record WriteSnapshot(string File, List<Entity> Entities, string Source, List<RevisionRow>? Revisions, DateTime TakenUtc);

    private WriteSnapshot Snapshot(ProjectDocument doc, RevisionLog? revisions, string? projectPath) =>
        // ponytail: pendant une transaction ouverte la copie contient l'état en cours (valide entité par entité) ; sans effet sur IsDirty.
        new(FileFor(projectPath), doc.Entities.ToList(), projectPath == null ? "" : Path.GetFullPath(projectPath),
            revisions == null ? null : ProjectStore.RowsOf(revisions, out _), DateTime.UtcNow);

    private string WriteLocked(WriteSnapshot s)
    {
        if (!_owned.ContainsKey(s.File))
        {
            Directory.CreateDirectory(_dir);
            _owned[s.File] = new FileStream(OwnerFile(s.File), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        ProjectStore.WriteAtomic(s.Entities, s.File, new Dictionary<string, string> { [SourceKey] = s.Source, [SnapshotKey] = s.TakenUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture) }, null, s.Revisions);
        return s.File;
    }

    /// <summary>
    /// Supprime la copie (après enregistrement ou fermeture propre). <paramref name="projectPath"/> nul : copie de la session
    /// et copies orphelines sans fichier ouvertes (<see cref="Adopt"/>). Une copie seulement proposée (« plus tard ») n'est jamais supprimée. Une copie détenue par une autre instance est conservée.
    /// </summary>
    public void Discard(string? projectPath)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            var files = new List<string> { FileFor(projectPath) };
            if (projectPath == null) { files.AddRange(_adoptedUntitled); _adoptedUntitled.Clear(); }
            foreach (var f in files)
            {
                if (_owned.Remove(f, out var owner))
                {
                    if (File.Exists(f)) File.Delete(f);
                    owner.Dispose();
                }
                else if (!OwnedByAnotherInstance(f) && File.Exists(f)) File.Delete(f);
            }
        }
    }

    /// <summary>La copie sans fichier <paramref name="entry"/> vient d'être ouverte : son contenu vit désormais dans la session, <c>Discard(null)</c> la supprimera.</summary>
    public void Adopt(RecoveryEntry entry)
    {
        var f = Path.GetFullPath(entry.AutosavePath);
        lock (_gate)
            if (entry.SourcePath == "" && !_owned.ContainsKey(entry.AutosavePath) && !OwnedByAnotherInstance(f)) _adoptedUntitled.Add(entry.AutosavePath);
    }

    /// <summary>
    /// Supprime une copie proposée par <see cref="FindRecoverable"/> (et elle seule). Une copie détenue par une autre instance vivante,
    /// ou située hors du dossier de récupération, n'est jamais supprimée.
    /// </summary>
    public void DiscardEntry(RecoveryEntry entry)
    {
        var f = Path.GetFullPath(entry.AutosavePath);
        if (!string.Equals(Path.GetDirectoryName(f), Path.GetFullPath(_dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || !f.EndsWith(".autosave.vcad", StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            _adoptedUntitled.Remove(entry.AutosavePath);
            if (_owned.Remove(entry.AutosavePath, out var owner))
            {
                if (File.Exists(f)) File.Delete(f);
                owner.Dispose();
            }
            else if (!OwnedByAnotherInstance(f) && File.Exists(f)) File.Delete(f);
        }
    }

    /// <summary>
    /// Copies à proposer : documents sans fichier, ou copie plus récente que le fichier d'origine. Les copies illisibles et celles
    /// d'une autre instance encore vivante sont ignorées.
    /// </summary>
    public IReadOnlyList<RecoveryEntry> FindRecoverable()
    {
        var list = new List<RecoveryEntry>();
        if (!Directory.Exists(_dir)) return list;
        foreach (var f in Directory.EnumerateFiles(_dir, "*.autosave.vcad"))
        {
            bool mine;
            lock (_gate) mine = _owned.ContainsKey(f);
            if (!mine && OwnedByAnotherInstance(f)) continue;
            try
            {
                var meta = ProjectStore.ReadMeta(f);
                var source = meta.GetValueOrDefault(SourceKey, "");
                var ended = DateTime.Parse(meta["saved_utc"], null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();   // copie sans date lisible : ignorée
                var saved = meta.TryGetValue(SnapshotKey, out var taken) && taken != null ? DateTime.Parse(taken, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime() : ended;
                if (source == "" || !File.Exists(source) || File.GetLastWriteTimeUtc(source) < saved)
                {
                    list.Add(new RecoveryEntry(f, source, saved) { EntityCount = meta.TryGetValue("entity_count", out var n) && int.TryParse(n, out var count) && count >= 0 ? count : 0 });
                }
            }
            catch (Exception ex) when (ex is ProjectCorruptedException or KeyNotFoundException or FormatException or IOException or UnauthorizedAccessException) { }
        }
        return list.OrderByDescending(e => e.SavedUtc).ToList();
    }

    private static bool OwnedByAnotherInstance(string autosave)
    {
        try
        {
            using var probe = new FileStream(OwnerFile(autosave), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>Libère la propriété des copies sans les supprimer (elles redeviennent récupérables, comme après un arrêt brutal).</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            foreach (var s in _owned.Values) s.Dispose();
            _owned.Clear();
        }
    }
}
