using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>cable.wire.assign</c> (tests, scripts) : câble existant (nul = formulaire), fils (nul = fils sélectionnés du folio actif),
/// option « tout le potentiel », âmes explicites (fil vers âme) et confirmation de libérer les âmes d'autres câbles.
/// </summary>
public sealed record CableWireAssignArgs(EntityId? Cable = null, bool WholePotential = false, IReadOnlyList<EntityId>? Wires = null,
    IReadOnlyDictionary<EntityId, EntityId>? Explicit = null, bool ReleaseOtherCables = false);

/// <summary>Paramètre de <c>cable.wire.unassign</c> : câble et âmes à libérer (nul = toutes les âmes du câble).</summary>
public sealed record CableUnassignArgs(EntityId Cable, IReadOnlyList<EntityId>? Cores = null);

/// <summary>Paramètre de <c>cable.conductors.report</c> : câble (nul = câble choisi) et fichier CSV d'export facultatif.</summary>
public sealed record ConductorReportArgs(EntityId? Cable = null, string? ExportPath = null);

/// <summary>Câbles multiconducteurs (spec P13 L3-c, menu « Fils/Câbles », F-06) : affectation de fils aux âmes, libération, listes.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Dernière liste de conducteurs (<c>cable.conductors.report</c>), recalculée à la demande, jamais stockée dans le projet.</summary>
    public ConductorList? LastConductorList { get; private set; }

    private void RegisterCableCommands()
    {
        const string W = "Fils/Câbles";
        Reg("cable.wire.assign", "Affecter des fils à un câble…", W, "F-06", null, p => RunTagging(() => AssignWiresToCable(p as CableWireAssignArgs)),
            _ => CableSvc.Cables.Any());
        Reg("cable.wire.unassign", "Libérer les âmes…", W, "F-06", null, p => RunTagging(() => UnassignCores(p as CableUnassignArgs)), p => CableFor(p is CableUnassignArgs ? null : p) != null);
        Reg("cable.conductors.report", "Liste des conducteurs…", W, "F-06", null, p => RunTagging(() => ConductorReport(p as ConductorReportArgs)), p => CableFor(p is ConductorReportArgs ? null : p) != null, sep: true);
        Reg("cable.list.report", "Liste des câbles", W, "F-06", null, _ => Guard(() => RunReport(ReportTemplates.Cables)));
        Reg("cable.tag.ends", "Repérer les câbles origine/destination", W, "F-06", null, p => RunTagging(() => TagCablesFromEnds(p)), _ => CableSvc.Cables.Any());
    }

    /// <summary>Câble désigné ou sélectionné : celui-là seul ; sinon tous les câbles du projet.</summary>
    private void TagCablesFromEnds(object? p)
    {
        var one = CableFor(p);
        int n = CableSvc.TagFromEnds(one is { } id ? new HashSet<EntityId> { id } : null);
        Log(Text.Format("cable.tag.ends.done", n));
    }

    private string CoreName(EntityId core) =>
        Doc.Get<CableCore>(core) is { } k ? $"{Doc.Get<Cable>(k.CableId)?.Tag ?? "?"}.{k.Index}" : core.ToString();

    private string WireLabel(EntityId wire) =>
        Doc.Get<Wire>(wire)?.Number?.Trim() is { Length: > 0 } n ? n : Text.Format("p13.l3c.wire", wire.ToString()[..8]);

    private void AssignWiresToCable(CableWireAssignArgs? given)
    {
        var args = given ?? new CableWireAssignArgs();
        var wires = args.Wires ?? SelectedWires();
        if (wires.Count == 0) throw new InvalidOperationException(Text.Get("mvm-electrical.017"));
        var cable = args.Cable;
        bool whole = args.WholePotential;
        if (cable == null)
        {
            var tags = CableSvc.Cables.Select(c => c.Tag).ToList();
            if (tags.Count == 0) throw new InvalidOperationException(Text.Get("p13.l3c.nocable"));
            string chosen = CableFor(null) is { } cur ? Doc.Get<Cable>(cur)!.Tag : tags[0], all = Text.Get("p12.no");
            var yesNo = new[] { Text.Get("p12.no"), Text.Get("p12.yes") };
            var fields = new List<FormField>
            {
                new(Text.Get("p13.l3c.f.cable"), () => chosen, v => chosen = v, tags),
                new(Text.Get("p13.l3c.f.whole"), () => all, v => all = v, yesNo),
            };
            if (!Ui.EditForm(Text.Get("cmd.cable.wire.assign"), fields, () => tags.Contains(chosen) ? null : Text.Get("p13.l3c.f.cable"))) return;
            cable = CableSvc.Cables.First(c => c.Tag == chosen).Id;
            whole = all == yesNo[1];
        }
        var plan = CableSvc.PlanAssign(cable.Value, wires, whole, args.Explicit, args.ReleaseOtherCables);
        if (plan.Refusals.Count > 0 && plan.NeedsConfirmation)
        {
            if (!Ui.AskYesNo(Text.Format("p13.l3c.release", string.Join(Environment.NewLine, plan.Refusals)), warning: true))
            {
                Log(string.Join(" ", plan.Refusals));
                return;
            }
            plan = CableSvc.PlanAssign(cable.Value, wires, whole, args.Explicit, releaseOtherCables: true);
        }
        if (plan.Refusals.Count > 0) throw new InvalidOperationException(string.Join(" ", plan.Refusals));
        var tag = Doc.Get<Cable>(cable.Value)!.Tag;
        if (plan.Changes.Count == 0) { Log(Text.Format("p13.l3c.nothing", tag)); return; }
        var preview = plan.Changes.Where(c => c.NewWire != null).Select(c => $"{CoreName(c.Core)} ({c.Color}) <- {WireLabel(c.NewWire!.Value)}").ToList();
        if (given == null && !Ui.AskYesNo(Text.Format("p13.l3c.confirm", tag, string.Join(Environment.NewLine, preview)))) return;
        int n = CableSvc.Apply(plan);
        Log(Text.Format("p13.l3c.done", tag, n));
        foreach (var line in preview) Log("  " + line);
        foreach (var i in plan.Issues) Log($"  {i.Kind} : {i.Detail}");
        ShowIssues(ElectricalIssueRow.CableOrigin, CableSvc.Check().Select(i => ElectricalIssueRow.From(ElectricalIssueRow.CableOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc)));
    }

    private void UnassignCores(CableUnassignArgs? given)
    {
        var cable = given?.Cable ?? CableFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.018"));
        var cores = given?.Cores
            ?? (SelectedLogical is { } sel && Doc.Get<CableCore>(sel) is { } k && k.CableId == cable ? new[] { k.Id } : CableSvc.CoresOf(cable).Select(c => c.Id).ToArray());
        var tag = Doc.Get<Cable>(cable)?.Tag ?? "?";
        if (given == null && cores.Any(c => Doc.Get<CableCore>(c)?.Wire != null) && !Ui.AskYesNo(Text.Format("p13.l3c.unassign.ask", tag, cores.Count), warning: true)) return;
        int n = CableSvc.Unassign(cable, cores);
        Log(n > 0 ? Text.Format("p13.l3c.unassigned", tag, n) : Text.Get("p13.l3c.unassign.none"));
    }

    private void ConductorReport(ConductorReportArgs? given)
    {
        var cable = given?.Cable ?? CableFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.018"));
        var list = CableSvc.BuildConductorList(cable);
        LastConductorList = list;
        var tag = Doc.Get<Cable>(cable)!.Tag;
        Log(Text.Format("p13.l3c.conductors", tag, list.Used, list.Spare, list.Missing.Count));
        Log("  " + string.Join(" | ", ConductorList.Columns));
        foreach (var r in list.Rows) Log("  " + string.Join(" | ", r.Cells()));
        ResultsTabRequested?.Invoke(2);
        var path = given?.ExportPath;
        if (path == null && given == null && Ui.AskYesNo(Text.Get("p13.l3c.export.ask")))
            path = Ui.PickSaveFile(Text.Get("p13.l3c.export.filter"), Text.Get("cmd.cable.conductors.report"), "csv", $"{tag}-conducteurs.csv");
        if (path == null) return;
        TableExport.WriteCsv(new ExportSheet(tag, ConductorList.Columns, list.Rows.Select(r => r.Cells()).ToList()), path);
        Log(Text.Format("p13.l3c.exported", path));
    }
}
