using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

/// <summary>Le cartouche n'est pas une zone de dessin : points, symboles posés et symboles déplacés en sont repoussés.</summary>
public class TitleBlockKeepOutTests
{
    private static Rect2 TitleBlock(TestEnv t)
    {
        var f = t.Doc.Get<Folio>(t.Folio)!;
        return DrawingZone.TitleBlockBounds(TitleBlocks.Resolve(t.Doc.Info, f, Array.Empty<TitleBlockDefinition>()), f.Width, f.Height);
    }

    [Fact]
    public void Snapped_points_never_fall_inside_the_title_block()
    {
        var t = new TestEnv();
        var tb = TitleBlock(t);
        var inside = tb.Center;
        var s = t.Snapper.Snap(inside, t.Folio);
        DrawingZone.Overlaps(new Rect2(s.Point.X, s.Point.Y, 0, 0), tb).Should().BeFalse();
        (s.Point.X % 5).Should().BeApproximately(0, 1e-9);
        (s.Point.Y % 5).Should().BeApproximately(0, 1e-9);

        t.Snapper.KeepOutEnabled = false;
        DrawingZone.Overlaps(new Rect2(t.Snapper.Snap(inside, t.Folio).Point.X, t.Snapper.Snap(inside, t.Folio).Point.Y, 0, 0), tb).Should().BeTrue("exclusion désactivable");
    }

    [Fact]
    public void An_inserted_symbol_body_stays_out_of_the_title_block()
    {
        var t = new TestEnv();
        var tb = TitleBlock(t);
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        Click(tool, tb.Center.X, tb.Y - 3);   // broche basse dans le cartouche
        var s = t.Of<SymbolInstance>().Single();
        DrawingZone.Overlaps(EntityGeometry.SymbolBounds(s, t.Catalog), tb).Should().BeFalse();
    }

    [Fact]
    public void Moving_a_symbol_into_the_title_block_stops_above_it()
    {
        var t = new TestEnv();
        var tb = TitleBlock(t);
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        Click(tool, 300, 150);
        var s = t.Of<SymbolInstance>().Single();
        t.Selection.Set(new[] { s.Id });
        var select = new SelectTool(t.Ctx);
        Drag(select, s.Position.X, s.Position.Y, s.Position.X, tb.Center.Y);
        var moved = t.Doc.Get<SymbolInstance>(s.Id)!;
        moved.Position.Y.Should().BeGreaterThan(150, "le déplacement a bien eu lieu");
        DrawingZone.Overlaps(EntityGeometry.SymbolBounds(moved, t.Catalog), tb).Should().BeFalse();
    }
}
