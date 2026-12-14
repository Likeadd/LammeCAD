using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Layout;

/// <summary>
/// Commandes d'implantation (F-12) : chaque méthode = UNE transaction nommée (une étape d'annulation, y compris quand elle est appelée
/// depuis un outil qui a déjà ouvert la sienne). Un refus lève <see cref="InvalidOperationException"/> ou <see cref="ArgumentException"/>
/// en français, sans rien écrire. Aucune dimension par défaut : rails, goulottes et accessoires reçoivent leurs dimensions de l'appelant.
/// </summary>
public sealed class LayoutCommands
{
    /// <summary>Échelles admises (1:n).</summary>
    public static readonly IReadOnlyList<int> Scales = new[] { 1, 2, 5, 10, 20, 25, 50 };

    private const double LeftMargin = 18, TopMargin = 18, ViewGap = 20, TitleBlockReserve = 32, LegendReserve = 14;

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
            double width = LeftMargin + (enclosure.FaceWidth(LayoutFace.Front) / n) + ViewGap + (enclosure.PlateWidth / n);
            double height = TopMargin + (Math.Max(enclosure.FaceHeight(LayoutFace.Front), enclosure.PlateHeight) / n) + TitleBlockReserve;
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
            Id = EntityId.New(), Face = LayoutFace.MountingPlate, Origin = new Point2(origin.X + (enclosure.FaceWidth(LayoutFace.Front) / n) + ViewGap, origin.Y),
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
    public LayoutView AddView(EntityId enclosure, LayoutFace face, EntityId folio, Point2? origin = null, int? scale = null, int sheet = 1)
    {
        var enc = _doc.Get<Enclosure>(enclosure) ?? throw new InvalidOperationException("armoire introuvable");
        var f = _doc.Get<Folio>(folio) ?? throw new InvalidOperationException("folio introuvable");
        if (f.Kind != FolioKind.Layout) throw new InvalidOperationException($"le folio « {f.Name} » n'est pas un folio d'implantation");
        RequireSheet(enc, face, sheet);
        var inner = FolioFrame.Of(f).Inner;
        double w = enc.FaceWidth(face, sheet), h = enc.FaceHeight(face, sheet);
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
            Id = EntityId.New(), FolioId = folio, EnclosureId = enclosure, Face = face, Sheet = sheet, ScaleDenominator = n,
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
        updated = updated with { Attributes = SheetLinks.Prune(updated) };   // moins de plaques/portes : dimensions et liaisons orphelines retirées
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        RequireSheetsFree(updated);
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
        Rotation90 rotation = Rotation90.R0, EntityId? mountedOn = null, Dimensions? size = null, int sheet = 1)
    {
        if (kind is LayoutItemKind.Rail or LayoutItemKind.Duct or LayoutItemKind.Accessory)
            throw new ArgumentException("un rail, une goulotte ou un accessoire se place par AddRail / AddDuct / AddAccessory");
        RequireSheet(RequireEnclosure(enclosure), face, sheet);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Sheet = sheet, Kind = kind, Target = target, Position = position, Rotation = rotation,
            Size = size, MountedOn = mountedOn,
        };
        if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
        var info = _svc.Context.Target(item);
        if (!info.Valid)
            throw new InvalidOperationException(info.Status == LayoutTargetStatus.Missing ? "objet à placer introuvable" : "cet objet ne peut pas être placé comme " + LayoutTable.KindLabel(kind).ToLowerInvariant());
        if (mountedOn is { } rail) RequireRail(enclosure, face, sheet, rail);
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

    public LayoutItem AddRail(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0, int sheet = 1) =>
        AddOwn("Ajouter un rail", LayoutItemKind.Rail, enclosure, face, position, size, article, label, rotation, sheet);

    public LayoutItem AddDuct(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0, int sheet = 1) =>
        AddOwn("Ajouter une goulotte", LayoutItemKind.Duct, enclosure, face, position, size, article, label, rotation, sheet);

    public LayoutItem AddAccessory(EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article = null, string label = "", Rotation90 rotation = Rotation90.R0, int sheet = 1) =>
        AddOwn("Ajouter un accessoire", LayoutItemKind.Accessory, enclosure, face, position, size, article, label, rotation, sheet);

