using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Navigation;

public class NavigationTests
{
    private static (List<Entity> Es, Dictionary<string, Entity> By) Project()
    {
        var (es, by) = Golden();
        var f2 = (Folio)by["F2"];
        var outS = S((Folio)by["F1"], OffOut, 400, 200, attrs: ValueMap.Empty.With("label", "L+"));
        var inS = S(f2, OffIn, 20, 200, attrs: ValueMap.Empty.With("label", "L+"));
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var mod = new IoModule { Id = EntityId.New(), PlcId = plc.Id };
        var ioSym = S(f2, Dev, 300, 100, "B1");
        var pt = new IoPoint { Id = EntityId.New(), ModuleId = mod.Id, Address = "%IX0.0", Symbol = new SymbolLink(ioSym.Id) };
        var core = new CableCore { Id = EntityId.New(), CableId = by["W1"].Id, Index = 1, Wire = by["wire"].Id };
        es.AddRange(new Entity[] { outS, inS, plc, mod, ioSym, pt, core });
        by["out"] = outS; by["in"] = inS; by["io"] = pt; by["ioSym"] = ioSym; by["core"] = core;
        return (es, by);
    }

    [Fact]
    public void GoTo_resolves_every_kind_of_designation()
    {
        var (es, by) = Project();
        var g = new GoToResolver(es, Lib, Pots(es));
        NavigationTarget One(string text) => g.Resolve(text).Should().ContainSingle().Subject;

        One("2").Should().Match<NavigationTarget>(t => t.Kind == NavigationKind.Folio && t.FolioId == by["F2"].Id && t.Entity == null);
        One("k2").Should().Match<NavigationTarget>(t => t.Kind == NavigationKind.Device && t.Entity == by["K2.coil"].Id && t.Bounds != null);
        One("x1:1").Entity.Should().Be(by["X1:1.s"].Id);
        g.Resolve("X1:2").Should().BeEmpty("borne non dessinée : rien à afficher");
        One("X1").Kind.Should().Be(NavigationKind.TerminalStrip);
        g.Resolve("101").Select(t => t.Kind).Should().Equal(NavigationKind.Wire);
        One("w1").Should().Match<NavigationTarget>(t => t.Kind == NavigationKind.Cable && t.Entity == by["wire"].Id);
        One("%ix0.0").Entity.Should().Be(by["ioSym"].Id);
        var label = g.Resolve("l+");
        label.Select(t => t.Kind).Should().Equal(NavigationKind.OffPage, NavigationKind.OffPage, NavigationKind.Signal);
        label.Take(2).Select(t => t.Entity).Should().Equal(by["out"].Id, by["in"].Id);
        var col = One("/2.3");
        col.FolioId.Should().Be(by["F2"].Id);
        col.Bounds!.Value.X.Should().BeApproximately(15 + (2 * 19.5), 1e-9);
        One("/1").Bounds.Should().BeNull();
        g.Resolve("/9").Should().BeEmpty();
        g.Resolve("  ").Should().BeEmpty();
        g.Resolve(new string('K', 500)).Should().BeEmpty();
        g.Resolve("MP").Should().BeEmpty();
        g.Resolve("K").Select(t => t.Label).Should().Equal("K1", "K2", "K3");
    }

    [Fact]
    public void Data_explorer_views_are_filtered_sorted_and_synchronized()
    {
        var (es, by) = Project();
        var x = DataExplorerModel.Build(es, Lib, Cat(), Pots(es));
        x.View(ExplorerList.Components).Rows.Should().HaveCount(6, "K1-K3, Q1, M1, B1");
        var view = DataExplorerModel.DefaultView(ExplorerList.Components) with
        {
            Columns = ValueList.Of(new ReportColumn("tag"), new ReportColumn("manufacturer")),
            Sort = ValueList.Of(new ReportSort("tag", true)),
            Filters = ValueList.Of(new ReportFilter("manufacturer", FilterOperator.Equals, "fabricant a")),
        };
        x.View(ExplorerList.Components, view).Rows.Select(r => r.Cells[0].Text).Should().Equal("Q1", "K3", "K2", "K1");
        x.View(ExplorerList.Components, search: "inconnue").Rows.Single().Cells[0].Text.Should().Be("M1");
        x.View(ExplorerList.Io).Rows.Single().Cells[2].Text.Should().Be("%IX0.0");
        x.View(ExplorerList.Signals).Rows.Should().NotBeEmpty();
        FluentActions.Invoking(() => x.View(ExplorerList.Wires, ReportTemplates.Cables)).Should().Throw<ArgumentException>();

        var loc = x.Locate(by["W1"].Id);
        loc.Keys.Should().BeEquivalentTo(new[] { ExplorerList.Cables, ExplorerList.Wires });
        x.Locate(by["X1"].Id)[ExplorerList.Terminals].Should().Equal(0, 1);
        x.Locate(by["K1.no"].Id).Keys.Should().Contain(ExplorerList.Components);
    }

