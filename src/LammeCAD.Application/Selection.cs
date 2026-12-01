using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;

namespace LammeCAD.Application;

/// <summary>Sélection courante. Se purge automatiquement des entités supprimées du document.</summary>
public sealed class Selection
{
    private readonly HashSet<EntityId> _ids = new();

    public event EventHandler? Changed;

    public IReadOnlyCollection<EntityId> Ids => _ids;
    public int Count => _ids.Count;
    public bool Contains(EntityId id) => _ids.Contains(id);

    private ProjectDocument? _doc;

    /// <summary>Retire les entités d'un calque masqué ou verrouillé (spec P14 L4-e § 7.3 : non sélectionnables, quelle que soit la source).</summary>
    private IEnumerable<EntityId> Pickable(IEnumerable<EntityId> ids)
    {
        var list = ids.ToList();
        if (_doc == null || list.Count == 0) return list;
        var table = LayerTable.Build(_doc.Entities);
        if (!table.HasEffect) return list;
        return list.Where(i => _doc.Get(i) is not FolioEntity f || table.IsPickable(f)).ToList();
    }

    public void Attach(ProjectDocument doc)
    {
        _doc = doc;
        doc.Changed += OnChanged;
    }

    private void OnChanged(object? sender, DocumentChangedEventArgs e)
    {
        var doc = _doc!;
        if (e.Kind == ChangeKind.Load) { Clear(); return; }
        bool changed = false;
        bool layerChanged = false;
        foreach (var c in e.Effective.Changes)
        {
            if (c.After == null) changed |= _ids.Remove(c.Id);
            else if (c.After is LayerDefinition || (c.After is FolioEntity fe && c.Before is FolioEntity fb && fe.Layer != fb.Layer && _ids.Contains(c.Id))) layerChanged = true;
        }
        // une entité sélectionnée dont le calque devient masqué ou verrouillé quitte la sélection (P14 L4-e)
        if (layerChanged && _ids.Count > 0)
        {
            var table = LayerTable.Build(doc.Entities);
            foreach (var id in _ids.ToList())
                if (doc.Get(id) is FolioEntity f && !table.IsPickable(f)) changed |= _ids.Remove(id);
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Set(IEnumerable<EntityId> ids)
    {
        var n = Pickable(ids).ToHashSet();
        if (n.SetEquals(_ids)) return;
        _ids.Clear();
        foreach (var i in n) _ids.Add(i);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(IEnumerable<EntityId> ids)
    {
        bool ch = false;
        foreach (var i in Pickable(ids)) ch |= _ids.Add(i);
        if (ch) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Toggle(EntityId id)
    {
        if (!_ids.Remove(id))
        {
            if (!Pickable(new[] { id }).Any()) return;
            _ids.Add(id);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        if (_ids.Count == 0) return;
        _ids.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
