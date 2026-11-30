using VoltCAD.Application.Documents;
using VoltCAD.Domain;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Layout;
using VoltCAD.Domain.Tagging;

namespace VoltCAD.Application.Layout;

/// <summary>
/// Commandes d'implantation (F-12) : chaque méthode = UNE transaction nommée (une étape d'annulation, y compris quand elle est appelée
/// depuis un outil qui a déjà ouvert la sienne). Un refus lève <see cref="InvalidOperationException"/> ou <see cref="ArgumentException"/>
/// en français, sans rien écrire. Aucune dimension par défaut : rails, goulottes et accessoires reçoivent leurs dimensions de l'appelant.
/// </summary>
public sealed class LayoutCommands
{
    /// <summary>Échelles admises (1:n).</summary>
    public static readonly IReadOnlyList<int> Scales = new[] { 1, 2, 5, 10, 20, 25, 50 };

    private const double LeftMargin = 12, TopMargin = 12, ViewGap = 20, TitleBlockReserve = 32;

    private readonly ProjectDocument _doc;
    private readonly LayoutService _svc;

    public LayoutCommands(ProjectDocument doc, LayoutService service)
    {
        _doc = doc;
        _svc = service;
    }

    public LayoutService Service => _svc;

    /// <summary>Accrochage de l'outil de placement à la grille de face de 5 mm (commande <c>layout.grid.toggle</c>).</summary>
    public bool FaceGridEnabled { get; set; } = true;

    // ---------- folio, armoire et vues ----------

    /// <summary>Nouveau folio d'implantation (numéro suivant).</summary>
    public Folio AddLayoutFolio(string name = "Implantation")
    {
        ArgumentNullException.ThrowIfNull(name);
        var folio = new Folio { Id = EntityId.New(), Name = name, Kind = FolioKind.Layout, Number = _doc.Folios.Select(f => f.Number).DefaultIfEmpty(0).Max() + 1 };
        using var tx = _doc.Begin("Nouveau folio d'implantation");
        tx.Add(folio);
        tx.Commit();
        return folio;
    }

