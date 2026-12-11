using System.Globalization;
using LammeCAD.Application;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Plc;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>plc.module.add</c> : automate (nul = sélection), clé du modèle de carte, rack, emplacement (nul = suivant libre).</summary>
public sealed record PlcModuleAddArgs(EntityId? Plc, string TemplateKey, int Rack = 0, int? Slot = null);

/// <summary>Paramètre de <c>plc.module.move</c>.</summary>
public sealed record PlcModuleMoveArgs(EntityId Module, int Rack, int Slot);

/// <summary>Paramètre de <c>plc.io.assign</c> : <c>Force</c> accepte un rôle ou un sens incompatible (l'écart reste signalé).</summary>
public sealed record PlcAssignArgs(EntityId Point, EntityId Symbol, string? Pin = null, bool Force = false);

/// <summary>Paramètre de <c>plc.io.edit</c> : adresse nulle ou vide = verrou levé.</summary>
public sealed record PlcPointEditArgs(EntityId Point, string Signal, string Comment, string? Address);

/// <summary>Automates, lot L3-d (spec P13 § 6) : cartes (ajout, déplacement, retrait), voies (affectation, édition), listes, rapport d'adresses, contrôle.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Dernière table d'E/S (<c>plc.io.list.report</c>) ; jamais stockée dans le projet.</summary>
    public IoTable? LastIoTable { get; private set; }

    /// <summary>Dernier rapport d'adresses (<c>plc.address.report</c>) ; jamais stocké dans le projet.</summary>
    public PlcAddressMap? LastAddressMap { get; private set; }

    private void RegisterPlcCommands()
    {
        const string A = "Automates", M = "F-07";
        Reg("plc.module.add", "Ajouter un module d'automate…", A, M, null, p => RunTagging(() => AddPlcModule(p)), _ => PlcSvc.Plcs.Any(), sep: true);
        Reg("plc.module.move", "Déplacer la carte…", A, M, null, p => RunTagging(() => MovePlcModule(p)), p => PlcModuleFor(p) != null);
        Reg("plc.module.remove", "Retirer la carte", A, M, null, p => RunTagging(() => RemovePlcModule(p)), p => PlcModuleFor(p) != null);
        Reg("plc.io.assign", "Affecter une entrée/sortie…", A, M, null, p => RunTagging(() => AssignPlcPoint(p)), _ => PlcSvc.Plcs.Any(), sep: true);
        Reg("plc.io.edit", "Modifier la voie…", A, M, null, p => RunTagging(() => EditPlcPoint(p)), p => PlcPointFor(p) != null);
        Reg("plc.io.list.report", "Liste des entrées/sorties", A, M, null, p => RunExchange(() => IoListReport(p as string)), _ => PlcSvc.Plcs.Any(), sep: true);
        Reg("plc.address.report", "Rapport d'adresses", A, M, null, p => RunExchange(() => AddressReport(p as string)), _ => PlcSvc.Plcs.Any());
        Reg("plc.io.check", "Vérifier les entrées/sorties", A, M, null, _ => RunTagging(CheckPlcIo), _ => PlcSvc.Plcs.Any());
        Reg("plc.configure", "Configurateur d'automate (cartes, mnémoniques, folios)…", A, M, null, p => RunTagging(() => ConfigurePlc(p, false)), sep: true);
        Reg("plc.configure.new", "Nouvel automate (configurateur)…", A, M, null, p => RunTagging(() => ConfigurePlc(p, true)));
        Reg("plc.folios.cards", "Mettre à jour les folios de cartes automate", A, M, null, _ => RunTagging(UpdateCardFolios), _ => PlcSvc.Plcs.Any());
    }

    // ---------- configurateur ----------

    /// <summary>Configurateur pour l'automate sélectionné (ou le seul), sinon un nouvel automate ; un <see cref="PlcConfigurator"/> en paramètre est appliqué tel quel (scripts, tests).</summary>
    public PlcConfigurator NewPlcConfigurator(EntityId? plc = null) => new(Doc, Catalog, () => ArticleCatalog, PlcSvc.Library, plc);

    private void ConfigurePlc(object? p, bool forceNew)
    {
        var cfg = p as PlcConfigurator;
        if (cfg == null)
        {
            cfg = NewPlcConfigurator(forceNew ? null : PlcFor(p));
            if (!Ui.EditPlcConfiguration(cfg)) return;
        }
        var before = Doc.Folios.Select(f => f.Id).ToHashSet();
        int steps = Doc.UndoHistory.Count;
        var plc = cfg.Apply();
        int cards = Doc.All<IoModule>().Count(m => m.PlcId == plc.Id);
        int named = Doc.All<IoPoint>().Count(x => x.Signal.Trim().Length > 0 && Doc.Get<IoModule>(x.ModuleId)?.PlcId == plc.Id);
        var (created, updated) = FolioCounts(before, steps);
        Log(Text.Format("plccfg.done", plc.Tag, cards, named, created, updated));
        RefreshIoListFolios(plc.Id);
        SelectLogical(plc.Id);
    }

    private void UpdateCardFolios()
    {
        int n = PlcSvc.GenerateCardFolios();
        Log(n > 0 ? Text.Format("plccfg.folios.updated", n) : Text.Get("plccfg.folios.uptodate"));
        foreach (var plc in PlcSvc.Plcs.ToList()) RefreshIoListFolios(plc.Id);
    }

    /// <summary>Folios créés et folios existants modifiés par la dernière étape (aucun si rien n'a été écrit).</summary>
    private (int Created, int Updated) FolioCounts(HashSet<EntityId> before, int steps)
    {
        if (Doc.UndoHistory.Count == steps) return (0, 0);
        var changes = Doc.UndoHistory[^1].Changes;
        int created = Doc.Folios.Count(f => !before.Contains(f.Id));
        var touched = changes.Select(c => c.Id).Where(before.Contains)
            .Concat(changes.Select(c => (c.After ?? c.Before) as FolioEntity).OfType<FolioEntity>().Select(e => e.FolioId).Where(before.Contains))
            .ToHashSet();
        return (created, touched.Count(id => Doc.Get<Folio>(id) != null));
    }

    /// <summary>Folios « liste d'E/S » déjà générés pour l'automate : remis à jour (repère, mnémoniques) ; jamais créés ici.</summary>
    private void RefreshIoListFolios(EntityId plc)
    {
        if (!PlcSvc.HasIoListFolios(plc)) return;
        int n = PlcSvc.GenerateFolios(plc);
        if (n > 0) Log(Text.Format("plccfg.iolist.updated", Doc.Get<PlcDevice>(plc)?.Tag ?? "?"));
    }

    private EntityId? PlcModuleFor(object? p) => p is EntityId id && Doc.Get<IoModule>(id) != null ? id
        : p is PlcModuleMoveArgs a && Doc.Get<IoModule>(a.Module) != null ? a.Module
        : SelectedLogical is { } s ? Doc.Get(s) switch { IoModule m => m.Id, IoPoint pt => pt.ModuleId, _ => (EntityId?)null } : null;

    private EntityId? PlcPointFor(object? p) => p is EntityId id && Doc.Get<IoPoint>(id) != null ? id
        : p is PlcPointEditArgs a && Doc.Get<IoPoint>(a.Point) != null ? a.Point
        : SelectedLogical is { } s && Doc.Get<IoPoint>(s) != null ? s : null;

    private string PointName(IoPoint p) => string.Create(CultureInfo.InvariantCulture, $"{p.Type}{p.Channel}");

    private static bool IsAddressNumber(string s, out int v) => int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v);

    // ---------- cartes ----------

    private void AddPlcModule(object? p)
    {
        var args = p as PlcModuleAddArgs;
        var plcId = args?.Plc ?? PlcFor(null) ?? throw new InvalidOperationException(Text.Get("p13.l3d.plc.none"));
        var plc = Doc.Get<PlcDevice>(plcId) ?? throw new InvalidOperationException(Text.Get("p13.l3d.plc.none"));
        if (args == null)
        {
            var family = PlcTemplates.FindFamily(plc.Family) ?? PlcTemplates.Files.FirstOrDefault() ?? throw new InvalidOperationException(Text.Get("mvm-electrical.011"));
            var key = p as string ?? Ui.PromptText(Text.Get("p13.l3d.module.add.title"),
                Text.Format("p13.l3d.module.add.prompt", string.Join(", ", family.Modules.Select(m => m.Key))), family.Modules.FirstOrDefault()?.Key ?? "");
            if (string.IsNullOrWhiteSpace(key)) return;
            args = new PlcModuleAddArgs(plcId, key.Trim());
        }
        var template = PlcTemplates.Find(plc.Family, args.TemplateKey) ?? throw new InvalidOperationException(Text.Format("p13.l3d.module.add.unknown", args.TemplateKey));
        if (args.Rack is < 0 or > PlcEditPlans.MaxPosition || args.Slot is < 0 or > PlcEditPlans.MaxPosition)
            throw new InvalidOperationException(Text.Get("p13.l3d.module.move.invalid"));
        int slot = args.Slot ?? Doc.All<IoModule>().Where(m => m.PlcId == plcId && m.Rack == args.Rack).Select(m => m.Slot + 1).DefaultIfEmpty(1).Max();
        if (slot > PlcEditPlans.MaxPosition) throw new InvalidOperationException(Text.Get("p13.l3d.module.move.invalid"));
        if (Doc.All<IoModule>().Any(m => m.PlcId == plcId && m.Rack == args.Rack && m.Slot == slot))
            throw new InvalidOperationException(Text.Format("p13.l3d.module.slot.taken", args.Rack, slot));
        var module = PlcSvc.AddModule(plcId, template, args.Rack, slot);
        Log(Text.Format("p13.l3d.module.add.done", module.Designation, plc.Tag, module.Rack, module.Slot));
        SelectLogical(module.Id);
    }

    private void MovePlcModule(object? p)
    {
        var id = PlcModuleFor(p) ?? throw new InvalidOperationException(Text.Get("p13.l3d.module.none"));
        var module = Doc.Get<IoModule>(id)!;
        var args = p as PlcModuleMoveArgs;
        if (args == null)
        {
            string rack = module.Rack.ToString(CultureInfo.InvariantCulture), slot = module.Slot.ToString(CultureInfo.InvariantCulture);
            var fields = new List<FormField>
            {
                new(Text.Get("p13.l3d.module.move.f.rack"), () => rack, v => rack = v),
                new(Text.Get("p13.l3d.module.move.f.slot"), () => slot, v => slot = v),
            };
            string? Validate() => IsAddressNumber(rack, out var r) && IsAddressNumber(slot, out var s) && r <= PlcEditPlans.MaxPosition && s <= PlcEditPlans.MaxPosition
                ? null : Text.Get("p13.l3d.module.move.invalid");
            if (!Ui.EditForm(Text.Get("cmd.plc.module.move"), fields, Validate)) return;
            IsAddressNumber(rack, out var rr);
            IsAddressNumber(slot, out var ss);
            args = new PlcModuleMoveArgs(id, rr, ss);
        }
        var plan = PlcSvc.PlanMoveModule(args.Module, args.Rack, args.Slot);
        int n = PlcSvc.Apply(plan, Text.Get("p13.l3d.module.move.tx"));
        if (n == 0) { Log(Text.Get("p13.l3d.module.move.same")); return; }
        Log(Text.Format("p13.l3d.module.move.done", module.Designation, args.Rack, args.Slot));
        foreach (var i in plan.Issues.Where(i => i.Detail.Contains("→", StringComparison.Ordinal))) Log("  " + i.Detail);
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(plan.Issues));
    }

    private void RemovePlcModule(object? p)
    {
        var id = PlcModuleFor(p) ?? throw new InvalidOperationException(Text.Get("p13.l3d.module.none"));
        var module = Doc.Get<IoModule>(id)!;
        var points = PlcSvc.PointsOf(id);
        int assigned = points.Count(x => x.Symbol != null);
        if (assigned > 0 && !Ui.AskYesNo(Text.Format("p13.l3d.module.remove.confirm", module.Designation, points.Count, assigned), warning: true)) return;
        PlcSvc.RemoveModule(id);
        Log(Text.Format("p13.l3d.module.remove.done", module.Designation));
        SelectLogical(null);
    }

    // ---------- voies ----------

    private void AssignPlcPoint(object? p)
    {
        var args = p as PlcAssignArgs;
        if (args == null)
        {
            var symbols = SelectedSymbols();
            if (SelectedLogical is not { } sel || Doc.Get<IoPoint>(sel) == null || symbols.Count != 1) throw new InvalidOperationException(Text.Get("p13.l3d.io.assign.none"));
            args = new PlcAssignArgs(sel, symbols[0]);
        }
        var point = Doc.Get<IoPoint>(args.Point) ?? throw new InvalidOperationException(Text.Get("p13.l3d.io.none"));
        var link = new SymbolLink(args.Symbol, args.Pin ?? "");
        var plan = PlcSvc.PlanAssignPoint(args.Point, link, args.Force);
        if (plan.IsRefused && !args.Force && !PlcSvc.PlanAssignPoint(args.Point, link, true).IsRefused)
        {
            // refus forçable (rôle ou sens) : l'utilisateur peut passer outre, l'écart reste dans les anomalies
            if (!Ui.AskYesNo(Text.Format("p13.l3d.io.assign.force", string.Join(" ; ", plan.Refusals)), warning: true)) return;
            plan = PlcSvc.PlanAssignPoint(args.Point, link, true);
        }
        int n = PlcSvc.Apply(plan, Text.Get("p13.l3d.io.assign.tx"));
        Log(n > 0 ? Text.Format("p13.l3d.io.assign.done", PointName(point)) : Text.Get("p13.l3d.io.nochange"));
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(plan.Issues));
    }

    private void EditPlcPoint(object? p)
    {
        var id = PlcPointFor(p) ?? throw new InvalidOperationException(Text.Get("p13.l3d.io.none"));
        var point = Doc.Get<IoPoint>(id)!;
        var args = p as PlcPointEditArgs;
        if (args == null)
        {
            string signal = point.Signal, comment = point.Comment, address = point.AddressLocked ? point.Address : "";
            var fields = new List<FormField>
            {
                new(Text.Get("p13.l3d.io.edit.f.signal"), () => signal, v => signal = v),
                new(Text.Get("p13.l3d.io.edit.f.comment"), () => comment, v => comment = v),
                new(Text.Get("p13.l3d.io.edit.f.address"), () => address, v => address = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.plc.io.edit"), fields, () => null)) return;
            args = new PlcPointEditArgs(id, signal, comment, address);
        }
        var plan = PlcSvc.PlanEditPoint(args.Point, args.Signal, args.Comment, args.Address);
        int n = PlcSvc.Apply(plan, Text.Get("p13.l3d.io.edit.tx"));
        Log(n > 0 ? Text.Format("p13.l3d.io.edit.done", PointName(point)) : Text.Get("p13.l3d.io.nochange"));
        foreach (var i in plan.Issues.Where(i => i.Kind == PlcIssueKind.InvalidAddressFormat && i.Subject == args.Point)) Log("  " + i.Detail);
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(plan.Issues));
    }

    // ---------- listes et contrôle (aucune transaction) ----------

    private void IoListReport(string? path)
    {
        LastIoTable = PlcSvc.BuildTable();
        Log(Text.Format("p13.l3d.io.list.done", LastIoTable.Rows.Count));
        if (path != null) Export(path, "liste-es", new[] { TableExport.FromIoTable(LastIoTable) });
    }

    private void AddressReport(string? path)
    {
        var map = PlcSvc.BuildAddressMap();
        LastAddressMap = map;
        foreach (var r in map.Rows)
            Log(Text.Format("p13.l3d.address.row", r.PlcTag, r.ModuleLabel, r.Zone == IoZone.Input ? Text.Get("p13.l3d.zone.input") : Text.Get("p13.l3d.zone.output"),
                r.FirstByte, r.LastByte, r.FirstAddress, r.LastAddress, r.Issues));
        Log(Text.Format("p13.l3d.address.done", map.Rows.Count, map.Issues.Count));
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(map.Issues));
        if (path != null)
            Export(path, "adresses", new[] { new ExportSheet(Text.Get("p13.l3d.address.sheet"), PlcAddressMap.Columns, map.Rows.Select(r => (IReadOnlyList<string>)r.Cells().ToArray()).ToList()) });
    }

    private void CheckPlcIo()
    {
        var issues = PlcSvc.Check();
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(issues));
        Log(issues.Count == 0 ? Text.Get("p13.l3d.check.ok") : Text.Format("p13.l3d.check.done", issues.Count));
        ResultsTabRequested?.Invoke(0);
    }
}
