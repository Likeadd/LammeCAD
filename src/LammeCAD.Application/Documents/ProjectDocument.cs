using LammeCAD.Domain.Drawing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Documents;

/// <summary>
/// Document projet : magasin d'entités immuables + historique d'annulation (ADR-0003).
/// Toute modification passe par <see cref="Begin"/>. Non thread-safe : à utiliser depuis le thread de l'interface.
/// </summary>
public sealed class ProjectDocument
{
    private readonly Dictionary<EntityId, Entity> _store = new();
    private readonly Dictionary<EntityId, HashSet<EntityId>> _byFolio = new();
    private readonly Dictionary<EntityId, HashSet<EntityId>> _byComponent = new();
    private readonly List<ChangeSet> _undo = new();
    private readonly List<ChangeSet> _redo = new();
    private readonly IReadOnlyList<ChangeSet> _undoView;
    /// <summary>Entités par type demandé à <see cref="Indexed{T}"/> ; une écriture retire les types qu'elle touche.</summary>
    private readonly Dictionary<Type, Array> _byType = new();
    private Guid _savedTop = Guid.Empty;
    /// <summary>Identifiant de l'état atteint quand la pile d'annulation est vide (≠ vide après éviction par <see cref="UndoLimit"/>).</summary>
    private Guid _baseId = Guid.Empty;
    /// <summary>Transaction la plus interne (sommet de la pile des transactions ouvertes).</summary>
    private Transaction? _active;
    private bool _notifying;

    public ProjectDocument() => _undoView = _undo.AsReadOnly();

    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>Compteur incrémenté à chaque commit/undo/redo/chargement (invalidation de caches).</summary>
    public int Revision { get; private set; }

    /// <summary>Nombre maximal d'étapes d'annulation conservées (illimité par défaut).</summary>
    public int UndoLimit { get; set; } = int.MaxValue;

    public bool CanUndo => _active == null && !IsReadOnly && _undo.Count > 0;
    public bool CanRedo => _active == null && !IsReadOnly && _redo.Count > 0;
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;
    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;
    public IReadOnlyList<ChangeSet> UndoHistory => _undoView;

    /// <summary>Vrai si une transaction est ouverte : l'état courant contient des changements non validés.</summary>
    public bool InTransaction => _active != null;

    private Guid TopId => _undo.Count == 0 ? _baseId : _undo[^1].Id;

    /// <summary>Vrai si l'état diffère de la dernière sauvegarde (revenir à l'état sauvegardé par annulation le remet à faux).</summary>
    public bool IsDirty => TopId != _savedTop;

