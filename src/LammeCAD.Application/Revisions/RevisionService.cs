using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;

namespace LammeCAD.Application.Revisions;

/// <summary>Pliage de <see cref="ChangeSet"/> : premier <c>Before</c> et dernier <c>After</c> de chaque entité (effet net).</summary>
public static class ChangeSetDiff
{
    public static ProjectDiffReport Net(IEnumerable<ChangeSet> changeSets)
    {
        ArgumentNullException.ThrowIfNull(changeSets);
        var first = new Dictionary<EntityId, Entity?>();
        var last = new Dictionary<EntityId, Entity?>();
        foreach (var cs in changeSets)
            foreach (var c in cs.Changes)
            {
                first.TryAdd(c.Id, c.Before);
                last[c.Id] = c.After;
            }
        return ProjectDiff.FromPairs(first.Select(kv => (kv.Key, kv.Value, last[kv.Key])));
    }
}

/// <summary>
/// Révisions du projet : instantanés nommés, hors historique d'annulation (ADR-0011 § 2). Une restauration est <b>une</b> transaction
/// (<see cref="Transaction.ReplaceContent"/>), donc une étape d'annulation. Refus : <see cref="InvalidOperationException"/> ou
/// <see cref="ArgumentException"/> en français, sans effet.
/// </summary>
public sealed class RevisionService
{
    public const int MaxRevisions = 200;
    public const int MaxNameLength = 100, MaxNoteLength = 2000;
    public const long MaxRevisionBytes = 256L * 1024 * 1024;
    public const long MaxTotalBytes = 1024L * 1024 * 1024;

    private readonly ProjectDocument _doc;
    private readonly RevisionLog _log;
    private readonly IClock _clock;
    private readonly Func<string> _author;

    private readonly long _maxRevisionBytes;

    // maxRevisionBytes : taille maximale (canonique, majorant de la taille compressée) d'une révision ; défaut MaxRevisionBytes
    public RevisionService(ProjectDocument doc, RevisionLog log, IClock clock, Func<string> author, long maxRevisionBytes = MaxRevisionBytes)
    {
        _maxRevisionBytes = maxRevisionBytes;
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _author = author ?? throw new ArgumentNullException(nameof(author));
    }

    public RevisionLog Log => _log;

    /// <summary>Avertissements de la dernière restauration (ex. clés d'identité de macro invalides écartées) ; vide sinon.</summary>
    public IReadOnlyList<string> LastRestoreWarnings { get; private set; } = [];

    public RevisionEntry Create(string name, string note)
    {
        if (_doc.InTransaction) throw new InvalidOperationException("une opération est en cours : terminez-la avant de créer une révision");
        name = CheckName(name, null);
        note = CheckNote(note);
        if (_log.Entries.Count >= MaxRevisions)
            throw new InvalidOperationException($"limite de {MaxRevisions} révisions atteinte : supprimez des révisions avant d'en créer une nouvelle");
        var entities = _doc.Entities.ToList();
        var payload = RevisionPayload.Canonical(entities);
        if (payload.LongLength > _maxRevisionBytes)
            throw new InvalidOperationException($"le projet est trop volumineux pour une révision ({_maxRevisionBytes / (1024 * 1024)} Mio au plus) : supprimez des éléments ou des révisions");
        // majorant : la taille compressée ne dépasse pas la taille canonique ; l'enregistrement remplace ce majorant par la taille réelle
        if (_log.TotalStoredBytes + payload.LongLength > MaxTotalBytes)
            throw new InvalidOperationException("volume maximal des révisions atteint (1 Gio) : supprimez des révisions avant d'en créer une nouvelle");
        var info = new RevisionInfo(Guid.NewGuid(), name, note, _clock.UtcNow, _author() ?? "", entities.Count,
            RevisionPayload.Sha256Hex(payload), false, null, payload.LongLength);
        var entry = new RevisionEntry(info, new MemoryRevisionContent(entities));
        _log.Add(entry);
        return entry;
    }

