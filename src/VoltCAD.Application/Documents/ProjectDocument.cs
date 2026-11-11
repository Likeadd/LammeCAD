using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Application.Documents;

/// <summary>
/// Document projet : magasin d'entités immuables + historique d'annulation (ADR-0003).
/// Toute modification passe par <see cref="Begin"/>. Non thread-safe : à utiliser depuis le thread de l'interface.
/// </summary>
public sealed class ProjectDocument
{
    private readonly Dictionary<EntityId, Entity> _store = new();
    private readonly Dictionary<EntityId, HashSet<EntityId>> _byFolio = new();
    private readonly List<ChangeSet> _undo = new();
    private readonly List<ChangeSet> _redo = new();
    private Guid _savedTop = Guid.Empty;
    private Transaction? _active;

    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>Compteur incrémenté à chaque commit/undo/redo/chargement (invalidation de caches).</summary>
    public int Revision { get; private set; }

    /// <summary>Nombre maximal d'étapes d'annulation conservées (illimité par défaut).</summary>
    public int UndoLimit { get; set; } = int.MaxValue;

    public bool CanUndo => _active == null && _undo.Count > 0;
    public bool CanRedo => _active == null && _redo.Count > 0;
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;
    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;
    public IReadOnlyList<ChangeSet> UndoHistory => _undo;

    private Guid TopId => _undo.Count == 0 ? Guid.Empty : _undo[^1].Id;

    /// <summary>Vrai si l'état diffère de la dernière sauvegarde (revenir à l'état sauvegardé par annulation le remet à faux).</summary>
    public bool IsDirty => TopId != _savedTop;

    public void MarkSaved() => _savedTop = TopId;

    // ---------- lecture ----------

    public int Count => _store.Count;
    public IEnumerable<Entity> Entities => _store.Values;
    public Entity? Get(EntityId id) => _store.TryGetValue(id, out var e) ? e : null;
    public T? Get<T>(EntityId id) where T : Entity => Get(id) as T;
    public bool Contains(EntityId id) => _store.ContainsKey(id);
    public IEnumerable<T> All<T>() where T : Entity => _store.Values.OfType<T>();
    public ProjectInfo? Info => All<ProjectInfo>().FirstOrDefault();
    public IEnumerable<Folio> Folios => All<Folio>().OrderBy(f => f.Number).ThenBy(f => f.Name, StringComparer.Ordinal);

    public IEnumerable<FolioEntity> EntitiesOf(EntityId folioId) =>
        _byFolio.TryGetValue(folioId, out var set) ? set.Select(id => (FolioEntity)_store[id]) : Enumerable.Empty<FolioEntity>();

    // ---------- création / chargement ----------

    /// <summary>Nouveau projet : informations + un premier folio, sans historique.</summary>
    public static ProjectDocument CreateNew(string name)
    {
        var doc = new ProjectDocument();
        doc.Load(new Entity[]
        {
            new ProjectInfo { Id = EntityId.New(), Name = name },
            new Folio { Id = EntityId.New(), Name = "Folio 1", Number = 1 },
        });
        return doc;
    }

