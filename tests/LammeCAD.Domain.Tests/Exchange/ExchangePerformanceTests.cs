using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Budgets de performance de la spec P10 § 8 (mesure unique après un échauffement ; Debug).</summary>
[Collection("perf")]
public class ExchangePerformanceTests
{
    [Fact]
    public void Plan_of_10000_rows_on_a_project_of_10000_components_is_under_two_seconds()
    {
        var es = new List<Entity> { new ProjectInfo { Id = EntityId.New() } };
        for (int i = 0; i < 10_000; i++) es.Add(new Component { Id = EntityId.New(), Tag = "K" + i });
        var rows = Enumerable.Range(0, 10_000).Select(i => new[] { "K" + i, "desc " + i }).ToArray();
        var table = Tab(new[] { "Repère", "Description" }, rows);
        ImportPlanner.Plan(Tab(new[] { "Repère", "Description" }, rows.Take(50).ToArray()), Opt(ExchangeKind.Components), es, null, null);
        var sw = Stopwatch.StartNew();
        var plan = ImportPlanner.Plan(table, Opt(ExchangeKind.Components), es, null, null);
        sw.Stop();
        plan.Updated.Should().HaveCount(10_000);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Build_of_the_worst_case_p1_folio_is_under_one_second()
    {
        var f = new Folio { Id = EntityId.New() };
        var def = new SymbolDefinition { Key = "s", Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-3, -3), new Point2(3, 3)) }) };
        var cat = new InMemorySymbolCatalog(new[] { def });
        var es = new List<Entity> { f };
        var rnd = new System.Random(3);
        for (int i = 0; i < 5000; i++) es.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = "s", Position = new Point2(rnd.Next(20, 400), rnd.Next(20, 280)) });
        for (int i = 0; i < 20000; i++) es.Add(new Wire { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(i % 400, 20), new Point2(i % 400, 20 + (i % 200))) });
        var inputs = new DrawingInputs(null, null, null, 1, TitleBlocks.Standard);
        FolioDrawingBuilder.Build(f, es, cat, inputs);
        var sw = Stopwatch.StartNew();
        var d = FolioDrawingBuilder.Build(f, es, cat, inputs);
        sw.Stop();
        d.Items.Count.Should().BeGreaterThan(25_000);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }
}
