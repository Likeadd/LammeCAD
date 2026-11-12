using VoltCAD.Domain.Entities;
using VoltCAD.Infrastructure.Export;
using VoltCAD.Infrastructure.Import;

namespace VoltCAD.UI.ViewModels;

/// <summary>Exports (Excel/CSV) et imports (création en masse, commentaires d'E/S) des objets P5. Fichiers = entrées non fiables : erreurs listées, rien d'écrit si l'import est refusé.</summary>
public sealed partial class MainViewModel
{
    private const string TableFilter = "Classeur Excel (*.xlsx)|*.xlsx|Fichier CSV (*.csv)|*.csv";
    private const string TableOpenFilter = "Tableur (*.xlsx;*.csv)|*.xlsx;*.csv";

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
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    private void Export(string? path, string name, IReadOnlyList<ExportSheet> sheets)
    {
        path ??= Ui.PickSaveFile(TableFilter, "Exporter", ".xlsx", name);
        if (path == null) return;
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) TableExport.WriteCsv(sheets[0], path);
        else TableExport.WriteExcel(sheets, path);
        Log($"Export : {path} ({sheets.Sum(s => s.Rows.Count)} ligne(s)).");
    }

    private void LogErrors(IEnumerable<ImportError> errors, string what)
    {
        foreach (var e in errors) Log($"{what}, ligne {e.Line} : {e.Message}");
    }

    private void ImportIoComments(string? path)
    {
        path ??= Ui.PickOpenFile(TableOpenFilter, "Importer des commentaires d'E/S");
        if (path == null) return;
        var data = TabularReader.Read(path);
        var plan = IoCommentImporter.Plan(data, Doc.Entities.ToList());
        LogErrors(data.Errors.Concat(plan.Errors), "Import E/S");
        if (plan.Changes.Count > 0)
        {
            using var tx = Doc.Begin("Importer les commentaires d'E/S");
            foreach (var c in plan.Changes) tx.Update(c.Updated);
            tx.Commit();
        }
        Log($"Import E/S : {plan.Changes.Count} voie(s) modifiée(s), {data.Errors.Count + plan.Errors.Count} erreur(s).");
    }

    private void ImportTerminals(string? path)
    {
        path ??= Ui.PickOpenFile(TableOpenFilter, "Importer des bornes");
        if (path == null) return;
        var data = TabularReader.Read(path);
        var strip = StripFor(null) is { } id ? Doc.Get<TerminalStrip>(id) : null;
        var res = BulkCreateImporter.Terminals(data, Doc.Entities.ToList(), strip);
        LogErrors(data.Errors.Concat(res.Errors), "Import de bornes");
        if (res.Items.Count > 0)
        {
            using var tx = Doc.Begin("Importer des bornes");
            foreach (var t in res.Items) tx.Add(t);
            TerminalSvc.Apply(TerminalSvc.PlanNumbers(renumberExisting: false));
            tx.Commit();
        }
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
        Log($"Import de bornes : {res.Items.Count} borne(s) créée(s), {data.Errors.Count + res.Errors.Count} erreur(s).");
    }

    private void ImportCables(string? path)
    {
        path ??= Ui.PickOpenFile(TableOpenFilter, "Importer des câbles");
        if (path == null) return;
        var data = TabularReader.Read(path);
        var res = BulkCreateImporter.Cables(data, Doc.Entities.ToList());
        LogErrors(data.Errors.Concat(res.Errors), "Import de câbles");
        if (res.Items.Count > 0)
        {
            using var tx = Doc.Begin("Importer des câbles");
            foreach (var c in res.Items)
            {
                tx.Add(c.Cable);
                foreach (var k in c.Cores) tx.Add(k);
            }
            tx.Commit();
        }
        Log($"Import de câbles : {res.Items.Count} câble(s) créé(s), {data.Errors.Count + res.Errors.Count} erreur(s).");
    }
}
