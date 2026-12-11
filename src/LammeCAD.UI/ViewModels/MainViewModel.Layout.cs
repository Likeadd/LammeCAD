using LammeCAD.Application.Localization;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Implantation d'armoire (F-12) : vues de face et de fond, placement des appareils, borniers, automates, rails, goulottes et accessoires,
/// cotes, contrôles géométriques et liste d'implantation. Les contrôles sont indicatifs (seuils saisis) : le bandeau
/// <see cref="LayoutReport.Disclaimer"/> accompagne le panneau, le journal et les exports.
/// </summary>
public sealed partial class MainViewModel
{
    private static string LayoutExportFilter => Text.Get("x.filter.LayoutExportFilter");
    private const int PlanWidthPx = 1680, PlanHeightPx = 1188;

    private Enclosure? _lastEnclosure;

    public LayoutService LayoutSvc { get; private set; } = null!;
    public LayoutCommands LayoutCmds { get; private set; } = null!;
    public LayoutPanelViewModel LayoutPanel { get; private set; } = null!;

    /// <summary>Texte du bandeau permanent des contrôles d'implantation.</summary>
    public string LayoutDisclaimer => Text.Get("x.disclaimer.layout");

    /// <summary>Vrai tant que la fenêtre d'implantation est ouverte : ses listes sont alors recalculées à chaque changement utile.</summary>
    public bool LayoutPanelActive { get; set; }

    private void CreateLayoutServices()
    {
        LayoutSvc = new LayoutService(Doc, () => Catalog, () => ArticleCatalog);
        LayoutCmds = new LayoutCommands(Doc, LayoutSvc);
        // Taux de remplissage des goulottes : listes de raccordement et réglages du projet, calculés seulement s'il y a une goulotte (voir LayoutService.DuctFill).
        LayoutSvc.DuctFillSource = ctx => DuctFill.Compute(ctx, TerminalSvc.BuildReport(), DuctFillSettings.FromSettings(Doc.Info?.Settings ?? ValueMap.Empty));
        LayoutSvc.RoutesSource = ctx => WireRouting.Compute(ctx, TerminalSvc.BuildReport());
        Index.Layout = LayoutSvc;
        Options.Layout = LayoutSvc;
        LayoutPanel ??= new LayoutPanelViewModel(this);
        if (LayoutPanelActive) LayoutPanel.Refresh();
    }

    private static bool LayoutRelevant(Entity? x) => x is Enclosure or LayoutItem or LayoutView or LayoutDimension or Component or SymbolInstance or TerminalStrip or Terminal or PlcDevice or IoModule;

    private void OnLayoutDocChanged(DocumentChangedEventArgs e)
    {
        if (LayoutSvc == null || !LayoutPanelActive) return;
        if (e.Kind == ChangeKind.Load || e.Effective.Changes.Any(c => LayoutRelevant(c.Before) || LayoutRelevant(c.After))) LayoutPanel.Refresh();
    }

