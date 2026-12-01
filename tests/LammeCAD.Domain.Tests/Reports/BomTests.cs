using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Reports;

public class BomTests
{
    [Fact]
    public void Golden_bom_groups_identical_contactors_and_flags_unknown_and_obsolete_articles()
    {
        var (es, by) = Golden();
        var bom = BomBuilder.Build(es, Lib, Cat());

        bom.Lines.Select(l => (l.Reference, l.Quantity, l.Status, l.TotalPrice)).Should().Equal(
            ("CAB-3G2.5", 12.5m, BomStatus.Ok, 26.25m),
            ("CT-09", 3m, BomStatus.Ok, 76.20m),
            ("MPCB-10", 1m, BomStatus.Obsolete, 48m),
            ("REF-INCONNUE", 1m, BomStatus.Unknown, (decimal?)null),
            ("SUP-1", 3m, BomStatus.Ok, 15m),
            ("TB-2.5", 2m, BomStatus.Ok, 1.70m));
        var ct = bom.Lines.Single(l => l.Key == "CT-09");
        ct.Tags.Should().Equal("K1", "K2", "K3");
        ct.Folios.Should().Equal("1");
        ct.Sources.Should().HaveCount(3);
        bom.Lines.Single(l => l.Key == "TB-2.5").Tags.Should().Equal("X1:1", "X1:2");
        bom.Lines.Single(l => l.Key == "CAB-3G2.5").Unit.Should().Be(ArticleUnit.Meter);
        bom.Total.Should().Be(167.15m);
        bom.UnpricedLines.Should().Be(1);
    }

    [Fact]
    public void Bom_report_sorts_by_manufacturer_then_reference_and_totals_equal_the_lines()
    {
        var (es, _) = Golden();
        var t = ReportEngine.Run(es, Lib, Cat(), null, null, ReportTemplates.Bom);

        t.Rows.Select(r => r.Cells[0].Text).Should().Equal("REF-INCONNUE", "CT-09", "MPCB-10", "SUP-1", "TB-2.5", "CAB-3G2.5");
        var unknown = t.Rows[0];
        unknown.Flags.Should().HaveFlag(ReportRowFlags.Unknown);
        unknown.Cells[8].Text.Should().Be("inconnu");
        unknown.Cells[6].Should().Be(ReportValue.Blank, "prix inconnu : cellule vide, jamais 0");
        t.Rows[2].Flags.Should().HaveFlag(ReportRowFlags.Obsolete);
        t.Rows[1].Cells[5].Text.Should().Be("K1, K2, K3");
        t.Rows[1].Cells[6].Text.Should().Be("25.40");
        t.Totals[7]!.Value.Number.Should().Be(167.15m);
        t.Totals[7]!.Value.Text.Should().Be("167.15");
        t.Totals[3].Should().BeNull("pas de total des quantités : il additionnerait pièces et mètres");
        t.Totals[0].Should().BeNull();
    }

    [Fact]
    public void Occurrence_filters_apply_before_grouping()
    {
        var (es, _) = Golden();
        var def = ReportTemplates.Bom with { Filters = ValueList.Of(new ReportFilter("folio", FilterOperator.Equals, "1")) };
        var t = ReportEngine.Run(es, Lib, Cat(), null, null, def);
        // folio 1 : K1..K3 (ancres : bobines sur F1), Q1, M1, borne X1:1 ; X1:2 et le câble ne sont pas dessinés
        t.Rows.Select(r => r.Cells[0].Text).Should().BeEquivalentTo("REF-INCONNUE", "CT-09", "MPCB-10", "SUP-1", "TB-2.5");
        t.Rows.Single(r => r.Cells[0].Text == "TB-2.5").Cells[3].Number.Should().Be(1);

        var post = ReportTemplates.Bom with { Filters = ValueList.Of(new ReportFilter("status", FilterOperator.NotBlank)) };
        ReportEngine.Run(es, Lib, Cat(), null, null, post).Rows.Select(r => r.Cells[0].Text).Should().Equal("REF-INCONNUE", "MPCB-10");

        var maker = ReportTemplates.Bom with { Filters = ValueList.Of(new ReportFilter("manufacturer", FilterOperator.In, "fabricant b|FABRICANT C")) };
        ReportEngine.Run(es, Lib, Cat(), null, null, maker).Rows.Select(r => r.Cells[0].Text).Should().Equal("TB-2.5", "CAB-3G2.5");
    }