    /// <summary>Plus petite échelle 1:n qui fait tenir côte à côte la face (porte) et le fond (plaque) dans le cadre du folio ; nul si aucune ne convient.</summary>
    public static int? ChooseScale(Folio folio, Enclosure enclosure)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(enclosure);
        var inner = FolioFrame.Of(folio).Inner;
        foreach (var n in Scales)
        {
            double width = LeftMargin + (enclosure.Width / n) + ViewGap + (enclosure.PlateWidth / n);
            double height = TopMargin + (Math.Max(enclosure.Height, enclosure.PlateHeight) / n) + TitleBlockReserve;
            if (width <= inner.Width && height <= inner.Height) return n;
        }
        return null;
    }

    /// <summary>
    /// Crée l'armoire (Id neuf) et ses deux vues, face puis fond, côte à côte sur un folio d'implantation, à l'échelle de
    /// <see cref="ChooseScale"/>. Refus explicite si le folio n'est pas un folio d'implantation ou si aucune échelle ne convient.
    /// </summary>
    public (Enclosure Enclosure, LayoutView Front, LayoutView Plate) PlaceEnclosure(Enclosure template, EntityId folio)
    {
        ArgumentNullException.ThrowIfNull(template);
        var f = _doc.Get<Folio>(folio) ?? throw new InvalidOperationException("folio introuvable");
        if (f.Kind != FolioKind.Layout) throw new InvalidOperationException($"le folio « {f.Name} » n'est pas un folio d'implantation");
        var enclosure = template with { Id = EntityId.New() };
        if (enclosure.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        var n = ChooseScale(f, enclosure) ?? throw new InvalidOperationException(
            $"aucune échelle (1:{Scales[0]} à 1:{Scales[^1]}) ne fait tenir la face et le fond de l'armoire {enclosure.Width:0.#} × {enclosure.Height:0.#} mm sur le folio « {f.Name} »");
        var inner = FolioFrame.Of(f).Inner;
        var origin = new Point2(inner.X + LeftMargin, inner.Y + TopMargin);
        var front = new LayoutView { Id = EntityId.New(), FolioId = folio, EnclosureId = enclosure.Id, Face = LayoutFace.Front, ScaleDenominator = n, Origin = origin };
        var plate = front with
        {
            Id = EntityId.New(), Face = LayoutFace.MountingPlate, Origin = new Point2(origin.X + (enclosure.Width / n) + ViewGap, origin.Y),
        };
        using var tx = _doc.Begin("Placer une armoire");
        tx.Add(enclosure);
        tx.Add(front);
        tx.Add(plate);
        tx.Commit();
        return (enclosure, front, plate);
    }

    /// <summary>
    /// Crée une vue d'une armoire existante (face donnée) sur un folio d'implantation, sans toucher aux éléments : sert à réafficher une armoire
    /// dont les vues ou le folio ont été supprimés. <paramref name="scale"/> nul : <see cref="ChooseScale"/> pour cette face seule ; sinon une
    /// des <see cref="Scales"/>. <paramref name="origin"/> nul : coin du cadre intérieur + marges.
    /// </summary>
    public LayoutView AddView(EntityId enclosure, LayoutFace face, EntityId folio, Point2? origin = null, int? scale = null)
    {
        var enc = _doc.Get<Enclosure>(enclosure) ?? throw new InvalidOperationException("armoire introuvable");
        var f = _doc.Get<Folio>(folio) ?? throw new InvalidOperationException("folio introuvable");
        if (f.Kind != FolioKind.Layout) throw new InvalidOperationException($"le folio « {f.Name} » n'est pas un folio d'implantation");
        var inner = FolioFrame.Of(f).Inner;
        double w = face == LayoutFace.Front ? enc.Width : enc.PlateWidth, h = face == LayoutFace.Front ? enc.Height : enc.PlateHeight;
        int n;
        if (scale is { } given)
        {
            if (!Scales.Contains(given)) throw new ArgumentException($"échelle 1:{given} non admise");
            n = given;
        }
        else
            n = Scales.Cast<int?>().FirstOrDefault(c => LeftMargin + (w / c!.Value) <= inner.Width && TopMargin + (h / c.Value) + TitleBlockReserve <= inner.Height)
                ?? throw new InvalidOperationException($"aucune échelle (1:{Scales[0]} à 1:{Scales[^1]}) ne fait tenir cette face sur le folio « {f.Name} »");
        var view = new LayoutView
        {
            Id = EntityId.New(), FolioId = folio, EnclosureId = enclosure, Face = face, ScaleDenominator = n,
            Origin = origin ?? new Point2(inner.X + LeftMargin, inner.Y + TopMargin),
        };
        if (view.Error() is { } err) throw new ArgumentException("vue invalide : " + err);
        using var tx = _doc.Begin("Ajouter une vue d'armoire");
        tx.Add(view);
        tx.Commit();
        return view;
    }

    /// <summary>Remplace l'armoire par la version modifiée (dimensions, localisation, règles…). Refus si elle est invalide.</summary>
    public void EditEnclosure(Enclosure updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (_doc.Get<Enclosure>(updated.Id) == null) throw new InvalidOperationException("armoire introuvable");
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        using var tx = _doc.Begin("Modifier l'armoire");
        tx.Update(updated);
        tx.Commit();
    }

    /// <summary>Supprime l'armoire, ses éléments, ses vues et ses cotes (<c>RemoveCascade</c>).</summary>
    public void DeleteEnclosure(EntityId enclosure)
    {
        if (_doc.Get<Enclosure>(enclosure) == null) throw new InvalidOperationException("armoire introuvable");
        using var tx = _doc.Begin("Supprimer l'armoire");
        tx.RemoveCascade(enclosure);
        tx.Commit();
    }

    // ---------- éléments ----------

    /// <summary>Place un équipement, un bornier ou un automate (lien faible vers sa cible). <paramref name="size"/> : surcharge facultative de l'encombrement.</summary>
    public LayoutItem PlaceItem(EntityId enclosure, LayoutFace face, LayoutItemKind kind, EntityId target, Point2 position,
        Rotation90 rotation = Rotation90.R0, EntityId? mountedOn = null, Dimensions? size = null)
    {
        if (kind is LayoutItemKind.Rail or LayoutItemKind.Duct or LayoutItemKind.Accessory)
            throw new ArgumentException("un rail, une goulotte ou un accessoire se place par AddRail / AddDuct / AddAccessory");
        RequireEnclosure(enclosure);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Kind = kind, Target = target, Position = position, Rotation = rotation,
            Size = size, MountedOn = mountedOn,
        };
        if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
        var info = _svc.Context.Target(item);
        if (!info.Valid)
            throw new InvalidOperationException(info.Status == LayoutTargetStatus.Missing ? "objet à placer introuvable" : "cet objet ne peut pas être placé comme " + LayoutTable.KindLabel(kind).ToLowerInvariant());
        if (mountedOn is { } rail) RequireRail(enclosure, face, rail);
        // Un équipement sans composant n'a pas d'identité stable (Device.Id = plus petit Id de symbole) : un composant est créé et
        // les symboles du groupe y sont rattachés dans la même transaction ; l'élément cible le composant. L'article reste porté par les symboles.
        var implicitDevice = kind == LayoutItemKind.Device ? _svc.Context.ImplicitDevice(target) : null;
        using var tx = _doc.Begin("Placer un appareil");
        if (implicitDevice != null)
        {
            var component = new Component { Id = EntityId.New(), Tag = implicitDevice.Tag };
            tx.Add(component);
            foreach (var m in implicitDevice.Members) tx.Update(m.Symbol with { ComponentId = component.Id });
            item = item with { Target = component.Id };
        }
        tx.Add(item);
        tx.Commit();
        return item;
    }

    public LayoutItem AddRail(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0) =>
        AddOwn("Ajouter un rail", LayoutItemKind.Rail, enclosure, face, position, size, article, label, rotation);

    public LayoutItem AddDuct(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0) =>
        AddOwn("Ajouter une goulotte", LayoutItemKind.Duct, enclosure, face, position, size, article, label, rotation);

    public LayoutItem AddAccessory(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0) =>
        AddOwn("Ajouter un accessoire", LayoutItemKind.Accessory, enclosure, face, position, size, article, label, rotation);

    private LayoutItem AddOwn(string name, LayoutItemKind kind, EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article, string label, Rotation90 rotation)
    {
        ArgumentNullException.ThrowIfNull(size);
        RequireEnclosure(enclosure);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Kind = kind, Position = position, Rotation = rotation, Size = size,
            ArticleRef = string.IsNullOrWhiteSpace(article) ? null : article.Trim(), Label = label ?? "",
        };
        if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
        using var tx = _doc.Begin(name);
        tx.Add(item);
        tx.Commit();
        return item;
    }

    /// <summary>
    /// Déplace des éléments et des cotes (mm de face). Un rail entraîne les éléments posés dessus, dans la même transaction.
    /// <paramref name="reattach"/> : après un déplacement à la main, l'élément garde son rail s'il est encore dessus, sinon prend le rail
    /// sous son axe, sinon n'est plus posé (les éléments entraînés par leur rail ne sont pas réévalués). Rend le nombre d'entités modifiées.
    /// </summary>
    public int Move(IEnumerable<EntityId> ids, Vector2 delta, bool reattach = false)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (!(double.IsFinite(delta.X) && double.IsFinite(delta.Y))) throw new ArgumentException("déplacement non fini");
        var chosen = ids.Distinct().ToList();
        if (delta.X == 0 && delta.Y == 0) return 0;
        var ctx = _svc.Context;
        var selectedItems = chosen.Select(i => _doc.Get<LayoutItem>(i)).Where(i => i != null).Select(i => i!).ToList();
        var moving = selectedItems.ToDictionary(i => i.Id);
        var railIds = selectedItems.Where(i => i.Kind == LayoutItemKind.Rail).Select(i => i.Id).ToHashSet();
        var dragged = new List<LayoutItem>();
        foreach (var it in _doc.All<LayoutItem>())
            if (!moving.ContainsKey(it.Id) && it.MountedOn is { } r && railIds.Contains(r)) { moving[it.Id] = it; dragged.Add(it); }
        var newPos = moving.Values.ToDictionary(i => i.Id, i => new Point2(i.Position.X + delta.X, i.Position.Y + delta.Y));
        var dims = chosen.Select(i => _doc.Get<LayoutDimension>(i)).Where(d => d != null).Select(d => d!).ToList();
        if (moving.Count == 0 && dims.Count == 0) throw new InvalidOperationException("aucun élément d'implantation à déplacer");

        var explicitItems = selectedItems.Where(i => i.Kind != LayoutItemKind.Rail && !(i.MountedOn is { } mr && railIds.Contains(mr))).ToHashSet();
        using var tx = _doc.Begin("Déplacer");
        foreach (var it in moving.Values)
        {
            var moved = it with { Position = newPos[it.Id] };
            if (reattach && explicitItems.Contains(it)) moved = moved with { MountedOn = RailFor(ctx, moved, newPos) };
            tx.Update(moved);
        }
        foreach (var d in dims) tx.Update(d with { Start = d.Start + delta, End = d.End + delta });
        tx.Commit();
        return moving.Count + dims.Count;
    }

    /// <summary>Rail conservé s'il porte encore l'élément, sinon rail dont l'axe traverse l'élément (le plus proche), sinon nul. Dimensions inconnues : inchangé.</summary>
    private EntityId? RailFor(LayoutContext ctx, LayoutItem moved, IReadOnlyDictionary<EntityId, Point2> newPos)
    {
        if (moved.IsOwn) return null;
        var size = LayoutSizes.Resolve(moved, ctx);
        if (!size.IsKnown) return moved.MountedOn;
        var rect = LayoutSizes.Footprint(moved, size);
        var candidates = new List<(LayoutItem Rail, Rect2 Rect)>();
        foreach (var rail in ctx.Items.Where(r => r.Kind == LayoutItemKind.Rail && r.EnclosureId == moved.EnclosureId && r.Face == moved.Face && r.Error() == null))
        {
            var at = newPos.TryGetValue(rail.Id, out var p) ? rail with { Position = p } : rail;
            candidates.Add((at, LayoutSizes.Footprint(at, LayoutSizes.Resolve(at, ctx))));
        }
        if (moved.MountedOn is { } cur && candidates.Any(c => c.Rail.Id == cur && LayoutChecker.IsOnRail(rect, c.Rect, c.Rail.Rotation))) return cur;
        double Axis((LayoutItem Rail, Rect2 Rect) c) => c.Rail.Rotation is Rotation90.R0 or Rotation90.R180
            ? Math.Abs(c.Rect.Y + (c.Rect.Height / 2) - rect.Center.Y) : Math.Abs(c.Rect.X + (c.Rect.Width / 2) - rect.Center.X);
        var under = candidates.Where(c => LayoutChecker.IsOnRail(rect, c.Rect, c.Rail.Rotation)).OrderBy(Axis).ThenBy(c => c.Rail.Id.Value).Select(c => (EntityId?)c.Rail.Id).FirstOrDefault();
        return under;
    }

    /// <summary>
    /// Quart de tour (sens horaire) autour du centre de l'emprise : la position est recalculée pour que le centre reste fixe.
    /// Dimensions inconnues : seule la rotation change (le marqueur est symétrique).
    /// </summary>
    public LayoutItem Rotate(EntityId item)
    {
        var it = _doc.Get<LayoutItem>(item) ?? throw new InvalidOperationException("élément d'implantation introuvable");
        var next = (Rotation90)(((int)it.Rotation + 90) % 360);
        var turned = it with { Rotation = next };
        var size = LayoutSizes.Resolve(it, _svc.Context);
        if (size.IsKnown)
        {
            var before = LayoutSizes.Footprint(it, size);
            var after = LayoutSizes.Footprint(turned, size);
            var c = before.Center;
            // Position arrondie au nanomètre (1e-6 mm) : quatre quarts de tour rendent exactement une position de cette grille (pas de dérive de flottants).
            turned = turned with { Position = new Point2(Math.Round(c.X - (after.Width / 2), 6), Math.Round(c.Y - (after.Height / 2), 6)) };
        }
        using var tx = _doc.Begin("Pivoter");
        tx.Update(turned);
        tx.Commit();
        return turned;
    }

    /// <summary>Pose l'élément sur un rail (même armoire, même face). L'élément n'est pas déplacé : un écart à l'axe est signalé par le contrôle.</summary>
    public void Mount(EntityId item, EntityId rail)
    {
        var it = _doc.Get<LayoutItem>(item) ?? throw new InvalidOperationException("élément d'implantation introuvable");
        if (it.IsOwn) throw new InvalidOperationException("seuls un appareil, un bornier ou un automate se posent sur un rail");
        RequireRail(it.EnclosureId, it.Face, rail);
        using var tx = _doc.Begin("Poser sur un rail");
        tx.Update(it with { MountedOn = rail });
        tx.Commit();
    }

    public void Unmount(EntityId item)
    {
        var it = _doc.Get<LayoutItem>(item) ?? throw new InvalidOperationException("élément d'implantation introuvable");
        if (it.MountedOn == null) return;
        using var tx = _doc.Begin("Retirer du rail");
        tx.Update(it with { MountedOn = null });
        tx.Commit();
    }

    public LayoutDimension AddDimension(EntityId enclosure, LayoutFace face, Point2 start, Point2 end, double offset = 10)
    {
        RequireEnclosure(enclosure);
        var d = new LayoutDimension { Id = EntityId.New(), EnclosureId = enclosure, Face = face, Start = start, End = end, Offset = offset };
        if (d.Error() is { } err) throw new ArgumentException("cote invalide : " + err);
        using var tx = _doc.Begin("Ajouter une cote");
        tx.Add(d);
        tx.Commit();
        return d;
    }

    /// <summary>
    /// Supprime des éléments et des cotes. Les éléments posés sur un rail supprimé et conservés sont remis à « non posé » dans la même
    /// transaction. Rend le nombre d'entités supprimées ; aucun objet d'implantation désigné → refus.
    /// </summary>
    public int DeleteItems(IEnumerable<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var doomed = ids.Distinct().Where(i => _doc.Get(i) is LayoutItem or LayoutDimension).ToList();
        if (doomed.Count == 0) throw new InvalidOperationException("aucun élément d'implantation à supprimer");
        var set = doomed.ToHashSet();
        using var tx = _doc.Begin("Supprimer des éléments d'implantation");
        foreach (var other in _doc.All<LayoutItem>().Where(i => !set.Contains(i.Id) && i.MountedOn is { } r && set.Contains(r)).ToList())
            tx.Update(other with { MountedOn = null });
        foreach (var id in doomed) tx.Remove(id);
        tx.Commit();
        return doomed.Count;
    }

    // ---------- zones, disposition automatique, orphelins ----------

    /// <summary>Zone nommée (rectangle de face, mm) : repère de dessin sans nomenclature ni chevauchement. Profondeur nulle.</summary>
    public LayoutItem AddZone(EntityId enclosure, LayoutFace face, Point2 position, double width, double height, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        RequireEnclosure(enclosure);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Kind = LayoutItemKind.Zone, Position = position,
            Size = new Dimensions(width, height, 0), Label = label.Trim(),
        };
        if (item.Error() is { } err) throw new ArgumentException("zone invalide : " + err);
        using var tx = _doc.Begin("Créer une zone");
        tx.Add(item);
        tx.Commit();
        return item;
    }

    /// <summary>Aperçu de la disposition automatique de la plaque : ce qui serait créé et ce qui n'a pas tenu, sans rien écrire.</summary>
    public ArrangePlan PlanArrangement(EntityId enclosure, ArrangeOptions options) => LayoutArranger.Plan(_svc.Context, enclosure, options);

    /// <summary>
    /// Applique la disposition automatique en UNE transaction (une étape d'annulation) : rails et goulottes neufs, appareils posés sur leur rail.
    /// Un équipement sans composant reçoit son composant dans la même transaction (comme <see cref="PlaceItem"/>). Rien n'est écrit si aucun
    /// appareil ne peut être placé ; le plan rendu dit alors pourquoi (<see cref="ArrangePlan.NotPlaced"/>).
    /// </summary>
    public ArrangePlan AutoArrange(EntityId enclosure, ArrangeOptions options)
    {
        var ctx = _svc.Context;
        var plan = LayoutArranger.Plan(ctx, enclosure, options);
        if (plan.IsEmpty) return plan;
        var railIds = plan.Rails.Select(_ => EntityId.New()).ToList();
        var entities = new List<LayoutItem>();
        foreach (var r in plan.Rails)
            entities.Add(Own(LayoutItemKind.Rail, enclosure, r.Position, new Dimensions(r.Length, options.RailHeight, options.RailDepth), options.RailArticle, $"{options.RailLabel} {r.Index + 1}", railIds[r.Index]));
        for (int i = 0; i < plan.Ducts.Count; i++)
            entities.Add(Own(LayoutItemKind.Duct, enclosure, plan.Ducts[i].Position, new Dimensions(plan.Ducts[i].Length, options.DuctHeight, options.DuctDepth), options.DuctArticle, $"{options.DuctLabel} {i + 1}", EntityId.New()));
        var components = new List<(Device Device, Component Component)>();
        foreach (var d in plan.Devices)
        {
            var item = new LayoutItem
            {
                Id = EntityId.New(), EnclosureId = enclosure, Face = LayoutFace.MountingPlate, Kind = d.Placeable.Kind, Target = d.Placeable.Target, Position = d.Position,
                MountedOn = d.NewRail is { } n ? railIds[n] : d.ExistingRail,
            };
            if (d.Placeable.Kind == LayoutItemKind.Device && ctx.ImplicitDevice(d.Placeable.Target) is { } implicitDevice)
            {
                var component = new Component { Id = EntityId.New(), Tag = implicitDevice.Tag };
                components.Add((implicitDevice, component));
                item = item with { Target = component.Id };
            }
            if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
            entities.Add(item);
        }
        using var tx = _doc.Begin("Disposition automatique");
        foreach (var (device, component) in components)
        {
            tx.Add(component);
            foreach (var m in device.Members) tx.Update(m.Symbol with { ComponentId = component.Id });
        }
        foreach (var e in entities) tx.Add(e);
        tx.Commit();
        return plan;
    }

    private static LayoutItem Own(LayoutItemKind kind, EntityId enclosure, Point2 position, Dimensions size, string? article, string label, EntityId id)
    {
        var item = new LayoutItem
        {
            Id = id, EnclosureId = enclosure, Face = LayoutFace.MountingPlate, Kind = kind, Position = position, Size = size,
            ArticleRef = string.IsNullOrWhiteSpace(article) ? null : article.Trim(), Label = label,
        };
        if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
        return item;
    }

    /// <summary>
    /// Supprime, sur demande explicite, les éléments d'implantation dont l'objet du schéma n'existe plus (anomalie « Cible absente »), en une
    /// transaction. <paramref name="enclosure"/> nul : toutes les armoires. Rend le nombre d'éléments supprimés (0 : rien n'est écrit).
    /// </summary>
    public int RemoveOrphans(EntityId? enclosure = null)
    {
        var orphans = _svc.Orphans.Where(i => enclosure == null || i.EnclosureId == enclosure).Select(i => i.Id).ToList();
        if (orphans.Count == 0) return 0;
        return DeleteItems(orphans);
    }

    // ---------- contrôles communs ----------

    private void RequireEnclosure(EntityId id)
    {
        if (_doc.Get<Enclosure>(id) == null) throw new InvalidOperationException("armoire introuvable");
    }

    private void RequireRail(EntityId enclosure, LayoutFace face, EntityId rail)
    {
        if (!(_doc.Get<LayoutItem>(rail) is { Kind: LayoutItemKind.Rail } r && r.EnclosureId == enclosure && r.Face == face))
            throw new InvalidOperationException("le rail doit appartenir à la même armoire et à la même face");
    }
}