    /// <summary>Remplace tout le contenu (ouverture de fichier). Efface l'historique ; l'état chargé est « enregistré ».</summary>
    public void Load(IEnumerable<Entity> entities)
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        _store.Clear(); _byFolio.Clear(); _undo.Clear(); _redo.Clear();
        foreach (var e in entities) SetRaw(e.Id, e);
        _savedTop = Guid.Empty;
        Revision++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(new ChangeSet("Chargement", Array.Empty<EntityChange>()), ChangeKind.Load));
    }

    // ---------- transactions ----------

    /// <summary>Ouvre une transaction. Imbriquée, elle est fusionnée dans la transaction parente (une seule étape d'annulation).</summary>
    public Transaction Begin(string name)
    {
        var tx = new Transaction(this, name, _active);
        _active ??= tx;
        return tx;
    }

    internal bool IsRoot(Transaction tx) => ReferenceEquals(_active, tx);

    internal void Finish(Transaction root, List<EntityChange> changes, string name, bool commit)
    {
        _active = null;
        if (!commit) return;
        var coalesced = Coalesce(changes);
        if (coalesced.Count == 0) return;
        var cs = new ChangeSet(name, coalesced);
        _undo.Add(cs);
        if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
        _redo.Clear();
        Revision++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(cs, ChangeKind.Commit));
    }

    /// <summary>Fusionne les changements successifs d'une même entité ; supprime les changements nuls (ajout puis suppression, retour à l'identique).</summary>
    private static List<EntityChange> Coalesce(List<EntityChange> raw)
    {
        var order = new List<EntityId>();
        var map = new Dictionary<EntityId, EntityChange>();
        foreach (var c in raw)
        {
            if (map.TryGetValue(c.Id, out var prev)) map[c.Id] = new EntityChange(c.Id, prev.Before, c.After);
            else { map[c.Id] = c; order.Add(c.Id); }
        }
        return order.Select(id => map[id]).Where(c => !c.IsNoOp).ToList();
    }

    public void Undo()
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        if (_undo.Count == 0) return;
        var cs = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        var inv = cs.Inverse();
        foreach (var c in inv.Changes) SetRaw(c.Id, c.After);
        _redo.Add(cs);
        Revision++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(inv, ChangeKind.Undo));
    }

    public void Redo()
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        if (_redo.Count == 0) return;
        var cs = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (var c in cs.Changes) SetRaw(c.Id, c.After);
        _undo.Add(cs);
        Revision++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(cs, ChangeKind.Redo));
    }

    // ---------- accès interne ----------

    /// <summary>Écrit (ou supprime si <paramref name="e"/> est nul) sans validation ; maintient l'index par folio.</summary>
    internal void SetRaw(EntityId id, Entity? e)
    {
        if (_store.TryGetValue(id, out var old) && old is FolioEntity of && _byFolio.TryGetValue(of.FolioId, out var oldSet))
        {
            oldSet.Remove(id);
            if (oldSet.Count == 0) _byFolio.Remove(of.FolioId);
        }
        if (e == null) { _store.Remove(id); return; }
        _store[id] = e;
        if (e is FolioEntity fe)
        {
            if (!_byFolio.TryGetValue(fe.FolioId, out var set)) _byFolio[fe.FolioId] = set = new HashSet<EntityId>();
            set.Add(id);
        }
    }

    /// <summary>Règles d'intégrité vérifiées à chaque ajout/mise à jour (pas à l'annulation : l'état restauré était valide).</summary>
    internal void Validate(Entity e, Entity? before)
    {
        switch (e)
        {
            case FolioEntity fe:
                if (_store.GetValueOrDefault(fe.FolioId) is not Folio) throw new InvalidOperationException($"folio inconnu : {fe.FolioId}");
                if (before is FolioEntity b && b.FolioId != fe.FolioId) throw new InvalidOperationException("le folio d'une entité ne peut pas changer (supprimer puis recréer)");
                break;
            case ProjectInfo when before == null && _store.Values.Any(v => v is ProjectInfo):
                throw new InvalidOperationException("un projet n'a qu'un seul ProjectInfo");
        }
        switch (e)
        {
            case SymbolInstance { ComponentId: { } cid } when _store.GetValueOrDefault(cid) is not Component:
                throw new InvalidOperationException($"composant inconnu : {cid}");
            case Wire w when !Wire.IsOrthogonal(w.Points):
                throw new ArgumentException("un fil est une polyligne orthogonale d'au moins 2 points");
            case GraphicShape s:
                int n = s.Points.Count;
                bool ok = s.Kind switch
                {
                    ShapeKind.Line or ShapeKind.Rect => n == 2,
                    ShapeKind.Circle => n == 1 && s.Radius > 0,
                    ShapeKind.Arc => n == 1 && s.Radius > 0 && s.SweepAngle != 0,
                    ShapeKind.Polyline => n >= 2,
                    _ => false,
                };
                if (!ok) throw new ArgumentException($"forme {s.Kind} invalide");
                break;
            case Folio f when f.Width <= 0 || f.Height <= 0:
                throw new ArgumentException("format de folio invalide");
        }
    }
}

