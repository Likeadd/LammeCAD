using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>layout.auto.arrange</c> : réglages explicites (tests, scripts) ; l'armoire par défaut est celle du panneau. Pas de saisie ni de confirmation.</summary>
public sealed record ArrangeLayoutArgs(ArrangeOptions Options, EntityId? Enclosure = null);

/// <summary>Paramètre de <c>layout.generate</c> (tests, scripts) : génération sans confirmation ; l'armoire par défaut est celle du panneau.</summary>
public sealed record GenerateLayoutArgs(EntityId? Enclosure = null);
/// <summary>Paramètre de <c>layout.zone.create</c>.</summary>
public sealed record NewZoneArgs(EntityId Enclosure, LayoutFace Face, Point2 Position, double Width, double Height, string Label, int Sheet = 1);
/// <summary>Paramètre de <c>layout.zone.assign</c> : zone et objets affectés (liste vide : affectation retirée) ; sans paramètre, bascule des objets sélectionnés.</summary>
public sealed record ZoneAssignArgs(EntityId Zone, IReadOnlyList<EntityId> Devices);
/// <summary>Paramètre de <c>layout.item.sheet</c> : éléments et plaque/porte d'arrivée ; sans paramètre, éléments sélectionnés et formulaire.</summary>
public sealed record MoveSheetArgs(IReadOnlyList<EntityId> Items, LayoutFace Face, int Sheet);
/// <summary>Paramètre de <c>layout.duct.attach</c> : goulotte, numéro de fil, rattacher ou détacher ; sans paramètre, goulotte sélectionnée, formulaire et bascule.</summary>
public sealed record DuctAttachArgs(EntityId Duct, string Wire, bool Attach = true);
/// <summary>Paramètre de <c>layout.ductfill.settings</c> : seuil (%) et section supposée (mm²).</summary>
public sealed record DuctFillSettingsArgs(DuctFillSettings Settings);

/// <summary>
/// Brouillon de disposition automatique (formulaire, mm). Aucune dimension n'est inventée : le formulaire est pré-rempli avec la dernière
/// disposition de la session ou avec la section d'un rail / d'une goulotte déjà posés sur la plaque, sinon vide (une section vide est refusée).
/// Hauteur de goulotte vide = aucune goulotte.
/// </summary>
public sealed class ArrangeDraft
{
    public string Gap = "0", RailHeight = "", RailDepth = "", RailArticle = "", DuctHeight = "", DuctDepth = "", DuctArticle = "", Order = "", Zone = "", Target = "", Sheet = "1", Direction = "", ZoneOnly = "";

    public static string[] OrderChoices => new[] { Text.Get("lp.order.tag"), Text.Get("lp.order.function") };
    public static string[] TargetChoices => new[] { Text.Get("lp24.target.plate"), Text.Get("lp24.target.front") };
    public static string[] DirectionChoices => new[] { Text.Get("lp24.dir.horizontal"), Text.Get("lp24.dir.vertical") };
    public static string[] YesNoChoices => new[] { Text.Get("lp24.no"), Text.Get("lp24.yes") };

