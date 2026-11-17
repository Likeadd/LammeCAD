using VoltCAD.Application.Documents;
using VoltCAD.Application.Layout;
using VoltCAD.Application.Tools;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Layout;
using VoltCAD.Infrastructure.Export;
using VoltCAD.Rendering;

namespace VoltCAD.UI.ViewModels;

/// <summary>
/// Implantation d'armoire (F-12) : vues de face et de fond, placement des appareils, borniers, automates, rails, goulottes et accessoires,
/// cotes, contrôles géométriques et liste d'implantation. Les contrôles sont indicatifs (seuils saisis) : le bandeau
/// <see cref="LayoutReport.Disclaimer"/> accompagne le panneau, le journal et les exports.
/// </summary>
public sealed partial class MainViewModel
{
    private const string LayoutExportFilter = "Classeur Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|Document PDF (*.pdf)|*.pdf|Image PNG du plan (*.png)|*.png";
    private const int PlanWidthPx = 1680, PlanHeightPx = 1188;

    private Enclosure? _lastEnclosure;

    public LayoutService LayoutSvc { get; private set; } = null!;
    public LayoutCommands LayoutCmds { get; private set; } = null!;
    public LayoutPanelViewModel LayoutPanel { get; private set; } = null!;

    /// <summary>Texte du bandeau permanent des contrôles d'implantation.</summary>
    public string LayoutDisclaimer => LayoutReport.Disclaimer;

    /// <summary>Vrai tant que la fenêtre d'implantation est ouverte : ses listes sont alors recalculées à chaque changement utile.</summary>
    public bool LayoutPanelActive { get; set; }

