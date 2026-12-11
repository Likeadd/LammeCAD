using System.Text.Json;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Reports;

public class ReportEngineTests
{
    private static ReportTable Run(List<Entity> es, ReportDefinition d) => ReportEngine.Run(es, Lib, Cat(), Pots(es), null, d);

    /// <summary>Projet doré enrichi pour que chaque modèle ait des lignes : automate A1 (une E/S), symbole Q9 non repéré, renvoi L+.</summary>
    internal static List<Entity> GoldenForAllTemplates()
    {
        var (es, by) = Golden();
        var f1 = (Folio)by["F1"];
        var f2 = (Folio)by["F2"];
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var mod = new IoModule { Id = EntityId.New(), PlcId = plc.Id };
        var ioSym = S(f2, Dev, 300, 100, "B1");
        es.AddRange(new Entity[]
        {
            plc, mod, ioSym, new IoPoint { Id = EntityId.New(), ModuleId = mod.Id, Address = "%IX0.0", Symbol = new SymbolLink(ioSym.Id) },
            S(f1, Dev, 380, 200), S(f1, OffOut, 400, 200, attrs: ValueMap.Empty.With("label", "L+")), S(f2, OffIn, 20, 200, attrs: ValueMap.Empty.With("label", "L+")),
            // liaison directe Q7:2 → Q8:1 (fil 201) pour la liste de câblage et les étiquettes
            S(f1, Dev, 200, 100, "Q7"), S(f1, Dev, 200, 140, "Q8"), W(f1, 200, 110, 200, 130, "201"),
        });
        return es;
    }

    [Fact]
    public void Wiring_labels_purchase_and_cable_lists_follow_their_definitions()
    {
        var rich = GoldenForAllTemplates();
        var wiring = Run(rich, ReportTemplates.Wiring);
        wiring.Rows.Should().ContainSingle(r => r.Cells[0].Text == "201").Which.Cells.Select(c => c.Text).Take(3).Should().Equal("201", "Q7:2", "Q8:1");
        var labels = Run(rich, ReportTemplates.WireLabels);
        labels.Rows.Where(r => r.Cells[1].Text == "201").Select(r => r.Cells[0].Text).Should().BeEquivalentTo(new[] { "Q7:2", "Q8:1" }, "une étiquette à chaque bout");
        labels.Totals[1]!.Value.Number.Should().Be(labels.Rows.Count);
        var purchase = Run(rich, ReportTemplates.Purchase);
        purchase.Groups.Should().NotBeEmpty();
        purchase.Totals.Last()!.Value.Number.Should().Be(Run(rich, ReportTemplates.Bom).Totals[7]!.Value.Number, "même total que la nomenclature");
        var types = Run(rich, ReportTemplates.CableTypes);
        types.Groups.Sum(g => g.Count).Should().Be(rich.OfType<Cable>().Count());
        Run(rich, ReportTemplates.CablesByLocation).Columns.Select(c => c.Field).Should().Contain(new[] { "fromLocation", "toLocation" });
    }

    [Fact]
    public void Every_template_runs_on_the_golden_project()
    {
        var (es, by) = Golden();
        var rich = GoldenForAllTemplates();
        foreach (var d in ReportTemplates.All)
        {
            d.Error().Should().BeNull(d.Key);
            var t = Run(rich, d);
            t.Columns.Should().HaveCount(d.Columns.Count);
            t.Rows.Should().NotBeEmpty(d.Key);
            t.Rows.Should().OnlyContain(r => r.Cells.Count == d.Columns.Count && r.Entities.Count > 0, d.Key);
        }
        Run(es, ReportTemplates.Components).Rows.Select(r => r.Cells[0].Text).Should().Equal("K1", "K2", "K3", "M1", "Q1");
        Run(es, ReportTemplates.Folios).Rows.Select(r => r.Cells[0].Text).Should().Equal("1", "2");
        Run(es, ReportTemplates.Terminals).Groups.Should().ContainSingle().Which.Should().Match<ReportGroup>(g => g.Key == "X1" && g.Count == 2);
        Run(es, ReportTemplates.Cables).Rows.Single().Cells[1].Text.Should().Be("3G2,5");
        var wires = Run(es, ReportTemplates.Wires);
        wires.Rows.Single().Cells[0].Text.Should().Be("101");
        wires.Rows.Single().Folio.Should().Be(by["F1"].Id);
        Run(es, ReportTemplates.CrossReferences).Rows.Select(r => (r.Cells[1].Text, r.Cells[3].Text)).Should().Contain(("K1", "13-14 /2.2"));
        Run(es, ReportTemplates.Untagged).Rows.Should().BeEmpty();
        var errors = Run(es, ReportTemplates.Errors);
        errors.Rows.Should().Contain(r => r.Cells[0].Text == "article" && r.Cells[1].Text == "article.unknown-article" && r.Cells[2].Text == "M1");
        errors.Totals[1]!.Value.Number.Should().Be(errors.Rows.Count);
    }

