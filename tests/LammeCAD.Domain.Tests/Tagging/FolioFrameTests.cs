using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using Xunit;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>B1 (revue P4) : la grille de repérage doit coïncider avec le cadre imprimé.</summary>
public class FolioFrameTests
{
    public static TheoryData<double, double, int, int> Formats => new()
    {
        { 420, 297, 20, 8 },     // A3 paysage (défaut)
        { 297, 210, 12, 6 },     // A4 paysage
        { 210, 297, 6, 10 },     // A4 portrait
        { 1189, 841, 40, 20 },   // A0
        { 420, 297, 7, 3 },      // colonnes/rangées personnalisées
        { 420, 297, 0, 30 },     // colonnes nulles (une seule), > 26 rangées
        { 841, 594, 33, 1 },     // A1, rangée unique
    };

    /// <summary>
    /// Reproduction littérale de <c>SceneRenderer.DrawFrame</c> (Rendering) au moment de la revue :
    /// inner = 15, cols = max(1, Columns), cw = (Width − 2·inner) / cols, colonne i tracée de inner + i·cw à inner + (i+1)·cw,
    /// libellé (i + 1) ; idem rangées, libellé 'A' + j (j &lt; 26).
    /// </summary>
    [Theory, MemberData(nameof(Formats))]
    public void Every_point_inside_a_printed_cell_is_located_in_that_cell(double w, double h, int columns, int rows)
    {
        var f = new Folio { Id = EntityId.New(), Number = 4, Width = w, Height = h, Columns = columns, Rows = rows };
        double inner = 15;
        int cols = Math.Max(1, f.Columns), rws = Math.Max(1, f.Rows);
        double cw = (f.Width - (2 * inner)) / cols, rh = (f.Height - (2 * inner)) / rws;
        var frame = FolioFrame.Of(f);
        (frame.Columns, frame.Rows, frame.ColumnWidth, frame.RowHeight).Should().Be((cols, rws, cw, rh));

        for (int i = 0; i < cols; i++)
        {
            double x0 = inner + (i * cw);
            FolioFrame.ColumnLabel(i + 1).Should().Be((i + 1).ToString());
            frame.ColumnX(i + 1).Should().Be(x0);
            foreach (var t in new[] { 0.0, 0.001, 0.25, 0.5, 0.75, 0.999 })
            {
                var x = x0 + (t * cw);
                FolioGrid.Locate(f, f.Id, new Point2(x, inner + (rh / 2))).Column.Should().Be(i + 1, $"x = {x} est dans la colonne imprimée {i + 1}");
            }
        }
        for (int j = 0; j < rws; j++)
        {
            double y0 = inner + (j * rh);
            if (j < 26) FolioFrame.RowLabel(j + 1).Should().Be(((char)('A' + j)).ToString());
            foreach (var t in new[] { 0.0, 0.001, 0.5, 0.999 })
            {
                var loc = FolioGrid.Locate(f, f.Id, new Point2(inner + (cw / 2), y0 + (t * rh)));
                loc.Row.Should().Be(j + 1);
                loc.RowLetter.Should().Be(FolioFrame.RowLabel(j + 1));
            }
        }
        for (int i = 1; i <= cols; i += Math.Max(1, cols / 5))
            for (int j = 1; j <= rws; j += Math.Max(1, rws / 5))
            {
                var cell = frame.Cell(i, j);
                cell.Should().Be(new Rect2(inner + ((i - 1) * cw), inner + ((j - 1) * rh), cw, rh));
                frame.Locate(cell.Center).Should().Be((i, j));
            }
    }

    [Theory, MemberData(nameof(Formats))]
    public void Points_outside_the_inner_frame_take_the_nearest_column_and_row(double w, double h, int columns, int rows)
    {
        var frame = new FolioFrame(w, h, columns, rows);
        frame.Locate(new Point2(12, 12)).Should().Be((1, 1));                       // entre les deux cadres
        frame.Locate(new Point2(-50, 0)).Should().Be((1, 1));                       // hors feuille
        frame.Locate(new Point2(w - 12, h - 1)).Should().Be((frame.Columns, frame.Rows));
        frame.Locate(new Point2(w + 100, 20)).Should().Be((frame.Columns, 1));
        frame.Outer.Should().Be(new Rect2(10, 10, w - 20, h - 20));
        frame.Inner.Should().Be(new Rect2(15, 15, w - 30, h - 30));
    }

    [Fact]
    public void Degenerate_frame_and_non_finite_points_give_cell_1()
    {
        new FolioFrame(25, 297, 20, 8).ColumnAt(20).Should().Be(1);                // zone de repérage de largeur ≤ 0
        new FolioFrame(double.NaN, 297, 20, 8).ColumnAt(20).Should().Be(1);
        new FolioFrame(420, 297, 20, 8).Locate(new Point2(double.NaN, double.NegativeInfinity)).Should().Be((1, 1));
    }

    [Theory]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(52, "AZ")]
    [InlineData(53, "BA")]
    [InlineData(702, "ZZ")]
    [InlineData(703, "AAA")]
    [InlineData(0, "0")]
    public void Row_labels(int row, string label) => FolioFrame.RowLabel(row).Should().Be(label);

    [Fact]
    public void Review_scenario_P1_symbol_at_25_40_is_column_1_row_A()
    {
        var f = new Folio { Id = EntityId.New(), Number = 3 };
        var l = FolioGrid.Locate(f, f.Id, new Point2(25, 40));
        (l.Column, l.RowLetter).Should().Be((1, "A"));
    }
}
