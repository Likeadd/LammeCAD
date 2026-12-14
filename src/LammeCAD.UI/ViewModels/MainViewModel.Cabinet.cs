using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>layout.view.side</c> : armoire, vues demandées (gauche, droite, dessus), échelle facultative.</summary>
public sealed record SideViewsArgs(EntityId Enclosure, IReadOnlyList<LayoutProjection>? Projections = null, int? Scale = null);
/// <summary>Paramètre de <c>layout.view.drilling</c> : armoire et porte (nul = une vue par porte).</summary>
public sealed record DrillingViewArgs(EntityId Enclosure, int? Door = null, int? Scale = null);
/// <summary>Paramètre de <c>layout.plate.size</c> : plaque (≥ 2) et dimensions en mm.</summary>
public sealed record PlateSizeArgs(EntityId Enclosure, int Sheet, double Width, double Height);
/// <summary>Paramètre de <c>layout.door.size</c> : porte (1 à n) et dimensions en mm (celles de l'armoire = dimensions propres retirées).</summary>
public sealed record DoorSizeArgs(EntityId Enclosure, int Door, double Width, double Height);
/// <summary>Paramètre de <c>layout.door.position</c> : porte (1 à n) et position de son coin haut-gauche dans l'armoire en mm ((0 ; 0) = position propre retirée).</summary>
public sealed record DoorPositionArgs(EntityId Enclosure, int Door, double X, double Y);
/// <summary>Paramètre de <c>layout.sheet.link</c> : point de liaison d'une plaque/porte (nul = retiré) et longueur de passage facultative.</summary>
public sealed record SheetLinkArgs(EntityId Enclosure, LayoutFace Face, int Sheet, Point2? Point, double? Gap = null);
/// <summary>Paramètre de <c>layout.thermal.settings</c> : coefficient d'échange k (W/(m²·K), nul = réglage retiré) et mode de pose.</summary>
public sealed record ThermalSettingsArgs(EntityId Enclosure, double? K, EnclosureInstall Install, double? Ambient = null, double? MaxInside = null);
/// <summary>Paramètre de <c>layout.drilling.export</c> et <c>layout.thermal.export</c> : fichier (.xlsx, .csv ou .pdf) et armoire facultative.</summary>
public sealed record CabinetExportArgs(string Path, EntityId? Enclosure = null);

/// <summary>Paramètre de <c>layout.pebar.add</c> : armoire, nombre de points, pas (mm) et plaque.</summary>
public sealed record EarthBarArgs(EntityId Enclosure, int Points, double Pitch = LayoutAccessories.DefaultEarthPitch, int Plate = 1);
/// <summary>Paramètre de <c>layout.handle.add</c> : sectionneur posé sur une plaque, porte (nulle = celle devant son axe) et taille de la poignée (mm).</summary>
public sealed record HandleArgs(EntityId Item, int? Door = null, double Size = LayoutAccessories.DefaultHandleSize);

