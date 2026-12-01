using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Navigation;

/// <summary>
/// Indicateurs de modification (spec 18 § 5), pur : la base est l'ensemble des entités au dernier enregistrement (ou chargement). Un identifiant est
/// modifié si l'entité courante diffère de la base (égalité de valeur), donc une annulation exacte efface la marque ; la suppression d'une entité de
/// folio marque aussi son folio. <see cref="Apply"/> coûte O(taille du ChangeSet). Hors document : aucune écriture.
/// </summary>
public sealed class ModificationTracker
{
    private readonly Dictionary<EntityId, Entity> _base = new();
    private readonly HashSet<EntityId> _changed = new();
    private readonly Dictionary<EntityId, HashSet<EntityId>> _deletedByFolio = new();
    private readonly Dictionary<EntityId, HashSet<EntityId>> _touchedByFolio = new();
    private readonly Dictionary<EntityId, (EntityId Folio, bool Deleted, EntityId? Left)> _attribution = new();

    /// <summary>Nouvelle base (chargement, nouveau document, enregistrement) : plus aucune marque.</summary>
    public void Reset(IEnumerable<Entity> current)
    {
        _base.Clear();
        foreach (var e in current) _base[e.Id] = e;
        _changed.Clear();
        _deletedByFolio.Clear();
        _touchedByFolio.Clear();
        _attribution.Clear();
    }

    /// <summary>Applique les changements « dans le sens de l'effet » (<see cref="DocumentChangedEventArgs.Effective"/>).</summary>
    public void Apply(ChangeSet effective)
    {
        foreach (var change in effective.Changes)
        {
            var id = change.Id;
            if (_attribution.Remove(id, out var old))
            {
                Remove(_touchedByFolio, old.Folio, id);
                if (old.Left is { } previous) Remove(_touchedByFolio, previous, id);
                if (old.Deleted) Remove(_deletedByFolio, old.Folio, id);
            }
            var saved = _base.GetValueOrDefault(id);
            if (Equals(saved, change.After)) { _changed.Remove(id); continue; }
            _changed.Add(id);
            if ((change.After ?? saved) is not FolioEntity drawn) continue;
            bool deleted = change.After == null;
            // une suppression se rattache au folio de la base : c'est lui qui a perdu quelque chose
            var folio = deleted && saved is FolioEntity b ? b.FolioId : drawn.FolioId;
            // entité recréée sur un autre folio : le folio de la base a lui aussi perdu quelque chose
            EntityId? left = saved is FolioEntity origin && origin.FolioId != folio ? origin.FolioId : null;
            _attribution[id] = (folio, deleted, left);
            Add(_touchedByFolio, folio, id);
            if (left is { } departure) Add(_touchedByFolio, departure, id);
            if (deleted) Add(_deletedByFolio, folio, id);
        }
    }

    public bool HasModifications => _changed.Count > 0;

    /// <summary>Vrai si l'entité diffère de la base, ou s'il s'agit d'un folio dont une entité enregistrée a été supprimée.</summary>
    public bool IsModified(EntityId id) => _changed.Contains(id) || _deletedByFolio.ContainsKey(id);

    /// <summary>Vrai si le folio ou son dessin diffère de la base (affichage de l'explorateur).</summary>
    public bool IsFolioContentModified(EntityId folio) => IsModified(folio) || _touchedByFolio.ContainsKey(folio);

    /// <summary>Ensemble des identifiants marqués.</summary>
    public IReadOnlyCollection<EntityId> Marked
    {
        get
        {
            var all = new HashSet<EntityId>(_changed);
            all.UnionWith(_deletedByFolio.Keys);
            return all;
        }
    }

    private static void Add(Dictionary<EntityId, HashSet<EntityId>> map, EntityId folio, EntityId id)
    {
        if (!map.TryGetValue(folio, out var set)) map[folio] = set = new HashSet<EntityId>();
        set.Add(id);
    }

    private static void Remove(Dictionary<EntityId, HashSet<EntityId>> map, EntityId folio, EntityId id)
    {
        if (!map.TryGetValue(folio, out var set)) return;
        set.Remove(id);
        if (set.Count == 0) map.Remove(folio);
    }
}
