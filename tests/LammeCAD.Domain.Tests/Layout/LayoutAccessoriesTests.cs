using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Règles pures des accessoires à rôle : points de la barrette PE, encombrement, report plaque → porte, lecture du lien poignée → sectionneur.</summary>
public class LayoutAccessoriesTests
{
    [Theory]
    [InlineData(0, 1, 1, 4)]
    [InlineData(5, 1, 1, 10)]
    [InlineData(10, 2, 2, 18)]
    public void Earth_points_cover_incoming_doors_plates_and_pe_cables_plus_reserve(int cables, int doors, int plates, int expected) =>
        LayoutAccessories.SuggestEarthPoints(cables, doors, plates).Should().Be(expected);

    [Fact]
    public void Earth_bar_size_follows_points_and_pitch_within_bounds()
    {
        LayoutAccessories.EarthBarSize(10, 10).Width.Should().Be(120);
        ((Action)(() => LayoutAccessories.EarthBarSize(0, 10))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => LayoutAccessories.EarthBarSize(10, 1))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void A_plate_point_is_carried_onto_the_door_through_the_centred_plate_and_the_door_position()
    {
        var enc = new Enclosure { Id = EntityId.New(), Width = 800, Height = 1000, Depth = 300, PlateWidth = 700, PlateHeight = 900 };
        LayoutAccessories.PlateToDoor(enc, 1, 1, new Point2(100, 200)).Should().Be(new Point2(150, 250));
        var twoDoors = enc with { Attributes = enc.WithDoorSize(2, 400, 1000) };
        twoDoors = twoDoors with { Doors = 2, Attributes = twoDoors.WithDoorPosition(2, 400, 0) };
        LayoutAccessories.PlateToDoor(twoDoors, 1, 2, new Point2(500, 200)).Should().Be(new Point2(150, 250));
    }

    [Fact]
    public void Only_role_accessories_are_recognised_and_the_handle_link_is_read_back()
    {
        var target = EntityId.New();
        var handle = new LayoutItem
        {
            Id = EntityId.New(), EnclosureId = EntityId.New(), Kind = LayoutItemKind.Accessory, Size = new LammeCAD.Domain.Articles.Dimensions(60, 60, 30),
            Attributes = ValueMap.Empty.With(LayoutAccessories.RoleKey, LayoutAccessories.Handle).With(LayoutAccessories.HandleOfKey, target.Value.ToString()),
        };
        LayoutAccessories.IsHandle(handle).Should().BeTrue();
        LayoutAccessories.HandleTarget(handle).Should().Be(target);
        LayoutAccessories.IsHandle(handle with { Kind = LayoutItemKind.Rail }).Should().BeFalse("seul un accessoire porte un rôle");
        LayoutAccessories.HandleTarget(handle with { Attributes = handle.Attributes.With(LayoutAccessories.HandleOfKey, "x") }).Should().BeNull();
    }
}