    public static ArrangeDraft From(ArrangeOptions? last, Enclosure enc, IEnumerable<LayoutItem> plateItems)
    {
        var d = new ArrangeDraft { Gap = FormParse.Num(Math.Max(enc.Rules.MinGap, 0)), Order = OrderChoices[0], Target = TargetChoices[0], Direction = DirectionChoices[0], ZoneOnly = YesNoChoices[0] };
        if (last != null)
        {
            d.Target = TargetChoices[last.FrontPanel ? 1 : 0]; d.Sheet = last.Sheet.ToString(System.Globalization.CultureInfo.InvariantCulture); d.Direction = DirectionChoices[last.Direction == ArrangeDirection.Vertical ? 1 : 0];
            d.Gap = FormParse.Num(last.Gap); d.RailHeight = FormParse.Num(last.RailHeight); d.RailDepth = FormParse.Num(last.RailDepth);
            d.RailArticle = last.RailArticle ?? ""; d.DuctHeight = last.DuctHeight > 0 ? FormParse.Num(last.DuctHeight) : ""; d.DuctDepth = last.DuctHeight > 0 ? FormParse.Num(last.DuctDepth) : "";
            d.DuctArticle = last.DuctArticle ?? ""; d.Order = OrderChoices[last.Order == ArrangeOrder.Function ? 1 : 0];
            return d;
        }
        var items = plateItems.ToList();
        if (items.FirstOrDefault(i => i.Kind == LayoutItemKind.Rail && i.Size != null) is { } rail)
        {
            d.RailHeight = FormParse.Num(rail.Size!.Height); d.RailDepth = FormParse.Num(rail.Size.Depth); d.RailArticle = rail.ArticleRef ?? "";
        }
        if (items.FirstOrDefault(i => i.Kind == LayoutItemKind.Duct && i.Size != null) is { } duct)
        {
            d.DuctHeight = FormParse.Num(duct.Size!.Height); d.DuctDepth = FormParse.Num(duct.Size.Depth); d.DuctArticle = duct.ArticleRef ?? "";
        }
        return d;
    }

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(Text.Get("lp.f.gap"), () => Gap, v => Gap = v),
        new FormField(Text.Get("lp.f.railh"), () => RailHeight, v => RailHeight = v),
        new FormField(Text.Get("lp.f.raild"), () => RailDepth, v => RailDepth = v),
        new FormField(Text.Get("lp.f.railart"), () => RailArticle, v => RailArticle = v),
        new FormField(Text.Get("lp.f.ducth"), () => DuctHeight, v => DuctHeight = v),
        new FormField(Text.Get("lp.f.ductd"), () => DuctDepth, v => DuctDepth = v),
        new FormField(Text.Get("lp.f.ductart"), () => DuctArticle, v => DuctArticle = v),
        new FormField(Text.Get("lp.f.order"), () => Order, v => Order = v, OrderChoices),
        new FormField(Text.Get("lp.f.zone"), () => Zone, v => Zone = v),
        new FormField(Text.Get("lp24.f.target"), () => Target, v => Target = v, TargetChoices),
        new FormField(Text.Get("lp24.f.sheet"), () => Sheet, v => Sheet = v),
        new FormField(Text.Get("lp24.f.direction"), () => Direction, v => Direction = v, DirectionChoices),
        new FormField(Text.Get("lp24.f.zoneonly"), () => ZoneOnly, v => ZoneOnly = v, YesNoChoices),
    };

    /// <summary>Réglages validés ; saisie invalide → <see cref="ArgumentException"/> en français. La zone nommée est résolue par l'appelant (<see cref="Zone"/>).</summary>
    public ArrangeOptions Apply(string railLabel, string ductLabel)
    {
        bool front = string.Equals(Target.Trim(), TargetChoices[1], StringComparison.OrdinalIgnoreCase);
        bool ducts = !front && !string.IsNullOrWhiteSpace(DuctHeight);
        var sheet = FormParse.Number(Text.Get("lp24.f.sheet"), Sheet);
        if (sheet != Math.Floor(sheet) || sheet < 1 || sheet > Enclosure.MaxSheets) throw new ArgumentException(Text.Format("lp24.count.invalid", Text.Get("lp24.f.sheet"), Enclosure.MaxSheets));
        var o = new ArrangeOptions
        {
            Gap = FormParse.Number(Text.Get("lp.f.gap"), Gap),
            FrontPanel = front, Sheet = (int)sheet,
            Direction = string.Equals(Direction.Trim(), DirectionChoices[1], StringComparison.OrdinalIgnoreCase) ? ArrangeDirection.Vertical : ArrangeDirection.Horizontal,
            ZoneMembersOnly = string.Equals(ZoneOnly.Trim(), YesNoChoices[1], StringComparison.OrdinalIgnoreCase),
            RailHeight = front && string.IsNullOrWhiteSpace(RailHeight) ? 0 : FormParse.Number(Text.Get("lp.f.railh"), RailHeight),
            RailDepth = front && string.IsNullOrWhiteSpace(RailDepth) ? 0 : FormParse.Number(Text.Get("lp.f.raild"), RailDepth),
            RailArticle = string.IsNullOrWhiteSpace(RailArticle) ? null : RailArticle.Trim(), RailLabel = railLabel,
            DuctHeight = ducts ? FormParse.Number(Text.Get("lp.f.ducth"), DuctHeight) : 0, DuctDepth = ducts ? FormParse.Number(Text.Get("lp.f.ductd"), DuctDepth) : 0,
            DuctArticle = string.IsNullOrWhiteSpace(DuctArticle) ? null : DuctArticle.Trim(), DuctLabel = ductLabel,
            Order = string.Equals(Order.Trim(), OrderChoices[1], StringComparison.OrdinalIgnoreCase) ? ArrangeOrder.Function : ArrangeOrder.Tag,
        };
        if (o.Error() is { } err) throw new ArgumentException(Text.Get("lp.invalid") + err);
        return o;
    }
}