public sealed partial class MainViewModel
{
    private void RegisterCabinetCommands()
    {
        const string L = "Implantation";
        Reg("layout.plate.size", "Dimensions d'une plaque de montage…", L, "F-22", null, SetPlateSize, p => p is PlateSizeArgs || EnclosureFor(p) != null, sep: true);
        Reg("layout.door.size", "Dimensions d'une porte…", L, "F-22", null, SetDoorSize, p => p is DoorSizeArgs || EnclosureFor(p) != null);
        Reg("layout.door.position", "Position d'une porte dans l'armoire…", L, "F-22", null, SetDoorPosition, p => p is DoorPositionArgs || EnclosureFor(p) != null);
        Reg("layout.sheet.link", "Point de liaison plaque/porte (charnière, passe-câbles)…", L, "F-22", null, SetSheetLink, p => p is SheetLinkArgs || EnclosureFor(p) != null);
        Reg("layout.view.side", "Poser les vues de côté (gauche, droite, dessus)", L, "F-22", null, PlaceSideViews, p => p is SideViewsArgs || (ViewsFolio() != null && EnclosureFor(p) != null));
        Reg("layout.view.drilling", "Poser le plan de perçage de la porte", L, "F-22", null, PlaceDrillingViews, p => p is DrillingViewArgs || (ViewsFolio() != null && EnclosureFor(p) != null));
        Reg("layout.drilling.export", "Exporter le perçage de porte (Excel, CSV, PDF)…", L, "F-22", null, ExportDrilling, _ => LayoutSvc.Enclosures.Count > 0);
        Reg("layout.thermal.settings", "Réglages thermiques de l'armoire (k, pose)…", L, "F-22", null, SetThermalSettings, p => p is ThermalSettingsArgs || EnclosureFor(p) != null);
        Reg("layout.thermal", "Estimation thermique de l'armoire (simplifiée)", L, "F-22", null, ShowThermal, _ => LayoutSvc.Enclosures.Count > 0);
        Reg("layout.thermal.export", "Exporter l'estimation thermique (Excel, CSV, PDF)…", L, "F-22", null, ExportThermal, _ => LayoutSvc.Enclosures.Count > 0);
        Reg("layout.pebar.add", "Ajouter une barrette de terre (PE)…", L, "F-22", null, AddEarthBar, p => p is EarthBarArgs || EnclosureFor(p) != null, sep: true);
        Reg("layout.handle.add", "Poignée du sectionneur en porte", L, "F-22", null, AddHandle, p => p is HandleArgs || SelectedPlateDevice() != null);
        Reg("layout.handle.align", "Aligner les poignées sur leurs sectionneurs", L, "F-22", null, AlignHandles,
            _ => Doc.All<LayoutItem>().Any(LayoutAccessories.IsHandle));
        Reg("layout.routes.toggle", "Afficher le routage des fils", L, "F-22", null, _ => ToggleRoutes(), _ => LayoutSvc.Enclosures.Count > 0, sep: true);
        Reg("layout.routes.report", "Routage des fils dans les goulottes (tableau)", L, "F-22", null, _ => Guard(ReportRoutes), _ => LayoutSvc.Enclosures.Count > 0);
    }

    // ---------- routage des fils dans les goulottes ----------

    private void ToggleRoutes()
    {
        LayoutSvc.ShowRoutes = !LayoutSvc.ShowRoutes;
        ActiveFolio?.Context.Invalidate();
        if (LayoutSvc.ShowRoutes && LayoutSvc.Routes is { } r) LogRouteSummary(r);
    }

    private void LogRouteSummary(WireRouteReport r) =>
        Log(Text.Format("route.summary", r.Routes.Count(x => x.Status == WireRouteStatus.Routed), r.Routes.Count(x => x.Status == WireRouteStatus.Disconnected),
            r.Routes.Count(x => x.Status == WireRouteStatus.NoDuct), r.Skipped));