    private LayoutItem AddOwn(string name, LayoutItemKind kind, EntityId enclosure, LayoutFace face, Point2 position, Dimensions size, string? article, string label, Rotation90 rotation, int sheet)
    {
        ArgumentNullException.ThrowIfNull(size);
        RequireSheet(RequireEnclosure(enclosure), face, sheet);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Sheet = sheet, Kind = kind, Position = position, Rotation = rotation, Size = size,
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
        // la poignée en porte suit son sectionneur (report plaque → porte = translation : même déplacement)
        foreach (var h in _doc.All<LayoutItem>())
            if (!moving.ContainsKey(h.Id) && LayoutAccessories.HandleTarget(h) is { } ht && moving.ContainsKey(ht)) moving[h.Id] = h;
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
        foreach (var rail in ctx.Items.Where(r => r.Kind == LayoutItemKind.Rail && r.EnclosureId == moved.EnclosureId && r.Face == moved.Face && r.Sheet == moved.Sheet && r.Error() == null))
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

    /// <summary>
    /// Déplace des éléments (une seule armoire) vers une autre plaque ou porte de cette armoire (<paramref name="face"/>, <paramref name="sheet"/>), en gardant
    /// leur position en mm de face : les contrôles (débordement, chevauchement, rail, remplissage) sont recalculés par l'état du document. Un rail entraîne
    /// les éléments posés dessus ; un élément posé sur un rail qui ne l'accompagne pas est détaché. Les cotes ne bougent pas. Une transaction.
    /// Rend le nombre d'éléments déplacés (0 : tous y sont déjà, rien n'est écrit).
    /// </summary>
    public int MoveToSheet(IEnumerable<EntityId> ids, LayoutFace face, int sheet)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (!Enum.IsDefined(face)) throw new ArgumentException("face invalide");
        var chosen = ids.Distinct().Select(i => _doc.Get<LayoutItem>(i)).Where(i => i != null).Select(i => i!).ToList();
        if (chosen.Count == 0) throw new InvalidOperationException("aucun élément d'implantation à déplacer");
        var enclosure = chosen[0].EnclosureId;
        if (chosen.Any(i => i.EnclosureId != enclosure)) throw new InvalidOperationException("les éléments déplacés doivent appartenir à la même armoire");
        RequireSheet(RequireEnclosure(enclosure), face, sheet);
        var moving = chosen.ToDictionary(i => i.Id);
        var railIds = chosen.Where(i => i.Kind == LayoutItemKind.Rail).Select(i => i.Id).ToHashSet();
        foreach (var it in _doc.All<LayoutItem>())
            if (!moving.ContainsKey(it.Id) && it.MountedOn is { } r && railIds.Contains(r)) moving[it.Id] = it;
        var changing = moving.Values.Where(i => i.Face != face || i.Sheet != sheet).ToList();
        if (changing.Count == 0) return 0;
        using var tx = _doc.Begin("Déplacer vers une autre plaque ou porte");
        foreach (var it in changing)
        {
            var keepsRail = it.MountedOn is { } mr && railIds.Contains(mr);
            tx.Update(it with { Face = face, Sheet = sheet, MountedOn = keepsRail ? it.MountedOn : null });
        }
        tx.Commit();
        return changing.Count;
    }

