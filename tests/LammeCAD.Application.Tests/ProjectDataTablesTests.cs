using FluentAssertions;
using LammeCAD.Application.DataExplorer;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Explorateur de données du projet : tableaux, filtre, modification en masse en une étape d'annulation, refus sans effet.</summary>
public class ProjectDataTablesTests
{
    private static (TestEnv T, Component K1, Component K2, SymbolInstance S1, Wire W1, Wire W2) Scene()
    {
        var t = new TestEnv();
        var k1 = t.Add(new Component { Id = EntityId.New(), Tag = "-K1" });
        var k2 = t.Add(new Component { Id = EntityId.New(), Tag = "-K2", ArticleRef = "A-1" });
        var s1 = t.Add(new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = TestEnv.SymKey, Position = new Point2(100, 100), ComponentId = k1.Id });
        var w1 = t.Wire(0, (0, 0), (10, 0));
        var w2 = t.Wire(0, (0, 20), (10, 20));
        return (t, k1, k2, s1, w1, w2);
    }

    [Fact]
    public void Rows_list_the_project_data_sorted_with_the_element_to_show()
    {
        var (t, k1, k2, s1, w1, _) = Scene();
        var comps = ProjectDataTables.Rows(t.Doc, DataTableKind.Components);
        comps.Select(r => r.Cells[0]).Should().Equal("-K1", "-K2");
        comps[0].Drawn.Should().Be(s1.Id);
        comps[0].Cells[^1].Should().Be("1");
        comps[1].Drawn.Should().BeNull("composant sans symbole");
        comps[1].Cells[2].Should().Be("A-1");
        ProjectDataTables.Rows(t.Doc, DataTableKind.Wires).Should().HaveCount(2).And.Contain(r => r.Id == w1.Id && r.Drawn == w1.Id);
        ProjectDataTables.Columns(DataTableKind.Components).Should().HaveCount(comps[0].Cells.Count);
        foreach (var k in Enum.GetValues<DataTableKind>())
            foreach (var r in ProjectDataTables.Rows(t.Doc, k)) r.Cells.Should().HaveCount(ProjectDataTables.Columns(k).Count);
        comps[0].Matches("k1").Should().BeTrue();
        comps[0].Matches("zzz").Should().BeFalse();
        comps[0].Matches("  ").Should().BeTrue();
    }

    [Fact]
    public void Bulk_edit_is_one_undo_step()
    {
        var (t, k1, k2, _, _, _) = Scene();
        int steps = t.Doc.UndoHistory.Count;
        ProjectDataTables.Apply(t.Doc, DataTableKind.Components, new[] { k1.Id, k2.Id }, "article", " REF-9 ").Should().BeNull();
        t.Doc.Get<Component>(k1.Id)!.ArticleRef.Should().Be("REF-9");
        t.Doc.Get<Component>(k2.Id)!.ArticleRef.Should().Be("REF-9");
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.Undo();
        t.Doc.Get<Component>(k1.Id)!.ArticleRef.Should().BeNull();
        t.Doc.Get<Component>(k2.Id)!.ArticleRef.Should().Be("A-1");

        ProjectDataTables.Apply(t.Doc, DataTableKind.Components, new[] { k1.Id }, ProjectDataTables.Description, "Contacteur pompe").Should().BeNull();
        ProjectDataTables.Rows(t.Doc, DataTableKind.Components)[0].Cells[3].Should().Be("Contacteur pompe");
    }

    [Fact]
    public void A_refused_value_changes_nothing()
    {
        var (t, _, _, _, w1, w2) = Scene();
        int steps = t.Doc.UndoHistory.Count;
        ProjectDataTables.Apply(t.Doc, DataTableKind.Wires, new[] { w1.Id, w2.Id }, "color", "pas-une-couleur").Should().NotBeNull();
        ProjectDataTables.Apply(t.Doc, DataTableKind.Wires, new[] { w1.Id }, "folio", "x").Should().Contain("non modifiable");
        ProjectDataTables.Apply(t.Doc, DataTableKind.Wires, new[] { EntityId.New() }, "number", "1").Should().NotBeNull();
        t.Doc.UndoHistory.Count.Should().Be(steps);
        t.Doc.Get<Wire>(w1.Id).Should().Be(w1);

        ProjectDataTables.Apply(t.Doc, DataTableKind.Wires, new[] { w1.Id, w2.Id }, "number", "101").Should().BeNull();
        t.Doc.Get<Wire>(w2.Id)!.Number.Should().Be("101");
        t.Doc.Get<Wire>(w2.Id)!.NumberLocked.Should().BeTrue("numéro saisi à la main : verrouillé contre la renumérotation");
    }

    [Fact]
    public void Terminal_and_cable_values_are_parsed()
    {
        var t = new TestEnv();
        var strip = t.Add(new TerminalStrip { Id = EntityId.New(), Tag = "X1" });
        var term = t.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1" });
        var cable = t.Add(new Cable { Id = EntityId.New(), Tag = "W1" });
        ProjectDataTables.Apply(t.Doc, DataTableKind.Terminals, new[] { term.Id }, "reserved", "oui").Should().BeNull();
        t.Doc.Get<Terminal>(term.Id)!.Reserved.Should().BeTrue();
        ProjectDataTables.Rows(t.Doc, DataTableKind.Terminals)[0].Cells[4].Should().Be(ProjectDataTables.Yes);
        ProjectDataTables.Apply(t.Doc, DataTableKind.Terminals, new[] { term.Id }, "reserved", "peut-être").Should().NotBeNull();
        ProjectDataTables.Apply(t.Doc, DataTableKind.Cables, new[] { cable.Id }, "length", "12,5").Should().BeNull();
        t.Doc.Get<Cable>(cable.Id)!.Length.Should().Be(12.5);
        ProjectDataTables.Apply(t.Doc, DataTableKind.Cables, new[] { cable.Id }, "length", "-3").Should().NotBeNull();
        t.Doc.Get<Cable>(cable.Id)!.Length.Should().Be(12.5);
    }
}