    [Fact]
    public void Quantity_prefix_and_multiple_references_are_counted()
    {
        var f = F(1);
        var c = new Component { Id = EntityId.New(), Tag = "K9", ArticleRef = "2*TB-2.5; CT-09" };
        var es = new List<Entity> { f, c, S(f, Coil, 10, 10, component: c.Id) };
        var bom = BomBuilder.Build(es, Lib, Cat());
        bom.Lines.Select(l => (l.Key, l.Quantity)).Should().Equal(("CT-09", 1m), ("SUP-1", 1m), ("TB-2.5", 2m));
    }

    [Fact]
    public void Symbol_attributes_count_once_per_device_and_component_reference_prevails()
    {
        var f = F(1);
        var attrs = ValueMap.Empty.With("article", "TB-2.5");
        // K5 sans composant : bobine + contact portant le même attribut → une seule fois
        var es = new List<Entity> { f, S(f, Coil, 10, 10, "K5", attrs: attrs), S(f, No, 50, 10, "K5", attrs: attrs) };
        var c = new Component { Id = EntityId.New(), Tag = "K6", ArticleRef = "CT-09" };
        es.AddRange(new Entity[] { c, S(f, Coil, 90, 10, component: c.Id, attrs: attrs) });
        var bom = BomBuilder.Build(es, Lib, Cat());
        bom.Lines.Single(l => l.Key == "TB-2.5").Quantity.Should().Be(1);
        bom.Lines.Single(l => l.Key == "CT-09").Quantity.Should().Be(1);
    }

    [Fact]
    public void Component_without_drawing_and_terminal_symbol_attribute_are_counted_without_double_counting()
    {
        var f = F(1);
        var spare = new Component { Id = EntityId.New(), Tag = "K99", ArticleRef = "CT-09" };
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X2" };
        var ts = S(f, Term, 10, 10, attrs: ValueMap.Empty.With("article", "TB-2.5"));
        var t = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", ArticleRef = "TB-2.5", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(ts.Id) }) };
        var loose = S(f, Term, 50, 10, attrs: ValueMap.Empty.With("article", "TB-2.5"));
        var bom = BomBuilder.Build(new List<Entity> { f, spare, strip, ts, t, loose }, Lib, Cat());
        bom.Lines.Single(l => l.Key == "CT-09").Tags.Should().Equal("K99");
        bom.Lines.Single(l => l.Key == "TB-2.5").Quantity.Should().Be(2, "borne (référence de la borne) + symbole de borne libre ; le symbole lié à la borne n'est pas recompté");
    }

    [Fact]
    public void Comparer_reports_added_removed_and_changed_lines_with_quantity_and_price_variation()
    {
        var (es, by) = Golden();
        var cat = Cat();
        var before = BomBuilder.Build(es, Lib, cat);
        var after = es.Where(e => e.Id != by["M1"].Id).Select(e => e.Id == by["K3"].Id ? ((Component)e) with { ArticleRef = "" } : e).ToList();
        var c = new Component { Id = EntityId.New(), Tag = "Q2", ArticleRef = "MPCB-10N" };
        after.AddRange(new Entity[] { c, S((Folio)by["F1"], Dev, 220, 60, component: c.Id) });
        var diff = BomComparer.Compare(before, BomBuilder.Build(after, Lib, cat));

        diff.Lines.Select(l => (l.Key, l.Kind, l.DeltaQuantity, l.DeltaTotal)).Should().Equal(
            ("CT-09", BomChangeKind.Changed, -1m, -25.40m),
            ("MPCB-10N", BomChangeKind.Added, 1m, 51m),
            ("REF-INCONNUE", BomChangeKind.Removed, -1m, 0m),
            ("SUP-1", BomChangeKind.Changed, -1m, -5m));
        diff.Lines[0].TagsRemoved.Should().Equal("K3");
        diff.DeltaTotal.Should().Be(diff.Lines.Sum(l => l.DeltaTotal)).And.Be(20.60m);
        BomComparer.Compare(before, before).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Price_change_in_catalog_is_a_changed_line()
    {
        var (es, _) = Golden();
        var a = Cat();
        var b = Cat();
        b.Upsert(b.Find("TB-2.5")! with { Price = 0.95m });
        var diff = BomComparer.Compare(BomBuilder.Build(es, Lib, a), BomBuilder.Build(es, Lib, b));
        diff.Lines.Should().ContainSingle().Which.Should().Match<BomDiffLine>(l => l.Key == "TB-2.5" && l.DeltaQuantity == 0 && l.DeltaTotal == 0.20m);
    }
}