    public void Rename(Guid id, string name, string note)
    {
        var entry = Get(id);
        name = CheckName(name, id);
        note = CheckNote(note);
        _log.Replace(entry.Info with { Name = name, Note = note });
    }

    public void Delete(Guid id)
    {
        Get(id);
        _log.Remove(id);
    }

    /// <summary>Différences entre la révision <paramref name="from"/> (avant) et <paramref name="to"/> (après) ; <paramref name="to"/> nul = état courant.</summary>
    public ProjectDiffReport Compare(Guid from, Guid? to)
    {
        var a = Load(Get(from));
        var b = to is { } t ? Load(Get(t)) : _doc.Entities.ToList();
        return ProjectDiff.Compare(a, b);
    }

    /// <summary>Aperçu d'une restauration : différences entre l'état courant (avant) et la révision (après). N'écrit rien.</summary>
    public ProjectDiffReport PreviewRestore(Guid id) => ProjectDiff.Compare(_doc.Entities.ToList(), ProjectDocument.WithoutInvalidIdentityKeys(Load(Get(id)), out _));

    /// <summary>
    /// Restaure la révision : une transaction « Restaurer la révision « nom » ». Refusé si la révision est corrompue ou si une transaction
    /// est ouverte. Rend l'effet net de la restauration (vide si l'état était déjà identique : aucune étape d'annulation).
    /// Le journal des révisions n'est pas modifié.
    /// </summary>
    public ProjectDiffReport Restore(Guid id)
    {
        if (_doc.InTransaction) throw new InvalidOperationException("une opération est en cours : terminez-la avant de restaurer une révision");
        var entry = Get(id);
        // clés d'identité de macro invalides (révision écrite par une version antérieure) : écartées avec avertissement, l'occurrence reste modifiable
        var target = ProjectDocument.WithoutInvalidIdentityKeys(Load(entry), out var dropped);
        LastRestoreWarnings = dropped > 0 ? [Text.Format("p26b.read.identitydropped", dropped)] : [];
        ChangeSet? committed = null;
        void OnChanged(object? s, DocumentChangedEventArgs e) { if (e.Kind == ChangeKind.Commit) committed = e.Effective; }
        _doc.Changed += OnChanged;
        try
        {
            using var tx = _doc.Begin($"Restaurer la révision « {entry.Info.Name} »");
            tx.ReplaceContent(target.ToList());
            tx.Commit();
        }
        finally { _doc.Changed -= OnChanged; }
        return committed == null ? new ProjectDiffReport(ValueList<EntityDiff>.Empty) : ChangeSetDiff.Net(new[] { committed });
    }

    private RevisionEntry Get(Guid id) => _log.Find(id) ?? throw new InvalidOperationException("révision introuvable");

    private static IReadOnlyList<Entity> Load(RevisionEntry e)
    {
        if (e.Info.Corrupted) throw new InvalidOperationException($"la révision « {e.Info.Name} » est corrompue : {e.Info.CorruptionReason}");
        try { return e.Content.Load(); }
        catch (InvalidDataException ex) { throw new InvalidOperationException($"la révision « {e.Info.Name} » est illisible : {ex.Message}", ex); }
    }

    private string CheckName(string? name, Guid? self)
    {
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > MaxNameLength) throw new ArgumentException($"le nom d'une révision comporte 1 à {MaxNameLength} caractères");
        if (name.Any(char.IsControl)) throw new ArgumentException("le nom d'une révision ne peut pas contenir de caractère de contrôle");
        if (_log.Entries.Any(e => e.Info.Id != self && string.Equals(e.Info.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"une révision nommée « {name} » existe déjà (la casse n'est pas prise en compte)");
        return name;
    }

    private static string CheckNote(string? note)
    {
        note ??= "";
        if (note.Length > MaxNoteLength) throw new ArgumentException($"la note d'une révision comporte au plus {MaxNoteLength} caractères");
        return note;
    }
}
