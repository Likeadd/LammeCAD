using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Documents;

/// <summary>Modification d'une entité : insertion (Before nul), suppression (After nul) ou mise à jour.</summary>
public sealed record EntityChange(EntityId Id, Entity? Before, Entity? After)
{
    public EntityChange Inverse() => new(Id, After, Before);
    public bool IsNoOp => Equals(Before, After);
}

/// <summary>Ensemble atomique de changements = une étape d'annulation.</summary>
public sealed class ChangeSet
{
    public ChangeSet(string name, IReadOnlyList<EntityChange> changes, Guid? id = null)
    {
        Name = name;
        Changes = changes;
        Id = id ?? Guid.NewGuid();
    }

    public Guid Id { get; }
    public string Name { get; }
    public IReadOnlyList<EntityChange> Changes { get; }
    public bool IsEmpty => Changes.Count == 0;

    /// <summary>Changements inversés, dans l'ordre inverse (pour l'annulation).</summary>
    public ChangeSet Inverse() => new(Name, Changes.Reverse().Select(c => c.Inverse()).ToList(), Id);

    /// <summary>Identifiants des entités ajoutées, modifiées ou supprimées.</summary>
    public IEnumerable<EntityId> TouchedIds => Changes.Select(c => c.Id);
}

public enum ChangeKind { Commit, Undo, Redo, Load }

/// <summary>
/// Notification de changement. <see cref="Effective"/> est toujours exprimé « dans le sens de l'effet » :
/// les abonnés appliquent simplement After pour chaque changement (après annulation, c'est l'inverse qui est fourni).
/// </summary>
public sealed class DocumentChangedEventArgs : EventArgs
{
    public DocumentChangedEventArgs(ChangeSet effective, ChangeKind kind) { Effective = effective; Kind = kind; }
    public ChangeSet Effective { get; }
    public ChangeKind Kind { get; }
}
