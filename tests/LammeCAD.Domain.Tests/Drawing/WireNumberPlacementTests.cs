using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Revue P20 I5 et M1 : numéro de fil écarté des jonctions et extrémités ; libellés des symboles de borne liés.</summary>
public class WireNumberPlacementTests
{
    private static readonly EntityId Folio = EntityId.New();

    private static Wire W(params (double X, double Y)[] p) =>
        new() { Id = EntityId.New(), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList(), Number = "1" };

    [Fact]
    public void Number_stays_at_the_middle_when_no_node_is_near()
    {
        var w = W((0, 0), (0, 40));
        var n = DrawPlacement.WireNumber(w, new WireNodes(new[] { w }))!.Value;
        n.Position.Should().Be(DrawPlacement.WireNumber(w)!.Value.Position, "aucun changement des folios existants sans nœud au milieu");
        n.Position.Y.Should().BeApproximately(20.8, 1e-9);
    }

    [Fact]
    public void The_column_band_frame_has_numbered_columns_on_top_and_no_rows_and_the_grid_is_unchanged()
    {
        var f = new Folio { Id = Folio, Name = "1", Number = 1 };
        var info = new ProjectInfo { Id = EntityId.New(), Name = "p", Settings = ValueMap.Empty.With(FolioFrameStyles.SettingKey, "Columns") };
        var grid = DrawPlacement.Frame(f).OfType<DrawText>().Select(t => t.Text).ToList();
        var band = DrawPlacement.Frame(f, info).OfType<DrawText>().ToList();
        var fr = LammeCAD.Domain.Geometry.FolioFrame.Of(f);

        grid.Should().Contain("A", "défaut historique : rangées repérées");
        band.Select(t => t.Text).Should().Equal(Enumerable.Range(1, fr.Columns).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "une case numérotée par colonne, aucune rangée");
        band.Should().OnlyContain(t => t.Position.Y > LammeCAD.Domain.Geometry.FolioFrame.OuterMargin && t.Position.Y <= LammeCAD.Domain.Geometry.FolioFrame.InnerMargin, "dans la bande du haut");
        FolioFrameStyles.Of(f with { Properties = ValueMap.Empty.With(FolioFrameStyles.SettingKey, "Grid") }, info).Should().Be(FolioFrameStyle.Grid, "le folio prime sur le projet");
        FolioFrameStyles.Of(f, null).Should().Be(FolioFrameStyle.Grid, "projets existants inchangés");
    }

    [Fact]
    public void Number_avoids_the_contact_table_under_a_coil()
    {
        var w = W((0, 10), (0, 30));                                  // conducteur de A2, milieu (0, 20) sous le tableau
        var table = new Rect2(-0.5, 10, 25, 14);                       // zone d'un tableau de contacts (axe compris)
        var nodes = new WireNodes(new[] { w }).WithZones(new[] { table });
        var n = DrawPlacement.WireNumber(w, nodes)!.Value;
        var foot = new Point2(n.Position.X - 0.8, n.Position.Y - 0.8);
        table.Contains(foot).Should().BeFalse("le numéro ne tombe plus sous le tableau de contacts");
        nodes.Nearest(foot).Should().BeGreaterThan(0);
    }

    [Fact]
    public void Number_slides_away_from_a_junction_at_the_middle()
    {
        var w = W((0, 30), (0, 45));
        var branch = W((0, 35), (15, 35), (15, 40));
        var nodes = new WireNodes(new[] { w, branch });
        var n = DrawPlacement.WireNumber(w, nodes)!.Value;
        var foot = new Point2(n.Position.X - 0.8, n.Position.Y - 0.8);
        foot.DistanceTo(new Point2(0, 35)).Should().BeGreaterThanOrEqualTo(DrawPlacement.WireNumberClearance - 1e-9);
        nodes.Nearest(foot).Should().BeGreaterThanOrEqualTo(DrawPlacement.WireNumberClearance - 1e-9);
    }

    [Fact]
    public void Linked_terminal_symbols_show_the_full_designation_once_and_the_number_on_the_others()
    {
        var s1 = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = "t", Tag = "-X1" };
        var s2 = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = "t" };
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "-X1" };
        var t1 = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "4", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s1.Id) }) };
        var t2 = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "5", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s2.Id) }) };
        var labels = DrawPlacement.TerminalLabels(new Entity[] { s1, s2, strip, t1, t2 });
        labels[s1.Id].Should().Be("-X1:4");
        labels[s2.Id].Should().Be(":5");
    }
}