/// <summary>Brouillon de zone : coin haut-gauche, largeur, hauteur (mm de face) et nom.</summary>
public sealed class ZoneDraft
{
    public string X = "", Y = "", Width = "", Height = "", Label = "";

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(Text.Get("lp.z.x"), () => X, v => X = v), new FormField(Text.Get("lp.z.y"), () => Y, v => Y = v),
        new FormField(Text.Get("lp.z.w"), () => Width, v => Width = v), new FormField(Text.Get("lp.z.h"), () => Height, v => Height = v),
        new FormField(Text.Get("lp.z.label"), () => Label, v => Label = v),
    };

    public (Point2 Position, double Width, double Height, string Label) Apply()
    {
        var w = FormParse.Number(Text.Get("lp.z.w"), Width);
        var h = FormParse.Number(Text.Get("lp.z.h"), Height);
        if (!(w > 0 && h > 0)) throw new ArgumentException(Text.Get("lp.z.positive"));
        return (new Point2(FormParse.Number(Text.Get("lp.z.x"), X), FormParse.Number(Text.Get("lp.z.y"), Y)), w, h, Label.Trim());
    }
}

public sealed partial class MainViewModel
{
    private ArrangeOptions? _lastArrange;

    private void RegisterLayoutProCommands()
    {
        const string L = "Implantation";
        Reg("layout.bom.sync", "Synchroniser avec le schéma (À placer, orphelins)", L, "F-22", null, SyncLayout, _ => LayoutSvc.Enclosures.Count > 0 || LayoutSvc.Context.Placeables.Count > 0, sep: true);
        Reg("layout.auto.arrange", "Disposition automatique de la plaque…", L, "F-22", null, p => ArrangeLayout(p, null, false), p => p is ArrangeLayoutArgs || EnclosureFor(p) != null);
        Reg("layout.generate", "Générer l'implantation (rails, goulottes, appareils, cotes)…", L, "F-22", null, GenerateLayout, _ => true);
        Reg("layout.dimension.auto", "Coter le matériel", L, "F-22", null, DimensionLayout, p => EnclosureFor(p is EntityId ? p : null) != null || ViewTarget() != null);
        Reg("layout.component.autoplace", "Placer l'appareil sélectionné sur la plaque (un clic)", L, "F-12", null, AutoPlaceComponent, p => EnclosureFor(null) != null || p is EntityId or LayoutPlaceable);
        Reg("layout.zone.create", "Créer une zone…", L, "F-12", null, CreateZone, p => p is NewZoneArgs || ViewTarget() != null);
        Reg("layout.zone.assign", "Affecter les appareils sélectionnés à la zone", L, "F-22", null, AssignZone, p => p is ZoneAssignArgs || ZoneSelection() != null);
        Reg("layout.ductfill.settings", "Réglages du remplissage des goulottes…", L, "F-22", null, SetDuctFill, _ => Doc.Info != null);
        Reg("layout.item.sheet", "Déplacer vers une autre plaque ou porte…", L, "F-12", null, MoveToSheet, p => p is MoveSheetArgs || LayoutTargets(p).Any(i => Doc.Get(i) is LayoutItem));
        Reg("layout.duct.attach", "Rattacher un fil à la goulotte…", L, "F-22", null, AttachWire, p => p is DuctAttachArgs || SelectedDuct() != null);
        Reg("layout.orphans.remove", "Supprimer les éléments orphelins…", L, "F-12", null, RemoveOrphans, _ => LayoutSvc.Orphans.Count > 0);
    }

