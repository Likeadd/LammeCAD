using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>terminal.bridge.add</c> (tests, scripts) : bornes (nul = sélection), niveau (1-based) et label (nul = prochain libre).</summary>
public sealed record BridgeAddArgs(IReadOnlyList<EntityId>? Terminals = null, int Level = 1, string? Label = null, string Slot = BridgeSlots.Default);

/// <summary>Paramètre de <c>terminal.jumper.add</c> : membres (borne, niveau) (nul = sélection) et label (nul = prochain libre).</summary>
public sealed record JumperAddArgs(IReadOnlyList<(EntityId Terminal, int Level)>? Members = null, string? Label = null);

/// <summary>Paramètre de <c>terminal.bridge.remove</c> / <c>terminal.jumper.remove</c> : bornier (nul = bornier courant) et label (nul = formulaire).</summary>
public sealed record StripLabelArgs(EntityId? Strip = null, string? Label = null);

/// <summary>Paramètre de <c>terminal.reorder</c> : bornes déplacées, rang d'insertion parmi les bornes non déplacées, retrait des ponts rompus.</summary>
public sealed record ReorderArgs(EntityId Strip, IReadOnlyList<EntityId> Moved, int TargetIndex, bool DropBrokenBridges = false);

/// <summary>Paramètre de <c>terminal.number.auto</c> : renumérotation des bornes existantes et portée (bornier ; nul = tout le projet).</summary>
public sealed record AutoNumberArgs(bool RenumberExisting, EntityId? Strip = null);

/// <summary>Paramètre de <c>terminal.strip.report</c> : bornier (nul = bornier courant) et fichier d'export CSV/Excel facultatif.</summary>
public sealed record StripReportArgs(EntityId? Strip = null, string? ExportPath = null);

