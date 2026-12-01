using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

public class TitleBlockResolveTests
{
    private static Folio F(int n = 1, ValueMap? props = null) => new() { Id = EntityId.New(), Name = "F" + n, Number = n, Properties = props ?? ValueMap.Empty };
    private static ProjectInfo P(ValueMap? s = null) => new() { Id = EntityId.New(), Name = "Proj", Settings = s ?? ValueMap.Empty };

    internal static TitleBlockTemplate Custom(string id = "perso") => new(id, 100, 20, 10, 10,
        ValueList.Of(new Rect2(0, 10, 100, 0)),
        ValueList.Of(new TitleBlockCell(new Rect2(2, 8, 0, 0), "Lieu : ", "var.Lieu", 3, false, TextAnchor.BottomLeft, 20)));

    private static TitleBlockDefinition Def(string id = "perso") => new() { Id = EntityId.New(), Name = "Perso", Template = Custom(id) };

    [Fact]
    public void Default_is_standard_and_legacy_overload_is_equivalent()
    {
        var info = P(); var f = F();
        TitleBlocks.Resolve(info, f, Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Standard);
        TitleBlocks.Resolve(info).Should().Be(TitleBlocks.Resolve(info, f, Array.Empty<TitleBlockDefinition>()));
        TitleBlocks.Resolve(null, f, Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Standard);
    }

    [Fact]
    public void B1_folio_overrides_project()
    {
        var info = P(ValueMap.Empty.With("titleblock.template", "standard"));
        var f2 = F(2, ValueMap.Empty.With(TitleBlocks.FolioSettingTemplate, "extended"));
        TitleBlocks.Resolve(info, F(1), Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Standard);
        TitleBlocks.Resolve(info, f2, Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Extended);
    }

    [Fact]
    public void Project_definition_is_found_case_insensitive_and_folio_blank_follows_project()
    {
        var d = Def("perso");
        var info = P(ValueMap.Empty.With("titleblock.template", "PERSO"));
        TitleBlocks.Resolve(info, F(), new[] { d }).Should().Be(d.Template);
        TitleBlocks.Resolve(info, F(1, ValueMap.Empty.With(TitleBlocks.FolioSettingTemplate, "  ")), new[] { d }).Should().Be(d.Template);
    }

    [Fact]
    public void B6_unknown_id_falls_back_to_standard()
    {
        var f = F(1, ValueMap.Empty.With(TitleBlocks.FolioSettingTemplate, "inconnu"));
        TitleBlocks.Resolve(P(), f, Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Standard);
        var items = TitleBlocks.Draw(TitleBlocks.Resolve(P(), f, Array.Empty<TitleBlockDefinition>()), TitleBlocks.Fields(P(), f, 1), 420, 297);
        items.Should().NotBeEmpty();
    }

    [Fact]
    public void B2_variable_folio_prevails_over_project()
    {
        var info = P(ValueMap.Empty.With("var.Lieu", "Lyon"));
        TitleBlocks.Fields(info, F(1), 3)["var.Lieu"].Should().Be("Lyon");
        TitleBlocks.Fields(info, F(3, ValueMap.Empty.With("var.Lieu", "Paris")), 3)["var.Lieu"].Should().Be("Paris");
        TitleBlocks.Fields(P(), F(), 1).ContainsKey("var.Lieu").Should().BeFalse();
    }

    [Fact]
    public void Draw_shows_variable_or_blank()
    {
        var t = Custom(); var info = P(ValueMap.Empty.With("var.Lieu", "Lyon"));
        TitleBlocks.Draw(t, TitleBlocks.Fields(info, F(), 1), 420, 297).OfType<DrawText>().Select(x => x.Text).Should().Contain("Lieu : Lyon");
        TitleBlocks.Draw(t, TitleBlocks.Fields(P(), F(), 1), 420, 297).OfType<DrawText>().Select(x => x.Text).Should().Contain("Lieu : ");
    }

    [Fact]
    public void New_fields_are_provided()
    {
        var info = P(ValueMap.Empty.With("project.description", "desc").With("project.author", "Aut")) with { Job = "J1", Standard = "NF" };
        var m = TitleBlocks.Fields(info, F(), 1);
        m["project.job"].Should().Be("J1"); m["project.standard"].Should().Be("NF");
        m["project.description"].Should().Be("desc"); m["project.author"].Should().Be("Aut");
        m["folio.name"].Should().Be("F1"); m["folio.kind"].Should().Be("Multiwire");
    }

    [Fact]
    public void Valid_variable_names()
    {
        TitleBlocks.IsVariableName("Lieu_1").Should().BeTrue();
        TitleBlocks.IsVariableName("").Should().BeFalse();
        TitleBlocks.IsVariableName(new string('a', 33)).Should().BeFalse();
        TitleBlocks.IsVariableName("a b").Should().BeFalse();
        TitleBlocks.IsVariableName("é").Should().BeFalse();
    }
}