    private string PlaceName(LayoutPlaceable p) => p.Tag.Length > 0 ? p.Tag : Text.Get("lp.notag");

    private void SyncLayout(object? p) => Guard(() =>
    {
        var r = LayoutSvc.Sync();
        Log(Text.Format("lp.sync.summary", r.ToPlace.Count, r.WithArticle, r.WithoutArticle, r.UnknownSize.Count, r.Orphans.Count));
        foreach (var (pl, detail) in r.UnknownSize.Take(30)) Log(Text.Format("lp.sync.unknown", PlaceName(pl), detail));
        if (r.UnknownSize.Count > 30) Log(Text.Format("lp.more", r.UnknownSize.Count - 30));
        foreach (var o in r.Orphans.Take(30)) Log(Text.Format("lp.sync.orphan", LayoutOrphanName(o)));
        if (r.Orphans.Count > 0) Log(Text.Get("lp.sync.orphan.hint"));
        Log(Text.Get("x.disclaimer.layout"));
        LayoutPanel.Refresh();
        Ui.ShowLayoutWindow(this);
    });

    private string LayoutOrphanName(LayoutItem o)
    {
        var loc = Doc.Get<Enclosure>(o.EnclosureId) is { } e && e.Location.Length > 0 ? "+" + e.Location : Text.Get("layoutvms.002");
        return $"{loc} ({FormParse.Num(o.Position.X)} ; {FormParse.Num(o.Position.Y)})";
    }

    private string ReasonText(ArrangeReason r) => Text.Get("lp.reason." + r.ToString().ToLowerInvariant());

    private string ArrangeSummary(ArrangePlan plan, int notPlacedShown)
    {
        var lines = new List<string> { Text.Format("lp.arrange.summary", plan.Devices.Count, plan.Rails.Count, plan.Ducts.Count, plan.NotPlaced.Count) };
        foreach (var n in plan.NotPlaced.Take(notPlacedShown)) lines.Add(Text.Format("lp.arrange.notplaced", PlaceName(n.Placeable), ReasonText(n.Reason), n.Detail));
        if (plan.NotPlaced.Count > notPlacedShown) lines.Add(Text.Format("lp.more", plan.NotPlaced.Count - notPlacedShown));
        return string.Join(Environment.NewLine, lines);
    }

    private void AutoPlaceComponent(object? p) => Guard(() =>
    {
        var target = p switch
        {
            LayoutPlaceable x => x,
            EntityId id => LayoutSvc.Context.Placeables.FirstOrDefault(x => x.DeviceId == id || x.Target == id),
            _ => LayoutPanel.SelectedPlaceable?.Item,
        } ?? throw new InvalidOperationException(Text.Get("mvm-layout.015"));
        ArrangeLayout(p is ArrangeLayoutArgs ? p : null, new HashSet<EntityId> { target.DeviceId }, true);
    });