/// <summary>Transaction : applique les changements immédiatement et les enregistre ; <see cref="Commit"/> les rend annulables.</summary>
public sealed class Transaction : IDisposable
{
    private readonly ProjectDocument _doc;
    private readonly Transaction? _parent;
    private readonly List<EntityChange> _changes;
    private readonly int _start;
    private bool _done;

    internal Transaction(ProjectDocument doc, string name, Transaction? activeParent)
    {
        _doc = doc;
        Name = name;
        _parent = activeParent;
        _changes = activeParent?._changes ?? new List<EntityChange>();
        _start = _changes.Count;
    }

    public string Name { get; }

    private void Check()
    {
        if (_done) throw new InvalidOperationException("transaction terminée");
    }

    public void Add(Entity e)
    {
        Check();
        if (_doc.Contains(e.Id)) throw new InvalidOperationException($"entité déjà présente : {e.Id}");
        _doc.Validate(e, null);
        _doc.SetRaw(e.Id, e);
        _changes.Add(new EntityChange(e.Id, null, e));
    }

    public void Update(Entity e)
    {
        Check();
        var before = _doc.Get(e.Id) ?? throw new InvalidOperationException($"entité absente : {e.Id}");
        if (before.GetType() != e.GetType()) throw new InvalidOperationException("le type d'une entité ne peut pas changer");
        _doc.Validate(e, before);
        _doc.SetRaw(e.Id, e);
        _changes.Add(new EntityChange(e.Id, before, e));
    }

    /// <summary>Met à jour une entité par transformation fonctionnelle (<c>e =&gt; e with { … }</c>).</summary>
    public void Update<T>(EntityId id, Func<T, T> change) where T : Entity
    {
        var cur = _doc.Get<T>(id) ?? throw new InvalidOperationException($"entité absente ou de type inattendu : {id}");
        Update(change(cur));
    }

    /// <summary>Supprime une entité. Refusé si elle est encore référencée (dossier non vide, composant utilisé) : voir <see cref="RemoveCascade"/>.</summary>
    public void Remove(EntityId id)
    {
        Check();
        var before = _doc.Get(id) ?? throw new InvalidOperationException($"entité absente : {id}");
        if (before is Folio && _doc.EntitiesOf(id).Any()) throw new InvalidOperationException("le folio n'est pas vide (utiliser RemoveCascade)");
        if (before is Component && _doc.All<SymbolInstance>().Any(s => s.ComponentId == id)) throw new InvalidOperationException("composant encore utilisé (utiliser RemoveCascade)");
        _doc.SetRaw(id, null);
        _changes.Add(new EntityChange(id, before, null));
    }

    /// <summary>Supprime l'entité et ce qui en dépend : contenu d'un folio ; détache les symboles d'un composant.</summary>
    public void RemoveCascade(EntityId id)
    {
        Check();
        var e = _doc.Get(id) ?? throw new InvalidOperationException($"entité absente : {id}");
        switch (e)
        {
            case Folio:
                foreach (var child in _doc.EntitiesOf(id).Select(c => c.Id).ToList()) Remove(child);
                break;
            case Component:
                foreach (var s in _doc.All<SymbolInstance>().Where(s => s.ComponentId == id).ToList()) Update(s with { ComponentId = null });
                break;
        }
        Remove(id);
    }

    public void Commit()
    {
        Check();
        _done = true;
        if (_parent == null) _doc.Finish(this, _changes, Name, commit: true);
        // transaction imbriquée : les changements sont déjà dans la liste du parent
    }

    public void Rollback()
    {
        if (_done) return;
        _done = true;
        for (int i = _changes.Count - 1; i >= _start; i--)
        {
            var c = _changes[i];
            _doc.SetRaw(c.Id, c.Before);
        }
        _changes.RemoveRange(_start, _changes.Count - _start);
        if (_parent == null) _doc.Finish(this, _changes, Name, commit: false);
    }

    /// <summary>Sans <see cref="Commit"/>, la fin de portée annule tout (sécurité en cas d'exception).</summary>
    public void Dispose() => Rollback();
}