/// <summary>Borniers (spec P13 L3-a, menu « Borniers/Connecteurs », F-06) : ponts, cavaliers, ordre, plan de bornes, cohérence.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Dernier plan de bornes (<c>terminal.strip.report</c>), recalculé à la demande, jamais stocké dans le projet.</summary>
    public TerminalStripReport? LastStripReport { get; private set; }

    private void RegisterTerminalCommands()
    {
        const string B = "Borniers/Connecteurs";
        Reg("terminal.bridge.add", "Ajouter un pont", B, "F-06", null, p => RunTagging(() => AddBridge(p as BridgeAddArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.bridge.remove", "Retirer le pont", B, "F-06", null, p => RunTagging(() => RemoveLabel(p as StripLabelArgs, jumper: false)), p => StripFor(p is StripLabelArgs ? null : p) != null);
        Reg("terminal.jumper.add", "Ajouter un cavalier", B, "F-06", null, p => RunTagging(() => AddJumper(p as JumperAddArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.jumper.remove", "Retirer le cavalier", B, "F-06", null, p => RunTagging(() => RemoveLabel(p as StripLabelArgs, jumper: true)), p => StripFor(p is StripLabelArgs ? null : p) != null);
        Reg("terminal.reorder", "Réordonner les bornes", B, "F-06", null, p => RunTagging(() => Reorder(p as ReorderArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.strip.report", "Plan de bornes", B, "F-06", null, p => RunTagging(() => StripReport(p as StripReportArgs, p)), p => StripFor(p is StripReportArgs ? null : p) != null, sep: true);
        Reg("terminal.check", "Contrôler la cohérence des bornes", B, "F-06", null, _ => RunTagging(CheckTerminals), _ => TerminalSvc.Strips.Any());
    }

    /// <summary>Bornes et niveaux désignés par la sélection : symboles sélectionnés liés à un niveau de borne, sinon borne choisie dans l'explorateur (niveau 1).</summary>
    private List<(Terminal T, int Level)> SelectedTerminalLevels()
    {
        var found = new List<(Terminal, int)>();
        var symbols = ActiveFolio == null ? new HashSet<EntityId>() : SelectedSymbols().ToHashSet();
        if (symbols.Count > 0)
            foreach (var t in Doc.All<Terminal>().OrderBy(t => t.Id.Value))
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                    if (t.Levels[lv - 1].Symbol is { } link && symbols.Contains(link.Symbol)) found.Add((t, lv));
        if (found.Count == 0 && SelectedLogical is { } sel && Doc.Get<Terminal>(sel) is { } one) found.Add((one, 1));
        return found;
    }

    private static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    private void LogPlanIssues(TerminalEditPlan plan)
    {
        foreach (var i in plan.Issues.Where(i => i.Kind is TerminalIssueKind.BridgeJoinsPotentials or TerminalIssueKind.JumperJoinsPotentials))
            Log(Text.Format("p13.l3a.joins", i.Kind, i.Detail));
    }

    private void AddBridge(BridgeAddArgs? given)
    {
        var args = given ?? new BridgeAddArgs();
        var terminals = args.Terminals?.ToList() ?? SelectedTerminalLevels().Select(x => x.T.Id).Distinct().ToList();
        if (terminals.Count < 2) throw new InvalidOperationException(Text.Get("p13.l3a.bridge.select"));
        int level = args.Level;
        string slot = args.Slot;
        if (given == null)
        {
            int max = terminals.Select(id => Doc.Get<Terminal>(id)?.Levels.Count ?? 1).Min();
            if (max > 1)
            {
                var text = Ui.PromptText(Text.Get("p13.l3a.level.title"), Text.Format("p13.l3a.level.prompt", max), "1");
                if (string.IsNullOrWhiteSpace(text)) return;
                if (!int.TryParse(text.Trim(), out level)) throw new FormatException(Text.Get("p13.l3a.level.bad"));
            }
            // emplacement (ADR-0023) : demandé seulement si toutes les bornes en offrent plusieurs
            var slots = BridgeSlots.All.Where(k => terminals.All(id => Doc.Get<Terminal>(id)?.HasSlot(k) ?? false)).ToList();
            if (slots.Count > 1)
            {
                var names = slots.Select(k => $"{k} ({BridgeSlots.Describe(k)})").ToList();
                if (ChooseIndex(Text.Get("t6.slot.title"), Text.Get("t6.slot.prompt"), names) is not { } i) return;
                slot = slots[i];
            }
        }
        var plan = TerminalSvc.PlanBridge(terminals, level, args.Label, slot);
        int n = TerminalSvc.Apply(plan, "Ajouter un pont");
        var label = plan.Edits.Select(e => e.After.Levels[level - 1].BridgeAt(slot)).FirstOrDefault() ?? "";
        Log(Text.Format("p13.l3a.bridge.done", label, n));
        LogPlanIssues(plan);
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void AddJumper(JumperAddArgs? given)
    {
        var members = given?.Members?.ToList() ?? SelectedTerminalLevels().Select(x => (x.T.Id, x.Level)).Distinct().ToList();
        if (members.Count < 2) throw new InvalidOperationException(Text.Get("p13.l3a.jumper.select"));
        var plan = TerminalSvc.PlanJumper(members, given?.Label);
        int n = TerminalSvc.Apply(plan, "Ajouter un cavalier");
        var label = plan.Edits.SelectMany(e => e.After.Levels.Select(l => l.Jumper)).FirstOrDefault(l => l.Length > 0) ?? "";
        Log(Text.Format("p13.l3a.jumper.done", label, members.Count));
        _ = n;
        LogPlanIssues(plan);
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void RemoveLabel(StripLabelArgs? given, bool jumper)
    {
        var strip = given?.Strip ?? StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        var label = given?.Label;
        if (label == null)
        {
            var terms = TerminalNumbering.Ordered(Doc.Entities.ToList(), strip);
            var labels = terms.SelectMany(t => t.Levels.SelectMany(l => jumper ? new[] { l.Jumper.Trim() } : l.Bridges().Select(b => b.Label.Trim()))).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal)
                .OrderBy(l => l, StringComparer.Ordinal).ToList();
            if (labels.Count == 0) throw new InvalidOperationException(Text.Get(jumper ? "p13.l3a.jumper.none" : "p13.l3a.bridge.none"));
            string chosen = labels[0];
            var fields = new List<FormField> { new(Text.Get(jumper ? "p13.l3a.f.jumper" : "p13.l3a.f.bridge"), () => chosen, v => chosen = v, labels) };
            if (!Ui.EditForm(Text.Get(jumper ? "cmd.terminal.jumper.remove" : "cmd.terminal.bridge.remove"), fields, () => labels.Contains(chosen) ? null : Text.Get("p13.l3a.f.bridge"))) return;
            label = chosen;
        }
        var plan = jumper ? TerminalSvc.PlanJumperRemove(strip, label) : TerminalSvc.PlanBridgeRemove(strip, label);
        int n = TerminalSvc.Apply(plan, jumper ? "Retirer le cavalier" : "Retirer le pont");
        Log(Text.Format(jumper ? "p13.l3a.jumper.removed" : "p13.l3a.bridge.removed", label, n));
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void Reorder(ReorderArgs? given)
    {
        var args = given;
        if (args == null)
        {
            if (SelectedLogical is not { } sel || Doc.Get<Terminal>(sel) is not { } t) throw new InvalidOperationException(Text.Get("mvm-electrical.040"));
            var order = TerminalNumbering.Ordered(Doc.Entities.ToList(), t.StripId).Select(x => x.Id).ToList();
            int pos = order.IndexOf(t.Id), last = order.Count - 1;
            var actions = new[] { Text.Get("p13.l3a.act.up"), Text.Get("p13.l3a.act.down"), Text.Get("p13.l3a.act.rank") };
            string action = actions[0], rank = (pos + 1).ToString();
            var fields = new List<FormField>
            {
                new(Text.Get("p13.l3a.f.action"), () => action, v => action = v, actions),
                new(Text.Get("p13.l3a.f.rank"), () => rank, v => rank = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.terminal.reorder"), fields, () => action == actions[2] && !int.TryParse(rank.Trim(), out _) ? Text.Get("p13.l3a.f.rank") : null)) return;
            int target = action == actions[0] ? pos - 1 : action == actions[1] ? pos + 1 : int.Parse(rank.Trim()) - 1;
            args = new ReorderArgs(t.StripId, new[] { t.Id }, Math.Clamp(target, 0, last));
        }
        var plan = TerminalSvc.PlanMove(args.Strip, args.Moved, args.TargetIndex, args.DropBrokenBridges);
        if (plan.IsRefused && !args.DropBrokenBridges && plan.Refusals.All(r => r.Contains("rompt le pont")))
        {
            // aperçu des ponts rompus : confirmation avant de les retirer
            if (given != null || !Ui.AskYesNo(Text.Format("p13.l3a.reorder.ask", Join(plan.Refusals)), warning: true)) throw new InvalidOperationException(Join(plan.Refusals));
            plan = TerminalSvc.PlanMove(args.Strip, args.Moved, args.TargetIndex, true);
        }
        int n = TerminalSvc.Apply(plan, "Réordonner les bornes");
        Log(n > 0 ? Text.Format("p13.l3a.reorder.done", n) : Text.Get("p13.l3a.reorder.none"));
        foreach (var note in plan.Notes) Log("  " + note);
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void StripReport(StripReportArgs? given, object? raw)
    {
        var strip = given?.Strip ?? StripFor(raw is StripReportArgs ? null : raw) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        var report = TerminalSvc.BuildStripReport(strip);
        LastStripReport = report;
        var h = report.Header;
        Log(Text.Format("p13.l3a.report", h.Tag, report.Rows.Count, h.Reserved, h.Bridges, h.Jumpers));
        Log("  " + string.Join(" | ", TerminalStripReport.Columns));
        foreach (var r in report.Rows) Log("  " + string.Join(" | ", r.Cells()));
        ResultsTabRequested?.Invoke(3);
        var path = given?.ExportPath;
        if (path == null && given == null && Ui.AskYesNo(Text.Get("p13.l3a.export.ask")))
            Export(null, $"{h.Tag}-bornes", new[] { SheetOf(report) });
        else if (path != null)
            Export(path, "", new[] { SheetOf(report) });
    }

    private static ExportSheet SheetOf(TerminalStripReport report) =>
        new(report.Header.Tag, TerminalStripReport.Columns, report.Rows.Select(r => r.Cells()).ToList());

    private void CheckTerminals()
    {
        var issues = TerminalSvc.CheckCoherence();
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(issues));
        Log(issues.Count == 0 ? Text.Get("p13.l3a.check.ok") : Text.Format("p13.l3a.check.n", issues.Count));
        ResultsTabRequested?.Invoke(0);
    }
}
