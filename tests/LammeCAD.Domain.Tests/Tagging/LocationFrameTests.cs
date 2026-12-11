using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

public class LocationFrameTests
{
    private static GraphicShape Frame(Folio f, string? location, double x0, double y0, double x1, double y1) => new()
    {
        Id = EntityId.New(), FolioId = f.Id, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(x0, y0), new Point2(x1, y1)), Location = location,
        Stroke = new Stroke(0.35, 0xFF1E5AA8, DashStyle.DashDot),
    };

    [Fact]
    public void Innermost_frame_wins_and_plain_rectangles_are_ignored()
    {
        var f = F(1);
        var big = Frame(f, "EXT", 0, 0, 400, 200);
        var small = Frame(f, "POMPE", 100, 20, 180, 80);
        var plain = Frame(f, null, 0, 0, 50, 50);
        var corners = Frame(f, "INV", 300, 150, 250, 100);   // coins dans l'ordre inverse
        var all = new[] { big, small, plain, corners };
        LocationFrames.Find(all, new Point2(120, 50))!.Location.Should().Be("POMPE");
        LocationFrames.Find(all, new Point2(10, 10))!.Location.Should().Be("EXT", "un rectangle sans localisation n'est pas un cadre");
        LocationFrames.Find(all, new Point2(275, 125))!.Location.Should().Be("INV");
        LocationFrames.Find(all, new Point2(500, 10)).Should().BeNull();
        plain.IsLocationFrame.Should().BeFalse();
        (small with { Kind = ShapeKind.Line }).IsLocationFrame.Should().BeFalse();
    }

    [Fact]
    public void Iec81346_location_priority_is_device_then_frame_then_folio_then_project()
    {
        var f1 = F(1); var f2 = F(2);
        var p = Project(("tag.scheme", "iec81346"), ("tag.location", "A1"), ($"tag.folio.{f2.Id}.location", "B2"));
        var inFrame = S(f1, Coil, 2, y: 50);
        var own = S(f1, Coil, 3, y: 50, attrs: ValueMap.Empty.With(TagEngine.LocationAttribute, "L9"));
        var outside = S(f1, Coil, 15, y: 150);
        var onF2 = S(f2, Coil, 2, y: 50);
        var frame = Frame(f1, "EXT", 0, 0, ColX(5), 100);
        var es = new List<Entity> { p, f1, f2, inFrame, own, outside, onF2, frame };
        var t = TagsAfter(TagEngine.Plan(es, Catalog), es);
        (t[inFrame.Id], t[own.Id], t[outside.Id], t[onF2.Id]).Should().Be(("+EXT-K1", "+L9-K1", "+A1-K1", "+B2-K1"));

        var model = DeviceModel.Build(es, Catalog);
        var s = TagSettings.FromSettings(p.Settings);
        TagEngine.EffectiveLocation(model.DeviceOf(inFrame.Id)!, s, model).Should().Be(("EXT", LocationSource.Frame));
        TagEngine.EffectiveLocation(model.DeviceOf(own.Id)!, s, model).Should().Be(("L9", LocationSource.Device));
        TagEngine.EffectiveLocation(model.DeviceOf(outside.Id)!, s, model).Should().Be(("A1", LocationSource.Project));
        TagEngine.EffectiveLocation(model.DeviceOf(onF2.Id)!, s, model).Should().Be(("B2", LocationSource.Folio));
    }

    [Fact]
    public void Location_field_is_not_written_for_plain_shapes()
    {
        var f = F(1);
        DomainJson.Serialize(Frame(f, null, 0, 0, 10, 10)).Should().NotContain("Location");
        var json = DomainJson.Serialize(Frame(f, "EXT", 0, 0, 10, 10));
        ((GraphicShape)DomainJson.Deserialize(json)).Location.Should().Be("EXT");
    }
}