    /// <summary>
    /// Disposition automatique : saisie des réglages (ou dernière disposition de la session pour le placement en un clic), aperçu = rapport de ce
    /// qui serait posé et de ce qui n'a pas tenu, confirmation, puis UNE transaction annulable.
    /// </summary>
    private void ArrangeLayout(object? p, IReadOnlySet<EntityId>? only, bool oneClick) => Guard(() =>
    {
        var id = EnclosureFor(p is ArrangeLayoutArgs a0 ? a0.Enclosure : p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020"));
        var enc = Doc.Get<Enclosure>(id) ?? throw new InvalidOperationException(Text.Get("mvm-layout.026"));
        ArrangeOptions options;
        bool explicitArgs = p is ArrangeLayoutArgs;
        if (p is ArrangeLayoutArgs args) options = args.Options;
        else if (oneClick && _lastArrange != null) options = _lastArrange;
        else
        {
            var draft = ArrangeDraft.From(_lastArrange, enc, Doc.All<LayoutItem>().Where(i => i.EnclosureId == id && i.Face == LayoutFace.MountingPlate));
            if (!Form(Text.Get("lp.arrange.title"), draft.Fields, () => draft.Apply(Text.Get("lp.label.rail"), Text.Get("lp.label.duct")), out options!)) return;
            if (draft.Zone.Trim().Length > 0)
            {
                var zoneFace = options.FrontPanel ? LayoutFace.Front : LayoutFace.MountingPlate;
                var zones = Doc.All<LayoutItem>().Where(i => i.EnclosureId == id && i.Kind == LayoutItemKind.Zone && i.Face == zoneFace && i.Sheet == options.Sheet
                    && string.Equals(i.Label.Trim(), draft.Zone.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (zones.Count != 1) throw new InvalidOperationException(Text.Format("lp.zone.unknown", draft.Zone.Trim()));
                options = options with { Zone = zones[0].Id };
            }
        }
        options = options with { Only = only ?? options.Only };
        var plan = LayoutCmds.PlanArrangement(id, options);
        if (plan.IsEmpty)
        {
            foreach (var line in ArrangeSummary(plan, 300).Split(Environment.NewLine)) Log(line);
            throw new InvalidOperationException(Text.Get("lp.arrange.nothing") + Environment.NewLine + ArrangeSummary(plan, 8));
        }
        if (!explicitArgs && !oneClick && !Ui.AskYesNo(ArrangeSummary(plan, 8) + Environment.NewLine + Text.Get("lp.arrange.confirm"))) return;
        LayoutCmds.AutoArrange(id, options);
        _lastArrange = options with { Only = null, Zone = null, ZoneMembersOnly = false };
        foreach (var line in ArrangeSummary(plan, 300).Split(Environment.NewLine)) Log(line);
        Log(Text.Get("x.disclaimer.layout"));
    });

    /// <summary>Échelle de la vue de face qui montre cette plaque ou porte (cotes à quelques mm du papier) ; sans vue : 1:10.</summary>
    private int FaceScale(EntityId enclosure, LayoutFace face, int sheet) =>
        Doc.All<LayoutView>().Where(v => v.EnclosureId == enclosure && v.Face == face && v.Sheet == sheet && v.Projection == LayoutProjection.Face)
            .Select(v => v.ScaleDenominator).DefaultIfEmpty(10).First();

    /// <summary>Cotation automatique de toutes les plaques et portes garnies de l'armoire ; rend le nombre de cotes posées.</summary>
    private int DimensionEnclosure(EntityId id)
    {
        var enc = Doc.Get<Enclosure>(id) ?? throw new InvalidOperationException(Text.Get("mvm-layout.026"));
        int total = 0;
        foreach (var face in new[] { LayoutFace.MountingPlate, LayoutFace.Front })
            for (int s = 1; s <= enc.SheetCount(face); s++)
                if (Doc.All<LayoutItem>().Any(i => i.EnclosureId == id && i.Face == face && i.Sheet == s) || Doc.All<LayoutDimension>().Any(d => d.Auto && d.EnclosureId == id && d.Face == face && d.Sheet == s))
                    total += LayoutCmds.ReplaceAutoDimensions(id, face, s, FaceScale(id, face, s));
        return total;
    }

    /// <summary>« Coter le matériel » : la face de la vue active, sinon toutes les faces de l'armoire. Les cotes automatiques précédentes sont remplacées.</summary>
    private void DimensionLayout(object? p) => Guard(() =>
    {
        int count;
        if (p is not EntityId && ViewTarget() is var (enclosure, face, sheet)) count = LayoutCmds.ReplaceAutoDimensions(enclosure, face, sheet, FaceScale(enclosure, face, sheet));
        else count = DimensionEnclosure(EnclosureFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020")));
        Log(Text.Format("lgen.dims", count));
    });

    /// <summary>
    /// « Générer l'implantation » : sans armoire, la pose d'armoire est d'abord demandée. Réglages choisis d'après le matériel (rail TH35, section
    /// des goulottes selon le nombre d'appareils, goulottes latérales), plaques puis portes, puis cotation ; aperçu, confirmation, une étape d'annulation.
    /// </summary>
    private void GenerateLayout(object? p) => Guard(() =>
    {
        var args = p as GenerateLayoutArgs;
        var id = EnclosureFor(args?.Enclosure);
        if (id == null)
        {
            if (args != null) throw new InvalidOperationException(Text.Get("lgen.noenclosure"));
            Registry.Execute("layout.panel.place");
            id = EnclosureFor(null);
            if (id == null) return;
        }
        var steps = LayoutCmds.PlanGeneration(id.Value, Text.Get("lp.label.rail"), Text.Get("lp.label.duct"));
        var placed = steps.SelectMany(s => s.Plan.Devices).Select(d => d.Placeable.DeviceId).ToHashSet();
        var lost = steps.SelectMany(s => s.Plan.NotPlaced).Where(n => !placed.Contains(n.Placeable.DeviceId)).GroupBy(n => n.Placeable.DeviceId).Select(g => g.Last()).ToList();
        var lines = new List<string>();
        foreach (var (o, plan) in steps.Where(s => !s.Plan.IsEmpty))
            lines.Add(o.FrontPanel
                ? Text.Format("lgen.door", o.Sheet, plan.Devices.Count)
                : Text.Format("lgen.plate", o.Sheet, plan.Devices.Count, plan.Rails.Count, plan.Ducts.Count, o.DuctHeight > 0 ? $"{FormParse.Num(o.DuctHeight)} × {FormParse.Num(o.DuctDepth)}" : "—",
                    Text.Get(o.SideDucts ? "lgen.side.yes" : "lgen.side.no")));
        foreach (var n in lost.Take(8)) lines.Add(Text.Format("lp.arrange.notplaced", PlaceName(n.Placeable), ReasonText(n.Reason), n.Detail));
        if (lost.Count > 8) lines.Add(Text.Format("lp.more", lost.Count - 8));
        if (placed.Count == 0)
        {
            foreach (var l in lines) Log(l);
            throw new InvalidOperationException(Text.Get("lgen.nothing") + Environment.NewLine + string.Join(Environment.NewLine, lines));
        }
        if (args == null && !Ui.AskYesNo(string.Join(Environment.NewLine, lines) + Environment.NewLine + Text.Get("lgen.confirm"))) return;
        var enclosureId = id.Value;
        int dims = LayoutCmds.Generate(enclosureId, steps, (face, sheet) => FaceScale(enclosureId, face, sheet));
        foreach (var l in lines) Log(l);
        Log(Text.Format("lgen.dims", dims));
        Log(Text.Get("x.disclaimer.layout"));
        LayoutPanel.Refresh();
    });

    private void CreateZone(object? p) => Guard(() =>
    {
        if (p is NewZoneArgs a) { LayoutCmds.AddZone(a.Enclosure, a.Face, a.Position, a.Width, a.Height, a.Label, a.Sheet); return; }
        var (enclosure, face, sheet) = ViewTarget() ?? throw new InvalidOperationException(Text.Get("mvm-layout.011"));
        var draft = new ZoneDraft();
        if (!Form(Text.Get("lp.zone.title"), draft.Fields, draft.Apply, out var z)) return;
        LayoutCmds.AddZone(enclosure, face, z.Position, z.Width, z.Height, z.Label, sheet);
    });

    /// <summary>Zone sélectionnée sur le folio actif et objets sélectionnés (éléments placés et objet du panneau « À placer »).</summary>
    private (LayoutItem Zone, List<EntityId> Devices)? ZoneSelection()
    {
        if (ActiveFolio == null) return null;
        var selected = ActiveFolio.Selection.Ids.Select(i => Doc.Get(i)).OfType<LayoutItem>().ToList();
        if (selected.FirstOrDefault(i => i.Kind == LayoutItemKind.Zone) is not { } zone) return null;
        var devices = new List<EntityId>();
        var ctx = LayoutSvc.Context;
        foreach (var it in selected.Where(i => !i.IsOwn))
            if (ctx.Target(it) is { Valid: true, DeviceId: { } d }) devices.Add(d);
        if (LayoutPanel.SelectedPlaceable?.Item is { } pl) devices.Add(pl.DeviceId);
        return devices.Count == 0 ? null : (zone, devices.Distinct().ToList());
    }

    /// <summary>Affecte les objets choisis à la zone ; s'ils y sont déjà tous, l'affectation est retirée (bascule). Une étape d'annulation.</summary>
    private void AssignZone(object? p) => Guard(() =>
    {
        if (p is ZoneAssignArgs a) { LayoutCmds.AssignZone(a.Zone, a.Devices); return; }
        var (zone, devices) = ZoneSelection() ?? throw new InvalidOperationException(Text.Get("lp24.zone.nosel"));
        var current = LayoutZones.Assigned(zone);
        bool remove = devices.All(current.Contains);
        var next = remove ? current.Where(c => !devices.Contains(c)) : current.Concat(devices);
        LayoutCmds.AssignZone(zone.Id, next);
        Log(Text.Format(remove ? "lp24.zone.removed" : "lp24.zone.assigned", devices.Count, zone.Label.Trim()));
    });

    private sealed class DuctFillDraft
    {
        public string Max = "", Section = "";

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("lp24.f.fillmax"), () => Max, v => Max = v),
            new FormField(Text.Get("lp24.f.fillsection"), () => Section, v => Section = v),
        };

        public DuctFillSettings Apply()
        {
            var max = FormParse.Number(Text.Get("lp24.f.fillmax"), Max);
            var section = FormParse.Number(Text.Get("lp24.f.fillsection"), Section);
            if (!(max > 0 && max <= 100)) throw new ArgumentException(Text.Get("lp24.fill.invalid.max"));
            if (!(section > 0 && section <= 1000)) throw new ArgumentException(Text.Get("lp24.fill.invalid.section"));
            return new DuctFillSettings(max, section);
        }
    }

    /// <summary>Réglages du remplissage des goulottes (seuil et section supposée), enregistrés dans les réglages du projet.</summary>
    private void SetDuctFill(object? p) => Guard(() =>
    {
        DuctFillSettings settings;
        if (p is DuctFillSettingsArgs a) settings = a.Settings;
        else
        {
            DuctFillSettings current;
            try { current = DuctFillSettings.FromSettings(Doc.Info?.Settings ?? ValueMap.Empty); } catch (FormatException) { current = new DuctFillSettings(); }
            var draft = new DuctFillDraft { Max = FormParse.Num(current.MaxPercent), Section = FormParse.Num(current.DefaultSection) };
            if (!Form(Text.Get("lp24.fill.title"), draft.Fields, draft.Apply, out settings!)) return;
        }
        LayoutCmds.SetDuctFillSettings(settings);
        Log(Text.Format("lp24.fill.set", FormParse.Num(settings.MaxPercent), FormParse.Num(settings.DefaultSection), Text.Get("lp24.fill.disclaimer")));
    });

    private sealed class SheetDraft
    {
        public string Target = "", Sheet = "1";
        public static string[] TargetChoices => ArrangeDraft.TargetChoices;

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("lp24.f.target"), () => Target, v => Target = v, TargetChoices),
            new FormField(Text.Get("lp24.f.sheet"), () => Sheet, v => Sheet = v),
        };

        public (LayoutFace Face, int Sheet) Apply()
        {
            var n = FormParse.Number(Text.Get("lp24.f.sheet"), Sheet);
            if (n != Math.Floor(n) || n < 1 || n > Enclosure.MaxSheets) throw new ArgumentException(Text.Format("lp24.count.invalid", Text.Get("lp24.f.sheet"), Enclosure.MaxSheets));
            return (string.Equals(Target.Trim(), TargetChoices[1], StringComparison.OrdinalIgnoreCase) ? LayoutFace.Front : LayoutFace.MountingPlate, (int)n);
        }
    }