    private void RegisterLayoutCommands()
    {
        const string L = "Implantation", W = "Fenêtre";
        Reg("layout.panel.place", "Placer une armoire…", L, "F-12", null, PlaceEnclosure, HasFolio);
        Reg("layout.panel.edit", "Modifier l'armoire…", L, "F-12", null, EditEnclosure, p => EnclosureFor(p) != null);
        Reg("layout.panel.delete", "Supprimer l'armoire", L, "F-12", null, DeleteEnclosure, p => EnclosureFor(p) != null);
        Reg("layout.view.place", "Afficher l'armoire sur le folio (recréer ses vues)…", L, "F-12", null, PlaceViews, p => ViewsFolio() is { } vf && (p is NewViewArgs || (EnclosureFor(p) is { } ve && MissingViews(vf.Id, ve).Count > 0)));
        Reg("layout.component.place", "Placer un appareil, un bornier ou un automate…", L, "F-12", null, PlaceComponent, _ => HasLayoutViews(), sep: true, isTool: true);
        Reg("layout.rail.add", "Ajouter un rail DIN…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Rail, Text.Get("mvm-layout.033")), _ => HasLayoutViews(), isTool: true);
        Reg("layout.duct.add", "Ajouter une goulotte…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Duct, Text.Get("mvm-layout.032")), _ => HasLayoutViews(), isTool: true);
        Reg("layout.accessory.add", "Ajouter un accessoire…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Accessory, Text.Get("mvm-layout.031")), _ => HasLayoutViews(), isTool: true);
        Reg("layout.item.rotate", "Pivoter l'élément d'un quart de tour", L, "F-12", null, RotateItems, p => LayoutTargets(p).Any(i => Doc.Get(i) is LayoutItem), sep: true);
        Reg("layout.item.mount", "Poser sur un rail", L, "F-12", null, MountItems, p => p is MountArgs || LayoutTargets(p).Count >= 2);
        Reg("layout.item.delete", "Supprimer l'élément d'implantation", L, "F-12", null, DeleteLayoutItems, p => LayoutTargets(p).Count > 0);
        Reg("layout.dimension.add", "Ajouter une cote…", L, "F-12", null, AddDimension, p => p is NewDimensionArgs || ViewTarget() != null, sep: true);
        Reg("layout.grid.toggle", "Accrochage à la grille de face (5 mm)", L, "F-12", null, _ => ToggleLayoutGrid());
        Reg("layout.check", "Contrôler l'implantation (indicatif)", L, "F-12", null, CheckLayout, _ => LayoutSvc.Enclosures.Count > 0, sep: true);
        Reg("layout.export", "Exporter la liste d'implantation…", L, "F-12", null, ExportLayout, _ => LayoutSvc.Enclosures.Count > 0);
        RegisterLayoutProCommands();
        RegisterCabinetCommands();
        Reg("window.layout", "Implantation d'armoire…", W, "F-12", null, _ => { LayoutPanel.Refresh(); Ui.ShowLayoutWindow(this); });
    }

    // ---------- sélection ----------

    private bool HasLayoutViews() => ActiveFolio != null && Doc.EntitiesOf(ActiveFolio.FolioId).OfType<LayoutView>().Any();

    /// <summary>Éléments et cotes d'implantation visés : paramètre (Id ou liste d'Id), sinon sélection du folio actif.</summary>
    private IReadOnlyList<EntityId> LayoutTargets(object? p)
    {
        IEnumerable<EntityId> ids = p switch
        {
            EntityId id => new[] { id },
            IEnumerable<EntityId> many => many,
            _ => ActiveFolio?.Selection.Ids ?? (IEnumerable<EntityId>)Array.Empty<EntityId>(),
        };
        return ids.Where(i => Doc.Get(i) is LayoutItem or LayoutDimension).ToList();
    }

    private EntityId? EnclosureFor(object? p)
    {
        if (p is EntityId id)
        {
            if (Doc.Get(id) is Enclosure) return id;
            return Doc.Get(id) switch { LayoutItem i => i.EnclosureId, LayoutView v => v.EnclosureId, LayoutDimension d => d.EnclosureId, _ => null };
        }
        if (LayoutPanel?.SelectedEnclosure is { } s && Doc.Get<Enclosure>(s) != null) return s;
        if (ActiveFolio != null)
            foreach (var sel in ActiveFolio.Selection.Ids)
                if (EnclosureFor(sel) is { } e) return e;
        return Doc.Indexed<Enclosure>().Count() == 1 ? Doc.Indexed<Enclosure>().Single().Id : null;
    }

    /// <summary>Armoire et face de la vue visée par une cote : élément ou vue sélectionnés, sinon première vue du folio actif.</summary>
    private (EntityId Enclosure, LayoutFace Face, int Sheet)? ViewTarget()
    {
        if (ActiveFolio == null) return null;
        foreach (var id in ActiveFolio.Selection.Ids)
            switch (Doc.Get(id))
            {
                case LayoutItem i: return (i.EnclosureId, i.Face, i.Sheet);
                case LayoutView v: return (v.EnclosureId, v.Face, v.Sheet);
                case LayoutDimension d: return (d.EnclosureId, d.Face, d.Sheet);
            }
        return Doc.EntitiesOf(ActiveFolio.FolioId).OfType<LayoutView>().Where(v => v.Projection == LayoutProjection.Face).OrderBy(v => v.Id.Value).Select(v => ((EntityId, LayoutFace, int)?)(v.EnclosureId, v.Face, v.Sheet)).FirstOrDefault();
    }

    // ---------- armoire ----------

    private void PlaceEnclosure(object? p) => Guard(() =>
    {
        Enclosure template;
        if (p is NewEnclosureArgs a) template = a.Template;
        else
        {
            var draft = EnclosureDraft.From(_lastEnclosure);
            if (!Form(Text.Get("mvm-layout.029"), draft.Fields, () => draft.Apply(new Enclosure { Id = EntityId.New(), Width = 0, Height = 0, Depth = 0, PlateWidth = 0, PlateHeight = 0 }), out template)) return;
        }
        var folio = ActiveFolio == null ? null : Doc.Get<Folio>(ActiveFolio.FolioId);
        bool createFolio = folio is not { Kind: FolioKind.Layout };
        if (createFolio && !Ui.AskYesNo(Text.Get("mvm-layout.030"))) return;
        Enclosure placed;
        using (var tx = Doc.Begin(Text.Get("mvm-layout.029")))
        {
            var folioId = createFolio ? LayoutCmds.AddLayoutFolio().Id : folio!.Id;
            (placed, _, _) = LayoutCmds.PlaceEnclosure(template, folioId);
            tx.Commit();
        }
        _lastEnclosure = placed;
        LayoutPanel.SelectedEnclosure = placed.Id;
        var v = LayoutCmds.Service.Context.Views.First(x => x.EnclosureId == placed.Id);
        Log(Text.Format("mvm-layout.028", (placed.Location.Length > 0 ? "+" + placed.Location : ""), v.ScaleDenominator, Text.Get("x.disclaimer.layout")));
    });

    private Folio? ViewsFolio() => ActiveFolio == null ? null : Doc.Get<Folio>(ActiveFolio.FolioId) is { Kind: FolioKind.Layout } f ? f : null;

    /// <summary>Faces (porte, plaque) et indices sans vue sur le folio : une vue par plaque et par porte de l'armoire.</summary>
    private IReadOnlyList<(LayoutFace Face, int Sheet)> MissingViews(EntityId folio, EntityId enclosure)
    {
        if (Doc.Get<Enclosure>(enclosure) is not { } enc) return Array.Empty<(LayoutFace, int)>();
        var shown = Doc.EntitiesOf(folio).OfType<LayoutView>().Where(v => v.EnclosureId == enclosure && v.Projection == LayoutProjection.Face).Select(v => (v.Face, v.Sheet)).ToHashSet();
        var missing = new List<(LayoutFace, int)>();
        foreach (var face in new[] { LayoutFace.Front, LayoutFace.MountingPlate })
            for (int n = 1; n <= enc.SheetCount(face); n++)
                if (!shown.Contains((face, n))) missing.Add((face, n));
        return missing;
    }

    /// <summary>Recrée les vues d'une armoire existante (faces sans vue sur le folio actif) ; aucun élément n'est modifié.</summary>
    private void PlaceViews(object? p) => Guard(() =>
    {
        var folio = ViewsFolio() ?? throw new InvalidOperationException(Text.Get("mvm-layout.027"));
        var id = p is NewViewArgs a ? a.Enclosure : EnclosureFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020"));
        var enc = Doc.Get<Enclosure>(id) ?? throw new InvalidOperationException(Text.Get("mvm-layout.026"));
        var faces = (p as NewViewArgs)?.Faces is { } given ? given.Select(f => (f, (p as NewViewArgs)!.Sheet)).ToList() : MissingViews(folio.Id, id);
        if (faces.Count == 0) throw new InvalidOperationException(Text.Get("mvm-layout.025"));
        var scale = (p as NewViewArgs)?.Scale ?? LayoutCommands.ChooseScale(folio, enc);
        var created = new List<LayoutView>();
        using (var tx = Doc.Begin(Text.Get("mvm-layout.024")))
        {
            foreach (var (face, sheet) in faces)
            {
                Point2? origin = null;
                if (created.Count > 0)
                {
                    var prev = created[^1];
                    origin = new Point2(prev.Origin.X + (enc.FaceWidth(prev.Face, prev.Sheet) / prev.ScaleDenominator) + 20, prev.Origin.Y);
                }
                created.Add(LayoutCmds.AddView(id, face, folio.Id, origin, scale, sheet));
            }
            tx.Commit();
        }
        Log(Text.Format("mvm-layout.023", created.Count, created[0].ScaleDenominator));
    });

    private void EditEnclosure(object? p) => Guard(() =>
    {
        var id = EnclosureFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020"));
        var existing = Doc.Get<Enclosure>(id)!;
        Enclosure? updated = p is NewEnclosureArgs a ? a.Template with { Id = id } : null;
        if (updated == null)
        {
            var draft = EnclosureDraft.From(existing);
            if (!Form(Text.Get("mvm-layout.022"), draft.Fields, () => draft.Apply(existing), out updated)) return;
        }
        LayoutCmds.EditEnclosure(updated!);
        _lastEnclosure = updated;
        Log(Text.Format("mvm-layout.021", (updated!.Location.Length > 0 ? "+" + updated.Location : "")));
    });

    private void DeleteEnclosure(object? p) => Guard(() =>
    {
        var id = EnclosureFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020"));
        var e = Doc.Get<Enclosure>(id)!;
        if (!Ui.AskYesNo(Text.Format("mvm-layout.019", (e.Location.Length > 0 ? "+" + e.Location : "sans localisation")), warning: true)) return;
        LayoutCmds.DeleteEnclosure(id);
        if (LayoutPanel.SelectedEnclosure == id) LayoutPanel.SelectedEnclosure = null;
        Log(Text.Get("mvm-layout.018"));
    });

    // ---------- outils de placement ----------

    private void StartLayoutTool(LayoutPlaceRequest request)
    {
        if (ActiveFolio == null || !HasLayoutViews()) throw new InvalidOperationException(Text.Get("mvm-layout.017"));
        ActiveFolio.SetTool(new LayoutPlaceTool(ActiveFolio.Context, request));
        Log(Text.Get("mvm-layout.016"));
    }

    private void PlaceComponent(object? p) => Guard(() =>
    {
        var placeable = p switch
        {
            LayoutPlaceable x => x,
            EntityId id => LayoutSvc.Context.Placeables.FirstOrDefault(x => x.DeviceId == id || x.Target == id),
            _ => LayoutPanel.SelectedPlaceable?.Item,
        };
        if (placeable == null)
        {
            Log(Text.Get("mvm-layout.015"));
            LayoutPanel.Refresh();
            Ui.ShowLayoutWindow(this);
            return;
        }
        StartLayoutTool(new LayoutPlaceRequest(placeable.Kind, placeable.Target));
    });

    private void PlaceOwn(object? p, LayoutItemKind kind, string title) => Guard(() =>
    {
        NewLayoutItemArgs args;
        if (p is NewLayoutItemArgs a) args = a;
        else
        {
            var draft = new OwnItemDraft();
            if (!Form(title, draft.Fields, draft.Apply, out args!)) return;
        }
        StartLayoutTool(new LayoutPlaceRequest(kind, Size: args.Size, Article: args.Article, Label: args.Label));
    });

    // ---------- éléments ----------

    private void RotateItems(object? p) => Guard(() =>
    {
        var ids = LayoutTargets(p).Where(i => Doc.Get(i) is LayoutItem).ToList();
        if (ids.Count == 0) throw new InvalidOperationException(Text.Get("mvm-layout.014"));
        using var tx = Doc.Begin(Text.Get("layoutwindow.011"));
        foreach (var id in ids) LayoutCmds.Rotate(id);
        tx.Commit();
    });

    private void MountItems(object? p) => Guard(() =>
    {
        if (p is MountArgs m) { LayoutCmds.Mount(m.Item, m.Rail); return; }
        var items = LayoutTargets(p).Select(i => Doc.Get<LayoutItem>(i)).Where(i => i != null).Select(i => i!).ToList();
        var rails = items.Where(i => i.Kind == LayoutItemKind.Rail).ToList();
        var devices = items.Where(i => !i.IsOwn).ToList();
        if (rails.Count != 1 || devices.Count == 0) throw new InvalidOperationException(Text.Get("mvm-layout.013"));
        using var tx = Doc.Begin(Text.Get("layoutwindow.010"));
        foreach (var d in devices) LayoutCmds.Mount(d.Id, rails[0].Id);
        tx.Commit();
    });

    private void DeleteLayoutItems(object? p) => Guard(() =>
    {
        var n = LayoutCmds.DeleteItems(LayoutTargets(p));
        Log(Text.Format("mvm-layout.012", n));
    });

    private void AddDimension(object? p) => Guard(() =>
    {
        if (p is NewDimensionArgs a) { LayoutCmds.AddDimension(a.Enclosure, a.Face, a.Start, a.End, a.Offset, a.Sheet); return; }
        var (enclosure, face, sheet) = ViewTarget() ?? throw new InvalidOperationException(Text.Get("mvm-layout.011"));
        var draft = new DimensionDraft();
        if (!Form(Text.Get("mvm-layout.010"), draft.Fields, draft.Apply, out var d)) return;
        LayoutCmds.AddDimension(enclosure, face, d.Start, d.End, d.Offset, sheet);
    });

    private void ToggleLayoutGrid()
    {
        LayoutCmds.FaceGridEnabled = !LayoutCmds.FaceGridEnabled;
        Log(Text.Get("mvm-layout.009") + (LayoutCmds.FaceGridEnabled ? Text.Get("mvm-layout.008") : Text.Get("mvm-layout.007")) + ".");
    }

    // ---------- contrôle et export ----------

    private void CheckLayout(object? p) => Guard(() =>
    {
        var report = LayoutSvc.Report;
        Log(Text.Get("x.disclaimer.layout"));
        var table = LayoutSvc.Table;
        var names = table.Rows.ToDictionary(r => r.Item, r => $"{r.Kind} {r.Tag}".Trim());
        foreach (var i in report.Issues.Take(300))
        {
            var subject = names.TryGetValue(i.Subject, out var n) ? n
                : Doc.Get(i.Subject) is Enclosure e ? "+" + e.Location
                : LayoutSvc.Context.Placeables.FirstOrDefault(x => x.DeviceId == i.Subject)?.Tag ?? SubjectName(i.Subject);
            Log(Text.Format("mvm-layout.006", LayoutTable.Label(i), subject, (i.Detail.Length > 0 ? " (" + i.Detail + ")" : "")));
        }
        if (report.Issues.Count > 300) Log(Text.Format("mvm-layout.005", report.Issues.Count - 300));
        if (LayoutSvc.DuctFill is { Ducts.Count: > 0 } fill)
        {
            foreach (var row in fill.Ducts)
            {
                var name = names.TryGetValue(row.Duct, out var dn) ? dn : SubjectName(row.Duct);
                Log(Text.Format("lp24.fill.line", name, FormParse.Num(row.Ratio * 100), FormParse.Num(fill.MaxRatio * 100), row.Wires, row.AssumedSection));
            }
            Log(Text.Format("lp24.fill.summary", fill.Routed, fill.Unrouted, fill.UnknownDiameter, FormParse.Num(fill.DefaultSection), fill.Source));
            Log(DuctFillReport.Disclaimer);
        }
        Log(Text.Format("mvm-layout.004", report.Issues.Count));
        LayoutPanel.Refresh();
        ResultsTabRequested?.Invoke(JournalTab);
    });

    /// <summary>PNG du plan : folio actif s'il porte des vues d'armoire, sinon le premier folio d'implantation qui en porte ; nul s'il n'y en a pas.</summary>
    private byte[]? PlanPng()
    {
        var folio = ActiveFolio != null && HasLayoutViews() ? ActiveFolio.FolioId
            : Doc.Folios.Where(f => f.Kind == FolioKind.Layout && Doc.EntitiesOf(f.Id).OfType<LayoutView>().Any()).Select(f => (EntityId?)f.Id).FirstOrDefault();
        if (folio is not { } id) return null;
        return new SceneRenderer(Doc, Index).RenderPng(id, PlanWidthPx, PlanHeightPx, null, new RenderOptions { Theme = Theme.Light, ShowGrid = false, Layout = LayoutSvc });
    }

    private void ExportLayout(object? p) => Guard(() =>
    {
        var args = p as ExportLayoutArgs;
        var path = args?.Path ?? p as string ?? Ui.PickSaveFile(LayoutExportFilter, Text.Get("mvm-layout.003"), ".xlsx", "implantation");
        if (path == null) return;
        var enclosure = args?.Enclosure;
        var table = enclosure is { } e ? LayoutSvc.TableFor(e) : LayoutSvc.Table;
        var report = enclosure is { } e2 ? LayoutSvc.ReportFor(e2) : LayoutSvc.Report;
        var export = LayoutExport.From(table, report);
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) LayoutExport.WriteCsv(export, path);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) LayoutExport.WritePdf(export, PlanPng(), path);
        else if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            var png = PlanPng() ?? throw new InvalidOperationException(Text.Get("mvm-layout.002"));
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(tmp, png); File.Move(tmp, path, overwrite: true); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        else LayoutExport.WriteExcel(export, path);
        Log(Text.Format("mvm-layout.001", path, Text.Get("x.disclaimer.layout")));
    });
}
