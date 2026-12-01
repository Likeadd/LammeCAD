using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;

namespace LammeCAD.Domain.Tests.Exchange;

internal static class ExchangeKit
{
    public static readonly Guid Seed = new("11111111-2222-3333-4444-555555555555");

    /// <summary>Table neutre : la première ligne est l'en-tête (ligne 1) ; les lignes de données sont numérotées 2, 3…</summary>
    public static TabularTable Tab(string[] header, params string[][] rows) => Tab(header, ValueList<ImportMessage>.Empty, rows);

    public static TabularTable Tab(string[] header, ValueList<ImportMessage> read, params string[][] rows) =>
        new(header.ToValueList(), rows.Select((r, i) => new TabularLine(i + 2, r.ToValueList())).ToValueList(),
            new TabularSource("test.csv", "csv", "utf-8", ';', null, read));

    public static ImportOptions Opt(ExchangeKind k, ImportMode m = ImportMode.CreateAndUpdate, ImportPolicy p = ImportPolicy.AllOrNothing, bool strips = false) =>
        new(k, m, p, strips, default, Seed);

    /// <summary>Applique un plan à une liste d'entités (équivalent de la transaction de l'Application).</summary>
    public static List<Entity> Apply(IEnumerable<Entity> es, ImportPlan plan)
    {
        var map = es.ToDictionary(e => e.Id);
        foreach (var r in plan.Removed) map.Remove(r.Id);
        foreach (var u in plan.Updated) map[u.Before.Id] = u.After;
        foreach (var a in plan.Added) map.Add(a.Id, a);
        return map.Values.ToList();
    }

    public static string[][] ToRows(LammeCAD.Domain.Reports.ReportTable t) => t.Rows.Select(r => r.Cells.Select(c => c.Text).ToArray()).ToArray();

    public static TabularTable FromTable(LammeCAD.Domain.Reports.ReportTable t) =>
        Tab(t.Columns.Select(c => c.Header).ToArray(), ToRows(t));

    public static (ImportMessage Message, string Key)[] Keys(ImportPlan p) => p.Messages.Select(m => (m, $"{m.Line}|{m.Column}|{m.Severity}|{m.Code}")).ToArray();
}