    /// <summary>Déclare l'état courant enregistré. Refusé pendant une transaction (l'état écrit pourrait encore être annulé).</summary>
    public void MarkSaved()
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours : l'état courant n'est pas validé");
        _savedTop = TopId;
    }

    /// <summary>
    /// Efface l'historique d'annulation et de rétablissement sans toucher au contenu ni à l'état « modifié » : utilisé quand une
    /// définition externe au document (symbole utilisateur) change et rendrait les étapes passées incohérentes à rejouer.
    /// Refusé pendant une transaction.
    /// </summary>
    public void ClearHistory()
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        _baseId = TopId;
        _undo.Clear();
        _redo.Clear();
    }

    // ---------- lecture ----------

    public int Count => _store.Count;
    public IEnumerable<Entity> Entities => _store.Values;
    public Entity? Get(EntityId id) => _store.TryGetValue(id, out var e) ? e : null;
    public T? Get<T>(EntityId id) where T : Entity => Get(id) as T;
    public bool Contains(EntityId id) => _store.ContainsKey(id);
    public IEnumerable<T> All<T>() where T : Entity => _store.Values.OfType<T>();
    public ProjectInfo? Info => All<ProjectInfo>().FirstOrDefault();
    public IEnumerable<Folio> Folios => Indexed<Folio>().OrderBy(f => f.Number).ThenBy(f => f.Name, StringComparer.Ordinal);

    /// <summary>
    /// Mêmes éléments et même ordre que <see cref="All{T}"/>, mémorisés jusqu'à la prochaine écriture d'une entité de ce type (y compris
    /// dans une transaction, à son annulation et au chargement). Pour les lectures répétées, notamment l'état des commandes.
    /// L'évaluation reste différée, comme celle de <see cref="All{T}"/>.
    /// </summary>
    public IEnumerable<T> Indexed<T>() where T : Entity
    {
        if (!_byType.TryGetValue(typeof(T), out var found)) _byType[typeof(T)] = found = _store.Values.OfType<T>().ToArray();
        foreach (var e in (T[])found) yield return e;
    }

    private void Forget(Entity? written)
    {
        if (written == null) return;
        foreach (var type in _byType.Keys)
            if (type.IsInstanceOfType(written)) _byType.Remove(type);
    }

    public IEnumerable<FolioEntity> EntitiesOf(EntityId folioId) =>
        _byFolio.TryGetValue(folioId, out var set) ? set.Select(id => (FolioEntity)_store[id]) : Enumerable.Empty<FolioEntity>();

    /// <summary>Symboles rattachés à un composant (index maintenu par le document).</summary>
    public IEnumerable<SymbolInstance> SymbolsOf(EntityId componentId) =>
        _byComponent.TryGetValue(componentId, out var set) ? set.Select(id => (SymbolInstance)_store[id]) : Enumerable.Empty<SymbolInstance>();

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

    /// <summary>
    /// Remplace tout le contenu (ouverture de fichier, récupération). Efface l'historique ; l'état chargé est « enregistré ».
    /// Le contenu est validé en entier avant d'être appliqué (identifiants uniques, un seul <see cref="ProjectInfo"/>,
    /// références et règles de <see cref="Validate"/>) : sinon <see cref="InvalidDataException"/> nommant l'entité fautive,
    /// et le document est inchangé.
    /// </summary>
    /// <summary>Plafond du nombre de définitions de cartouche (et de calques) d'un projet : borne le coût de validation d'un fichier hostile.</summary>
    public const int MaxDefinitions = 1000;
    /// <summary>Images embarquées (logos) : au plus 8 de 2 Mio.</summary>
    public const int MaxImages = 8;

    /// <summary>Macros embarquées : nombre et taille de chaque enveloppe (octets).</summary>
    public const int MaxProjectMacros = 32, MaxProjectMacroBytes = 1024 * 1024;

    /// <summary>Occurrences de macro liées (P24) : au plus 4 000 par projet.</summary>
    public const int MaxMacroOccurrences = 4000;

    public void Load(IEnumerable<Entity> entities)
    {
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        if (_notifying) throw new InvalidOperationException("chargement interdit pendant une notification Changed");
        var list = WithoutInvalidIdentityKeys(entities, out _);   // clés indicatives : jamais d'occurrence non modifiable après chargement
        ValidateWhole(list);
        _store.Clear(); _byFolio.Clear(); _byComponent.Clear(); _byType.Clear(); _undo.Clear(); _redo.Clear();
        foreach (var e in list) SetRaw(e.Id, e);
        _savedTop = _baseId = Guid.Empty;
        Revision++;
        Notify(new DocumentChangedEventArgs(new ChangeSet("Chargement", Array.Empty<EntityChange>()), ChangeKind.Load));
    }

    /// <summary>
    /// Contenu lu (fichier, révision, import) dont les occurrences de macro sont privées de leurs clés d'identité « E: » invalides
    /// (<see cref="MacroOccurrence.WithoutInvalidIdentityKeys"/>) : ces clés ne sont qu'indicatives, la mise à jour retombe alors sur les règles par position,
    /// et l'occurrence reste modifiable (contrôle strict à l'écriture). <paramref name="dropped"/> = nombre de clés écartées, pour l'avertissement de l'appelant.
    /// </summary>
    public static List<Entity> WithoutInvalidIdentityKeys(IEnumerable<Entity> entities, out int dropped)
    {
        ArgumentNullException.ThrowIfNull(entities);
        dropped = 0;
        var list = entities.ToList();
        for (int i = 0; i < list.Count; i++)
            if (list[i] is MacroOccurrence mo)
            {
                list[i] = MacroOccurrence.WithoutInvalidIdentityKeys(mo, out var n);
                dropped += n;
            }
        return list;
    }

    /// <summary>
    /// Validation complète d'un contenu candidat, sans toucher à aucun document : entité non nulle, identifiants uniques, un seul
    /// <see cref="ProjectInfo"/>, puis les règles de chaque entité sur l'état cible (références, valeurs finies…). Partagée par
    /// <see cref="Load"/>, <see cref="Transaction.ReplaceContent"/> et la lecture des révisions : aucune règle n'est recopiée.
    /// </summary>
    /// <exception cref="InvalidDataException">Message nommant l'entité fautive.</exception>
    public static void ValidateWhole(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = entities as IReadOnlyList<Entity> ?? entities.ToList();
        var staged = new ProjectDocument();
        foreach (var e in list)
        {
            if (e == null) throw new InvalidDataException("entité nulle");
            if (staged.Contains(e.Id)) throw new InvalidDataException($"identifiant en double : {e.Id}");
            staged.SetRaw(e.Id, e);
        }
        if (list.Count(e => e is ProjectInfo) > 1) throw new InvalidDataException("plusieurs ProjectInfo");
        if (list.Count(e => e is NetworkSettings) > 1) throw new InvalidDataException("plusieurs NetworkSettings");
        var tbCount = list.Count(e => e is TitleBlockDefinition);
        if (tbCount > MaxDefinitions) throw new InvalidDataException($"trop de définitions de cartouche : {tbCount} (maximum {MaxDefinitions})");
        var attCount = list.Count(e => e is ProjectAttachment);
        if (attCount > ProjectAttachment.MaxCount) throw new InvalidDataException($"trop de pièces jointes : {attCount} (maximum {ProjectAttachment.MaxCount})");
        if (list.Count(e => e is TextGlossary) > 1) throw new InvalidDataException("plusieurs glossaires de traduction");
        var attachments = list.OfType<ProjectAttachment>().ToList();
        if (attachments.Sum(a => (long)(a.Data?.Length ?? 0)) > ProjectAttachment.MaxTotalBytes)
            throw new InvalidDataException($"pièces jointes : plus de {ProjectAttachment.MaxTotalBytes} octets au total");
        if (attachments.GroupBy(a => a.Name ?? "", StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new InvalidDataException("deux pièces jointes portent le même nom");
        var imgCount = list.Count(e => e is ImageAsset);
        if (imgCount > MaxImages) throw new InvalidDataException($"trop d'images embarquées : {imgCount} (maximum {MaxImages})");
        var layerCount = list.Count(e => e is LayerDefinition);
        if (layerCount > MaxDefinitions) throw new InvalidDataException($"trop de définitions de calque : {layerCount} (maximum {MaxDefinitions})");
        var symCount = list.Count(e => e is EmbeddedSymbol);
        if (symCount > MaxDefinitions) throw new InvalidDataException($"trop de symboles embarqués : {symCount} (maximum {MaxDefinitions})");
        var macroCount = list.Count(e => e is ProjectMacro);
        if (macroCount > MaxProjectMacros) throw new InvalidDataException($"trop de macros embarquées : {macroCount} (maximum {MaxProjectMacros})");
        var occCount = list.Count(e => e is MacroOccurrence);
        if (occCount > MaxMacroOccurrences) throw new InvalidDataException($"trop d'occurrences de macro : {occCount} (maximum {MaxMacroOccurrences})");
        foreach (var e in list)
        {
            try { staged.ValidateCore(e, whole: true); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : {ex.Message}", ex);
            }
        }
        // unicité en O(n), après la validation entité par entité (aucun déréférencement d'une entité non validée)
        var tbIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var layerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var symKeys = new HashSet<string>(StringComparer.Ordinal);
        var macroNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in list)
        {
            // indice de plaque ou de porte dans le nombre de l'armoire (fichier forgé) : au chargement seulement, l'ordre d'application d'une transaction étant libre
            var (encId, face, sheet) = e switch
            {
                LayoutItem i => (i.EnclosureId, i.Face, i.Sheet),
                LayoutView v => (v.EnclosureId, v.Face, v.Sheet),
                LayoutDimension d => (d.EnclosureId, d.Face, d.Sheet),
                _ => (default(EntityId), default(LayoutFace), 0),
            };
            if (sheet != 0 && staged._store.GetValueOrDefault(encId) is Enclosure enc && sheet > enc.SheetCount(face))
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : indice {sheet} hors des {enc.SheetCount(face)} {(face == LayoutFace.Front ? "portes" : "plaques")} de l'armoire");
            if (e is ProjectMacro pm && !macroNames.Add(pm.Name))
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : macro déjà embarquée : {pm.Name}");
            if (e is EmbeddedSymbol es && !symKeys.Add(es.Definition.Key))
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : symbole déjà embarqué : {es.Definition.Key}");
            if (e is TitleBlockDefinition tb && !tbIds.Add(tb.Template.Id))
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : identifiant de cartouche déjà utilisé : {tb.Template.Id}");
            if (e is LayerDefinition ld && !layerNames.Add(ld.Name))
                throw new InvalidDataException($"entité {e.Id} ({e.GetType().Name}) invalide : calque déjà défini : {ld.Name}");
        }
    }

    /// <summary>
    /// Diffuse <see cref="Changed"/> à chaque abonné même si l'un d'eux lève (les suivants — index, potentiels — restent synchronisés) ;
    /// les exceptions sont relancées à la fin. Pendant la diffusion, toute modification du document est interdite.
    /// </summary>
    private void Notify(DocumentChangedEventArgs args)
    {
        var handlers = Changed;
        if (handlers == null) return;
        List<Exception>? errors = null;
        _notifying = true;
        try
        {
            foreach (EventHandler<DocumentChangedEventArgs> h in handlers.GetInvocationList())
            {
                try { h(this, args); }
                catch (Exception ex) { (errors ??= new()).Add(ex); }
            }
        }
        finally { _notifying = false; }
        if (errors != null) throw errors.Count == 1 ? errors[0] : new AggregateException(errors);
    }

    // ---------- transactions ----------

    /// <summary>
    /// Ouvre une transaction. Imbriquée, elle est fusionnée dans la transaction parente (une seule étape d'annulation).
    /// Discipline de pile : seule la transaction la plus interne est utilisable, et elle doit être terminée avant sa parente.
    /// </summary>
    /// <summary>
    /// Projet ouvert en lecture seule (fichier verrouillé par une autre instance, en lecture seule sur disque, ou choix de l'utilisateur) :
    /// toute transaction est refusée (<see cref="DocumentReadOnlyException"/>) avant la moindre écriture ; navigation, recherche, export et
    /// impression restent possibles. <see cref="Load"/> n'est pas concerné.
    /// </summary>
    public bool IsReadOnly { get; set; }

    public Transaction Begin(string name)
    {
        if (IsReadOnly) throw new DocumentReadOnlyException(name);
        if (_notifying) throw new InvalidOperationException("transaction interdite pendant une notification Changed");
        var tx = new Transaction(this, name, _active);
        _active = tx;
        return tx;
    }

    internal Transaction? Active => _active;

    /// <summary>Dépile la transaction au sommet ; si c'est la racine et qu'elle est validée, empile l'étape d'annulation.</summary>
    internal void Finish(Transaction? parent, List<EntityChange> changes, string name, bool commit)
    {
        _active = parent;
        if (parent != null || !commit) return;
        var coalesced = Coalesce(changes);
        if (coalesced.Count == 0) return;
        var cs = new ChangeSet(name, coalesced);
        _undo.Add(cs);
        while (_undo.Count > Math.Max(0, UndoLimit))
        {
            _baseId = _undo[0].Id;
            _undo.RemoveAt(0);
        }
        _redo.Clear();
        Revision++;
        Notify(new DocumentChangedEventArgs(cs, ChangeKind.Commit));
    }

    /// <summary>
    /// Fusionne les changements successifs d'une même entité ; supprime les changements nuls (ajout puis suppression, retour à l'identique).
    /// Une suppression suivie d'une recréation avec un autre type ou un autre folio reste une suppression puis une insertion :
    /// jamais une « mise à jour » de type ou de folio, que les abonnés incrémentaux (index par folio) ne savent pas traiter.
    /// </summary>
    private static List<EntityChange> Coalesce(List<EntityChange> raw)
    {
        var order = new List<EntityId>();
        var map = new Dictionary<EntityId, EntityChange>();
        foreach (var c in raw)
        {
            if (map.TryGetValue(c.Id, out var prev)) map[c.Id] = new EntityChange(c.Id, prev.Before, c.After);
            else { map[c.Id] = c; order.Add(c.Id); }
        }
        var result = new List<EntityChange>(order.Count);
        foreach (var c in order.Select(id => map[id]))
        {
            if (c.IsNoOp) continue;
            if (c.Before != null && c.After != null && !SameSlot(c.Before, c.After))
            {
                result.Add(new EntityChange(c.Id, c.Before, null));
                result.Add(new EntityChange(c.Id, null, c.After));
            }
            else result.Add(c);
        }
        return result;
    }

    private static bool SameSlot(Entity a, Entity b) =>
        a.GetType() == b.GetType() && (a as FolioEntity)?.FolioId == (b as FolioEntity)?.FolioId;

    public void Undo()
    {
        if (IsReadOnly) throw new DocumentReadOnlyException("Annuler");
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        if (_notifying) throw new InvalidOperationException("annulation interdite pendant une notification Changed");
        if (_undo.Count == 0) return;
        var cs = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        var inv = cs.Inverse();
        foreach (var c in inv.Changes) SetRaw(c.Id, c.After);
        _redo.Add(cs);
        Revision++;
        Notify(new DocumentChangedEventArgs(inv, ChangeKind.Undo));
    }

    public void Redo()
    {
        if (IsReadOnly) throw new DocumentReadOnlyException("Rétablir");
        if (_active != null) throw new InvalidOperationException("transaction en cours");
        if (_notifying) throw new InvalidOperationException("rétablissement interdit pendant une notification Changed");
        if (_redo.Count == 0) return;
        var cs = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (var c in cs.Changes) SetRaw(c.Id, c.After);
        _undo.Add(cs);
        Revision++;
        Notify(new DocumentChangedEventArgs(cs, ChangeKind.Redo));
    }

    // ---------- accès interne ----------

    /// <summary>Écrit (ou supprime si <paramref name="e"/> est nul) sans validation ; maintient les index par folio et par composant.</summary>
    internal void SetRaw(EntityId id, Entity? e)
    {
        Forget(e);
        if (_store.TryGetValue(id, out var old))
        {
            Forget(old);
            if (old is FolioEntity of) Unindex(_byFolio, of.FolioId, id);
            if (old is SymbolInstance { ComponentId: { } oc }) Unindex(_byComponent, oc, id);
        }
        if (e == null) { _store.Remove(id); return; }
        _store[id] = e;
        if (e is FolioEntity fe) Index(_byFolio, fe.FolioId, id);
        if (e is SymbolInstance { ComponentId: { } c }) Index(_byComponent, c, id);
    }

    private static void Index(Dictionary<EntityId, HashSet<EntityId>> ix, EntityId key, EntityId id)
    {
        if (!ix.TryGetValue(key, out var set)) ix[key] = set = new HashSet<EntityId>();
        set.Add(id);
    }

    private static void Unindex(Dictionary<EntityId, HashSet<EntityId>> ix, EntityId key, EntityId id)
    {
        if (!ix.TryGetValue(key, out var set)) return;
        set.Remove(id);
        if (set.Count == 0) ix.Remove(key);
    }

    /// <summary>Règles d'intégrité vérifiées à chaque ajout/mise à jour (pas à l'annulation : l'état restauré était valide).</summary>
    internal void Validate(Entity e, Entity? before)
    {
        if (e is ProjectInfo && before == null && _store.Values.Any(v => v is ProjectInfo))
            throw new InvalidOperationException("un projet n'a qu'un seul ProjectInfo");
        if (e is NetworkSettings && before == null && _store.Values.Any(v => v is NetworkSettings))
            throw new InvalidOperationException("un projet n'a qu'un seul NetworkSettings");
        if (before is FolioEntity b && e is FolioEntity nf && b.FolioId != nf.FolioId)
            throw new InvalidOperationException("le folio d'une entité ne peut pas changer (supprimer puis recréer)");
        // calques (P14 L4-e) : un nom non conforme déjà présent (fichier) est toléré au chargement, jamais créé ni renommé par l'édition
        // (un nom déjà porté par une entité du document, ex. lu d'un fichier, reste gérable : masquer, verrouiller, colorer)
        if (e is LayerDefinition ld && (before is not LayerDefinition lb || lb.Name != ld.Name) && LayerTable.CheckName(ld.Name ?? "") is { } badName && !LayerNameInUse(ld.Name))
            throw new ArgumentException(badName);
        if (before == null && e is TitleBlockDefinition && _store.Values.Count(v => v is TitleBlockDefinition) >= MaxDefinitions)
            throw new InvalidOperationException($"plus de {MaxDefinitions} définitions de cartouche");
        if (before == null && e is ProjectAttachment && _store.Values.Count(v => v is ProjectAttachment) >= ProjectAttachment.MaxCount)
            throw new InvalidOperationException($"plus de {ProjectAttachment.MaxCount} pièces jointes");
        if (e is ProjectAttachment pa && _store.Values.OfType<ProjectAttachment>().Where(o => o.Id != pa.Id).Sum(o => (long)o.Data.Length) + (pa.Data?.Length ?? 0) > ProjectAttachment.MaxTotalBytes)
            throw new InvalidOperationException($"pièces jointes : plus de {ProjectAttachment.MaxTotalBytes / (1024 * 1024)} Mo au total");
        if (before == null && e is TextGlossary && _store.Values.Any(v => v is TextGlossary))
            throw new InvalidOperationException("le projet a déjà un glossaire de traduction");
        if (before == null && e is ImageAsset && _store.Values.Count(v => v is ImageAsset) >= MaxImages)
            throw new InvalidOperationException($"plus de {MaxImages} images embarquées");
        if (before == null && e is LayerDefinition && _store.Values.Count(v => v is LayerDefinition) >= MaxDefinitions)
            throw new InvalidOperationException($"plus de {MaxDefinitions} définitions de calque");
        if (before == null && e is ProjectMacro && _store.Values.Count(v => v is ProjectMacro) >= MaxProjectMacros)
            throw new InvalidOperationException($"plus de {MaxProjectMacros} macros embarquées");
        if (before == null && e is EmbeddedSymbol && _store.Values.Count(v => v is EmbeddedSymbol) >= MaxDefinitions)
            throw new InvalidOperationException($"plus de {MaxDefinitions} symboles embarqués");
        ValidateCore(e, whole: false);
    }

    /// <summary>Règles propres à l'entité et à ses références, partagées par l'édition et le chargement. Toute valeur réelle doit être finie.</summary>
    private bool LayerNameInUse(string? name) =>
        name != null && _store.Values.Any(v => (v is FolioEntity f && string.Equals(f.Layer, name, StringComparison.OrdinalIgnoreCase))
            || (v is LayerDefinition d && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)));

    /// <param name="e">Entité à valider.</param>
    /// <param name="whole">Chargement complet : l'unicité des définitions est vérifiée en O(n) par <see cref="ValidateWhole"/>, pas ici.</param>
    private void ValidateCore(Entity e, bool whole)
    {
        if (e is FolioEntity fe)
        {
            if (_store.GetValueOrDefault(fe.FolioId) is not Folio) throw new InvalidOperationException($"folio inconnu : {fe.FolioId}");
            if (fe.Layer == null) throw new ArgumentException("calque nul");
        }
        switch (e)
        {
            case SymbolInstance si:
                if (string.IsNullOrEmpty(si.SymbolKey)) throw new ArgumentException("clé de symbole vide");
                Finite(si.Position, "position");
                if (!Enum.IsDefined(si.Rotation)) throw new ArgumentException($"rotation invalide : {(int)si.Rotation}");
                if (si.Tag == null) throw new ArgumentException("repère nul");
                if (si.ComponentId is { } cid && _store.GetValueOrDefault(cid) is not Component)
                    throw new InvalidOperationException($"composant inconnu : {cid}");
                break;
            case Wire w:
                foreach (var p in w.Points) Finite(p, "point de fil");
                if (!Wire.IsOrthogonal(w.Points)) throw new ArgumentException("un fil est une polyligne orthogonale d'au moins 2 points");
                if (!LammeCAD.Domain.Cables.WireColors.IsCanonical(w.Color)) throw new ArgumentException($"couleur de fil inconnue : {w.Color}");
                if (!LammeCAD.Domain.Wiring.WireClasses.IsValidId(w.Class)) throw new ArgumentException($"classe de fil invalide : {w.Class}");
                break;
            case GraphicShape s:
                foreach (var p in s.Points) Finite(p, "point de forme");
                Finite(s.Radius, "rayon");
                Finite(s.StartAngle, "angle de départ");
                Finite(s.SweepAngle, "angle d'ouverture");
                if (s.Stroke == null) throw new ArgumentException("style de trait nul");
                if (!(double.IsFinite(s.Stroke.Width) && s.Stroke.Width >= 0)) throw new ArgumentException($"épaisseur de trait invalide : {s.Stroke.Width}");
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
                if (s.Location is { } loc && (s.Kind != ShapeKind.Rect || loc.Length > 32 || loc.Any(char.IsControl)))
                    throw new ArgumentException("cadre de localisation : rectangle uniquement, 32 caractères au plus, sans caractère de contrôle");
                break;
            case TextItem t:
                Finite(t.Position, "position");
                Finite(t.Height, "hauteur");
                Finite(t.Angle, "angle");
                if (t.Text == null) throw new ArgumentException("texte nul");
                break;
            case Component c:
                if (c.Tag == null) throw new ArgumentException("repère nul");
                if (c.FunctionCode == null) throw new ArgumentException("code de fonction nul");
                break;
            case Folio f:
                if (!(double.IsFinite(f.Width) && f.Width > 0 && double.IsFinite(f.Height) && f.Height > 0))
                    throw new ArgumentException($"format de folio invalide : {f.Width} × {f.Height}");
                if (!(double.IsFinite(f.GridSpacing) && f.GridSpacing > 0)) throw new ArgumentException($"pas de grille invalide : {f.GridSpacing}");
                if (f.Name == null) throw new ArgumentException("nom de folio nul");
                foreach (var kv in f.Properties)
                {
                    if (kv.Key == null || kv.Key.Length > 64 || kv.Key.Any(char.IsControl)) throw new ArgumentException("propriété de folio : clé de 64 caractères au plus, sans caractère de contrôle");
                    // relevé des éléments générés (une entrée courte par élément) : donnée interne du générateur, plafond plus large
                    int max = kv.Key == LammeCAD.Domain.Reports.EndFolioMarks.ItemsKey ? 262_144 : 256;
                    if (kv.Value == null || kv.Value.Length > max || kv.Value.Any(char.IsControl)) throw new ArgumentException($"propriété de folio « {kv.Key} » : {max} caractères au plus, sans caractère de contrôle");
                }
                break;
            case EmbeddedSymbol es:
                // contenu de fichier non fiable : même contrôle que la bibliothèque utilisateur (clé user.*, validateur, bornes)
                if (es.Definition == null) throw new ArgumentException("définition de symbole nulle");
                var sd = es.Definition;
                if (sd.Key == null || sd.Name == null || sd.Category == null || sd.FunctionLetter == null || sd.Primitives.Any(p => p == null)
                    || sd.ConnectionPoints.Any(c => c == null || c.Id == null || c.Label == null) || sd.InternalLinks.Any(l => l == null) || sd.Keywords.Any(k => k == null))
                    throw new ArgumentException("définition de symbole incomplète");
                var ctx = sd.Attributes.TryGetValue(SymbolEditing.SymbolEditorRules.SourceKeyAttribute, out var src) && !string.IsNullOrWhiteSpace(src)
                    ? SymbolEditing.SymbolEditorContext.None with { InheritedPins = sd.ConnectionPoints } : SymbolEditing.SymbolEditorContext.None;
                if (SymbolEditing.SymbolEditorRules.Check(sd, ctx).FirstOrDefault(i => i.IsBlocking) is { } issue) throw new ArgumentException("symbole embarqué invalide : " + issue.Message);
                if (!whole && _store.Values.Any(v => v is EmbeddedSymbol o && o.Id != es.Id && o.Definition.Key == sd.Key))
                    throw new InvalidOperationException($"symbole déjà embarqué : {sd.Key}");
                break;
            case ProjectMacro pm:
                // contenu de fichier non fiable : taille bornée avant lecture, enveloppe relue par le codec, nom = nom de l'en-tête
                if (pm.Name == null || pm.Data == null) throw new ArgumentException("macro embarquée incomplète");
                if (pm.Data.Length > MaxProjectMacroBytes) throw new ArgumentException($"macro embarquée trop volumineuse ({pm.Data.Length} octets > {MaxProjectMacroBytes})");
                var decoded = LammeCAD.Domain.Macros.MacroCodec.TryDecode(pm.Data);
                if (!decoded.IsOk) throw new ArgumentException("macro embarquée invalide : " + decoded.Error);
                if (!string.Equals(decoded.Value!.Header.Name, pm.Name, StringComparison.Ordinal)) throw new ArgumentException("nom de macro embarquée différent de son en-tête");
                if (!whole && _store.Values.Any(v => v is ProjectMacro o && o.Id != pm.Id && string.Equals(o.Name, pm.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"macro déjà embarquée : {pm.Name}");
                break;
            case MacroOccurrence mo:
                // lien occurrence → macro (P24) : contenu de fichier non fiable, bornes et identifiants relus ; références mortes tolérées (entités supprimées à la main)
                // clés d'identité (P26b) contrôlées strictement à l'écriture seulement ; à la lecture, indicatives (écartées par la lecture du fichier, ignorées par la mise à jour)
                if (MacroOccurrence.Check(mo, strictIdentity: !whole) is { } badOcc) throw new ArgumentException(badOcc);
                if (!whole && _store.Values.Count(v => v is MacroOccurrence o && o.Id != mo.Id) >= MaxMacroOccurrences)
                    throw new InvalidOperationException($"plus de {MaxMacroOccurrences} occurrences de macro");
                break;
            case ProjectAttachment att:
                if (ProjectAttachment.Check(att) is { } badAttachment) throw new ArgumentException(badAttachment);
                break;
            case TextGlossary gl:
                if (TextGlossary.Check(gl) is { } badGlossary) throw new ArgumentException(badGlossary);
                break;
            case FolioImage fi:
                // contenu de fichier non fiable : cadre fini, non vide, à l'échelle d'un folio
                if (!(double.IsFinite(fi.Box.X) && double.IsFinite(fi.Box.Y) && fi.Box.Width > 0 && fi.Box.Height > 0 && fi.Box.Width <= 10_000 && fi.Box.Height <= 10_000
                      && Math.Abs(fi.Box.X) <= 100_000 && Math.Abs(fi.Box.Y) <= 100_000))
                    throw new ArgumentException("image de folio : cadre invalide");
                break;
            case ImageAsset img:
                // contenu de fichier non fiable : format, dimensions et taille revérifiés sur les octets
                if (ImageFormats.Check(img) is { } badImage) throw new ArgumentException(badImage);
                break;
            case ProjectInfo pi:
                if (DrawingRevisions.Check(pi.Revisions) is { } badRev) throw new ArgumentException(badRev);
                break;
            case TitleBlockDefinition tb:
                if (tb.Template == null) throw new ArgumentException("gabarit de cartouche nul");
                if (tb.Name == null || tb.Name.Length > 128 || tb.Name.Any(char.IsControl)) throw new ArgumentException("nom de cartouche : 128 caractères au plus, sans caractère de contrôle");
                if (TitleBlocks.Validate(tb.Template) is { Count: > 0 } bad) throw new ArgumentException("cartouche invalide : " + bad[0]);
                if (!whole && _store.Values.Any(v => v is TitleBlockDefinition { Template.Id: { } oid } o && o.Id != tb.Id && oid.Equals(tb.Template.Id, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"identifiant de cartouche déjà utilisé : {tb.Template.Id}");
                break;
            case LayerDefinition ld:
                if (ld.Name == null || ld.Name.Length > 4096) throw new ArgumentException("nom de calque nul ou trop long");
                if (ld.Description == null || ld.Description.Length > 4096) throw new ArgumentException("description de calque nulle ou trop longue");
                if (!whole && _store.Values.Any(v => v is LayerDefinition o && o.Id != ld.Id && string.Equals(o.Name, ld.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"calque déjà défini : {ld.Name}");
                break;
            default:
                ValidateElectrical(e);
                break;
        }
    }

    // ---------- borniers, câbles, automates (spec phase 5 § Intégrité, ADR-0006 § 2) ----------

    private const int MaxStart = 1_000_000;

    private void ValidateElectrical(Entity e)
    {
        switch (e)
        {
            case TerminalStrip ts:
                NotNull(ts.Tag, "repère"); NotNull(ts.Location, "localisation"); NotNull(ts.Description, "description"); NotNull(ts.FirstNumber, "premier numéro");
                if (!Enum.IsDefined(ts.Kind)) throw new ArgumentException($"type de bornier invalide : {(int)ts.Kind}");
                if (!Enum.IsDefined(ts.Gender)) throw new ArgumentException($"genre de connecteur invalide : {(int)ts.Gender}");
                if (ts.Gender != ConnectorGender.None && ts.Kind != TerminalStripKind.Connector) throw new ArgumentException("un genre n'est permis que sur un connecteur");
                if (ts.MateId == ts.Id) throw new ArgumentException("un connecteur ne peut pas être apparié à lui-même");
                NotNull(ts.FirstLevel, "premier étage");
                if (ts.FirstLevel.Length > 64 || ts.FirstLevel.Any(char.IsControl)) throw new ArgumentException("premier étage : 64 caractères au plus, sans caractère de contrôle");
                if (!Enum.IsDefined(ts.LevelOrder)) throw new ArgumentException($"enchaînement d'étages invalide : {(int)ts.LevelOrder}");
                break;
            case Terminal t:
                Parent<TerminalStrip>(t.StripId, "bornier");
                NotNull(t.Number, "numéro");
                if (!Enum.IsDefined(t.Kind)) throw new ArgumentException($"type de borne invalide : {(int)t.Kind}");
                if (t.Levels.Count is < 1 or > 16) throw new ArgumentException($"nombre de niveaux hors [1, 16] : {t.Levels.Count}");
                foreach (var l in t.Levels)
                {
                    if (l == null) throw new ArgumentException("niveau nul");
                    NotNull(l.Name, "nom de niveau"); NotNull(l.Bridge, "pont"); NotNull(l.Jumper, "cavalier");
                    if (l.Jumper.Length > 64 || l.Jumper.Any(char.IsControl)) throw new ArgumentException("cavalier : 64 caractères au plus, sans caractère de contrôle");
                    if (l.Symbol is { Pin: null }) throw new ArgumentException("broche de lien nulle");
                    // ADR-0023 : emplacements connus, L1 seulement dans Bridge, labels bornés
                    foreach (var (slot, label) in l.ExtraBridges)
                        if (slot == BridgeSlots.Default || !BridgeSlots.TryParse(slot, out _, out _) || label == null || label.Length > 64 || label.Any(char.IsControl))
                            throw new ArgumentException($"pont d'emplacement invalide : {slot}");
                }
                if (t.BridgeRanksLeft is < 1 or > BridgeSlots.MaxRank || t.BridgeRanksRight is < 1 or > BridgeSlots.MaxRank)
                    throw new ArgumentException($"rangs de pont hors [1, {BridgeSlots.MaxRank}]");
                if (t.MaxWiresPerSide is < 0 or > Terminal.MaxWiresLimit) throw new ArgumentException($"fils par côté hors [0, {Terminal.MaxWiresLimit}] : {t.MaxWiresPerSide}");
                if (t.Levels.SelectMany(l => l.Bridges()).FirstOrDefault(b => !t.HasSlot(b.Slot)) is { Label: { } over })
                    throw new ArgumentException($"pont « {over} » au-delà des rangs de pont de la borne");
                break;
            case Cable c:
                NotNull(c.Tag, "repère"); NotNull(c.Reference, "référence"); NotNull(c.Type, "type");
                if (c.CoreCount is < 1 or > 1000) throw new ArgumentException($"nombre d'âmes hors [1, 1000] : {c.CoreCount}");
                NonNegative(c.CrossSection, "section"); NonNegative(c.Length, "longueur");
                break;
            case CableCore k:
                Parent<Cable>(k.CableId, "câble");
                if (k.Index < 1) throw new ArgumentException($"numéro d'âme invalide : {k.Index}");
                NotNull(k.Color, "couleur"); NotNull(k.Marking, "marquage");
                NonNegative(k.CrossSection, "section");
                if (k.From is { Pin: null } || k.To is { Pin: null }) throw new ArgumentException("broche d'extrémité nulle");
                break;
            case PlcDevice p:
                NotNull(p.Tag, "repère"); NotNull(p.Family, "famille"); NotNull(p.Manufacturer, "fabricant");
                if (p.Addressing == null) throw new ArgumentException("format d'adresse nul");
                if (p.Addressing.Error() is { } err) throw new ArgumentException($"format d'adresse invalide : {err}");
                Start(p.InputStart); Start(p.OutputStart);
                break;
            case IoModule m:
                Parent<PlcDevice>(m.PlcId, "automate");
                NotNull(m.Tag, "repère"); NotNull(m.TemplateKey, "modèle"); NotNull(m.Designation, "désignation");
                if (m.Rack < 0 || m.Slot < 0) throw new ArgumentException($"emplacement invalide : {m.Rack}/{m.Slot}");
                if (m.Blocks.Count > 64) throw new ArgumentException("plus de 64 blocs de voies");
                foreach (var b in m.Blocks)
                    if (b == null || !Enum.IsDefined(b.Type) || b.Count is < 1 or > 4096) throw new ArgumentException($"bloc de voies invalide : {b}");
                if (m.InputStart is { } i) Start(i);
                if (m.OutputStart is { } o) Start(o);
                break;
            case IoPoint pt:
                Parent<IoModule>(pt.ModuleId, "carte");
                if (!Enum.IsDefined(pt.Type)) throw new ArgumentException($"type d'E/S invalide : {(int)pt.Type}");
                if (pt.Channel < 0) throw new ArgumentException($"canal invalide : {pt.Channel}");
                NotNull(pt.Address, "adresse"); NotNull(pt.Signal, "signal"); NotNull(pt.Comment, "commentaire");
                if (pt.Symbol is { Pin: null }) throw new ArgumentException("broche de lien nulle");
                break;
            // tableaux et circuits (spec phase 7 § Intégrité, ADR-0009 § 2-3) : règles partagées avec les moteurs
            case Board bd:
                if (bd.Error() is { } be) throw new ArgumentException($"tableau invalide : {be}");
                break;
            case Enclosure en:
                if (en.Error() is { } ene) throw new ArgumentException($"armoire invalide : {ene}");
                break;
            case LayoutItem li:
                Parent<Enclosure>(li.EnclosureId, "armoire");
                if (li.Error() is { } lie) throw new ArgumentException($"élément d'implantation invalide : {lie}");
                break;
            case LayoutView lv:
                Parent<Enclosure>(lv.EnclosureId, "armoire");
                if (lv.Error() is { } lve) throw new ArgumentException($"vue d'implantation invalide : {lve}");
                break;
            case LayoutDimension ld:
                Parent<Enclosure>(ld.EnclosureId, "armoire");
                if (ld.Error() is { } lde) throw new ArgumentException($"cote d'implantation invalide : {lde}");
                break;
            case NetworkSettings ns:
                if (ns.Error() is { } nse) throw new ArgumentException($"données de réseau invalides : {nse}");
                break;
            case Circuit ci:
                Parent<Board>(ci.BoardId, "tableau");
                if (ci.Error() is { } ce) throw new ArgumentException($"circuit invalide : {ce}");
                break;
        }
    }

    private void Parent<T>(EntityId id, string what) where T : Entity
    {
        if (_store.GetValueOrDefault(id) is not T) throw new InvalidOperationException($"{what} inconnu : {id}");
    }

    private static void NotNull(string? s, string what)
    {
        if (s == null) throw new ArgumentException($"{what} nul");
    }

    private static void NonNegative(double v, string what)
    {
        if (!(double.IsFinite(v) && v >= 0)) throw new ArgumentException($"{what} invalide : {v}");
    }

    private static void Start(int v)
    {
        if (v is < 0 or > MaxStart) throw new ArgumentException($"début d'adresse hors [0, {MaxStart}] : {v}");
    }

    /// <summary>Enfants de composition (bornes d'un bornier, âmes d'un câble, cartes d'un automate, voies d'une carte, circuits d'un tableau).</summary>
    // ponytail: balayage O(n) ; index par parent si la suppression de parents devient fréquente
    internal IEnumerable<Entity> ChildrenOf(EntityId parent) => _store.Values.Where(e => e switch
    {
        Terminal t => t.StripId == parent,
        CableCore k => k.CableId == parent,
        IoModule m => m.PlcId == parent,
        IoPoint p => p.ModuleId == parent,
        Circuit c => c.BoardId == parent,
        LayoutItem i => i.EnclosureId == parent,
        LayoutView v => v.EnclosureId == parent,
        LayoutDimension d => d.EnclosureId == parent,
        _ => false,
    });

    private static void Finite(double v, string what)
    {
        if (!double.IsFinite(v)) throw new ArgumentException($"{what} non finie : {v}");
    }

    private static void Finite(Point2 p, string what)
    {
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new ArgumentException($"{what} non finie : ({p.X} ; {p.Y})");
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
        if (!ReferenceEquals(_doc.Active, this)) throw new InvalidOperationException("une transaction imbriquée est encore ouverte : la terminer d'abord");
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
        Check();
        var cur = _doc.Get<T>(id) ?? throw new InvalidOperationException($"entité absente ou de type inattendu : {id}");
        Update(change(cur));
    }

    /// <summary>Supprime une entité. Refusé si elle est encore référencée (folio non vide, composant utilisé, parent de composition) : voir <see cref="RemoveCascade"/>.</summary>
    public void Remove(EntityId id)
    {
        Check();
        var before = _doc.Get(id) ?? throw new InvalidOperationException($"entité absente : {id}");
        if (before is Folio && _doc.EntitiesOf(id).Any()) throw new InvalidOperationException("le folio n'est pas vide (utiliser RemoveCascade)");
        if (before is Component && _doc.SymbolsOf(id).Any()) throw new InvalidOperationException("composant encore utilisé (utiliser RemoveCascade)");
        if (before is TerminalStrip or Cable or PlcDevice or IoModule or Board or Enclosure && _doc.ChildrenOf(id).Any())
            throw new InvalidOperationException($"{before.GetType().Name} a encore des éléments rattachés (utiliser RemoveCascade)");
        _doc.SetRaw(id, null);
        _changes.Add(new EntityChange(id, before, null));
    }

    /// <summary>Supprime l'entité et ce qui en dépend : contenu d'un folio ; détache les symboles d'un composant ; enfants de composition (bornes, âmes, cartes, voies, circuits).</summary>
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
                foreach (var s in _doc.SymbolsOf(id).ToList()) Update(s with { ComponentId = null });
                break;
            case TerminalStrip or Cable or PlcDevice or IoModule or Board or Enclosure:
                foreach (var child in _doc.ChildrenOf(id).Select(c => c.Id).ToList()) RemoveCascade(child);
                break;
        }
        Remove(id);
    }

    /// <summary>
    /// Remplace tout le contenu du document par <paramref name="target"/>, dans cette transaction (une seule étape d'annulation).
    /// Le contenu cible est validé <b>en entier</b> (<see cref="ProjectDocument.ValidateWhole"/>) avant la moindre écriture : sinon
    /// <see cref="InvalidDataException"/> et ni le document ni la transaction ne changent. Changements émis : suppressions, mises à jour,
    /// insertions (chacune triée par Id) ; un changement de type sous un même Id = suppression puis insertion.
    /// Une cible identique à l'état courant n'émet aucun changement.
    /// </summary>
    public void ReplaceContent(IReadOnlyCollection<Entity> target)
    {
        Check();
        ArgumentNullException.ThrowIfNull(target);
        var list = target.ToList();
        ProjectDocument.ValidateWhole(list);
        var wanted = list.ToDictionary(e => e.Id);
        var removals = new List<EntityChange>();
        var updates = new List<EntityChange>();
        var inserts = new List<EntityChange>();
        foreach (var cur in _doc.Entities)
        {
            if (!wanted.TryGetValue(cur.Id, out var next)) removals.Add(new EntityChange(cur.Id, cur, null));
            else if (cur.GetType() != next.GetType())
            {
                removals.Add(new EntityChange(cur.Id, cur, null));
                inserts.Add(new EntityChange(cur.Id, null, next));
            }
            else if (!cur.Equals(next)) updates.Add(new EntityChange(cur.Id, cur, next));
        }
        foreach (var e in list)
            if (!_doc.Contains(e.Id)) inserts.Add(new EntityChange(e.Id, null, e));
        foreach (var group in new[] { removals, updates, inserts })
        {
            group.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
            foreach (var c in group)
            {
                _doc.SetRaw(c.Id, c.After);
                _changes.Add(c);
            }
        }
    }

    /// <summary>Valide. Imbriquée : rend la main à la parente (ses changements sont déjà dans la liste commune). Refusé si une enfant est ouverte.</summary>
    public void Commit()
    {
        Check();
        if (_parent == null) FollowWireNumbers();
        _done = true;
        _doc.Finish(_parent, _changes, Name, commit: true);
    }

    /// <summary>Annule cette transaction, après avoir annulé ses transactions imbriquées encore ouvertes. Sans effet si elle est terminée.</summary>
    public void Rollback()
    {
        if (_done) return;
        while (_doc.Active is { } inner && !ReferenceEquals(inner, this)) inner.Rollback();
        _done = true;
        for (int i = _changes.Count - 1; i >= _start; i--)
        {
            var c = _changes[i];
            _doc.SetRaw(c.Id, c.Before);
        }
        _changes.RemoveRange(_start, _changes.Count - _start);
        _doc.Finish(_parent, _changes, Name, commit: false);
    }

    /// <summary>
    /// Un fil qui change de numéro (renumérotation, saisie, suppression) emporte ses rattachements aux goulottes dans la même étape d'annulation
    /// (<see cref="Domain.Layout.DuctWires.FollowRenumbering"/>) : quel que soit le service qui renumérote, le rattachement ne passe jamais à un autre fil.
    /// </summary>
    private void FollowWireNumbers()
    {
        static string? Num(Entity? e) => (e as Wire)?.Number?.Trim();
        Dictionary<EntityId, (string? Before, string? After)>? numbers = null;
        foreach (var c in _changes)
        {
            if (c.Before is not Wire && c.After is not Wire) continue;
            numbers ??= new();
            numbers[c.Id] = numbers.TryGetValue(c.Id, out var prev) ? (prev.Before, Num(c.After)) : (Num(c.Before), Num(c.After));
        }
        if (numbers == null || !numbers.Values.Any(n => !string.IsNullOrEmpty(n.Before) && !string.Equals(n.Before, n.After, StringComparison.OrdinalIgnoreCase))) return;
        var changes = numbers.Select(kv => (kv.Key, kv.Value.Before, kv.Value.After)).ToList();
        foreach (var duct in Domain.Layout.DuctWires.FollowRenumbering(changes, _doc.All<Wire>(), _doc.All<LayoutItem>()))
            Update(duct);
    }

    /// <summary>Sans <see cref="Commit"/>, la fin de portée annule tout (sécurité en cas d'exception).</summary>
    public void Dispose() => Rollback();
}