    [Fact]
    public void Untagged_symbols_list_only_untagged_devices()
    {
        var (es, _) = Golden();
        var f = (Folio)es.First(e => e is Folio);
        var lone = S(f, Dev, 380, 200);
        es.Add(lone);
        es.Add(S(f, Term, 380, 250));
        var t = Run(es, ReportTemplates.Untagged);
        t.Rows.Should().ContainSingle().Which.Entities[0].Should().Be(lone.Id);
    }

    [Fact]
    public void Grouping_produces_subtotals_and_totals_equal_the_sum_of_rows()
    {
        var (es, _) = Golden();
        var def = ReportTemplates.Bom with { GroupBy = "manufacturer", Key = "bom.by-maker" };
        var t = Run(es, def);
        t.Groups.Select(g => (g.Key, g.Count)).Should().Equal(("", 1), ("Fabricant A", 3), ("Fabricant B", 1), ("Fabricant C", 1));
        t.Groups[1].Subtotals[7]!.Value.Number.Should().Be(76.20m + 48m + 15m);
        t.Groups.Sum(g => g.Subtotals[7]!.Value.Number).Should().Be(t.Totals[7]!.Value.Number);
        t.Groups.Sum(g => g.Count).Should().Be(t.Rows.Count);
    }

    [Fact]
    public void Sort_is_natural_numeric_and_descending_with_attribute_columns()
    {
        var f = F(1);
        var es = new List<Entity> { f };
        foreach (var (tag, i) in new[] { "K10", "K2", "k1", "K1" }.Select((t, i) => (t, i)))
        {
            var c = new Component { Id = EntityId.New(), Tag = tag, Attributes = ValueMap.Empty.With("rating", (10 - i).ToString(System.Globalization.CultureInfo.InvariantCulture)) };
            es.AddRange(new Entity[] { c, S(f, Coil, 20 + (40 * i), 50, component: c.Id) });
        }
        var def = new ReportDefinition { Key = "t", Source = ReportSource.Components, Columns = ValueList.Of(new ReportColumn("tag"), new ReportColumn("attr.rating")), Sort = ValueList.Of(new ReportSort("tag")) };
        Run(es, def).Rows.Select(r => r.Cells[0].Text).Should().Equal("K1", "k1", "K2", "K10");
        Run(es, def with { Sort = ValueList.Of(new ReportSort("tag", true)) }).Rows.Select(r => r.Cells[0].Text).Should().Equal("K10", "K2", "k1", "K1");
        Run(es, def).Columns[1].Header.Should().Be("rating");
        Run(es, def with { Filters = ValueList.Of(new ReportFilter("attr.rating", FilterOperator.Equals, "8")) }).Rows.Single().Cells[0].Text.Should().Be("k1");
    }

    public static TheoryData<string> BadDefinitions => new()
    {
        """{ "key": "x", "source": "Bom", "columns": [ { "field": "reference" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [] }""",
        """{ "format": "lammecad-report/1", "key": "X Y", "source": "Bom", "columns": [ { "field": "reference" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [ { "field": "nope" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": 0, "columns": [ { "field": "reference" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [ { "field": "reference", "aggregate": "Sum" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "key": "y", "source": "Bom", "columns": [ { "field": "reference" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [ { "field": "reference" } ], "filters": [ { "field": "reference", "operator": "Regex" } ] }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [ { "field": "reference" } ], "groupBy": "attr." }""",
        """{ "format": "lammecad-report/1", "key": "x", "source": "Bom", "columns": [ { "field": "reference" """,
    };

    [Theory]
    [MemberData(nameof(BadDefinitions))]
    public void Hostile_definitions_are_rejected(string json) =>
        FluentActions.Invoking(() => ReportJson.Parse(json)).Should().Throw<JsonException>();

