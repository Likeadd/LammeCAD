using FluentAssertions;
using LammeCAD.Domain.Generation;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Import;

/// <summary>Description XML de projet V6 : lecture, options, écriture, entrées hostiles.</summary>
public class ProjectRecipeTests
{
    private const string Sample = """
        <?xml version="1.0" encoding="utf-8"?>
        <lammecad-project version="1">
          <property name="client" value="ACME"/>
          <group name="Puissance">
            <folio name="Départs" title="Départs moteurs">
              <macro name="Départ moteur direct"><var name="DEPART" value="M1"/></macro>
              <macro name="Départ moteur direct" option="opt1">
                <var name="DEPART" value="M2"/>
                <option-point name="inverseur" macro="Inverseur" option="opt2"/>
              </macro>
            </folio>
          </group>
          <folio name="Options" option="opt2"/>
        </lammecad-project>
        """;

    [Fact]
    public void Reads_properties_groups_macros_fills_and_options()
    {
        var r = ProjectRecipeXml.Parse(Sample).Value!;
        r.Properties["client"].Should().Be("ACME");
        r.Folios.Select(f => (f.Name, f.Group, f.Option)).Should().Equal(("Départs", "Puissance", ""), ("Options", "", "opt2"));
        r.Folios[0].Macros[1].Fills.Single().Should().Match<RecipeFill>(x => x.Point == "inverseur" && x.Macro == "Inverseur" && x.Option == "opt2" && x.Line > 0);
        r.Options().Should().Equal("opt1", "opt2");
    }

    [Fact]
    public void Filtering_keeps_standard_and_chosen_options_only()
    {
        var r = ProjectRecipeXml.Parse(Sample).Value!;
        var std = r.Filter(Array.Empty<string>());
        std.Folios.Should().ContainSingle().Which.Macros.Should().ContainSingle();
        var o1 = r.Filter(new[] { "OPT1" });
        o1.Folios[0].Macros.Should().HaveCount(2);
        o1.Folios[0].Macros[1].Fills.Should().BeEmpty();
        r.Filter(new[] { "opt1", "opt2" }).Folios.Should().HaveCount(2);
    }

    [Fact]
    public void Written_xml_reads_back_the_same_recipe()
    {
        var r = ProjectRecipeXml.Parse(Sample).Value!;
        var back = ProjectRecipeXml.Parse(ProjectRecipeXml.Write(r)).Value!;
        static object Shape(ProjectRecipe x) => string.Join("|", x.Folios.Select(f => $"{f.Name}/{f.Title}/{f.Group}/{f.Option}:" +
            string.Join(",", f.Macros.Select(m => $"{m.Name}/{m.Option}/{string.Join("+", m.Values.Select(kv => kv.Key + "=" + kv.Value))}/{string.Join("+", m.Fills.Select(z => z.Point + ">" + z.Macro + "/" + z.Option))}"))));
        Shape(back).Should().Be(Shape(r));
        back.Properties.Should().Equal(r.Properties);
    }

    [Theory]
    [InlineData("<!DOCTYPE x [<!ENTITY e \"a\">]><lammecad-project><folio name=\"&e;\"/></lammecad-project>", "DTD")]
    [InlineData("<lammecad-project><folio name=\"A\"><symbol/></folio></lammecad-project>", "symbol")]
    [InlineData("<lammecad-project><property name=\"secret\" value=\"x\"/><folio name=\"A\"/></lammecad-project>", "propriété inconnue")]
    [InlineData("<lammecad-project><folio name=\"\"/></lammecad-project>", "vide")]
    [InlineData("<lammecad-project version=\"9\"><folio name=\"A\"/></lammecad-project>", "version")]
    [InlineData("<lammecad-project/>", "aucun folio")]
    [InlineData("<other><folio name=\"A\"/></other>", "racine")]
    [InlineData("<lammecad-project><folio name=\"A\" option=\"a,b\"/></lammecad-project>", "option invalide")]
    [InlineData("<lammecad-project><folio name=\"A\"><macro name=\"M\"><var name=\"V\" value=\"1\"/><var name=\"V\" value=\"2\"/></macro></folio></lammecad-project>", "double")]
    public void Hostile_or_invalid_descriptions_are_refused_with_a_reason(string xml, string reason)
    {
        var r = ProjectRecipeXml.Parse(xml);
        r.IsOk.Should().BeFalse();
        r.Error.Should().ContainEquivalentOf(reason);
    }

    [Fact]
    public void Overlong_attributes_and_too_many_folios_are_refused()
    {
        ProjectRecipeXml.Parse($"<lammecad-project><folio name=\"{new string('a', 300)}\"/></lammecad-project>").Error.Should().Contain("256");
        var many = "<lammecad-project>" + string.Concat(Enumerable.Range(0, ProjectRecipeXml.MaxFolios + 1).Select(i => $"<folio name=\"F{i}\"/>")) + "</lammecad-project>";
        ProjectRecipeXml.Parse(many).Error.Should().Contain("500");
    }

    [Fact]
    public void Written_description_declares_utf8_like_the_saved_file()
    {
        ProjectRecipeXml.Write(ProjectRecipeXml.Parse("<lammecad-project version=\"1\"><folio name=\"F\"/></lammecad-project>").Value!)
            .Should().StartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
    }
}