    private void ReportRoutes()
    {
        var r = LayoutSvc.Routes ?? throw new InvalidOperationException(Text.Get("route.none"));
        var names = Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Duct)
            .ToDictionary(i => i.Id, i => i.Label.Trim().Length > 0 ? i.Label.Trim() : Text.Get("route.duct"));
        Log(Text.Get("x.disclaimer.calc") + " " + Text.Get("x.disclaimer.indicative"));
        foreach (var w in r.Routes.OrderBy(w => w.WireNumber, StringComparer.OrdinalIgnoreCase).ThenBy(w => w.From, StringComparer.Ordinal))
        {
            string via = w.Status switch
            {
                WireRouteStatus.Routed => string.Join(" → ", w.Ducts.Select(d => names.GetValueOrDefault(d, "?"))) + (w.Manual ? " " + Text.Get("route.manual") : ""),
                WireRouteStatus.Disconnected => Text.Get("route.disconnected"),
                _ => Text.Get("route.direct"),
            };
            Log($"  {w.From} → {w.To}{(w.WireNumber.Length > 0 ? $" ({w.WireNumber})" : "")} : "
                + Text.Format("route.row", Math.Round(w.Length, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture), via));
        }
        foreach (var (duct, n) in r.LoadByDuct().OrderByDescending(x => x.Value))
            Log(Text.Format("route.load", names.GetValueOrDefault(duct, "?"), n));
        LogRouteSummary(r);
        ResultsTabRequested?.Invoke(JournalTab);
    }

    // ---------- barrette PE, poignée de sectionneur ----------

    /// <summary>Appareil unique sélectionné, posé sur une plaque de montage (nul sinon).</summary>
    private EntityId? SelectedPlateDevice() =>
        LayoutTargets(null).Select(i => Doc.Get<LayoutItem>(i)).Where(i => i is { IsOwn: false, Face: LayoutFace.MountingPlate }).ToList() is { Count: 1 } one ? one[0]!.Id : null;

    private void AddEarthBar(object? p) => Guard(() =>
    {
        var args = p as EarthBarArgs;
        if (args == null)
        {
            var enc = EnclosureOrThrow(p);
            string points = LayoutCmds.SuggestEarthPoints(enc.Id).ToString(CultureInfo.CurrentCulture), pitch = LayoutAccessories.DefaultEarthPitch.ToString(CultureInfo.CurrentCulture), plate = "1";
            var fields = new List<FormField>
            {
                new(Text.Get("cab.pebar.points"), () => points, v => points = v),
                new(Text.Get("cab.pebar.pitch"), () => pitch, v => pitch = v),
                new(Text.Get("cab.pebar.plate"), () => plate, v => plate = v, Enumerable.Range(1, enc.Plates).Select(i => i.ToString(CultureInfo.CurrentCulture)).ToList()),
            };
            if (!Ui.EditForm(Text.Get("cmd.layout.pebar.add"), fields, () =>
                    int.TryParse(points, out _) && double.TryParse(pitch, NumberStyles.Float, CultureInfo.CurrentCulture, out _) && int.TryParse(plate, out _) ? null : Text.Get("cab.pebar.invalid")))
                return;
            args = new EarthBarArgs(enc.Id, int.Parse(points, CultureInfo.CurrentCulture), double.Parse(pitch, CultureInfo.CurrentCulture), int.Parse(plate, CultureInfo.CurrentCulture));
        }
        var bar = LayoutCmds.AddEarthBar(args.Enclosure, args.Points, args.Pitch, args.Plate);
        Log(Text.Format("cab.pebar.done", args.Points, bar.Size!.Width.ToString("0", CultureInfo.CurrentCulture)));
    });

    private void AddHandle(object? p) => Guard(() =>
    {
        var args = p as HandleArgs ?? new HandleArgs(SelectedPlateDevice() ?? throw new InvalidOperationException(Text.Get("cab.handle.select")));
        var h = LayoutCmds.AddHandle(args.Item, args.Door, args.Size);
        Log(Text.Format("cab.handle.done", h.Label, h.Sheet));
    });

    private void AlignHandles(object? p) => Guard(() => Log(Text.Format("cab.handle.aligned", LayoutCmds.AlignHandles(p is EntityId e ? EnclosureFor(e) : null))));

    private static string CabinetFilter => Text.Get("lp26.filter.table");

    private Enclosure EnclosureOrThrow(object? p, EntityId? given = null) =>
        Doc.Get<Enclosure>(given ?? EnclosureFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-layout.020"))) ?? throw new InvalidOperationException(Text.Get("mvm-layout.026"));

    private string EnclosureName(Enclosure e) => e.Location.Length > 0 ? "+" + e.Location : Text.Get("layoutvms.002");

    private IReadOnlyDictionary<EntityId, string> EnclosureNames() => Doc.All<Enclosure>().ToDictionary(e => e.Id, EnclosureName);

    // ---------- plaques de dimensions différentes, points de liaison ----------

    private sealed class PlateSizeDraft
    {
        public string Sheet = "2", Width = "", Height = "";

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("lp24.f.sheet"), () => Sheet, v => Sheet = v),
            new FormField(Text.Get("lp26.f.width"), () => Width, v => Width = v),
            new FormField(Text.Get("lp26.f.height"), () => Height, v => Height = v),
        };

        public (int Sheet, double Width, double Height) Apply()
        {
            var n = FormParse.Number(Text.Get("lp24.f.sheet"), Sheet);
            if (n != Math.Floor(n) || n < 2 || n > Enclosure.MaxSheets) throw new ArgumentException(Text.Get("lp26.plate.sheet.invalid"));
            var w = FormParse.Number(Text.Get("lp26.f.width"), Width);
            var h = FormParse.Number(Text.Get("lp26.f.height"), Height);
            if (!(w > 0 && h > 0)) throw new ArgumentException(Text.Get("lp.z.positive"));
            return ((int)n, w, h);
        }
    }

    private void SetPlateSize(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as PlateSizeArgs)?.Enclosure);
        if (p is PlateSizeArgs a) { LayoutCmds.SetPlateSize(enc.Id, a.Sheet, a.Width, a.Height); return; }
        if (enc.Plates < 2) throw new InvalidOperationException(Text.Get("lp26.plate.single"));
        var draft = new PlateSizeDraft { Width = FormParse.Num(enc.PlateWidth), Height = FormParse.Num(enc.PlateHeight) };
        if (!Form(Text.Get("lp26.plate.title"), draft.Fields, draft.Apply, out var r)) return;
        LayoutCmds.SetPlateSize(enc.Id, r.Sheet, r.Width, r.Height);
        Log(Text.Format("lp26.plate.done", EnclosureName(enc), r.Sheet, FormParse.Num(r.Width), FormParse.Num(r.Height)));
        Log(Text.Get("x.disclaimer.layout"));
    });

    private sealed class DoorSizeDraft
    {
        public string Door = "1", Width = "", Height = "";
        public int Doors = 1;

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("cab.f.door"), () => Door, v => Door = v),
            new FormField(Text.Get("cab.f.width"), () => Width, v => Width = v),
            new FormField(Text.Get("cab.f.height"), () => Height, v => Height = v),
        };

        public (int Door, double Width, double Height) Apply()
        {
            var n = FormParse.Number(Text.Get("cab.f.door"), Door);
            if (n != Math.Floor(n) || n < 1 || n > Doors) throw new ArgumentException(Text.Format("cab.door.invalid", Doors));
            var w = FormParse.Number(Text.Get("cab.f.width"), Width);
            var h = FormParse.Number(Text.Get("cab.f.height"), Height);
            if (!(w > 0 && h > 0)) throw new ArgumentException(Text.Get("lp.z.positive"));
            return ((int)n, w, h);
        }
    }

    private void SetDoorSize(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as DoorSizeArgs)?.Enclosure);
        if (p is DoorSizeArgs a) { LayoutCmds.SetDoorSize(enc.Id, a.Door, a.Width, a.Height); return; }
        var (w0, h0) = enc.DoorSize(1);
        var draft = new DoorSizeDraft { Doors = enc.Doors, Width = FormParse.Num(w0), Height = FormParse.Num(h0) };
        if (!Form(Text.Get("cab.door.title"), draft.Fields, draft.Apply, out var r)) return;
        var updated = LayoutCmds.SetDoorSize(enc.Id, r.Door, r.Width, r.Height);
        Log(updated.HasOwnDoorSize(r.Door)
            ? Text.Format("cab.door.done", EnclosureName(enc), r.Door, FormParse.Num(r.Width), FormParse.Num(r.Height))
            : Text.Format("cab.door.reset", EnclosureName(enc), r.Door));
        LogDoorOverlaps(enc, updated);
        Log(Text.Get("x.disclaimer.layout"));
    });

    private sealed class DoorPositionDraft
    {
        public string Door = "1", X = "0", Y = "0";
        public int Doors = 1;

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("cab.f.door"), () => Door, v => Door = v),
            new FormField(Text.Get("cab.f.x"), () => X, v => X = v),
            new FormField(Text.Get("cab.f.y"), () => Y, v => Y = v),
        };

        public (int Door, double X, double Y) Apply()
        {
            var n = FormParse.Number(Text.Get("cab.f.door"), Door);
            if (n != Math.Floor(n) || n < 1 || n > Doors) throw new ArgumentException(Text.Format("cab.door.invalid", Doors));
            var x = FormParse.Number(Text.Get("cab.f.x"), X);
            var y = FormParse.Number(Text.Get("cab.f.y"), Y);
            if (!(x >= 0 && y >= 0)) throw new ArgumentException(Text.Get("cab.doorpos.negative"));
            return ((int)n, x, y);
        }
    }

    /// <summary>Journalise les chevauchements de portes qui subsistent (fichier antérieur) : signalés par le contrôle d'implantation, jamais bloquants.</summary>
    private void LogDoorOverlaps(Enclosure enc, Enclosure updated)
    {
        foreach (var (a, b, _, _) in updated.DoorOverlaps()) Log(Text.Format("cab.door.overlap", EnclosureName(enc), a, b));
    }

    private void SetDoorPosition(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as DoorPositionArgs)?.Enclosure);
        if (p is DoorPositionArgs a) { LayoutCmds.SetDoorPosition(enc.Id, a.Door, a.X, a.Y); return; }
        var at = enc.DoorPosition(1);
        var draft = new DoorPositionDraft { Doors = enc.Doors, X = FormParse.Num(at.X), Y = FormParse.Num(at.Y) };
        if (!Form(Text.Get("cab.doorpos.title"), draft.Fields, draft.Apply, out var r)) return;
        var updated = LayoutCmds.SetDoorPosition(enc.Id, r.Door, r.X, r.Y);
        Log(updated.HasOwnDoorPosition(r.Door)
            ? Text.Format("cab.doorpos.done", EnclosureName(enc), r.Door, FormParse.Num(r.X), FormParse.Num(r.Y))
            : Text.Format("cab.doorpos.reset", EnclosureName(enc), r.Door));
        LogDoorOverlaps(enc, updated);
        Log(Text.Get("x.disclaimer.layout"));
    });

    private sealed class LinkDraft
    {
        public string Target = "", Sheet = "1", X = "", Y = "", Gap = "";

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("lp24.f.target"), () => Target, v => Target = v, ArrangeDraft.TargetChoices),
            new FormField(Text.Get("lp24.f.sheet"), () => Sheet, v => Sheet = v),
            new FormField(Text.Get("lp26.f.linkx"), () => X, v => X = v),
            new FormField(Text.Get("lp26.f.linky"), () => Y, v => Y = v),
            new FormField(Text.Get("lp26.f.gap"), () => Gap, v => Gap = v),
        };

        public (LayoutFace Face, int Sheet, Point2? Point, double? Gap) Apply()
        {
            var n = FormParse.Number(Text.Get("lp24.f.sheet"), Sheet);
            if (n != Math.Floor(n) || n < 1 || n > Enclosure.MaxSheets) throw new ArgumentException(Text.Format("lp24.count.invalid", Text.Get("lp24.f.sheet"), Enclosure.MaxSheets));
            var face = string.Equals(Target.Trim(), ArrangeDraft.TargetChoices[1], StringComparison.OrdinalIgnoreCase) ? LayoutFace.Front : LayoutFace.MountingPlate;
            Point2? point = X.Trim().Length == 0 && Y.Trim().Length == 0 ? null : new Point2(FormParse.Number(Text.Get("lp26.f.linkx"), X), FormParse.Number(Text.Get("lp26.f.linky"), Y));
            double? gap = Gap.Trim().Length == 0 ? null : FormParse.Number(Text.Get("lp26.f.gap"), Gap);
            return (face, (int)n, point, gap);
        }
    }

    private void SetSheetLink(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as SheetLinkArgs)?.Enclosure);
        if (p is SheetLinkArgs a) { LayoutCmds.SetSheetLink(enc.Id, a.Face, a.Sheet, a.Point, a.Gap); return; }
        var draft = new LinkDraft { Target = ArrangeDraft.TargetChoices[0], Gap = FormParse.Num(SheetLinks.Gap(enc)) };
        if (!Form(Text.Get("lp26.link.title"), draft.Fields, draft.Apply, out var r)) return;
        LayoutCmds.SetSheetLink(enc.Id, r.Face, r.Sheet, r.Point, r.Gap);
        Log(Text.Format(r.Point == null ? "lp26.link.removed" : "lp26.link.done", EnclosureName(enc), Text.Get(r.Face == LayoutFace.Front ? "lp25.door" : "lp25.plate"), r.Sheet));
        Log(Text.Get("lp26.link.disclaimer"));
    });

    // ---------- vues de côté, plan de perçage ----------

    private void PlaceSideViews(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as SideViewsArgs)?.Enclosure);
        var folio = ViewsFolio() ?? throw new InvalidOperationException(Text.Get("mvm-layout.027"));
        var args = p as SideViewsArgs;
        var projections = args?.Projections ?? new[] { LayoutProjection.Left, LayoutProjection.Right, LayoutProjection.Top };
        var created = LayoutCmds.PlaceProjectionViews(enc.Id, projections, folio.Id, 1, args?.Scale);
        Log(Text.Format("lp26.side.done", created.Count, created[0].ScaleDenominator));
        Log(Text.Get("lp26.side.unknown"));
    });

    private void PlaceDrillingViews(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as DrillingViewArgs)?.Enclosure);
        var folio = ViewsFolio() ?? throw new InvalidOperationException(Text.Get("mvm-layout.027"));
        var args = p as DrillingViewArgs;
        var doors = args?.Door is { } d ? new[] { d } : Enumerable.Range(1, enc.Doors).ToArray();
        int count = 0, scale = 0;
        using (var tx = Doc.Begin(Text.Get("cmd.layout.view.drilling")))
        {
            foreach (var door in doors)
            {
                var v = LayoutCmds.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Drilling }, folio.Id, door, args?.Scale);
                count += v.Count; scale = v[0].ScaleDenominator;
            }
            tx.Commit();
        }
        var report = DoorDrilling.Compute(LayoutSvc.OutputContext, enc.Id);
        Log(Text.Format("lp26.drill.done", count, scale, report.Rows.Count, report.Unknown));
        if (report.Outside > 0) Log(Text.Format("cab.drill.outside", report.Outside));
        Log(Text.Get("x.disclaimer.layout"));
    });

    // ---------- exports ----------

    private string? PickCabinetFile(object? p, string titleKey, string fileName) =>
        (p as CabinetExportArgs)?.Path ?? p as string ?? Ui.PickSaveFile(CabinetFilter, Text.Get(titleKey), ".xlsx", fileName);

    private static void WriteCabinetTable(LammeCAD.Infrastructure.Reports.ExportTable table, byte[]? plan, string path)
    {
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) LayoutExport.WriteCsv(table, path);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) LayoutExport.WritePdf(table, plan, path);
        else LayoutExport.WriteExcel(table, path);
    }

    private void ExportDrilling(object? p) => Guard(() =>
    {
        var path = PickCabinetFile(p, "lp26.drill.export.title", "percage");
        if (path == null) return;
        var enclosure = (p as CabinetExportArgs)?.Enclosure;
        var report = DoorDrilling.Compute(LayoutSvc.OutputContext, enclosure);
        var table = CabinetExport.Drilling(report, EnclosureNames());
        WriteCabinetTable(table, path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? DrillingPlanPng() : null, path);
        Log(Text.Format("lp26.drill.exported", path, report.Rows.Count, report.Unknown));
        if (report.Outside > 0) Log(Text.Format("cab.drill.outside", report.Outside));
    });

    /// <summary>PNG du premier folio d'implantation portant un plan de perçage (page 1 du PDF) ; nul s'il n'y en a pas.</summary>
    private byte[]? DrillingPlanPng()
    {
        var folio = Doc.Folios.Where(f => f.Kind == FolioKind.Layout && Doc.EntitiesOf(f.Id).OfType<LayoutView>().Any(v => v.Projection == LayoutProjection.Drilling))
            .Select(f => (EntityId?)f.Id).FirstOrDefault();
        return folio is { } id ? new SceneRenderer(Doc, Index).RenderPng(id, PlanWidthPx, PlanHeightPx, null, new RenderOptions { Theme = Theme.Light, ShowGrid = false, Layout = LayoutSvc }) : null;
    }

    private void ExportThermal(object? p) => Guard(() =>
    {
        var path = PickCabinetFile(p, "lp26.thermal.export.title", "thermique");
        if (path == null) return;
        var report = ThermalEstimate.Compute(LayoutSvc.OutputContext, (p as CabinetExportArgs)?.Enclosure);
        WriteCabinetTable(CabinetExport.Thermal(report, EnclosureNames()), null, path);
        Log(Text.Format("lp26.thermal.exported", path, Text.Get("lp26.thermal.disclaimer")));
    });

    // ---------- estimation thermique ----------

    private static string[] InstallChoices => new[] { Text.Get("lp26.install.free"), Text.Get("lp26.install.wall") };

    private sealed class ThermalDraft
    {
        public string K = "", Install = "", Ambient = "", Max = "";

        public IReadOnlyList<FormField> Fields => new[]
        {
            new FormField(Text.Get("lp26.f.k"), () => K, v => K = v),
            new FormField(Text.Get("lp26.f.install"), () => Install, v => Install = v, InstallChoices),
            new FormField(Text.Get("thermal.f.ambient"), () => Ambient, v => Ambient = v),
            new FormField(Text.Get("thermal.f.max"), () => Max, v => Max = v),
        };

        private static double? Temperature(string label, string text)
        {
            var t = FormParse.OptionalNumber(label, text);
            if (t is { } v && !(v >= ThermalEstimate.MinTemperature && v <= ThermalEstimate.MaxTemperature))
                throw new ArgumentException(Text.Format("thermal.t.invalid", label, ThermalEstimate.MinTemperature, ThermalEstimate.MaxTemperature));
            return t;
        }

        public (double? K, EnclosureInstall Install, double? Ambient, double? Max) Apply()
        {
            var install = string.Equals(Install.Trim(), InstallChoices[1], StringComparison.OrdinalIgnoreCase) ? EnclosureInstall.WallMounted : EnclosureInstall.FreeStanding;
            double? ambient = Temperature(Text.Get("thermal.f.ambient"), Ambient), max = Temperature(Text.Get("thermal.f.max"), Max);
            if (K.Trim().Length == 0) return (null, install, ambient, max);
            var k = FormParse.Number(Text.Get("lp26.f.k"), K);
            if (!(k > 0 && k <= ThermalEstimate.MaxK)) throw new ArgumentException(Text.Format("lp26.thermal.k.invalid", ThermalEstimate.MaxK));
            return (k, install, ambient, max);
        }
    }

    private void SetThermalSettings(object? p) => Guard(() =>
    {
        var enc = EnclosureOrThrow(p, (p as ThermalSettingsArgs)?.Enclosure);
        if (p is ThermalSettingsArgs a) { LayoutCmds.SetThermalSettings(enc.Id, a.K, a.Install, a.Ambient, a.MaxInside); return; }
        var draft = new ThermalDraft
        {
            K = ThermalEstimate.KOf(enc) is { } k ? FormParse.Num(k) : "",
            Install = InstallChoices[ThermalEstimate.InstallOf(enc) == EnclosureInstall.WallMounted ? 1 : 0],
            Ambient = ThermalEstimate.TemperatureOf(enc, ThermalEstimate.AmbientKey) is { } ta ? FormParse.Num(ta) : "",
            Max = ThermalEstimate.TemperatureOf(enc, ThermalEstimate.MaxInsideKey) is { } tm ? FormParse.Num(tm) : "",
        };
        if (!Form(Text.Get("lp26.thermal.settings.title"), draft.Fields, draft.Apply, out var r)) return;
        LayoutCmds.SetThermalSettings(enc.Id, r.K, r.Install, r.Ambient, r.Max);
        Log(Text.Get(r.K == null ? "lp26.thermal.settings.removed" : "lp26.thermal.settings.done"));
    });

    private void ShowThermal(object? p) => Guard(() =>
    {
        var enclosure = p is CabinetExportArgs c ? c.Enclosure : EnclosureFor(p);
        var report = ThermalEstimate.Compute(LayoutSvc.OutputContext, enclosure);
        if (report.Summaries.Count == 0) throw new InvalidOperationException(Text.Get("mvm-layout.020"));
        Log(Text.Get("lp26.thermal.disclaimer"));
        foreach (var s in report.Summaries)
        {
            var name = s.Location.Length > 0 ? "+" + s.Location : Text.Get("layoutvms.002");
            Log(Text.Format(s.LowerBound ? "lp26.thermal.power.lower" : "lp26.thermal.power", name, FormParse.Num(s.Power), s.Devices, s.Unknown));
            Log(s.Rise is { } dt
                ? Text.Format("lp26.thermal.rise", FormParse.Num(Math.Round(dt, 1)), FormParse.Num(Math.Round(s.Area ?? 0, 2)), FormParse.Num(s.K ?? 0), s.LowerBound ? Text.Get("lp26.thermal.minimum") : "")
                : Text.Get("lp26.thermal.norise"));
            if (s.Cooling is { } cool)
                Log(!cool.Needed ? Text.Format("thermal.cooling.none", FormParse.Num(s.MaxInside ?? 0))
                    : cool.Airflow is { } v ? Text.Format("thermal.cooling.fan", FormParse.Num(Math.Ceiling(v)), FormParse.Num(Math.Ceiling(cool.Power)), FormParse.Num(s.MaxInside ?? 0))
                    : Text.Format("thermal.cooling.ac", FormParse.Num(Math.Ceiling(cool.Power)), FormParse.Num(s.MaxInside ?? 0)));
            else if (s.Rise != null) Log(Text.Get("thermal.cooling.unset"));
            foreach (var r in report.Rows.Where(r => r.Enclosure == s.Enclosure && !r.Complete).Take(30)) Log(Text.Format("lp26.thermal.missing", r.Tag.Length > 0 ? r.Tag : Text.Get("lp.notag"), r.Detail));
        }
        Log(Text.Get("lp26.thermal.source"));
    });
}