    [Fact]
    public void Bulk_edit_plans_valid_changes_and_rejects_the_rest_without_touching_the_document()
    {
        var (es, by) = Project();
        var cat = Cat();
        var rows = new[] { by["K1"].Id, by["K2.coil"].Id, by["W1"].Id, by["wire"].Id, EntityId.New() };
        var plan = BulkEdit.Plan(es, rows, BulkEdit.Article, " MPCB-10 ", cat);
        plan.Changes.Select(c => c.Entity).Should().BeEquivalentTo(new[] { by["K1"].Id, by["K2"].Id, by["W1"].Id }, "symbole rattaché : le composant porte l'article");
        plan.Changes.Should().OnlyContain(c => c.New == "MPCB-10");
        plan.Rejected.Select(r => r.Reason).Should().BeEquivalentTo(new[] { BulkEditRejection.NotEditable, BulkEditRejection.Missing });
        plan.Warnings.Should().Equal("article obsolète : MPCB-10");
        var applied = plan.ApplyTo(es).ToList();
        ((Component)applied.Single(e => e.Id == by["K2"].Id)).ArticleRef.Should().Be("MPCB-10");
        ((Cable)applied.Single(e => e.Id == by["W1"].Id)).Reference.Should().Be("MPCB-10");
        ((Component)es.Single(e => e.Id == by["K2"].Id)).ArticleRef.Should().Be("ct-09", "le plan n'écrit pas dans le document");
        BulkEdit.Plan(applied, rows, BulkEdit.Article, "MPCB-10", cat).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Bulk_edit_tag_rules()
    {
        var (es, by) = Project();
        BulkEdit.Plan(es, new[] { by["K1"].Id, by["K2"].Id }, BulkEdit.Tag, "K7").Rejected.Should().OnlyContain(r => r.Reason == BulkEditRejection.AmbiguousTag);
        var dup = BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Tag, "K2");
        dup.Changes.Should().ContainSingle();
        dup.Warnings.Should().Equal("repère déjà utilisé : K2");
        var locked = es.Select(e => e.Id == by["K1"].Id ? ((Component)e) with { Attributes = ValueMap.Empty.With("tagLocked", "true") } : e).ToList();
        BulkEdit.Plan(locked, new[] { by["K1"].Id }, BulkEdit.Tag, "K9").Rejected.Single().Reason.Should().Be(BulkEditRejection.Locked);
        BulkEdit.Plan(es, new[] { by["K1"].Id, by["K2"].Id }, BulkEdit.Tag, "").Changes.Should().HaveCount(2, "effacer plusieurs repères n'est pas ambigu");
    }

    [Fact]
    public void Bulk_edit_attributes_descriptions_signals_and_invalid_values()
    {
        var (es, by) = Project();
        var p = BulkEdit.Plan(es, new[] { by["K1"].Id, by["X1"].Id, by["M1"].Id }, "attr.couleur", "rouge");
        p.Changes.Should().HaveCount(3);
        var applied = p.ApplyTo(es).ToList();
        ((Component)applied.Single(e => e.Id == by["K1"].Id)).Attributes["couleur"].Should().Be("rouge");
        BulkEdit.Plan(applied, new[] { by["K1"].Id }, "attr.couleur", " ").ApplyTo(applied)
            .OfType<Component>().Single(c => c.Id == by["K1"].Id).Attributes.ContainsKey("couleur").Should().BeFalse();

        BulkEdit.Plan(es, new[] { by["X1"].Id }, BulkEdit.Description, "Bornier puissance").ApplyTo(es)
            .OfType<TerminalStrip>().Single().Description.Should().Be("Bornier puissance");
        BulkEdit.Plan(es, new[] { by["io"].Id }, BulkEdit.Signal, "Marche").ApplyTo(es).OfType<IoPoint>().Single().Signal.Should().Be("Marche");
        BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Article, "x*bad").Rejected.Single().Reason.Should().Be(BulkEditRejection.InvalidValue);
        BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Description, "a\nb").Rejected.Single().Reason.Should().Be(BulkEditRejection.InvalidValue);
        BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Description, new string('a', 1001)).Rejected.Single().Reason.Should().Be(BulkEditRejection.InvalidValue);
        FluentActions.Invoking(() => BulkEdit.Plan(es, new[] { by["K1"].Id }, "Id", "x")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => BulkEdit.Plan(es, new[] { by["K1"].Id }, "attr.", "x")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Io_table_used_by_explorer_matches_domain_io_table()
    {
        var (es, _) = Project();
        var table = IoTable.Build(es, Lib, Pots(es));
        DataExplorerModel.Build(es, Lib, null, Pots(es)).View(ExplorerList.Io).Rows.Select(r => r.Cells[2].Text)
            .Should().Equal(table.Rows.Select(r => r.Address));
    }
}
