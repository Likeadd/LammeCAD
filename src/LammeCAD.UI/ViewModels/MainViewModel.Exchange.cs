using LammeCAD.Application.Localization;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Terminals;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>Exports (Excel/CSV) et imports (création en masse, commentaires d'E/S) des objets P5. Fichiers = entrées non fiables : erreurs listées, rien d'écrit si l'import est refusé.</summary>
public sealed partial class MainViewModel
{
    private static string TableFilter => Text.Get("x.filter.TableFilter");
    private static string TableOpenFilter => Text.Get("x.filter.TableOpenFilter");

    private void RegisterExchangeCommands()
    {
        Reg("plc.io.export", "Exporter la table d'E/S…", "Automates", "F-07", null, p => RunExchange(() => Export(p as string, "table-es", new[] { TableExport.FromIoTable(PlcSvc.BuildTable()) })), _ => PlcSvc.Plcs.Any(), sep: true);
        Reg("plc.io.import", "Importer des commentaires d'E/S…", "Automates", "F-07", null, p => RunExchange(() => ImportIoComments(p as string)), _ => PlcSvc.Plcs.Any());
        Reg("report.connections.export", "Exporter la liste de raccordement…", "Borniers/Connecteurs", "F-06", null,
            p => RunExchange(() => Export(p as string, "raccordement", TableExport.FromReport(TerminalSvc.BuildReport()))));
        Reg("terminal.import", "Importer des bornes…", "Borniers/Connecteurs", "F-06", null, p => RunExchange(() => ImportTerminals(p as string)), _ => TerminalSvc.Strips.Any());
        Reg("cable.import", "Importer des câbles…", "Fils/Câbles", "F-06", null, p => RunExchange(() => ImportCables(p as string)));
    }

    private void RunExchange(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    private void Export(string? path, string name, IReadOnlyList<ExportSheet> sheets)
    {
        path ??= Ui.PickSaveFile(TableFilter, Text.Get("mvm-exchange.013"), ".xlsx", name);
        if (path == null) return;
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) TableExport.WriteCsv(sheets[0], path);
        else TableExport.WriteExcel(sheets, path);
        Log(Text.Format("mvm-exchange.012", path, sheets.Sum(s => s.Rows.Count)));
    }

    private void LogErrors(IEnumerable<ImportError> errors, string what)
    {
        foreach (var e in errors) Log(Text.Format("mvm-exchange.007", what, e.Line, e.Message));
    }

    private void ImportIoComments(string? path)
    {
        path ??= Ui.PickOpenFile(TableOpenFilter, Text.Get("mvm-exchange.011"));
        if (path == null) return;
        var data = TabularReader.Read(path);
        var plan = IoCommentImporter.Plan(data, Doc.Entities.ToList());
        LogErrors(data.Errors.Concat(plan.Errors), Text.Get("mvm-exchange.010"));
        var warned = plan.ConflictList.Where(c => c.Kind is IoConflictKind.Overwrite or IoConflictKind.DuplicateSignal).ToList();
        foreach (var c in warned) Log(Text.Format("gen.io.conflict", c.Line, c.Message));
        if (plan.Changes.Count > 0)
        {
            using var tx = Doc.Begin(Text.Get("mvm-exchange.009"));
            foreach (var c in plan.Changes) tx.Update(c.Updated);
            tx.Commit();
        }
        Log(Text.Format("mvm-exchange.008", plan.Changes.Count, data.Errors.Count + plan.Errors.Count));
        if (plan.ConflictList.Count > 0) Log(Text.Format("gen.io.conflicts", plan.ConflictList.Count));
    }

    /// <summary>
    /// Création de bornes/câbles depuis une liste : même id de commande et même comportement de création que P5, mais par <c>ImportService</c>
    /// (aperçu puis application exacte, une étape d'annulation). Lignes en erreur ignorées, existants non modifiés, aucun bornier créé.
    /// </summary>
    private void ImportViaService(string? path, ExchangeKind kind, string title, string what, Func<TabularTable, TabularTable>? adapt = null)
    {
        path ??= Ui.PickOpenFile(TableOpenFilter, title);
        if (path == null) return;
        var opts = new ImportOptions(kind, ImportMode.CreateOnly, ImportPolicy.SkipInvalidRows);
        var preview = ImportSvc.Preview(path, opts);
        if (adapt != null) preview = ImportSvc.Replan(preview with { Table = adapt(preview.Table) }, opts);
        foreach (var m in preview.Plan.Messages.Where(m => m.Severity != ImportSeverity.Info))
            Log(Text.Format("mvm-exchange.007", what, m.Line, m.Text));
        int errors = preview.Plan.Messages.Count(m => m.Severity == ImportSeverity.Error);
        if (preview.Plan.CanApply)
        {
            var r = ImportSvc.Apply(preview);
            Log(Text.Format("mvm-exchange.006", what, r.Added, errors));
        }
        else Log(Text.Format("mvm-exchange.005", what, errors));
    }

    private void ImportTerminals(string? path)
    {
        var strip = StripFor(null) is { } id ? Doc.Get<TerminalStrip>(id) : null;
        ImportViaService(path, ExchangeKind.Terminals, Text.Get("mvm-exchange.004"), Text.Get("mvm-exchange.003"), t => PrepareTerminals(t, strip));
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    /// <summary>
    /// Comportement P5 : sans colonne de bornier, le bornier cible est celui choisi ; un numéro vide est numéroté automatiquement (séquence du bornier,
    /// numéros déjà pris sautés) avant l'aperçu.
    /// </summary>
    private TabularTable PrepareTerminals(TabularTable t, TerminalStrip? strip)
    {
        var map = ExchangeSchema.Map(ExchangeKind.Terminals, t.Header, ValueMap.Empty);
        int iStrip = ExchangeSchema.FieldIndex(ExchangeKind.Terminals, "strip"), iNum = ExchangeSchema.FieldIndex(ExchangeKind.Terminals, "number");
        var header = t.Header.ToList();
        var rows = t.Rows.Select(r => r.Cells.ToList()).ToList();
        int cStrip = map.FieldToColumn[iStrip] ?? -1;
        if (cStrip < 0 && strip != null)
        {
            header.Add(Text.Get("mvm-electrical.028"));
            cStrip = header.Count - 1;
            foreach (var r in rows) { while (r.Count < cStrip) r.Add(""); r.Add(strip.Tag.Trim()); }
        }
        int cNum = map.FieldToColumn[iNum] ?? -1;
        if (cStrip >= 0 && cNum >= 0)
        {
            var all = Doc.Entities.ToList();
            var fresh = new List<(int Row, Terminal Term)>();
            int order = all.OfType<Terminal>().Select(x => x.Order).DefaultIfEmpty(-1).Max() + 1;
            for (int i = 0; i < rows.Count; i++)
            {
                string Cell(int c) => c < rows[i].Count ? rows[i][c].Trim() : "";
                if (Cell(cNum).Length > 0 || Cell(cStrip).Length == 0) continue;
                var target = all.OfType<TerminalStrip>().Where(s => s.Tag.Trim() == Cell(cStrip)).ToList();
                if (target.Count != 1) continue;
                fresh.Add((i, new Terminal { Id = EntityId.New(), StripId = target[0].Id, Order = order++ }));
            }
            if (fresh.Count > 0)
            {
                var plan = TerminalNumbering.Plan(all.Concat(fresh.Select(f => f.Term)), renumberExisting: false);
                var numbers = plan.Changes.ToDictionary(c => c.Terminal, c => c.NewNumber);
                foreach (var (row, term) in fresh)
                    if (numbers.TryGetValue(term.Id, out var n))
                    {
                        while (rows[row].Count <= cNum) rows[row].Add("");
                        rows[row][cNum] = n;
                    }
            }
        }
        return t with { Header = header.ToValueList(), Rows = t.Rows.Select((r, i) => r with { Cells = rows[i].ToValueList() }).ToValueList() };
    }

    private void ImportCables(string? path) => ImportViaService(path, ExchangeKind.Cables, Text.Get("mvm-exchange.002"), Text.Get("mvm-exchange.001"));
}