    /// <summary>
    /// Rattache (<paramref name="attach"/>) ou détache le fil de numéro <paramref name="wireNumber"/> à la goulotte (attribut <see cref="DuctWires.Key"/>,
    /// aucun nouveau membre persisté). Un fil rattaché emprunte seulement les goulottes qui lui sont rattachées sur sa plaque/porte. Une transaction ;
    /// rien n'est écrit si l'état ne change pas. Rend la goulotte.
    /// </summary>
    public LayoutItem AttachWire(EntityId duct, string wireNumber, bool attach = true)
    {
        var d = _doc.Get<LayoutItem>(duct) is { Kind: LayoutItemKind.Duct } found ? found : throw new InvalidOperationException("goulotte introuvable");
        if (DuctWires.NumberError(wireNumber) is { } err) throw new ArgumentException(err);
        var number = wireNumber.Trim();
        var current = DuctWires.Attached(d).ToList();
        bool present = current.Contains(number, StringComparer.OrdinalIgnoreCase);
        if (present == attach) return d;
        if (attach) current.Add(number); else current.RemoveAll(n => string.Equals(n, number, StringComparison.OrdinalIgnoreCase));
        var updated = d with { Attributes = DuctWires.WithAttached(d.Attributes, current) };
        using var tx = _doc.Begin(attach ? "Rattacher un fil à la goulotte" : "Détacher un fil de la goulotte");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>Pose l'élément sur un rail (même armoire, même face). L'élément n'est pas déplacé : un écart à l'axe est signalé par le contrôle.</summary>
    public void Mount(EntityId item, EntityId rail)
    {
        var it = _doc.Get<LayoutItem>(item) ?? throw new InvalidOperationException("élément d'implantation introuvable");
        if (it.IsOwn) throw new InvalidOperationException("seuls un appareil, un bornier ou un automate se posent sur un rail");
        RequireRail(it.EnclosureId, it.Face, it.Sheet, rail);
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

    public LayoutDimension AddDimension(EntityId enclosure, LayoutFace face, Point2 start, Point2 end, double offset = 10, int sheet = 1)
    {
        RequireSheet(RequireEnclosure(enclosure), face, sheet);
        var d = new LayoutDimension { Id = EntityId.New(), EnclosureId = enclosure, Face = face, Sheet = sheet, Start = start, End = end, Offset = offset };
        if (d.Error() is { } err) throw new ArgumentException("cote invalide : " + err);
        using var tx = _doc.Begin("Ajouter une cote");
        tx.Add(d);
        tx.Commit();
        return d;
    }

    /// <summary>
    /// Cotation automatique du matériel de la face (<see cref="LayoutAutoDimensions"/>) pour une vue à l'échelle 1:<paramref name="scale"/> : les cotes
    /// automatiques précédentes de cette face sont remplacées, les cotes saisies à la main sont gardées. Une transaction ; rend le nombre de cotes posées.
    /// </summary>
    public int ReplaceAutoDimensions(EntityId enclosure, LayoutFace face, int sheet, int scale)
    {
        var enc = RequireEnclosure(enclosure);
        RequireSheet(enc, face, sheet);
        var (old, dims) = AutoDimensions(_svc.Context, enc, new[] { (face, sheet) }, (_, _) => scale);
        if (old.Count == 0 && dims.Count == 0) return 0;
        using var tx = _doc.Begin("Coter le matériel");
        foreach (var d in old) tx.Remove(d.Id);
        foreach (var d in dims) tx.Add(d);
        tx.Commit();
        return dims.Count;
    }

    /// <summary>Cotes automatiques à retirer et à poser pour les faces données, d'après le contexte <paramref name="ctx"/> (éventuellement hypothétique).</summary>
    private (List<LayoutDimension> Old, List<LayoutDimension> New) AutoDimensions(LayoutContext ctx, Enclosure enc, IEnumerable<(LayoutFace Face, int Sheet)> faces, Func<LayoutFace, int, int> scale)
    {
        var old = new List<LayoutDimension>();
        var dims = new List<LayoutDimension>();
        foreach (var (face, sheet) in faces)
        {
            old.AddRange(_doc.All<LayoutDimension>().Where(d => d.Auto && d.EnclosureId == enc.Id && d.Face == face && d.Sheet == sheet));
            foreach (var a in LayoutAutoDimensions.Plan(ctx, enc, face, sheet, scale(face, sheet)))
            {
                var d = new LayoutDimension { Id = EntityId.New(), EnclosureId = enc.Id, Face = face, Sheet = sheet, Start = a.Start, End = a.End, Offset = a.Offset, Auto = true };
                if (d.Error() is { } err) throw new ArgumentException("cote invalide : " + err);
                dims.Add(d);
            }
        }
        return (old, dims);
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
        // la poignée d'un sectionneur supprimé part avec lui
        doomed.AddRange(_doc.All<LayoutItem>().Where(h => LayoutAccessories.HandleTarget(h) is { } t && doomed.Contains(t) && !doomed.Contains(h.Id)).Select(h => h.Id).ToList());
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
    public LayoutItem AddZone(EntityId enclosure, LayoutFace face, Point2 position, double width, double height, string label, int sheet = 1)
    {
        ArgumentNullException.ThrowIfNull(label);
        RequireSheet(RequireEnclosure(enclosure), face, sheet);
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = face, Sheet = sheet, Kind = LayoutItemKind.Zone, Position = position,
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
        var entities = new List<LayoutItem>();
        var components = new List<(Device Device, Component Component)>();
        Stage(ctx, enclosure, plan, options, entities, components);
        Commit("Disposition automatique", entities, components);
        return plan;
    }

    /// <summary>
    /// Plans de « Générer l'implantation » (rien n'est écrit) : chaque plaque de montage reçoit, avec les réglages de <see cref="LayoutAutoSettings.Plate"/>,
    /// ce que la précédente n'a pas pu prendre faute de place ; puis chaque porte reçoit boutons, voyants et IHM. Les plaques et portes sans rien à
    /// poser figurent avec un plan vide (leurs objets non placés restent signalés).
    /// </summary>
    public IReadOnlyList<(ArrangeOptions Options, ArrangePlan Plan)> PlanGeneration(EntityId enclosure, string railLabel = "Rail", string ductLabel = "Goulotte")
    {
        var enc = RequireEnclosure(enclosure);
        var ctx = _svc.Context;
        var steps = new List<(ArrangeOptions, ArrangePlan)>();
        foreach (var front in new[] { false, true })
        {
            var face = front ? LayoutFace.Front : LayoutFace.MountingPlate;
            IReadOnlySet<EntityId>? only = null;
            for (int s = 1; s <= enc.SheetCount(face); s++)
            {
                var (o, p) = front ? (LayoutAutoSettings.Front(s, only), LayoutArranger.Plan(ctx, enclosure, LayoutAutoSettings.Front(s, only)))
                    : LayoutAutoSettings.Plate(ctx, enclosure, s, railLabel, ductLabel, only);
                // goulottes trop remplies par les fils réellement raccordés : section suivante, tant qu'il en reste une plus grande
                while (!front && _svc.DuctFillSource != null && Overfilled(ctx, enclosure, o, p)
                       && LayoutAutoSettings.SectionIndex(o.DuctHeight, o.DuctDepth) is var k && k >= 0 && k + 1 < LayoutAutoSettings.DuctSections.Count)
                {
                    var bigger = LayoutAutoSettings.Plate(ctx, enclosure, s, railLabel, ductLabel, only, k + 1);
                    if (LayoutAutoSettings.SectionIndex(bigger.Options.DuctHeight, bigger.Options.DuctDepth) <= k) break;
                    (o, p) = bigger;
                }
                steps.Add((o, p));
                var left = p.NotPlaced.Where(x => x.Reason == ArrangeReason.NoRoom).Select(x => x.Placeable.DeviceId).ToHashSet();
                if (left.Count == 0) break;
                only = left;
            }
        }
        return steps;
    }

    /// <summary>Vrai si une goulotte du plan dépasse le taux de remplissage du projet une fois le plan posé (fils du schéma routés par les goulottes).</summary>
    private bool Overfilled(LayoutContext ctx, EntityId enclosure, ArrangeOptions o, ArrangePlan p)
    {
        if (p.IsEmpty || p.Ducts.Count == 0) return false;
        var entities = new List<LayoutItem>();
        var components = new List<(Device Device, Component Component)>();
        Stage(ctx, enclosure, p, o, entities, components);
        var staged = StagedContext(entities, components);
        var ducts = entities.Where(e => e.Kind == LayoutItemKind.Duct).Select(e => e.Id).ToHashSet();
        DuctFillReport? fill;
        try { fill = _svc.DuctFillSource!(staged); }
        catch (FormatException) { return false; }   // réglages de remplissage illisibles : signalés par la vérification, pas ici
        return fill != null && fill.Ducts.Any(d => d.Exceeded && ducts.Contains(d.Duct));
    }

    private LayoutContext StagedContext(List<LayoutItem> entities, List<(Device Device, Component Component)> components)
    {
        var staged = _doc.Entities.ToDictionary(e => e.Id);
        foreach (var (device, component) in components)
        {
            staged[component.Id] = component;
            foreach (var m in device.Members) staged[m.Symbol.Id] = m.Symbol with { ComponentId = component.Id };
        }
        foreach (var e in entities) staged[e.Id] = e;
        return _svc.ContextOf(staged.Values);
    }

    /// <summary>
    /// Applique des plans de <see cref="PlanGeneration"/> et cote le matériel des faces garnies (<see cref="LayoutAutoDimensions"/>, échelle de la vue
    /// de face donnée par <paramref name="scale"/>) en UNE transaction (une étape d'annulation). Rend le nombre de cotes posées ; aucun appareil : rien n'est écrit.
    /// </summary>
    public int Generate(EntityId enclosure, IReadOnlyList<(ArrangeOptions Options, ArrangePlan Plan)> steps, Func<LayoutFace, int, int>? scale = null)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var enc = RequireEnclosure(enclosure);
        var ctx = _svc.Context;
        var entities = new List<LayoutItem>();
        var components = new List<(Device Device, Component Component)>();
        foreach (var (o, p) in steps.Where(x => !x.Plan.IsEmpty)) Stage(ctx, enclosure, p, o, entities, components);
        if (entities.Count == 0) return 0;
        // état après génération, pour coter les appareils qui viennent d'être posés
        var faces = entities.Select(e => (e.Face, e.Sheet)).Concat(_doc.All<LayoutItem>().Where(i => i.EnclosureId == enclosure).Select(i => (i.Face, i.Sheet))).Distinct().ToList();
        var (old, dims) = AutoDimensions(StagedContext(entities, components), enc, faces, scale ?? ((_, _) => 10));
        Commit("Générer l'implantation", entities, components, old, dims);
        return dims.Count;
    }

    private static void Stage(LayoutContext ctx, EntityId enclosure, ArrangePlan plan, ArrangeOptions options, List<LayoutItem> entities, List<(Device Device, Component Component)> components)
    {
        var railIds = plan.Rails.Select(_ => EntityId.New()).ToList();
        foreach (var r in plan.Rails)
            entities.Add(Own(LayoutItemKind.Rail, enclosure, plan, r.Position, new Dimensions(r.Length, options.RailHeight, options.RailDepth), options.RailArticle, $"{options.RailLabel} {r.Index + 1}", railIds[r.Index], r.Vertical));
        for (int i = 0; i < plan.Ducts.Count; i++)
            entities.Add(Own(LayoutItemKind.Duct, enclosure, plan, plan.Ducts[i].Position, new Dimensions(plan.Ducts[i].Length, options.DuctHeight, options.DuctDepth), options.DuctArticle, $"{options.DuctLabel} {i + 1}", EntityId.New(), plan.Ducts[i].Vertical));
        foreach (var d in plan.Devices)
        {
            var item = new LayoutItem
            {
                Id = EntityId.New(), EnclosureId = enclosure, Face = plan.Face, Sheet = plan.Sheet, Kind = d.Placeable.Kind, Target = d.Placeable.Target, Position = d.Position,
                MountedOn = d.NewRail is { } n ? railIds[n] : d.ExistingRail,
            };
            if (d.Placeable.Kind == LayoutItemKind.Device && ctx.ImplicitDevice(d.Placeable.Target) is { } implicitDevice)
            {
                var component = new Component { Id = EntityId.New(), Tag = implicitDevice.Tag };   // plans disjoints : un appareil n'est posé qu'une fois
                components.Add((implicitDevice, component));
                item = item with { Target = component.Id };
            }
            if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
            entities.Add(item);
        }
    }

    private void Commit(string name, List<LayoutItem> entities, List<(Device Device, Component Component)> components, List<LayoutDimension>? oldDims = null, List<LayoutDimension>? newDims = null)
    {
        using var tx = _doc.Begin(name);
        foreach (var d in oldDims ?? new()) tx.Remove(d.Id);
        foreach (var (device, component) in components)
        {
            tx.Add(component);
            foreach (var m in device.Members) tx.Update(m.Symbol with { ComponentId = component.Id });
        }
        foreach (var e in entities) tx.Add(e);
        foreach (var d in newDims ?? new()) tx.Add(d);
        tx.Commit();
    }

    private static LayoutItem Own(LayoutItemKind kind, EntityId enclosure, ArrangePlan plan, Point2 position, Dimensions size, string? article, string label, EntityId id, bool vertical)
    {
        var item = new LayoutItem
        {
            Id = id, EnclosureId = enclosure, Face = plan.Face, Sheet = plan.Sheet, Kind = kind, Position = position, Size = size,
            Rotation = vertical ? Rotation90.R90 : Rotation90.R0,
            ArticleRef = string.IsNullOrWhiteSpace(article) ? null : article.Trim(), Label = label,
        };
        if (item.Error() is { } err) throw new ArgumentException("élément invalide : " + err);
        return item;
    }

    // ---------- plaques, portes et zones ----------
    /// <summary>
    /// Pose sur un folio d'implantation des vues de côté (<see cref="LayoutProjection.Left"/>, <see cref="LayoutProjection.Right"/>, <see cref="LayoutProjection.Top"/>)
    /// ou le plan de perçage de la porte <paramref name="sheet"/> (<see cref="LayoutProjection.Drilling"/>), côte à côte, à la plus petite échelle qui les fait tenir
    /// (légende comprise). Une transaction. Les vues sont des présentations : aucune donnée d'implantation n'est créée ni modifiée.
    /// </summary>
    public IReadOnlyList<LayoutView> PlaceProjectionViews(EntityId enclosure, IReadOnlyList<LayoutProjection> projections, EntityId folio, int sheet = 1, int? scale = null)
    {
        ArgumentNullException.ThrowIfNull(projections);
        var enc = RequireEnclosure(enclosure);
        var f = _doc.Get<Folio>(folio) ?? throw new InvalidOperationException("folio introuvable");
        if (f.Kind != FolioKind.Layout) throw new InvalidOperationException($"le folio « {f.Name} » n'est pas un folio d'implantation");
        var list = projections.Distinct().Where(p => p != LayoutProjection.Face).ToList();
        if (list.Count == 0) throw new ArgumentException("aucune vue de côté ni plan de perçage demandé");
        if (list.Contains(LayoutProjection.Drilling)) RequireSheet(enc, LayoutFace.Front, sheet);
        var inner = FolioFrame.Of(f).Inner;
        var probes = list.Select(p => LayoutProjector.ViewExtent(new LayoutView { Id = default, FolioId = folio, EnclosureId = enclosure, Face = LayoutFace.Front, Sheet = sheet, Projection = p }, enc)).ToList();
        int n;
        if (scale is { } given)
        {
            if (!Scales.Contains(given)) throw new ArgumentException($"échelle 1:{given} non admise");
            n = given;
        }
        else
            n = Scales.Cast<int?>().FirstOrDefault(c => LeftMargin + probes.Sum(p => p.Width / c!.Value) + (ViewGap * (probes.Count - 1)) <= inner.Width
                    && TopMargin + (probes.Max(p => p.Height) / c!.Value) + LegendReserve + TitleBlockReserve <= inner.Height)
                ?? throw new InvalidOperationException($"aucune échelle (1:{Scales[0]} à 1:{Scales[^1]}) ne fait tenir ces vues sur le folio « {f.Name} »");
        var created = new List<LayoutView>();
        double x = inner.X + LeftMargin;
        using var tx = _doc.Begin("Ajouter des vues de côté ou un plan de perçage");
        for (int i = 0; i < list.Count; i++)
        {
            var view = new LayoutView
            {
                Id = EntityId.New(), FolioId = folio, EnclosureId = enclosure, Face = LayoutFace.Front, Sheet = list[i] == LayoutProjection.Drilling ? sheet : 1,
                Projection = list[i], ScaleDenominator = n, Origin = new Point2(x, inner.Y + TopMargin),
            };
            if (view.Error() is { } err) throw new ArgumentException("vue invalide : " + err);
            tx.Add(view);
            created.Add(view);
            x += (probes[i].Width / n) + ViewGap;
        }
        tx.Commit();
        return created;
    }

    /// <summary>Règle l'estimation thermique d'une armoire : coefficient d'échange k (W/(m²·K), nul = réglage retiré) et mode de pose, dans les attributs de l'armoire (aucun membre persisté). Une transaction.</summary>
    public Enclosure SetThermalSettings(EntityId enclosure, double? k, EnclosureInstall install) =>
        SetThermalSettings(enclosure, k, install, ThermalEstimate.TemperatureOf(RequireEnclosure(enclosure), ThermalEstimate.AmbientKey),
            ThermalEstimate.TemperatureOf(RequireEnclosure(enclosure), ThermalEstimate.MaxInsideKey));

    /// <summary>Comme ci-dessus, avec la température ambiante et la température intérieure maximale (°C, nulles = retirées) : besoin de ventilation ou de climatisation.</summary>
    public Enclosure SetThermalSettings(EntityId enclosure, double? k, EnclosureInstall install, double? ambient, double? maxInside)
    {
        var enc = RequireEnclosure(enclosure);
        var updated = enc with { Attributes = ThermalEstimate.WithTemperatures(ThermalEstimate.WithSettings(enc, k, install), ambient, maxInside) };
        if (updated == enc) return enc;
        using var tx = _doc.Begin("Réglages thermiques de l'armoire");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }


    /// <summary>
    /// Fixe le nombre de plaques de montage et de portes d'une armoire (une transaction). Refus si une plaque ou une porte retirée porte encore un
    /// élément, une vue ou une cote (rien n'est supprimé en silence) ou si le nombre sort de [1, 16]. Valeur nulle : inchangé.
    /// </summary>
    public Enclosure SetSheetCount(EntityId enclosure, int? plates = null, int? doors = null)
    {
        var enc = RequireEnclosure(enclosure);
        var updated = enc with { Plates = plates ?? enc.Plates, Doors = doors ?? enc.Doors };
        updated = updated with { Attributes = SheetLinks.Prune(updated) };   // dimensions et points de liaison des plaques/portes retirées
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        if (updated == enc) return enc;
        RequireSheetsFree(updated);
        using var tx = _doc.Begin("Nombre de plaques et de portes");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>
    /// Dimensions propres de la plaque <paramref name="sheet"/> (≥ 2) : stockées dans les attributs de l'armoire (<see cref="Enclosure.PlateSizeKey"/>), sans
    /// nouveau membre persisté ni migration. Mêmes dimensions que la plaque 1 : attribut retiré. Refus si la plaque dépasse l'armoire ou n'existe pas ;
    /// un élément qui dépasserait de la nouvelle plaque est signalé par le contrôle <c>OutsideFace</c>. Une transaction.
    /// </summary>
    public Enclosure SetPlateSize(EntityId enclosure, int sheet, double width, double height)
    {
        var enc = RequireEnclosure(enclosure);
        if (sheet < 2 || sheet > enc.Plates) throw new ArgumentOutOfRangeException(nameof(sheet), sheet, "plaque 2 à n attendue (la plaque 1 a les dimensions de l'armoire)");
        if (!(double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0)) throw new ArgumentException("dimensions de plaque : nombres finis > 0 attendus");
        var updated = enc with { Attributes = enc.WithPlateSize(sheet, width, height) };
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        if (updated == enc) return enc;
        using var tx = _doc.Begin("Dimensions de la plaque");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>
    /// Dimensions propres de la porte <paramref name="sheet"/> (1 à n) : attribut de l'armoire (<see cref="Enclosure.DoorSizeKey"/>), sans nouveau membre persisté
    /// ni migration. Mêmes dimensions que l'armoire : attribut retiré (comportement antérieur). Refus si la porte dépasse l'armoire ou n'existe pas ; un élément
    /// qui dépasserait de la nouvelle porte est signalé par le contrôle <c>OutsideFace</c>. Une transaction ; rien d'écrit sans changement.
    /// </summary>
    public Enclosure SetDoorSize(EntityId enclosure, int sheet, double width, double height)
    {
        var enc = RequireEnclosure(enclosure);
        if (sheet < 1 || sheet > enc.Doors) throw new ArgumentOutOfRangeException(nameof(sheet), sheet, $"porte 1 à {enc.Doors} attendue");
        if (!(double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0)) throw new ArgumentException("dimensions de porte : nombres finis > 0 attendus");
        var updated = enc with { Attributes = enc.WithDoorSize(sheet, width, height) };
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        RefuseNewDoorOverlap(enc, updated);
        if (updated == enc) return enc;
        using var tx = _doc.Begin("Dimensions de la porte");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>Refuse (motif) un changement qui crée un chevauchement de portes absent avant ; un chevauchement existant (fichier antérieur) n'empêche pas de le corriger.</summary>
    private static void RefuseNewDoorOverlap(Enclosure before, Enclosure after)
    {
        var old = before.DoorOverlaps().Select(o => (o.A, o.B)).ToHashSet();
        foreach (var (a, b, w, h) in after.DoorOverlaps())
            if (!old.Contains((a, b)))
                throw new ArgumentException($"chevauchement refusé : les portes {a} et {b} se recouvriraient ({w.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} × {h.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} mm)");
    }

    /// <summary>
    /// Position de la porte <paramref name="sheet"/> (1 à n) dans la face avant de l'armoire (coin haut-gauche, mm) : attribut de l'armoire
    /// (<see cref="Enclosure.DoorPositionKey"/>), sans nouveau membre persisté ni migration. (0 ; 0) : attribut retiré (comportement antérieur). Refus si la porte
    /// sortirait de l'armoire (position + dimensions de la porte) ou n'existe pas. Une transaction ; rien d'écrit sans changement.
    /// </summary>
    public Enclosure SetDoorPosition(EntityId enclosure, int sheet, double x, double y)
    {
        var enc = RequireEnclosure(enclosure);
        if (sheet < 1 || sheet > enc.Doors) throw new ArgumentOutOfRangeException(nameof(sheet), sheet, $"porte 1 à {enc.Doors} attendue");
        if (!(double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0)) throw new ArgumentException("position de porte : nombres finis ≥ 0 attendus");
        var updated = enc with { Attributes = enc.WithDoorPosition(sheet, x, y) };
        if (updated.Error() is { } err) throw new ArgumentException("armoire invalide : " + err);
        RefuseNewDoorOverlap(enc, updated);
        if (updated == enc) return enc;
        using var tx = _doc.Begin("Position de la porte");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>
    /// Règle (ou retire, <paramref name="point"/> nul) le point de liaison d'une plaque/porte (charnière, passe-câbles) et la longueur de passage
    /// (<paramref name="gap"/>, nulle = inchangée) : attributs de l'armoire (<see cref="SheetLinks"/>), aucun nouveau membre persisté. Une transaction.
    /// </summary>
    public Enclosure SetSheetLink(EntityId enclosure, LayoutFace face, int sheet, Point2? point, double? gap = null)
    {
        var enc = RequireEnclosure(enclosure);
        RequireSheet(enc, face, sheet);
        var updated = enc with { Attributes = SheetLinks.With(enc, face, sheet, point) };
        if (gap is { } g) updated = updated with { Attributes = SheetLinks.WithGap(updated, g) };
        if (updated == enc) return enc;
        using var tx = _doc.Begin("Point de liaison de plaque");
        tx.Update(updated);
        tx.Commit();
        return updated;
    }

    /// <summary>Refus si une plaque ou une porte au-delà du nombre de l'armoire porte encore un élément, une vue ou une cote.</summary>
    private void RequireSheetsFree(Enclosure updated)
    {
        int Used(LayoutFace f) => Math.Max(
            _doc.All<LayoutItem>().Where(i => i.EnclosureId == updated.Id && i.Face == f).Select(i => i.Sheet).DefaultIfEmpty(0).Max(),
            Math.Max(_doc.All<LayoutView>().Where(v => v.EnclosureId == updated.Id && v.Face == f).Select(v => v.Sheet).DefaultIfEmpty(0).Max(),
                _doc.All<LayoutDimension>().Where(d => d.EnclosureId == updated.Id && d.Face == f).Select(d => d.Sheet).DefaultIfEmpty(0).Max()));
        if (Used(LayoutFace.MountingPlate) > updated.Plates)
            throw new InvalidOperationException($"la plaque {Used(LayoutFace.MountingPlate)} porte encore des éléments, des vues ou des cotes : les déplacer ou les supprimer d'abord");
        if (Used(LayoutFace.Front) > updated.Doors)
            throw new InvalidOperationException($"la porte {Used(LayoutFace.Front)} porte encore des éléments, des vues ou des cotes : les déplacer ou les supprimer d'abord");
    }

    /// <summary>
    /// Réglages du remplissage des goulottes (seuil en % et section supposée en mm²) dans les réglages du projet, en une transaction ;
    /// valeurs hors bornes → <see cref="ArgumentOutOfRangeException"/>. Rend faux si rien ne change. Aucune migration : clés absentes = défauts.
    /// // À VALIDER par un électricien/BE avant usage réel
    /// </summary>
    public bool SetDuctFillSettings(DuctFillSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!DuctFillSettings.TryParse(settings.MaxPercent.ToString(System.Globalization.CultureInfo.InvariantCulture), 100, out _))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.MaxPercent, "seuil hors ]0, 100] %");
        if (!DuctFillSettings.TryParse(settings.DefaultSection.ToString(System.Globalization.CultureInfo.InvariantCulture), 1000, out _))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.DefaultSection, "section hors ]0, 1 000] mm²");
        var info = _doc.Info ?? throw new InvalidOperationException("informations du projet absentes");
        string max = settings.MaxPercent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), section = settings.DefaultSection.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        DuctFillSettings current;
        try { current = DuctFillSettings.FromSettings(info.Settings); } catch (FormatException) { current = new DuctFillSettings(0, 0); }
        if (current == settings) return false;
        using var tx = _doc.Begin("Réglages du remplissage des goulottes");
        tx.Update(info with { Settings = info.Settings.With(DuctFillSettings.MaxKey, max).With(DuctFillSettings.SectionKey, section) });
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Affecte exactement <paramref name="devices"/> (objets <see cref="LayoutPlaceable.DeviceId"/>) à la zone, en plus de l'appartenance calculée
    /// par la géométrie (<see cref="LayoutZones"/>) ; liste vide : affectation retirée. Une transaction.
    /// </summary>
    public LayoutItem AssignZone(EntityId zone, IEnumerable<EntityId> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var z = _doc.Get<LayoutItem>(zone) is { Kind: LayoutItemKind.Zone } found ? found : throw new InvalidOperationException("zone introuvable");
        var known = _svc.Context.Placeables.Select(p => p.DeviceId).ToHashSet();
        var list = devices.Distinct().ToList();
        var unknown = list.Where(d => !known.Contains(d)).ToList();
        if (unknown.Count > 0) throw new InvalidOperationException($"objet inconnu du schéma : {unknown[0]}");
        var updated = z with { Attributes = LayoutZones.WithAssigned(z.Attributes, list) };
        if (updated == z) return z;
        using var tx = _doc.Begin("Affecter des appareils à la zone");
        tx.Update(updated);
        tx.Commit();
        return updated;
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

    // ---------- barrette PE, poignée de sectionneur ----------

    /// <summary>Câbles à âme PE dont une extrémité (bornier, appareil, automate) est placée dans l'armoire.</summary>
    public int CablesWithPeInto(EntityId enclosure)
    {
        var ctx = _svc.Context;
        var placed = new HashSet<EntityId>();
        foreach (var it in _doc.All<LayoutItem>().Where(i => i.EnclosureId == enclosure && !i.IsOwn && i.Target != null))
        {
            placed.Add(it.Target!.Value);
            if (ctx.Target(it).DeviceId is { } d) placed.Add(d);
        }
        return _doc.All<Cable>().Count(c => c.HasProtectiveCore && ((c.From is { } f && placed.Contains(f)) || (c.To is { } t && placed.Contains(t))));
    }

    /// <summary>Nombre de points proposé pour la barrette PE de l'armoire (<see cref="LayoutAccessories.SuggestEarthPoints"/>).</summary>
    public int SuggestEarthPoints(EntityId enclosure)
    {
        var enc = RequireEnclosure(enclosure);
        return LayoutAccessories.SuggestEarthPoints(CablesWithPeInto(enclosure), enc.Doors, enc.Plates);
    }

    /// <summary>
    /// Barrette de terre (PE) de <paramref name="points"/> points au pas <paramref name="pitch"/> sur la plaque <paramref name="sheet"/> ; sans position :
    /// centrée en bas de plaque, 20 mm au-dessus du bord. Refus si elle est plus longue que la plaque. Une transaction.
    /// </summary>
    public LayoutItem AddEarthBar(EntityId enclosure, int points, double pitch = LayoutAccessories.DefaultEarthPitch, int sheet = 1, Point2? position = null)
    {
        var enc = RequireEnclosure(enclosure);
        RequireSheet(enc, LayoutFace.MountingPlate, sheet);
        var size = LayoutAccessories.EarthBarSize(points, pitch);
        var (pw, ph) = enc.PlateSize(sheet);
        if (size.Width > pw)
            throw new InvalidOperationException($"barrette PE de {size.Width:0} mm plus longue que la plaque ({pw:0} mm) : réduire le pas ou le nombre de points");
        var at = position ?? new Point2(Math.Max(0, (pw - size.Width) / 2), Math.Max(0, ph - size.Height - 20));
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enclosure, Face = LayoutFace.MountingPlate, Sheet = sheet, Kind = LayoutItemKind.Accessory, Position = at, Size = size,
            Label = "PE",
            Attributes = ValueMap.Empty.With(LayoutAccessories.RoleKey, LayoutAccessories.EarthBar)
                .With(LayoutAccessories.PointsKey, points.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        if (item.Error() is { } err) throw new ArgumentException("barrette PE invalide : " + err);
        using var tx = _doc.Begin("Ajouter une barrette PE");
        tx.Add(item);
        tx.Commit();
        return item;
    }

    /// <summary>
    /// Poignée en porte <paramref name="door"/> du sectionneur <paramref name="device"/> (élément posé sur une plaque) : centrée sur son axe reporté en porte,
    /// repère du sectionneur pour libellé. Elle suit ensuite le sectionneur (déplacement, suppression). Une transaction.
    /// </summary>
    public LayoutItem AddHandle(EntityId device, int? door = null, double size = LayoutAccessories.DefaultHandleSize)
    {
        var dev = _doc.Get<LayoutItem>(device) ?? throw new InvalidOperationException("élément d'implantation introuvable");
        if (dev.IsOwn || dev.Face != LayoutFace.MountingPlate) throw new InvalidOperationException("une poignée se rapporte à un appareil posé sur une plaque de montage");
        var ctx = _svc.Context;
        string tag = ctx.Target(dev).Tag.Trim();
        if (_doc.All<LayoutItem>().Any(h => LayoutAccessories.HandleTarget(h) == device)) throw new InvalidOperationException($"{tag} a déjà une poignée en porte");
        if (!(size is >= 20 and <= 300)) throw new ArgumentOutOfRangeException(nameof(size), "taille de poignée hors [20, 300] mm");
        var enc = RequireEnclosure(dev.EnclosureId);
        if (door is { } given) RequireSheet(enc, LayoutFace.Front, given);
        if (HandleAxis(enc, dev, 1, ctx) == null) throw new InvalidOperationException($"{tag} : encombrement inconnu, axe de commande impossible à situer");
        // porte demandée, sinon la première porte devant l'axe du sectionneur
        bool Inside(int d) => HandleAxis(enc, dev, d, ctx) is { } a && enc.DoorSize(d) is var (dw, dh) && a.X >= 0 && a.Y >= 0 && a.X <= dw && a.Y <= dh;
        int chosen = door ?? Enumerable.Range(1, enc.Doors).FirstOrDefault(Inside);
        if (chosen == 0 || !Inside(chosen))
            throw new InvalidOperationException(door is { } g ? $"{tag} : l'axe du sectionneur tombe hors de la porte {g}" : $"{tag} : aucune porte devant l'axe du sectionneur");
        var axis = HandleAxis(enc, dev, chosen, ctx)!.Value;
        var item = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = enc.Id, Face = LayoutFace.Front, Sheet = chosen, Kind = LayoutItemKind.Accessory,
            Position = new Point2(axis.X - (size / 2), axis.Y - (size / 2)), Size = new Dimensions(size, size, LayoutAccessories.HandleDepth), Label = tag,
            Attributes = ValueMap.Empty.With(LayoutAccessories.RoleKey, LayoutAccessories.Handle).With(LayoutAccessories.HandleOfKey, device.Value.ToString()),
        };
        if (item.Error() is { } err) throw new ArgumentException("poignée invalide : " + err);
        using var tx = _doc.Begin("Ajouter une poignée de sectionneur");
        tx.Add(item);
        tx.Commit();
        return item;
    }

    /// <summary>Recentre les poignées décalées sur l'axe de leur sectionneur (<paramref name="enclosure"/> nul : toutes). Une transaction ; rend le nombre corrigé.</summary>
    public int AlignHandles(EntityId? enclosure = null)
    {
        var ctx = _svc.Context;
        var moves = new List<LayoutItem>();
        foreach (var h in _doc.All<LayoutItem>().Where(h => LayoutAccessories.IsHandle(h) && (enclosure == null || h.EnclosureId == enclosure) && h.Size != null))
        {
            if (LayoutAccessories.HandleTarget(h) is not { } t || _doc.Get<LayoutItem>(t) is not { Face: LayoutFace.MountingPlate } dev || dev.EnclosureId != h.EnclosureId) continue;
            if (_doc.Get<Enclosure>(h.EnclosureId) is not { } enc || HandleAxis(enc, dev, h.Sheet, ctx) is not { } axis) continue;
            var f = LayoutSizes.Footprint(h, LayoutSizes.Resolve(h, ctx));
            var to = new Point2(h.Position.X + axis.X - (f.X + (f.Width / 2)), h.Position.Y + axis.Y - (f.Y + (f.Height / 2)));
            if (Math.Abs(to.X - h.Position.X) > 1e-6 || Math.Abs(to.Y - h.Position.Y) > 1e-6) moves.Add(h with { Position = to });
        }
        if (moves.Count == 0) return 0;
        using var tx = _doc.Begin("Aligner les poignées de sectionneur");
        foreach (var m in moves) tx.Update(m);
        tx.Commit();
        return moves.Count;
    }

    private static Point2? HandleAxis(Enclosure enc, LayoutItem dev, int door, LayoutContext ctx)
    {
        var rs = LayoutSizes.Resolve(dev, ctx);
        if (!rs.IsKnown) return null;
        var f = LayoutSizes.Footprint(dev, rs);
        return LayoutAccessories.PlateToDoor(enc, dev.Sheet, door, new Point2(f.X + (f.Width / 2), f.Y + (f.Height / 2)));
    }

    // ---------- contrôles communs ----------

    private Enclosure RequireEnclosure(EntityId id) => _doc.Get<Enclosure>(id) ?? throw new InvalidOperationException("armoire introuvable");

    private static void RequireSheet(Enclosure enc, LayoutFace face, int sheet)
    {
        if (sheet < 1 || sheet > enc.SheetCount(face))
            throw new InvalidOperationException($"{(face == LayoutFace.Front ? "porte" : "plaque")} {sheet} absente de l'armoire (elle en compte {enc.SheetCount(face)})");
    }

    private void RequireRail(EntityId enclosure, LayoutFace face, int sheet, EntityId rail)
    {
        if (!(_doc.Get<LayoutItem>(rail) is { Kind: LayoutItemKind.Rail } r && r.EnclosureId == enclosure && r.Face == face && r.Sheet == sheet))
            throw new InvalidOperationException("le rail doit appartenir à la même armoire, à la même face et à la même plaque ou porte");
    }
}
