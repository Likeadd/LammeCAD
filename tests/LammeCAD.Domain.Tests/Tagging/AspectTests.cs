using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>Aspects IEC 81346 V6 : ordre et préfixes configurables, arbre par aspect.</summary>
public class AspectTests
{
    private static Dictionary<EntityId, string> Run(List<Entity> es) =>
        TagsAfter(TagEngine.Plan(es, Catalog), es);

    [Fact]
    public void Default_order_and_prefixes_are_unchanged()
    {
        var s = TagSettings.FromSettings(ValueMap.Empty);
        (s.LocationFirst, s.FunctionSeparator, s.LocationSeparator, s.ProductSeparator).Should().Be((false, "=", "+", "-"));
        s.AspectPrefix("A1", "L2").Should().Be("=A1+L2-");
        s.AspectPrefix("", "").Should().Be("-");
    }

    [Fact]
    public void Location_first_and_custom_prefixes_drive_the_tag()
    {
        var f1 = F(1);
        var p = Project(("tag.scheme", "iec81346"), ($"tag.folio.{f1.Id}.function", "A1"), ($"tag.folio.{f1.Id}.location", "L2"),
            (TagSettings.AspectOrderKey, "location,function"), (TagSettings.ProductSepKey, "-"));
        var a = S(f1, Coil, 1);
        Run(new List<Entity> { p, f1, a })[a.Id].Should().Be("+L2=A1-K1");
    }

    [Theory]
    [InlineData(TagSettings.AspectOrderKey, "function")]
    [InlineData(TagSettings.FunctionSepKey, "+")]
    [InlineData(TagSettings.FunctionSepKey, "==")]
    [InlineData(TagSettings.LocationSepKey, "#")]
    [InlineData(TagSettings.ProductSepKey, ":")]
    public void Invalid_aspect_settings_name_their_key(string key, string value)
    {
        var act = () => TagSettings.FromSettings(ValueMap.Empty.With(key, value));
        act.Should().Throw<FormatException>().WithMessage("tag.aspect.*");
    }

    [Fact]
    public void Aspect_tree_splits_levels_on_dots_and_keeps_devices_without_value_at_the_root()
    {
        var f1 = F(1);
        var a = S(f1, Coil, 1, tag: "K1", attrs: ValueMap.Empty.With(TagEngine.LocationAttribute, "ARM1.PL2"));
        var b = S(f1, Coil, 2, tag: "K2", attrs: ValueMap.Empty.With(TagEngine.LocationAttribute, "ARM1"));
        var c = S(f1, Coil, 3, tag: "K3");
        var es = new List<Entity> { Project(), f1, a, b, c };
        var tree = AspectTree.Build(DeviceModel.Build(es, Catalog), new TagSettings(), AspectKind.Location);
        tree.Total.Should().Be(3);
        tree.Devices.Should().ContainSingle();
        var arm = tree.Children.Single();
        (arm.Name, arm.Path, arm.Devices.Count, arm.Total).Should().Be(("ARM1", "ARM1", 1, 2));
        arm.Children.Single().Path.Should().Be("ARM1.PL2");
        AspectTree.Paths(tree).Should().Equal(("ARM1", 0), ("ARM1.PL2", 1));
        AspectTree.Segments(string.Join(".", Enumerable.Range(1, 20))).Should().HaveCount(AspectTree.MaxDepth);
        AspectTree.Segments(" .A. .B ").Should().Equal("A", "B");
    }
}