    [Fact]
    public void Invalid_definition_passed_in_code_is_an_argument_error()
    {
        var (es, _) = Golden();
        FluentActions.Invoking(() => Run(es, ReportTemplates.Bom with { Columns = default })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Templates_round_trip_through_json()
    {
        foreach (var d in ReportTemplates.All)
            ReportJson.Parse(ReportJson.Write(d)).Should().Be(d);
        ReportJson.Write(ReportTemplates.Untagged).Should().Contain("\"operator\": \"Blank\"");
    }

    [Fact]
    public void Report_can_be_inserted_in_generated_folios_idempotently()
    {
        var (es, _) = Golden();
        var t = Run(es, ReportTemplates.Bom with { GroupBy = "manufacturer" });
        var owner = ReportFolioGenerator.OwnerOf("bom");
        var plan = ReportFolioGenerator.Plan(es, owner, t);
        plan.Added.OfType<Folio>().Should().ContainSingle().Which.Kind.Should().Be(FolioKind.Bom);
        plan.Added.OfType<TextItem>().Should().Contain(x => x.Text == "CT-09").And.Contain(x => x.Text == "167.15");
        var applied = plan.ApplyTo(es).ToList();
        ReportFolioGenerator.Plan(applied, owner, t).IsEmpty.Should().BeTrue();
        ReportFolioGenerator.Plan(applied, owner, t with { Rows = default, Groups = default, Totals = default }).Removed.Should().NotBeEmpty();
    }

    /// <summary>Petit projet aléatoire : composants à articles (connus/inconnus/obsolètes, quantités), bornes, câbles, fils.</summary>
    internal static List<Entity> Scenario(Random r)
    {
        var folios = Enumerable.Range(1, r.Next(1, 4)).Select(F).ToList();
        var es = new List<Entity>(folios);
        string[] refs = { "CT-09", "ct-09", "MPCB-10", "TB-2.5", "2*TB-2.5", "INCONNU", "", "SUP-1; CT-09", "x*bad", "CAB-3G2.5" };
        for (int i = 0; i < r.Next(0, 30); i++)
        {
            var f = folios[r.Next(folios.Count)];
            double x = 20 + (r.Next(0, 18) * 20), y = 30 + (r.Next(0, 10) * 25);
            if (r.Next(3) == 0)
                es.Add(S(f, new[] { Coil, No, Dev, Motor }[r.Next(4)], x, y, r.Next(2) == 0 ? "" : "K" + r.Next(1, 6), attrs: ValueMap.Empty.With("article", refs[r.Next(refs.Length)])));
            else
            {
                var c = new Component { Id = EntityId.New(), Tag = r.Next(5) == 0 ? "" : "Q" + r.Next(1, 8), ArticleRef = refs[r.Next(refs.Length)] };
                es.Add(c);
                if (r.Next(4) > 0) es.Add(S(f, new[] { Coil, No, Pow, Dev }[r.Next(4)], x, y, component: c.Id));
            }
            if (r.Next(3) == 0) es.Add(W(f, x, y + 10, x, y + 20, r.Next(2) == 0 ? null : r.Next(1, 20).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        es.Add(strip);
        for (int i = 0; i < r.Next(0, 6); i++) es.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = r.Next(1, 9).ToString(System.Globalization.CultureInfo.InvariantCulture), ArticleRef = refs[r.Next(refs.Length)] });
        for (int i = 0; i < r.Next(0, 3); i++) es.Add(new Cable { Id = EntityId.New(), Tag = "W" + i, Reference = refs[r.Next(refs.Length)], Length = r.Next(0, 50) / 2.0 });
        return es;
    }

    private static string Canon(ReportTable t) => JsonSerializer.Serialize(t);

    [Property(MaxTest = 60)]
    public Property Reports_are_deterministic_permutation_invariant_and_totals_sum_the_rows(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        var pots = Pots(es);
        var cat = Cat();
        bool ok = true;
        foreach (var d in ReportTemplates.All.Append(ReportTemplates.Bom with { Key = "g", GroupBy = "status" }))
        {
            var a = ReportEngine.Run(es, Lib, cat, pots, null, d);
            var b = ReportEngine.Run(Shuffle(es, r), Lib, cat, pots, null, d);
            ok &= Canon(a) == Canon(b) && a == ReportEngine.Run(es, Lib, cat, pots, null, d);
            for (int c = 0; c < a.Columns.Count; c++)
                if (a.Columns[c].Aggregate == ReportAggregate.Sum)
                    ok &= a.Totals[c]!.Value.Number == a.Rows.Sum(x => x.Cells[c].Number ?? 0)
                        && (a.Groups.Count == 0 || a.Groups.Sum(g => g.Subtotals[c]!.Value.Number) == a.Totals[c]!.Value.Number);
        }
        var bom = BomBuilder.Build(es, Lib, cat);
        ok &= bom.Total == bom.Lines.Sum(l => l.TotalPrice ?? 0) && bom == BomBuilder.Build(Shuffle(es, r), Lib, cat);
        ok &= BomComparer.Compare(bom, bom).IsEmpty;
        return ok.Label($"graine {graine.Item}");
    }

    [Property(MaxTest = 60)]
    public Property Comparer_delta_equals_difference_of_totals(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var cat = Cat();
        var a = BomBuilder.Build(Scenario(r), Lib, cat);
        var b = BomBuilder.Build(Scenario(r), Lib, cat);
        var d = BomComparer.Compare(a, b);
        bool ok = d.DeltaTotal == b.Total - a.Total && d.Lines.Sum(l => l.DeltaTotal) == d.DeltaTotal
            && d.Lines.Select(l => l.Key).SequenceEqual(d.Lines.Select(l => l.Key).Order(StringComparer.Ordinal));
        return ok.Label($"graine {graine.Item}");
    }
}
