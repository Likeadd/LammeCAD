using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange.Neutral;

/// <summary>Spec 18 § 8 : planificateur du modèle neutre (pur, déterministe, refus intégral, une issue par élément source).</summary>
public class ExchangePlannerTests
{
    private static readonly Guid Seed = new("0a0b0c0d-0102-0304-0506-070809101112");

    private static InMemorySymbolCatalog Catalog() => new(new[]
    {
        new SymbolDefinition
        {
            Key = "t", Role = SymbolRole.Generic,
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
    });

    private static ExFolio Folio(string id) => new(id, "F", 1, "", FolioKind.Multiwire, 420, 297, "", 5, 20, 8, ValueMap.Empty);
    private static ExPlacement Place(string id, double x, double y, string symbol = "t", string? component = null) =>
        new(id, "f", symbol, new Point2(x, y), Rotation90.R0, false, "", component, "0", 0, ValueMap.Empty);
    private static ExWire Wire(string id, params Point2[] pts) => new(id, "f", pts.ToValueList(), null, null, false, "", "0", 0);
    private static ExStrip Strip(string id, TerminalStripKind kind = TerminalStripKind.TerminalBlock, string? mate = null) =>
        new(id, "X1", kind, "", "", "1", ConnectorGender.None, mate, ValueMap.Empty);
    private static ExTerminal Terminal(string id, string strip, ExLink? link = null) =>
        new(id, strip, "1", false, 0, TerminalKind.Feedthrough, ValueList.Of(new ExLevel("", "", "", link)), false, null, ValueMap.Empty);
    private static ExchangeProject Empty() => ExchangeProject.Create(new ExInfo("P", "", "", "IEC", "fr", ValueMap.Empty));

    /// <summary>Deux symboles superposés (y = 0 et y = 100) reliés par un fil 2→1.</summary>
    private static ExchangeProject Sample() => Empty() with
    {
        Folios = ValueList.Of(Folio("f")),
        Components = ValueList.Of(new ExComponent("k", "K1", "K", null, ValueMap.Empty)),
        Placements = ValueList.Of(Place("a", 50, 0, component: "k"), Place("b", 50, 100)),
        Wires = ValueList.Of(Wire("w", new Point2(50, 5), new Point2(50, 95))),
    };

    private static ExchangePlan Ok(ExchangeProject p)
    {
        var r = ExchangePlanner.Plan(p, Catalog(), Seed);
        r.IsOk.Should().BeTrue(r.IsOk ? "" : string.Join(" ; ", r.Error!.Items.Where(i => i.Outcome == ItemOutcome.Error).Select(i => i.Message)));
        r.Value!.Report.SourceCount.Should().Be(r.Value.Report.Items.Count);
        return r.Value;
    }

    private static ConversionReport Refused(ExchangeProject p)
    {
        var r = ExchangePlanner.Plan(p, Catalog(), Seed);
        r.IsOk.Should().BeFalse();
        r.Error!.SourceCount.Should().Be(r.Error.Items.Count);
        r.Error.HasErrors.Should().BeTrue();
        r.Error.Items.Should().NotContain(i => i.Outcome == ItemOutcome.Imported || i.Outcome == ItemOutcome.Converted, "un refus ne crée rien");
        return r.Error;
    }

    [Fact]
    public void Every_source_element_gives_one_entity_and_one_outcome()
    {
        var plan = Ok(Sample());
        plan.Entities.Count.Should().Be(6);
        plan.Report.Items.Should().HaveCount(6).And.OnlyContain(i => i.Outcome == ItemOutcome.Imported);
        plan.Report.Lost.Count.Should().Be(0);
        var symbol = plan.Entities.OfType<SymbolInstance>().Single(s => s.Position.Y == 0);
        symbol.ComponentId.Should().Be(plan.Entities.OfType<Component>().Single().Id);
    }

    [Fact]
    public void Same_seed_gives_the_same_plan_and_another_seed_other_ids()
    {
        Ok(Sample()).Should().Be(Ok(Sample()));
        ExchangePlanner.Plan(Sample(), Catalog(), Guid.NewGuid()).Value!.Entities[0].Id.Should().NotBe(Ok(Sample()).Entities[0].Id);
    }

    public static IEnumerable<object[]> Bad()
    {
        var s = Sample();
        yield return new object[] { "doublon entre natures", s with { Wires = s.Wires.Add(Wire("a", new Point2(0, 0), new Point2(1, 0))) } };
        yield return new object[] { "id vide", s with { Folios = s.Folios.Add(Folio("")) } };
        yield return new object[] { "id interdit", s with { Folios = s.Folios.Add(Folio("a b")) } };
        yield return new object[] { "id trop long", s with { Folios = s.Folios.Add(Folio(new string('a', 65))) } };
        yield return new object[] { "folio orphelin", s with { Placements = s.Placements.Add(Place("z", 0, 0) with { Folio = "non" }) } };
        yield return new object[] { "composant orphelin", s with { Placements = s.Placements.Add(Place("z", 0, 0, component: "non")) } };
        yield return new object[] { "référence de mauvais type", s with { Placements = s.Placements.Add(Place("z", 0, 0, component: "w")) } };
        yield return new object[] { "symbole inconnu et folio orphelin", s with { Placements = s.Placements.Add(Place("z", 0, 0, "absent") with { Folio = "non" }) } };
        yield return new object[] { "coordonnée NaN", s with { Placements = s.Placements.Add(Place("z", double.NaN, 0)) } };
        yield return new object[] { "coordonnée hors borne", s with { Placements = s.Placements.Add(Place("z", 1e6 + 1, 0)) } };
        yield return new object[] { "fil à un point", s with { Wires = ValueList.Of(Wire("w", new Point2(0, 0))) } };
        yield return new object[] { "fil oblique", s with { Wires = ValueList.Of(Wire("w", new Point2(0, 0), new Point2(1, 1))) } };
        yield return new object[] { "fil infini", s with { Wires = ValueList.Of(Wire("w", new Point2(0, 0), new Point2(double.PositiveInfinity, 0))) } };
        yield return new object[] { "énumération", s with { Folios = ValueList.Of(Folio("f") with { Kind = (FolioKind)99 }) } };
        yield return new object[] { "rotation", s with { Placements = ValueList.Of(Place("a", 0, 0) with { Rotation = (Rotation90)45 }) } };
        yield return new object[] { "format de folio", s with { Folios = ValueList.Of(Folio("f") with { Width = -1 }) } };
        yield return new object[] { "découpage de folio", s with { Folios = ValueList.Of(Folio("f") with { Columns = int.MaxValue }) } };
        yield return new object[] { "borne orpheline", s with { Terminals = ValueList.Of(Terminal("t1", "non")) } };
        yield return new object[] { "lien de borne orphelin", s with { Strips = ValueList.Of(Strip("x")), Terminals = ValueList.Of(Terminal("t1", "x", new ExLink("non", ""))) } };
        yield return new object[] { "âme orpheline", s with { Cores = ValueList.Of(new ExCore("c", "non", 1, "", "", 0, null, null, null)) } };
        yield return new object[] { "voie orpheline", s with { IoPoints = ValueList.Of(new ExIoPoint("i", "non", IoType.DI, 0, "", false, "", "", null)) } };
        yield return new object[] { "carte orpheline", s with { Modules = ValueList.Of(new ExModule("m", "non", 0, 0, "", "", "", default, null, null)) } };
        yield return new object[] { "appariement à soi", s with { Strips = ValueList.Of(Strip("x", TerminalStripKind.Connector, "x")) } };
        yield return new object[] { "connexion orpheline", s with { Connections = ValueList.Of(new ExConnection("c", "a", "1", "non", "1")) } };
        yield return new object[] { "texte trop long", s with { Components = ValueList.Of(new ExComponent("k", new string('x', 4097), "", null, ValueMap.Empty)) } };
        yield return new object[] { "section NaN", s with { Cables = ValueList.Of(new ExCable("c", "", "", "", 1, double.NaN, false, 0, null, null, ValueMap.Empty)) } };
        yield return new object[] { "symboles empilés", s with { Placements = Enumerable.Range(0, 201).Select(i => Place("p" + i, 0, 0)).ToValueList() } };
        yield return new object[] { "fils longs superposés", s with { Wires = Enumerable.Range(0, 201).Select(i => Wire("w" + i, new Point2(i * 20, 1), new Point2(900_000, 1))).ToValueList() } };
        yield return new object[] { "câble vers un fil", s with { Cables = ValueList.Of(new ExCable("c", "", "", "", 1, 1, false, 0, "w", null, ValueMap.Empty)) } };
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public void Invalid_content_is_refused_as_a_whole(string why, ExchangeProject p) => Refused(p).Count(ItemOutcome.Error).Should().BeGreaterThan(0, why);

    [Fact]
    public void More_than_ten_thousand_folios_are_refused() =>
        Refused(Empty() with { Folios = Enumerable.Range(0, 10_001).Select(i => Folio("f" + i)).ToValueList() });

    [Fact]
    public void Unknown_symbol_keeps_the_component_marks_the_placement_missing_and_loses_its_connections()
    {
        var s = Sample();
        var plan = Ok(s with { Placements = ValueList.Of(Place("a", 50, 0, "absent", "k"), Place("b", 50, 100)), Connections = ValueList.Of(new ExConnection("c", "a", "2", "b", "1")) });
        plan.Entities.OfType<Component>().Should().ContainSingle();
        plan.Entities.OfType<SymbolInstance>().Should().ContainSingle();
        plan.Report.Items.Single(i => i.SourceId == "a").Outcome.Should().Be(ItemOutcome.Missing);
        plan.Report.Items.Single(i => i.SourceId == "c").Outcome.Should().Be(ItemOutcome.Missing);
        plan.Report.Lost.Should().ContainSingle().Which.SourceId.Should().Be("c");
        plan.Report.HasLosses.Should().BeTrue();
    }

    [Fact]
    public void Unknown_pin_is_a_lost_relation_never_guessed()
    {
        var s = Sample();
        var plan = Ok(s with
        {
            Connections = ValueList.Of(new ExConnection("c", "a", "99", "b", "1")),
            Strips = ValueList.Of(Strip("x")),
            Terminals = ValueList.Of(Terminal("t1", "x", new ExLink("a", "99")), Terminal("t2", "x", new ExLink("a", "1"))),
        });
        plan.Report.Lost.Select(l => l.SourceId).Should().BeEquivalentTo("c", "t1");
        plan.Entities.OfType<Terminal>().Count(t => t.Levels[0].Symbol == null).Should().Be(1);
        plan.Report.Items.Single(i => i.SourceId == "t1").Outcome.Should().Be(ItemOutcome.Converted);
    }

    [Fact]
    public void Geometry_wins_over_a_contradicting_declared_connection()
    {
        var s = Sample();
        var plan = Ok(s with { Connections = ValueList.Of(new ExConnection("good", "a", "2", "b", "1"), new ExConnection("bad", "a", "1", "b", "1")) });
        plan.Report.Items.Single(i => i.SourceId == "good").Outcome.Should().Be(ItemOutcome.Imported);
        plan.Report.Items.Single(i => i.SourceId == "bad").Outcome.Should().Be(ItemOutcome.Missing);
        plan.Report.Lost.Should().ContainSingle().Which.SourceId.Should().Be("bad");
        plan.Entities.OfType<Wire>().Should().ContainSingle("aucun fil n'est inventé");
    }

    [Fact]
    public void Reserved_layers_are_converted_to_the_default_layer()
    {
        var s = Sample();
        var plan = Ok(s with { Wires = ValueList.Of(s.Wires[0] with { Layer = "gen.sld" }) });
        plan.Entities.OfType<Wire>().Single().Layer.Should().Be("0");
        plan.Report.Items.Single(i => i.SourceId == "w").Outcome.Should().Be(ItemOutcome.Converted);
    }

    [Property(MaxTest = 300)]
    public bool Source_count_equals_the_number_of_items_accepted_or_refused(PositiveInt seed)
    {
        var rnd = new System.Random(seed.Get);
        string Id(string prefix, int n) => rnd.Next(40) == 0 ? "dup" : prefix + n;
        string Ref(string prefix, int n) => rnd.Next(60) == 0 ? "absent" : prefix + rnd.Next(Math.Max(1, n));
        int nf = rnd.Next(1, 4), np = rnd.Next(1, 8), nw = rnd.Next(0, 6), nc = rnd.Next(0, 6);
        var p = Empty() with
        {
            Folios = Enumerable.Range(0, nf).Select(i => Folio(Id("f", i))).ToValueList(),
            Placements = Enumerable.Range(0, np).Select(i => Place(Id("p", i), rnd.Next(0, 10) * 10, rnd.Next(0, 10) * 10, rnd.Next(6) == 0 ? "absent" : "t") with { Folio = Ref("f", nf) }).ToValueList(),
            Wires = Enumerable.Range(0, nw).Select(i => Wire(Id("w", i), new Point2(rnd.Next(0, 10) * 10, 0), new Point2(rnd.Next(0, 10) * 10, rnd.Next(40) == 0 ? 3 : 0)) with { Folio = Ref("f", nf) }).ToValueList(),
            Connections = Enumerable.Range(0, nc).Select(i => new ExConnection(Id("c", i), Ref("p", np), "1", Ref("p", np), rnd.Next(5) == 0 ? "9" : "2")).ToValueList(),
        };
        var r = ExchangePlanner.Plan(p, Catalog(), Seed);
        var report = r.IsOk ? r.Value!.Report : r.Error!;
        return report.SourceCount == 1 + nf + np + nw + nc && report.Items.Count == report.SourceCount
            && report.HasErrors != r.IsOk
            && (!r.IsOk || r.Value!.Entities.Select(e => e.Id).Distinct().Count() == r.Value.Entities.Count);
    }

    // ---------- admission : index et travail du moteur de potentiels (revue L7-g B1, M3) ----------

    private static string Errors(ConversionReport r) => string.Join(" ; ", r.Items.Where(i => i.Outcome == ItemOutcome.Error).Select(i => i.Message));

    private static ExchangeProject OnFolio(IEnumerable<ExPlacement>? placements = null, IEnumerable<ExWire>? wires = null) => Empty() with
    {
        Folios = ValueList.Of(Folio("f")),
        Placements = (placements ?? Array.Empty<ExPlacement>()).ToValueList(),
        Wires = (wires ?? Array.Empty<ExWire>()).ToValueList(),
    };

    /// <summary>Fil en créneaux : segments de <paramref name="step"/> mm alternativement horizontaux et verticaux, rangées de 1 m dans ±1e6.</summary>
    private static ExWire Crenel(string id, int segments, double step, string folio = "f")
    {
        var pts = new List<Point2> { new(-990_000, -990_000) };
        for (int i = 0; i < segments; i++)
        {
            var p = pts[^1];
            if (p.X > 980_000)
            {
                pts.Add(new Point2(p.X, p.Y + 1000));
                pts.Add(new Point2(-990_000, p.Y + 1000));
                continue;
            }
            pts.Add(i % 2 == 0 ? new Point2(p.X + step, p.Y) : new Point2(p.X, p.Y + (i % 4 == 1 ? step : -step)));
        }
        return Wire(id, pts.ToArray()) with { Folio = folio };
    }

    [Fact]
    public void Long_separate_wires_on_the_same_row_are_not_refused()
    {
        var wires = Enumerable.Range(0, 201).Select(i => Wire("w" + i, new Point2(i * 1000, 5), new Point2((i * 1000) + 400, 5)));
        Ok(OnFolio(wires: wires));
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void At_most_two_hundred_index_entries_share_a_cell(int n, bool accepted)
    {
        var p = OnFolio(Enumerable.Range(0, n).Select(i => Place("p" + i, 0, 0)));
        if (accepted) Ok(p);
        else Errors(Refused(p)).Should().Contain("trop dense");
    }

    [Fact]
    public void An_object_on_a_cell_border_counts_in_every_cell_it_touches()
    {
        // 100 symboles en x = 5 (case 0) et 101 en x = 10 : à la tolérance près, ceux-ci touchent les cases 0 et 1 → 201 dans la case 0
        var p = OnFolio(Enumerable.Range(0, 100).Select(i => Place("a" + i, 5, 50)).Concat(Enumerable.Range(0, 101).Select(i => Place("b" + i, 10, 50))));
        Errors(Refused(p)).Should().Contain("trop dense");
    }

    [Fact]
    public void Pins_are_counted_where_they_land_not_at_the_insertion_point()
    {
        // 201 symboles insérés dans 201 cases distinctes, dont les broches tombent toutes en (0, 0)
        var defs = Enumerable.Range(0, 201).Select(i => new SymbolDefinition
        {
            Key = "s" + i, Role = SymbolRole.Generic, ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(20 * i, 0) }),
        });
        var p = OnFolio(Enumerable.Range(0, 201).Select(i => Place("p" + i, -20 * i, 0, "s" + i)));
        var r = ExchangePlanner.Plan(p, new InMemorySymbolCatalog(defs), Seed);
        r.IsOk.Should().BeFalse();
        Errors(r.Error!).Should().Contain("trop dense");
    }

    [Fact]
    public void Too_many_index_cells_on_a_folio_are_refused_as_too_large_before_allocation()
    {
        // créneaux de 300 mm : jusqu'à 64 cases par segment ; le refus intervient sur le décompte, sans index construit
        var r = ExchangePlanner.Plan(OnFolio(wires: new[] { Crenel("w", 40_000, 300) }), Catalog(), Seed);
        r.IsOk.Should().BeFalse();
        var errors = Errors(r.Error!);
        errors.Should().Contain("trop étendu").And.NotContain("trop dense");
    }

    [Fact]
    public void Too_many_index_cells_over_all_folios_are_refused_as_too_large()
    {
        int folios = (ExchangeLimits.MaxCells / ExchangeLimits.MaxFolioCells) + 1;
        var p = Empty() with
        {
            Folios = Enumerable.Range(0, folios).Select(i => Folio("f" + i)).ToValueList(),
            Wires = Enumerable.Range(0, folios).Select(i => Crenel("w" + i, ExchangeLimits.MaxFolioCells / 64 - 100, 300, "f" + i)).ToValueList(),
        };
        Errors(Refused(p)).Should().Contain("trop étendu");
    }

    [Fact]
    public void Too_much_potential_work_is_refused_as_too_dense()
    {
        // 66 fils courts par case (3 entrées chacun : segment et deux extrémités = 198 ≤ 200) : chaque extrémité voit 198 candidats
        int n = (ExchangeLimits.MaxNeighbours / (2 * 198)) + 66;
        var wires = Enumerable.Range(0, n).Select(i => Wire("w" + i, new Point2(5 + (i / 66 * 10), 1), new Point2(5 + (i / 66 * 10), 2)));
        Errors(Refused(OnFolio(wires: wires))).Should().Contain("trop dense");
    }

    [Fact]
    public void A_cancelled_plan_throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var act = () => ExchangePlanner.Plan(Sample(), Catalog(), Seed, cts.Token);
        act.Should().Throw<OperationCanceledException>();
    }

