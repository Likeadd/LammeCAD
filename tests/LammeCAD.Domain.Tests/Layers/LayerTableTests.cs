using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using Xunit;

namespace LammeCAD.Domain.Tests.Layers;

/// <summary>Spec P14 L4-e : table de calques (état effectif, noms).</summary>
public class LayerTableTests
{
    private static readonly EntityId F = EntityId.New();

    internal static TextItem Text(string layer, string t = "x") =>
        new() { Id = EntityId.New(), FolioId = F, Layer = layer, Text = t };

    internal static LayerDefinition Def(string name, bool visible = true, bool locked = false, uint? color = null) =>
        new() { Id = EntityId.New(), Name = name, Visible = visible, Locked = locked, Color = color };

    [Fact]
    public void Layer_zero_always_exists_and_unknown_names_are_implicit_visible_unlocked()
    {
        var t = LayerTable.Build(new Entity[] { Text("Notes") });
        t.All.Select(l => l.Name).Should().Equal("0", "Notes");
        var n = t.Get("notes");   // insensible à la casse
        n.Visible.Should().BeTrue(); n.Locked.Should().BeFalse(); n.Color.Should().BeNull(); n.Definition.Should().BeNull(); n.Count.Should().Be(1);
        t.Get("inconnu").Visible.Should().BeTrue();
    }

    [Fact]
    public void Definitions_apply_case_insensitively_and_count_entities()
    {
        var d = Def("Annotations", visible: false, color: 0xFFFF0000);
        var e = Text("annotations");
        var t = LayerTable.Build(new Entity[] { d, e, Text("0") });
        var s = t.Get("ANNOTATIONS");
        s.Visible.Should().BeFalse(); s.Color.Should().Be(0xFFFF0000); s.Definition.Should().Be(d.Id); s.Count.Should().Be(1);
        t.IsVisible(e).Should().BeFalse();
        t.IsPickable(e).Should().BeFalse();
    }

    [Fact]
    public void Locked_is_visible_but_not_pickable()
    {
        var e = Text("L");
        var t = LayerTable.Build(new Entity[] { Def("L", locked: true), e });
        t.IsVisible(e).Should().BeTrue();
        t.IsPickable(e).Should().BeFalse();
    }

    [Fact]
    public void Layer_zero_can_be_hidden()
    {
        var e = Text("0");
        LayerTable.Build(new Entity[] { Def("0", visible: false), e }).IsVisible(e).Should().BeFalse();
    }

    [Fact]
    public void Current_comes_from_project_settings_default_zero()
    {
        LayerTable.Build(Array.Empty<Entity>()).Current.Should().Be("0");
        var info = new ProjectInfo { Id = EntityId.New(), Settings = new ValueMap(new[] { new KeyValuePair<string, string>("layers.current", "Puissance") }) };
        LayerTable.Build(new Entity[] { info }).Current.Should().Be("Puissance");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" a", false)]
    [InlineData("a ", false)]
    [InlineData("a\u0001", false)]
    [InlineData("VC_X", false)]
    [InlineData("vc_x", false)]
    [InlineData("gen.x", false)]
    [InlineData("Puissance", true)]
    [InlineData("0", true)]
    public void CheckName_rules(string name, bool ok) => (LayerTable.CheckName(name) is null).Should().Be(ok);

    [Fact]
    public void CheckName_length_bound()
    {
        LayerTable.CheckName(new string('a', 64)).Should().BeNull();
        LayerTable.CheckName(new string('a', 65)).Should().NotBeNull();
        LayerTable.CheckName(null!).Should().NotBeNull();
    }

    [Fact]
    public void Non_conforming_existing_name_is_tolerated_on_build()
    {
        var e = Text("VC_legacy");
        var t = LayerTable.Build(new Entity[] { Def(" odd "), e });
        t.Get("VC_legacy").Count.Should().Be(1);
        t.All.Should().HaveCount(3);
    }
}
