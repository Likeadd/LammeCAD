using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>T1 : règles d'intégrité <c>Error()</c> et JSON des 4 entités d'implantation (spec phase 8 § 2).</summary>
public class LayoutEntityTests
{
    private static Enclosure E(Func<Enclosure, Enclosure>? f = null) => f == null ? Cabinet() : f(Cabinet());
    private static LayoutItem Dev(Func<LayoutItem, LayoutItem>? f = null)
    {
        var it = Item(2, Cabinet(), LayoutItemKind.Device, Id(5), 10, 20);
        return f == null ? it : f(it);
    }
    private static LayoutItem Rail(Func<LayoutItem, LayoutItem>? f = null) => f == null ? RailItem(3, Cabinet(), 0, 0) : f(RailItem(3, Cabinet(), 0, 0));

    [Fact]
    public void Valid_entities_have_no_error()
    {
        E().Error().Should().BeNull();
        Dev().Error().Should().BeNull();
        Rail().Error().Should().BeNull();
        new LayoutRules().Error().Should().BeNull();
        new LayoutRules(1000, 1000).Error().Should().BeNull();
        View(4, Cabinet(), Id(900)).Error().Should().BeNull();
        new LayoutDimension { Id = Id(5), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(10, 0) }.Error().Should().BeNull();
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -0.1)]
    [InlineData(1000.1, 0)]
    [InlineData(0, 1001)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void Rules_out_of_range_are_refused(double gap, double margin) => new LayoutRules(gap, margin).Error().Should().NotBeNull();

    [Fact]
    public void Enclosure_rules_are_enforced()
    {
        E(e => e with { Location = null! }).Error().Should().Contain("localisation");
        E(e => e with { Description = null! }).Error().Should().Contain("description");
        foreach (var bad in new[] { 0, -5, double.NaN, double.PositiveInfinity, 100_001 })
        {
            E(e => e with { Width = bad }).Error().Should().NotBeNull($"largeur {bad}");
            E(e => e with { Height = bad }).Error().Should().NotBeNull($"hauteur {bad}");
            E(e => e with { Depth = bad }).Error().Should().NotBeNull($"profondeur {bad}");
        }
        E(e => e with { Width = 100_000, Height = 100_000, Depth = 100_000, PlateWidth = 100_000, PlateHeight = 100_000 }).Error().Should().BeNull();
        E(e => e with { PlateWidth = 0 }).Error().Should().NotBeNull();
        E(e => e with { PlateWidth = 600.1 }).Error().Should().NotBeNull();
        E(e => e with { PlateWidth = 600 }).Error().Should().BeNull();
        E(e => e with { PlateHeight = 800.5 }).Error().Should().NotBeNull();
        E(e => e with { PlateHeight = double.NaN }).Error().Should().NotBeNull();
        E(e => e with { UsableDepth = -1 }).Error().Should().NotBeNull();
        E(e => e with { UsableDepth = 250.1 }).Error().Should().NotBeNull();
        E(e => e with { UsableDepth = 250 }).Error().Should().BeNull();
        E(e => e with { Rules = null! }).Error().Should().NotBeNull();
        E(e => e with { Rules = new LayoutRules(-1, 0) }).Error().Should().NotBeNull();
    }

    [Fact]
    public void Item_rules_are_enforced()
    {
        Dev(i => i with { Face = (LayoutFace)7 }).Error().Should().NotBeNull();
        Dev(i => i with { Kind = (LayoutItemKind)9 }).Error().Should().NotBeNull();
        Dev(i => i with { Rotation = (Rotation90)45 }).Error().Should().NotBeNull();
        Dev(i => i with { Position = new Point2(double.NaN, 0) }).Error().Should().NotBeNull();
        Dev(i => i with { Position = new Point2(0, 1_000_001) }).Error().Should().NotBeNull();
        Dev(i => i with { Position = new Point2(-1_000_000, 1_000_000) }).Error().Should().BeNull();
        Dev(i => i with { Size = new Dimensions(0, 1, 1) }).Error().Should().NotBeNull();
        Dev(i => i with { Size = new Dimensions(1, double.NaN, 1) }).Error().Should().NotBeNull();
        Dev(i => i with { Size = new Dimensions(1, 1, 100_001) }).Error().Should().NotBeNull();
        Dev(i => i with { Size = new Dimensions(1, 1, 100_000) }).Error().Should().BeNull();
        Dev(i => i with { Target = null }).Error().Should().Contain("cible");
        Dev(i => i with { ArticleRef = "X" }).Error().Should().Contain("article");
        Rail(i => i with { Target = Id(5) }).Error().Should().NotBeNull();
        Rail(i => i with { Size = null }).Error().Should().Contain("dimensions");
        Rail(i => i with { MountedOn = Id(9) }).Error().Should().NotBeNull();
        Dev(i => i with { MountedOn = i.Id }).Error().Should().NotBeNull();
        Dev(i => i with { MountedOn = Id(9) }).Error().Should().BeNull();
        Dev(i => i with { Label = null! }).Error().Should().Contain("libellé");
        Item(2, Cabinet(), LayoutItemKind.Accessory, null, 0, 0, new Dimensions(10, 10, 10)).Error().Should().BeNull();
    }

    [Fact]
    public void View_and_dimension_rules_are_enforced()
    {
        var v = View(4, Cabinet(), Id(900));
        (v with { Face = (LayoutFace)5 }).Error().Should().NotBeNull();
        (v with { Origin = new Point2(double.PositiveInfinity, 0) }).Error().Should().NotBeNull();
        foreach (var n in new[] { 0, -1, 3, 100 }) (v with { ScaleDenominator = n }).Error().Should().NotBeNull($"1:{n}");
        foreach (var n in new[] { 1, 2, 5, 10, 20, 25, 50 }) (v with { ScaleDenominator = n }).Error().Should().BeNull($"1:{n}");

        var d = new LayoutDimension { Id = Id(5), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(10, 0) };
        (d with { End = d.Start }).Error().Should().NotBeNull();
        (d with { End = new Point2(1e-7, 0) }).Error().Should().NotBeNull();
        (d with { End = new Point2(double.NaN, 0) }).Error().Should().NotBeNull();
        (d with { Offset = double.NaN }).Error().Should().NotBeNull();
        (d with { Offset = 100_001 }).Error().Should().NotBeNull();
        (d with { Offset = -100_000 }).Error().Should().BeNull();
        (d with { Face = (LayoutFace)3 }).Error().Should().NotBeNull();
    }

    public static IEnumerable<object[]> Samples() => new[]
    {
        new object[] { Cabinet() with { Description = "Coffret é€", ArticleRef = "DEMO-ENC-600", BoardId = Id(7), Attributes = ValueMap.Empty.With("k", "v") } },
        new object[] { Item(2, Cabinet(), LayoutItemKind.Device, Id(5), 10.5, 20, new Dimensions(1, 2, 3), Id(3), LayoutFace.Front, Rotation90.R270) },
        new object[] { RailItem(3, Cabinet(), 25, 100, article: "DEMO-RAIL-TS35", label: "Rail 1") },
        new object[] { View(4, Cabinet(), Id(900), LayoutFace.Front, 25, 12.5, 40) },
        new object[] { new LayoutDimension { Id = Id(5), EnclosureId = Id(1), Face = LayoutFace.Front, Start = new Point2(1, 2), End = new Point2(30, 2), Offset = -12.5 } },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Json_round_trip_is_lossless_with_the_documented_discriminant(Entity e)
    {
        var json = DomainJson.Serialize(e);
        var kind = e switch { Enclosure => "enclosure", LayoutItem => "layoutItem", LayoutView => "layoutView", _ => "layoutDimension" };
        json.Should().Contain($"\"$kind\":\"{kind}\"");
        DomainJson.Deserialize(json).Should().Be(e);
    }

    [Fact]
    public void Forged_json_raises_JsonException()
    {
        var json = DomainJson.Serialize(Cabinet());
        FluentActions.Invoking(() => DomainJson.Deserialize(json.Replace("\"Width\":600", "\"Width\":\"NaN\""))).Should().Throw<JsonException>();
        FluentActions.Invoking(() => DomainJson.Deserialize(json.Replace("\"Width\":600,", ""))).Should().Throw<JsonException>("Width est obligatoire");
        FluentActions.Invoking(() => DomainJson.Deserialize(json.Replace("\"Id\":\"", "\"Id\":\"zz"))).Should().Throw<JsonException>();
        var item = DomainJson.Serialize(Item(2, Cabinet(), LayoutItemKind.Device, Id(5), 0, 0));
        FluentActions.Invoking(() => DomainJson.Deserialize(item.Replace("\"Kind\":\"Device\"", "\"Kind\":\"Inconnu\""))).Should().Throw<JsonException>();
        FluentActions.Invoking(() => DomainJson.Deserialize(item.Replace("\"EnclosureId\":\"" + Id(1) + "\",", ""))).Should().Throw<JsonException>("EnclosureId est obligatoire");
    }

    [Fact]
    public void Enclosure_has_no_default_dimension()
    {
        // `required` : aucune valeur implicite (attribut du compilateur sur chaque dimension).
        foreach (var name in new[] { nameof(Enclosure.Width), nameof(Enclosure.Height), nameof(Enclosure.Depth), nameof(Enclosure.PlateWidth), nameof(Enclosure.PlateHeight) })
            typeof(Enclosure).GetProperty(name)!.CustomAttributes.Should().Contain(a => a.AttributeType.Name == "RequiredMemberAttribute");
    }
}
