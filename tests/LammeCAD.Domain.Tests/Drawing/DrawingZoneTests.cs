using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

public class DrawingZoneTests
{
    // A3 paysage 420 × 297, cartouche standard 180 × 28 à 15 mm des bords : x 225…405, y 254…282
    private static readonly Rect2 Inner = new(15, 15, 390, 267);
    private static readonly Rect2 Tb = DrawingZone.TitleBlockBounds(TitleBlocks.Standard, 420, 297);

    [Fact]
    public void Title_block_bounds_match_its_drawing()
    {
        Tb.Should().Be(new Rect2(225, 254, 180, 28));
    }

    [Fact]
    public void A_point_inside_the_title_block_is_pushed_out_by_whole_grid_steps()
    {
        DrawingZone.Constrain(new Point2(300, 255), Inner, Tb, 5).Should().Be(new Point2(300, 250), "au-dessus : plus court");
        DrawingZone.Constrain(new Point2(230, 275), Inner, Tb, 5).Should().Be(new Point2(220, 275), "à gauche : plus court");
        DrawingZone.Constrain(new Point2(300, 254), Inner, Tb, 5).Y.Should().BeLessThan(254, "le bord du cartouche n'est pas admis non plus");
        DrawingZone.Constrain(new Point2(100, 255), Inner, Tb, 5).Should().Be(new Point2(100, 255), "hors cartouche : inchangé");
    }

    [Fact]
    public void A_box_overlapping_the_title_block_moves_entirely_out_and_a_box_touching_it_stays()
    {
        var box = new Rect2(290, 240, 20, 20);   // bas à 260 : empiète de 6 mm
        var d = DrawingZone.Push(box, Inner, Tb, 5);
        d.Should().Be(new Vector2(0, -10));
        DrawingZone.Overlaps(new Rect2(box.X + d.X, box.Y + d.Y, box.Width, box.Height), Tb).Should().BeFalse();
        DrawingZone.Push(new Rect2(290, 234, 20, 20), Inner, Tb, 5).Should().Be(default(Vector2), "bord bas sur le bord du cartouche : admis");
    }

    [Fact]
    public void Inner_frame_clamp_is_optional()
    {
        DrawingZone.Constrain(new Point2(5, 7), Inner, Tb, 5).Should().Be(new Point2(15, 17));
        DrawingZone.Constrain(new Point2(5, 7), Inner, Tb, 5, clampToInner: false).Should().Be(new Point2(5, 7));
    }
}