    /// <summary>Catalogue qui annule le jeton à son n-ième appel : annulation déterministe en cours de planification.</summary>
    private sealed class CancellingCatalog(ISymbolCatalog inner, CancellationTokenSource cts, int after) : ISymbolCatalog
    {
        private int _calls;
        public IEnumerable<SymbolDefinition> All => inner.All;
        public SymbolDefinition? Find(string key)
        {
            if (++_calls == after) cts.Cancel();
            return inner.Find(key);
        }
    }

    [Fact]
    public void A_plan_cancelled_during_the_admission_control_throws()
    {
        using var cts = new CancellationTokenSource();
        var p = OnFolio(Enumerable.Range(0, 1000).Select(i => Place("p" + i, i * 20, 0)));
        // 1 000 appels pendant les placements, puis la mesure des broches : annulé au début de celle-ci
        var act = () => ExchangePlanner.Plan(p, new CancellingCatalog(Catalog(), cts, 1005), Seed, cts.Token);
        act.Should().Throw<OperationCanceledException>();
        ExchangePlanner.Plan(p, Catalog(), Seed).IsOk.Should().BeTrue();
    }

    [Fact]
    public void Domain_does_not_use_system_xml()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        var sep = Path.DirectorySeparatorChar;
        foreach (var f in Directory.GetFiles(Path.Combine(dir!.FullName, "src", "LammeCAD.Domain"), "*.cs", SearchOption.AllDirectories))
            if (!f.Contains($"{sep}obj{sep}", StringComparison.Ordinal)) File.ReadAllText(f).Contains("System.Xml", StringComparison.Ordinal).Should().BeFalse(f);
    }
}
