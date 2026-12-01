using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Exchange;

public class ExchangeTablesTests
{
    [Fact]
    public void Headers_are_the_canonical_schema_headers_followed_by_sorted_attribute_columns()
    {
        var (es, _) = Golden();
        es = es.Select(e => e is Component { Tag: "K1" } c ? c with { Attributes = ValueMap.Empty.With("Zeta", "1").With("Alpha", "2").With("tagLocked", "true").With("description", "d") } : e).ToList();
        var t = ExchangeTables.Build(ExchangeKind.Components, es, Cat(), Lib);
        t.Columns.Select(c => c.Header).Should().Equal(ExchangeSchema.Columns(ExchangeKind.Components).Select(c => c.Header).Concat(new[] { "Attribut:Alpha", "Attribut:Zeta" }));
        t.Title.Should().Be("Équipements");
    }

    [Fact]
    public void Components_are_sorted_naturally_one_row_per_equipment_with_component_values_first()
    {
        var (es, by) = Golden();
        es.Add(new Component { Id = EntityId.New(), Tag = "K10" });
        var t = ExchangeTables.Build(ExchangeKind.Components, es, Cat(), Lib);
        var rows = ToRows(t);
        rows.Select(r => r[1]).Should().Equal("K1", "K2", "K3", "K10", "M1", "Q1");
        rows.Single(r => r[1] == "K1")[0].Should().Be(by["K1"].Id.ToString());
        rows.Single(r => r[1] == "M1")[0].Should().BeEmpty("équipement sans composant : pas d'identifiant");
        rows.Single(r => r[1] == "K1")[3].Should().Be("CT-09");
        rows.Single(r => r[1] == "M1")[3].Should().Be("REF-INCONNUE");
    }

    [Fact]
    public void Generated_content_is_excluded()
    {
        var (es, by) = Golden();
        es = es.Select(e => e.Id == by["Q1.s"].Id ? (SymbolInstance)e with { Layer = "gen.sld.x" } : e).ToList();
        var rows = ToRows(ExchangeTables.Build(ExchangeKind.Components, es, Cat(), Lib));
        rows.Select(r => r[1]).Should().NotContain("M1x");
    }

    [Fact]
    public void Terminals_are_ordered_by_strip_then_order_with_identifiers_and_labels()
    {
        var (es, by) = Golden();
        var t = ExchangeTables.Build(ExchangeKind.Terminals, es, Cat(), Lib);
        var rows = ToRows(t);
        rows.Select(r => r[1] + ":" + r[2]).Should().Equal("X1:1", "X1:2");
        rows[0][0].Should().Be(by["X1:1"].Id.ToString());
        rows[0][3].Should().Be("traversante");
        t.Rows[0].Cells[4].Number.Should().Be(0m);
    }

    [Fact]
    public void Cables_export_numbers_as_numbers_with_three_decimals_and_link_tags()
    {
        var (es, by) = Golden();
        es.Add(new Cable { Id = EntityId.New(), Tag = "W2", CoreCount = 2, CrossSection = 1.23456, Length = 4.5, To = by["K1"].Id });
        var t = ExchangeTables.Build(ExchangeKind.Cables, es, Cat(), Lib);
        var w2 = t.Rows.Single(r => r.Cells[1].Text == "W2");
        w2.Cells[5].Should().Be(new ReportValue("1.235", 1.235m));
        w2.Cells[7].Should().Be(new ReportValue("4.5", 4.5m));
        w2.Cells[10].Text.Should().Be("K1");
        w2.Cells[9].Text.Should().BeEmpty();
    }

    [Fact]
    public void Articles_are_those_referenced_by_the_project_and_found_in_the_catalog_with_unit_price()
    {
        var (es, _) = Golden();
        var t = ExchangeTables.Build(ExchangeKind.Articles, es, Cat(), Lib);
        var refs = ToRows(t).Select(r => r[0]).ToList();
        refs.Should().Equal("CAB-3G2.5", "CT-09", "MPCB-10", "TB-2.5");
        t.Rows.Single(r => r.Cells[0].Text == "TB-2.5").Cells[7].Should().Be(new ReportValue("0.85", 0.85m));
        ExchangeTables.Build(ExchangeKind.Articles, es, null, Lib).Rows.Should().BeEmpty();
    }

    [Fact]
    public void Null_or_duplicate_entities_are_refused()
    {
        var (es, _) = Golden();
        FluentActions.Invoking(() => ExchangeTables.Build(ExchangeKind.Cables, es.Append(es[0]), null, null)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ExchangeTables.Build(ExchangeKind.Cables, es.Append(null!), null, null)).Should().Throw<ArgumentException>();
    }
}