    /// <summary>Déplace les éléments choisis vers une autre plaque ou porte de leur armoire (une étape d'annulation) ; les contrôles se mettent à jour avec le document.</summary>
    private void MoveToSheet(object? p) => Guard(() =>
    {
        IReadOnlyList<EntityId> items;
        LayoutFace face;
        int sheet;
        if (p is MoveSheetArgs a) { items = a.Items; face = a.Face; sheet = a.Sheet; }
        else
        {
            items = LayoutTargets(p).Where(i => Doc.Get(i) is LayoutItem).ToList();
            if (items.Count == 0) throw new InvalidOperationException(Text.Get("lp25.move.nosel"));
            var first = Doc.Get<LayoutItem>(items[0])!;
            var draft = new SheetDraft { Target = SheetDraft.TargetChoices[first.Face == LayoutFace.Front ? 1 : 0] };
            if (!Form(Text.Get("lp25.move.title"), draft.Fields, draft.Apply, out var t)) return;
            (face, sheet) = t;
        }
        int n = LayoutCmds.MoveToSheet(items, face, sheet);
        LayoutPanel.Refresh();
        Log(Text.Format(n == 0 ? "lp25.move.none" : "lp25.move.done", n, Text.Get(face == LayoutFace.Front ? "lp25.door" : "lp25.plate"), sheet));
    });

