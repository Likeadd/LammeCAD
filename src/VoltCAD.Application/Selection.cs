using VoltCAD.Application.Documents;
using VoltCAD.Domain.Entities;

namespace VoltCAD.Application;

/// <summary>Sélection courante. Se purge automatiquement des entités supprimées du document.</summary>
public sealed class Selection
{
    private readonly HashSet<EntityId> _ids = new();

    public event EventHandler? Changed;

    public IReadOnlyCollection<EntityId> Ids => _ids;
    public int Count => _ids.Count;
    public bool Contains(EntityId id) => _ids.Contains(id);

    public void Attach(ProjectDocument doc) => doc.Changed += (_, e) =>
    {
        if (e.Kind == ChangeKind.Load) { Clear(); return; }
        bool changed = false;
        foreach (var c in e.Effective.Changes)
            if (c.After == null) changed |= _ids.Remove(c.Id);
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    };

    public void Set(IEnumerable<EntityId> ids)
    {
        var n = ids.ToHashSet();
        if (n.SetEquals(_ids)) return;
        _ids.Clear();
        foreach (var i in n) _ids.Add(i);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(IEnumerable<EntityId> ids)
    {
        bool ch = false;
        foreach (var i in ids) ch |= _ids.Add(i);
        if (ch) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Toggle(EntityId id)
    {
        if (!_ids.Remove(id)) _ids.Add(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        if (_ids.Count == 0) return;
        _ids.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
