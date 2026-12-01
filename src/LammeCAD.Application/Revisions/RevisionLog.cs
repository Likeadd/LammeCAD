using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Revisions;

/// <summary>Source de l'heure (UTC) : doublure fixe dans les tests.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>
/// Métadonnées d'une révision. <see cref="StoredBytes"/> : taille stockée (compressée) si connue, sinon majorant (taille canonique) ;
/// sert aux limites de volume. <see cref="Author"/> : réglage utilisateur, vide par défaut.
/// </summary>
public sealed record RevisionInfo(Guid Id, string Name, string Note, DateTimeOffset CreatedUtc, string Author,
    int EntityCount, string ContentSha256, bool Corrupted, string? CorruptionReason, long StoredBytes = 0);

/// <summary>Contenu d'une révision, lu à la demande. <see cref="Load"/> lève <see cref="InvalidDataException"/> si illisible.</summary>
public interface IRevisionContent
{
    IReadOnlyList<Entity> Load();
}

public sealed record RevisionEntry(RevisionInfo Info, IRevisionContent Content);

/// <summary>Contenu en mémoire : références vers des entités immuables (création en O(n), sans copie profonde).</summary>
public sealed class MemoryRevisionContent : IRevisionContent
{
    private readonly IReadOnlyList<Entity> _entities;

    public MemoryRevisionContent(IReadOnlyList<Entity> entities) => _entities = entities;

    public IReadOnlyList<Entity> Load() => _entities;
}

/// <summary>Contenu d'une révision corrompue : jamais lisible.</summary>
public sealed class CorruptedRevisionContent : IRevisionContent
{
    private readonly string _reason;

    public CorruptedRevisionContent(string reason) => _reason = reason;

    public IReadOnlyList<Entity> Load() => throw new InvalidDataException($"révision corrompue : {_reason}");
}

/// <summary>
/// Journal des révisions du projet : ordre = date de création puis identifiant. N'est pas une entité du document : non annulable,
/// sans effet sur <c>ProjectDocument.Revision</c> (ADR-0011 § 2). <see cref="IsDirty"/> marque le projet « à enregistrer ».
/// Les mutateurs sont réservés à <see cref="RevisionService"/> et à la couche fichier.
/// </summary>
public sealed class RevisionLog
{
    private readonly List<RevisionEntry> _entries = new();
    private readonly IReadOnlyList<RevisionEntry> _view;

    public RevisionLog(IEnumerable<RevisionEntry>? entries = null)
    {
        _view = _entries.AsReadOnly();
        if (entries != null)
        {
            _entries.AddRange(entries);
            if (_entries.Select(e => e.Info.Id).Distinct().Count() != _entries.Count) throw new ArgumentException("identifiants de révision en double", nameof(entries));
            Sort();
        }
    }

    public IReadOnlyList<RevisionEntry> Entries => _view;

    /// <summary>Vrai après création, renommage ou suppression ; remis à faux par <see cref="MarkSaved"/>.</summary>
    public bool IsDirty { get; private set; }

    public event EventHandler? Changed;

    public long TotalStoredBytes => _entries.Sum(e => e.Info.StoredBytes);

    public RevisionEntry? Find(Guid id) => _entries.FirstOrDefault(e => e.Info.Id == id);

    public void MarkSaved()
    {
        if (!IsDirty) return;
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(RevisionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (Find(entry.Info.Id) != null) throw new InvalidOperationException("révision déjà présente");
        _entries.Add(entry);
        Touch();
    }

    /// <summary>Remplace les métadonnées (renommage) en conservant le contenu.</summary>
    public void Replace(RevisionInfo info)
    {
        var i = _entries.FindIndex(e => e.Info.Id == info.Id);
        if (i < 0) throw new InvalidOperationException("révision absente");
        _entries[i] = _entries[i] with { Info = info };
        Touch();
    }

    public void Remove(Guid id)
    {
        if (_entries.RemoveAll(e => e.Info.Id == id) == 0) throw new InvalidOperationException("révision absente");
        Touch();
    }

    /// <summary>Remplace le contenu mémoire par sa forme enregistrée (après un enregistrement) : ne change ni le journal ni <see cref="IsDirty"/>.</summary>
    public void Rebind(Guid id, IRevisionContent content, long storedBytes)
    {
        var i = _entries.FindIndex(e => e.Info.Id == id);
        if (i < 0) return;
        _entries[i] = new RevisionEntry(_entries[i].Info with { StoredBytes = storedBytes }, content);
    }

    private void Touch()
    {
        Sort();
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Sort() => _entries.Sort((a, b) =>
    {
        int c = a.Info.CreatedUtc.CompareTo(b.Info.CreatedUtc);
        return c != 0 ? c : a.Info.Id.CompareTo(b.Info.Id);
    });
}
