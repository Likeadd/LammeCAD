using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Tagging;

/// <summary>
/// Applique les plans du Domain (repérage, numérotation des fils) et les opérations sur les composants.
/// Chaque opération = UNE transaction (une seule étape d'annulation) ; imbriquée dans une transaction ouverte, elle s'y fond.
/// </summary>
public sealed class TaggingService
{
    /// <summary>Longueur maximale d'un repère saisi (<see cref="AssignToComponent"/>), alignée sur le repère manuel de fil.</summary>
    public const int MaxTagLength = ManualWireNumber.MaxLength;

    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public TaggingService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
    }

    // ---------- repérage ----------

    /// <summary>
    /// Plan de repérage. <paramref name="symbols"/> non nul : seuls les équipements de ces symboles sont repérés,
    /// les autres sont figés (traités comme verrouillés, leurs repères restent réservés).
    /// </summary>
    public TagPlan PlanTags(bool renumberExisting, IReadOnlyCollection<EntityId>? symbols = null)
    {
        var entities = _doc.Entities.ToList();
        if (symbols != null) entities = Freeze(entities, symbols);
        return TagEngine.Plan(entities, _catalog, null, renumberExisting);
    }

    private List<Entity> Freeze(List<Entity> entities, IReadOnlyCollection<EntityId> symbols)
    {
        var model = DeviceModel.Build(entities, _catalog);
        var selected = symbols.Select(model.DeviceOf).Where(d => d != null).Select(d => d!.Id).ToHashSet();
        var frozen = new Dictionary<EntityId, Entity>();
        foreach (var d in model.Devices.Where(d => !selected.Contains(d.Id) && !d.Locked))
        {
            if (d.Component is { } c) frozen[c.Id] = c with { Attributes = c.Attributes.With(TagEngine.LockedAttribute, "true") };
            else foreach (var m in d.Members) frozen[m.Symbol.Id] = m.Symbol with { Attributes = m.Symbol.Attributes.With(TagEngine.LockedAttribute, "true") };
        }
        return entities.Select(e => frozen.GetValueOrDefault(e.Id, e)).ToList();
    }

    /// <summary>Applique un plan en une transaction ; retourne le nombre de changements.</summary>
    public int Apply(TagPlan plan, string name = "Repérage automatique")
    {
        if (plan.IsEmpty) return 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get(c.Entity) is { } e) tx.Update(TagPlan.Apply(e, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    public int AutoTag(bool renumberExisting, IReadOnlyCollection<EntityId>? symbols = null) =>
        Apply(PlanTags(renumberExisting, symbols), symbols == null ? "Repérage automatique" : "Repérage de la sélection");

    /// <summary>À l'insertion : repère l'équipement du symbole sans toucher aux autres ni renuméroter (même transaction que l'insertion si elle est ouverte).</summary>
    public int AutoTagInserted(EntityId symbol) => Apply(PlanTags(false, new[] { symbol }), "Repérage à l'insertion");

    // ---------- numérotation des fils ----------

    public WireNumberPlan PlanWires(bool renumberExisting)
    {
        var potentials = !_doc.InTransaction && _potentials != null
            ? _potentials.Result
            : new PotentialEngine(_catalog).Compute(_doc.All<FolioEntity>());
        return WireNumbering.Plan(_doc.Entities.ToList(), potentials, null, renumberExisting);
    }

    public int Apply(WireNumberPlan plan, string name = "Numérotation des fils")
    {
        if (plan.IsEmpty) return 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get<Wire>(c.Wire) is { } w) tx.Update(WireNumberPlan.Apply(w, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    public int AutoNumberWires(bool renumberExisting) => Apply(PlanWires(renumberExisting));

    // ---------- composants ----------

    private DeviceModel Model() => DeviceModel.Build(_doc.Entities.ToList(), _catalog);

    private static IEnumerable<Device> DevicesOf(DeviceModel m, IEnumerable<EntityId> ids) =>
        ids.Select(i => m.Devices.FirstOrDefault(d => d.Id == i) ?? m.DeviceOf(i)).Where(d => d != null).Select(d => d!).Distinct();

    /// <summary>
    /// Rattache les symboles (équipements) au composant de ce repère, créé s'il n'existe pas. Les composants laissés sans symbole sont supprimés,
    /// sauf s'ils sont visés par un élément d'implantation. Refus (aucune écriture) : repère vide, trop long ou avec caractère de contrôle
    /// (<see cref="ArgumentException"/>) ; symbole d'un équipement au repère verrouillé (<see cref="InvalidOperationException"/>).
    /// </summary>
    public Component AssignToComponent(IEnumerable<EntityId> symbols, string tag)
    {
        tag = tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("repère vide", nameof(tag));
        if (tag.Length > MaxTagLength || tag.Any(char.IsControl))
            throw new ArgumentException($"repère invalide : {MaxTagLength} caractères au plus, sans caractère de contrôle", nameof(tag));
        var targets = symbols.Distinct().Select(id => _doc.Get<SymbolInstance>(id))
            .Where(s => s != null && (_catalog.Find(s.SymbolKey) is not { } d || DeviceModel.IsDeviceRole(d.Role))).Select(s => s!).ToList();
        if (targets.Count == 0) throw new InvalidOperationException("aucun symbole à rattacher");

        var comp = _doc.All<Component>().Where(c => c.Tag.Trim() == tag).MinBy(c => c.Id.Value);
        var model = Model();
        // un équipement au repère verrouillé ne change pas de repère : refus avant toute écriture
        if (targets.Where(s => comp == null || s.ComponentId != comp.Id).Select(s => model.DeviceOf(s.Id)).FirstOrDefault(d => d is { Locked: true }) is { } locked)
            throw new InvalidOperationException($"le repère « {locked.Tag} » est verrouillé : déverrouiller l'équipement avant de le rattacher à un autre repère");

        using var tx = _doc.Begin("Rattacher au composant");
        if (comp == null) { comp = new Component { Id = EntityId.New(), Tag = tag }; tx.Add(comp); }
        var previous = new HashSet<EntityId>();
        foreach (var s in targets)
        {
            if (s.ComponentId is { } old && old != comp.Id) previous.Add(old);
            tx.Update(s with { ComponentId = comp.Id, Tag = comp.Tag });
        }
        // un composant visé par un élément d'implantation est gardé (pas de cible pendante, comme Couper)
        var targeted = _doc.All<LayoutItem>().Select(i => i.Target).OfType<EntityId>().ToHashSet();
        foreach (var old in previous)
            if (_doc.Contains(old) && !_doc.SymbolsOf(old).Any() && !targeted.Contains(old)) tx.Remove(old);
        tx.Commit();
        return comp;
    }

    /// <summary>Renomme l'équipement (composant ou symbole) et propage le repère à toutes ses représentations. Refusé si le repère est déjà pris.</summary>
    public void RenameComponent(EntityId target, string newTag)
    {
        newTag = newTag?.Trim() ?? "";
        if (newTag.Length == 0) throw new ArgumentException("repère vide", nameof(newTag));
        var model = Model();
        var dev = DevicesOf(model, new[] { target }).FirstOrDefault() ?? throw new InvalidOperationException("équipement introuvable");
        if (dev.Tag == newTag) return;
        if (model.Devices.Any(d => d != dev && d.Tag == newTag) || model.UnusedComponents.Any(c => c.Tag.Trim() == newTag))
            throw new InvalidOperationException($"le repère « {newTag} » est déjà utilisé");
        using var tx = _doc.Begin("Renommer le composant");
        SetTag(tx, dev, newTag);
        tx.Commit();
    }

    /// <summary>Efface le repère des équipements (hors verrouillés) ; retourne leur nombre.</summary>
    public int ClearTags(IEnumerable<EntityId> symbols)
    {
        var devices = DevicesOf(Model(), symbols).Where(d => !d.Locked && (d.Tag.Length > 0 || d.Members.Any(m => m.Symbol.Tag.Length > 0))).ToList();
        if (devices.Count == 0) return 0;
        using var tx = _doc.Begin("Effacer les repères");
        foreach (var d in devices) SetTag(tx, d, "");
        tx.Commit();
        return devices.Count;
    }

    private static void SetTag(Transaction tx, Device d, string tag)
    {
        if (d.Component is { } c) tx.Update(c with { Tag = tag });
        foreach (var m in d.Members) tx.Update(m.Symbol with { Tag = tag });
    }

    /// <summary>Verrouille ou déverrouille le repère des équipements ; retourne leur nombre.</summary>
    public int SetLocked(IEnumerable<EntityId> symbols, bool locked)
    {
        var devices = DevicesOf(Model(), symbols).ToList();
        if (devices.Count == 0) return 0;
        using var tx = _doc.Begin(locked ? "Verrouiller le repère" : "Déverrouiller le repère");
        foreach (var d in devices)
        {
            if (locked)
            {
                if (d.Locked) continue;
                if (d.Component is { } c) tx.Update(c with { Attributes = c.Attributes.With(TagEngine.LockedAttribute, "true") });
                else foreach (var m in d.Members) tx.Update(m.Symbol with { Attributes = m.Symbol.Attributes.With(TagEngine.LockedAttribute, "true") });
            }
            else
            {
                if (d.Component is { } c && c.Attributes.ContainsKey(TagEngine.LockedAttribute))
                    tx.Update(c with { Attributes = c.Attributes.Without(TagEngine.LockedAttribute) });
                foreach (var m in d.Members.Where(m => m.Symbol.Attributes.ContainsKey(TagEngine.LockedAttribute)))
                    tx.Update(m.Symbol with { Attributes = m.Symbol.Attributes.Without(TagEngine.LockedAttribute) });
            }
        }
        tx.Commit();
        return devices.Count;
    }

    /// <summary>Fonction ou localisation (aspect IEC 81346) de l'équipement : sur le composant s'il existe, sinon sur le symbole d'ancrage. Vide = retire.</summary>
    public void SetAspect(EntityId symbol, string key, string value)
    {
        if (key is not (TagEngine.FunctionAttribute or TagEngine.LocationAttribute)) throw new ArgumentException("aspect inconnu : " + key, nameof(key));
        var dev = DevicesOf(Model(), new[] { symbol }).FirstOrDefault() ?? throw new InvalidOperationException("équipement introuvable");
        value = value.Trim();
        ValueMap With(ValueMap a) => value.Length == 0 ? a.Without(key) : a.With(key, value);
        using var tx = _doc.Begin(key == TagEngine.FunctionAttribute ? "Modifier la fonction" : "Modifier la localisation");
        if (dev.Component is { } c) tx.Update(c with { Attributes = With(c.Attributes) });
        else tx.Update(dev.Anchor.Symbol with { Attributes = With(dev.Anchor.Symbol.Attributes) });
        tx.Commit();
    }

    /// <summary>
    /// Même valeur d'aspect pour les équipements des symboles donnés, en UNE transaction (sélecteur d'aspect V6) ; retourne le nombre
    /// d'équipements modifiés (0 : déjà à cette valeur, aucune étape). Valeur : 200 caractères au plus, sans caractère de contrôle.
    /// </summary>
    public int SetAspects(IReadOnlyCollection<EntityId> symbols, string key, string value)
    {
        if (key is not (TagEngine.FunctionAttribute or TagEngine.LocationAttribute)) throw new ArgumentException("aspect inconnu : " + key, nameof(key));
        value = (value ?? "").Trim();
        if (value.Length > 200 || value.Any(char.IsControl)) throw new ArgumentException("valeur d'aspect : 200 caractères au plus, sans caractère de contrôle", nameof(value));
        // revue lots 2-4 m5 : les préfixes d'aspect découperaient la valeur à la relecture du repère
        if (value.IndexOfAny(new[] { '=', '+', '-' }) >= 0) throw new ArgumentException("valeur d'aspect : sans « = », « + » ni « - » (préfixes IEC 81346)", nameof(value));
        ValueMap With(ValueMap a) => value.Length == 0 ? a.Without(key) : a.With(key, value);
        var changed = new List<Entity>();
        foreach (var dev in DevicesOf(Model(), symbols).DistinctBy(d => d.Id))
        {
            Entity after = dev.Component is { } c ? c with { Attributes = With(c.Attributes) } : dev.Anchor.Symbol with { Attributes = With(dev.Anchor.Symbol.Attributes) };
            Entity before = dev.Component is { } c0 ? c0 : dev.Anchor.Symbol;
            if (after != before) changed.Add(after);
            // effacement : l'attribut porté aussi par le symbole d'ancrage d'un composant garderait la valeur effective (revue lots 2-4 m5)
            if (value.Length == 0 && dev.Component != null && dev.Anchor.Symbol.Attributes.ContainsKey(key))
                changed.Add(dev.Anchor.Symbol with { Attributes = dev.Anchor.Symbol.Attributes.Without(key) });
        }
        if (changed.Count == 0) return 0;
        using var tx = _doc.Begin(key == TagEngine.FunctionAttribute ? "Modifier la fonction" : "Modifier la localisation");
        foreach (var e in changed) tx.Update(e);
        tx.Commit();
        return changed.Count;
    }

    /// <summary>Arbre des équipements par fonction ou par localisation effective (vue par aspect V6).</summary>
    public AspectNode AspectTree(AspectKind kind) => Domain.Tagging.AspectTree.Build(Model(), CurrentTagSettings, kind);

    // ---------- réglages ----------

    /// <summary>Réglages courants (<see cref="FormatException"/> si ceux du projet sont invalides).</summary>
    public TagSettings CurrentTagSettings => TagSettings.FromSettings(_doc.Info?.Settings ?? ValueMap.Empty);

    /// <summary>
    /// Modifie des clés de <see cref="ProjectInfo.Settings"/> (valeur vide ou nulle = retire la clé). Validé avant écriture :
    /// <see cref="FormatException"/> nommant la clé, rien n'est écrit.
    /// </summary>
    public void UpdateSettings(IEnumerable<KeyValuePair<string, string?>> changes)
    {
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var map = info.Settings;
        foreach (var (k, v) in changes) map = string.IsNullOrWhiteSpace(v) ? map.Without(k) : map.With(k, v.Trim());
        _ = TagSettings.FromSettings(map);
        _ = WireNumberSettings.FromSettings(map);
        if (map == info.Settings) return;
        using var tx = _doc.Begin("Réglages de repérage");
        tx.Update(info with { Settings = map });
        tx.Commit();
    }
}