    private void CreateLayoutServices()
    {
        LayoutSvc = new LayoutService(Doc, () => Catalog, () => ArticleCatalog);
        LayoutCmds = new LayoutCommands(Doc, LayoutSvc);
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
        Reg("layout.view.place", "Afficher l'armoire sur le folio (recréer ses vues)…", L, "F-12", null, PlaceViews, p => ViewsFolio() is { } vf && (p is NewViewArgs || (EnclosureFor(p) is { } ve && MissingFaces(vf.Id, ve).Count > 0)));
        Reg("layout.component.place", "Placer un appareil, un bornier ou un automate…", L, "F-12", null, PlaceComponent, _ => HasLayoutViews(), sep: true, isTool: true);
        Reg("layout.rail.add", "Ajouter un rail DIN…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Rail, "Rail DIN"), _ => HasLayoutViews(), isTool: true);
        Reg("layout.duct.add", "Ajouter une goulotte…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Duct, "Goulotte"), _ => HasLayoutViews(), isTool: true);
        Reg("layout.accessory.add", "Ajouter un accessoire…", L, "F-12", null, p => PlaceOwn(p, LayoutItemKind.Accessory, "Accessoire"), _ => HasLayoutViews(), isTool: true);
        Reg("layout.item.rotate", "Pivoter l'élément d'un quart de tour", L, "F-12", null, RotateItems, p => LayoutTargets(p).Any(i => Doc.Get(i) is LayoutItem), sep: true);
        Reg("layout.item.mount", "Poser sur un rail", L, "F-12", null, MountItems, p => p is MountArgs || LayoutTargets(p).Count >= 2);
        Reg("layout.item.delete", "Supprimer l'élément d'implantation", L, "F-12", null, DeleteLayoutItems, p => LayoutTargets(p).Count > 0);
        Reg("layout.dimension.add", "Ajouter une cote…", L, "F-12", null, AddDimension, p => p is NewDimensionArgs || ViewTarget() != null, sep: true);
        Reg("layout.grid.toggle", "Accrochage à la grille de face (5 mm)", L, "F-12", null, _ => ToggleLayoutGrid());
        Reg("layout.check", "Contrôler l'implantation (indicatif)", L, "F-12", null, CheckLayout, _ => LayoutSvc.Enclosures.Count > 0, sep: true);
        Reg("layout.export", "Exporter la liste d'implantation…", L, "F-12", null, ExportLayout, _ => LayoutSvc.Enclosures.Count > 0);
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
        return Doc.All<Enclosure>().Count() == 1 ? Doc.All<Enclosure>().Single().Id : null;
    }

    /// <summary>Armoire et face de la vue visée par une cote : élément ou vue sélectionnés, sinon première vue du folio actif.</summary>
    private (EntityId Enclosure, LayoutFace Face)? ViewTarget()
    {
        if (ActiveFolio == null) return null;
        foreach (var id in ActiveFolio.Selection.Ids)
            switch (Doc.Get(id))
            {
                case LayoutItem i: return (i.EnclosureId, i.Face);
                case LayoutView v: return (v.EnclosureId, v.Face);
                case LayoutDimension d: return (d.EnclosureId, d.Face);
            }
        return Doc.EntitiesOf(ActiveFolio.FolioId).OfType<LayoutView>().OrderBy(v => v.Id.Value).Select(v => ((EntityId, LayoutFace)?)(v.EnclosureId, v.Face)).FirstOrDefault();
    }

    // ---------- armoire ----------

    private void PlaceEnclosure(object? p) => Guard(() =>
    {
        Enclosure template;
        if (p is NewEnclosureArgs a) template = a.Template;
        else
        {
            var draft = EnclosureDraft.From(_lastEnclosure);
            if (!Form("Placer une armoire", draft.Fields, () => draft.Apply(new Enclosure { Id = EntityId.New(), Width = 0, Height = 0, Depth = 0, PlateWidth = 0, PlateHeight = 0 }), out template)) return;
        }
        var folio = ActiveFolio == null ? null : Doc.Get<Folio>(ActiveFolio.FolioId);
        bool createFolio = folio is not { Kind: FolioKind.Layout };
        if (createFolio && !Ui.AskYesNo("Le folio courant n'est pas un folio d'implantation. Créer un folio d'implantation pour cette armoire ?")) return;
        Enclosure placed;
        using (var tx = Doc.Begin("Placer une armoire"))
        {
            var folioId = createFolio ? LayoutCmds.AddLayoutFolio().Id : folio!.Id;
            (placed, _, _) = LayoutCmds.PlaceEnclosure(template, folioId);
            tx.Commit();
        }
        _lastEnclosure = placed;
        LayoutPanel.SelectedEnclosure = placed.Id;
        var v = LayoutCmds.Service.Context.Views.First(x => x.EnclosureId == placed.Id);
        Log($"Armoire {(placed.Location.Length > 0 ? "+" + placed.Location : "")} placée : vues de face et de fond à l'échelle 1:{v.ScaleDenominator}. {LayoutReport.Disclaimer}");
    });

    private Folio? ViewsFolio() => ActiveFolio == null ? null : Doc.Get<Folio>(ActiveFolio.FolioId) is { Kind: FolioKind.Layout } f ? f : null;

    private IReadOnlyList<LayoutFace> MissingFaces(EntityId folio, EntityId enclosure)
    {
        var shown = Doc.EntitiesOf(folio).OfType<LayoutView>().Where(v => v.EnclosureId == enclosure).Select(v => v.Face).ToHashSet();
        return new[] { LayoutFace.Front, LayoutFace.MountingPlate }.Where(f => !shown.Contains(f)).ToList();
    }

    /// <summary>Recrée les vues d'une armoire existante (faces sans vue sur le folio actif) ; aucun élément n'est modifié.</summary>
    private void PlaceViews(object? p) => Guard(() =>
    {
        var folio = ViewsFolio() ?? throw new InvalidOperationException("le folio courant n'est pas un folio d'implantation");
        var id = p is NewViewArgs a ? a.Enclosure : EnclosureFor(p) ?? throw new InvalidOperationException("sélectionnez une armoire");
        var enc = Doc.Get<Enclosure>(id) ?? throw new InvalidOperationException("armoire introuvable");
        var faces = (p as NewViewArgs)?.Faces ?? MissingFaces(folio.Id, id);
        if (faces.Count == 0) throw new InvalidOperationException("l'armoire est déjà affichée sur ce folio (face et fond)");
        var scale = (p as NewViewArgs)?.Scale ?? LayoutCommands.ChooseScale(folio, enc);
        var created = new List<LayoutView>();
        using (var tx = Doc.Begin("Ajouter les vues d'armoire"))
        {
            foreach (var face in faces)
            {
                Point2? origin = null;
                if (created.Count > 0)
                {
                    var prev = created[^1];
                    var w = prev.Face == LayoutFace.Front ? enc.Width : enc.PlateWidth;
                    origin = new Point2(prev.Origin.X + (w / prev.ScaleDenominator) + 20, prev.Origin.Y);
                }
                created.Add(LayoutCmds.AddView(id, face, folio.Id, origin, scale));
            }
            tx.Commit();
        }
        Log($"{created.Count} vue(s) d'armoire créée(s) à l'échelle 1:{created[0].ScaleDenominator}.");
    });

    private void EditEnclosure(object? p) => Guard(() =>
    {
        var id = EnclosureFor(p) ?? throw new InvalidOperationException("sélectionnez une armoire");
        var existing = Doc.Get<Enclosure>(id)!;
        Enclosure? updated = p is NewEnclosureArgs a ? a.Template with { Id = id } : null;
        if (updated == null)
        {
            var draft = EnclosureDraft.From(existing);
            if (!Form("Modifier l'armoire", draft.Fields, () => draft.Apply(existing), out updated)) return;
        }
        LayoutCmds.EditEnclosure(updated!);
        _lastEnclosure = updated;
        Log($"Armoire {(updated!.Location.Length > 0 ? "+" + updated.Location : "")} modifiée.");
    });

    private void DeleteEnclosure(object? p) => Guard(() =>
    {
        var id = EnclosureFor(p) ?? throw new InvalidOperationException("sélectionnez une armoire");
        var e = Doc.Get<Enclosure>(id)!;
        if (!Ui.AskYesNo($"Supprimer l'armoire « {(e.Location.Length > 0 ? "+" + e.Location : "sans localisation")} », ses éléments, ses vues et ses cotes ?", warning: true)) return;
        LayoutCmds.DeleteEnclosure(id);
        if (LayoutPanel.SelectedEnclosure == id) LayoutPanel.SelectedEnclosure = null;
        Log("Armoire supprimée.");
    });

    // ---------- outils de placement ----------

    private void StartLayoutTool(LayoutPlaceRequest request)
    {
        if (ActiveFolio == null || !HasLayoutViews()) throw new InvalidOperationException("le folio courant ne porte aucune vue d'armoire : placez d'abord une armoire");
        ActiveFolio.SetTool(new LayoutPlaceTool(ActiveFolio.Context, request));
        Log("Placement : cliquez dans une vue d'armoire (R pivote, Échap annule).");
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
            Log("Choisissez un objet dans la liste « À placer ».");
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
        if (ids.Count == 0) throw new InvalidOperationException("sélectionnez un élément d'implantation");
        using var tx = Doc.Begin("Pivoter");
        foreach (var id in ids) LayoutCmds.Rotate(id);
        tx.Commit();
    });

    private void MountItems(object? p) => Guard(() =>
    {
        if (p is MountArgs m) { LayoutCmds.Mount(m.Item, m.Rail); return; }
        var items = LayoutTargets(p).Select(i => Doc.Get<LayoutItem>(i)).Where(i => i != null).Select(i => i!).ToList();
        var rails = items.Where(i => i.Kind == LayoutItemKind.Rail).ToList();
        var devices = items.Where(i => !i.IsOwn).ToList();
        if (rails.Count != 1 || devices.Count == 0) throw new InvalidOperationException("sélectionnez un ou plusieurs appareils, bornier ou automates, puis un seul rail");
        using var tx = Doc.Begin("Poser sur un rail");
        foreach (var d in devices) LayoutCmds.Mount(d.Id, rails[0].Id);
        tx.Commit();
    });

    private void DeleteLayoutItems(object? p) => Guard(() =>
    {
        var n = LayoutCmds.DeleteItems(LayoutTargets(p));
        Log($"{n} élément(s) d'implantation supprimé(s).");
    });

    private void AddDimension(object? p) => Guard(() =>
    {
        if (p is NewDimensionArgs a) { LayoutCmds.AddDimension(a.Enclosure, a.Face, a.Start, a.End, a.Offset); return; }
        var (enclosure, face) = ViewTarget() ?? throw new InvalidOperationException("sélectionnez une vue d'armoire ou un élément");
        var draft = new DimensionDraft();
        if (!Form("Ajouter une cote", draft.Fields, draft.Apply, out var d)) return;
        LayoutCmds.AddDimension(enclosure, face, d.Start, d.End, d.Offset);
    });

    private void ToggleLayoutGrid()
    {
        LayoutCmds.FaceGridEnabled = !LayoutCmds.FaceGridEnabled;
        Log("Accrochage à la grille de face (5 mm) : " + (LayoutCmds.FaceGridEnabled ? "activé" : "désactivé") + ".");
    }

    // ---------- contrôle et export ----------

    private void CheckLayout(object? p) => Guard(() =>
    {
        var report = LayoutSvc.Report;
        Log(LayoutReport.Disclaimer);
        var table = LayoutSvc.Table;
        var names = table.Rows.ToDictionary(r => r.Item, r => $"{r.Kind} {r.Tag}".Trim());
        foreach (var i in report.Issues.Take(300))
        {
            var subject = names.TryGetValue(i.Subject, out var n) ? n
                : Doc.Get(i.Subject) is Enclosure e ? "+" + e.Location
                : LayoutSvc.Context.Placeables.FirstOrDefault(x => x.DeviceId == i.Subject)?.Tag ?? SubjectName(i.Subject);
            Log($"Implantation : {LayoutTable.Label(i)} — {subject}{(i.Detail.Length > 0 ? " (" + i.Detail + ")" : "")}");
        }
        if (report.Issues.Count > 300) Log($"Implantation : … et {report.Issues.Count - 300} autre(s) anomalie(s).");
        Log($"Implantation : {report.Issues.Count} anomalie(s) géométrique(s) sur des seuils saisis.");
        LayoutPanel.Refresh();
        ResultsTabRequested?.Invoke(4);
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
        var path = args?.Path ?? p as string ?? Ui.PickSaveFile(LayoutExportFilter, "Exporter la liste d'implantation", ".xlsx", "implantation");
        if (path == null) return;
        var enclosure = args?.Enclosure;
        var table = enclosure is { } e ? LayoutSvc.TableFor(e) : LayoutSvc.Table;
        var report = enclosure is { } e2 ? LayoutSvc.ReportFor(e2) : LayoutSvc.Report;
        var export = LayoutExport.From(table, report);
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) LayoutExport.WriteCsv(export, path);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) LayoutExport.WritePdf(export, PlanPng(), path);
        else if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            var png = PlanPng() ?? throw new InvalidOperationException("aucun folio d'implantation à exporter");
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(tmp, png); File.Move(tmp, path, overwrite: true); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        else LayoutExport.WriteExcel(export, path);
        Log($"Export : {path}. {LayoutReport.Disclaimer}");
    });
}