    private LayoutItem? SelectedDuct() =>
        ActiveFolio?.Selection.Ids.Select(i => Doc.Get(i)).OfType<LayoutItem>().FirstOrDefault(i => i.Kind == LayoutItemKind.Duct);

    /// <summary>Rattache le fil saisi (numéro) à la goulotte sélectionnée, ou le détache s'il l'est déjà (bascule). Une étape d'annulation.</summary>
    private void AttachWire(object? p) => Guard(() =>
    {
        if (p is DuctAttachArgs a) { LayoutCmds.AttachWire(a.Duct, a.Wire, a.Attach); return; }
        var duct = SelectedDuct() ?? throw new InvalidOperationException(Text.Get("lp25.attach.nosel"));
        string number = "";
        var fields = new List<FormField> { new(Text.Get("lp25.attach.number"), () => number, v => number = v) };
        if (!Form(Text.Get("lp25.attach.title"), fields, () => DuctWires.NumberError(number) is { } e ? throw new ArgumentException(e) : number.Trim(), out var wire)) return;
        bool detach = DuctWires.Attached(duct).Contains(wire, StringComparer.OrdinalIgnoreCase);
        LayoutCmds.AttachWire(duct.Id, wire, !detach);
        Log(Text.Format(detach ? "lp25.attach.removed" : "lp25.attach.added", wire));
    });

    private void RemoveOrphans(object? p) => Guard(() =>
    {
        var n = LayoutSvc.Orphans.Count;
        if (n == 0) throw new InvalidOperationException(Text.Get("lp.orphans.none"));
        if (!Ui.AskYesNo(Text.Format("lp.orphans.confirm", n), warning: true)) return;
        Log(Text.Format("mvm-layout.012", LayoutCmds.RemoveOrphans(p as EntityId?)));
    });
}
