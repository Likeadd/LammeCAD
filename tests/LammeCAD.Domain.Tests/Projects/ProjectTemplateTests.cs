using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using Xunit;

namespace LammeCAD.Domain.Tests.Projects;

/// <summary>Spec P14 L4-a : instanciation, nettoyage et modèles intégrés.</summary>
public class ProjectTemplateTests
{
    private static List<Entity> Sample(out Folio folio)
    {
        folio = new Folio { Id = EntityId.New(), Name = "F1", Number = 1 };
        return new List<Entity>
        {
            new ProjectInfo { Id = EntityId.New(), Name = "Source", Client = "C" },
            folio,
            new TextItem { Id = EntityId.New(), FolioId = folio.Id, Text = "hello" },
            new TerminalStrip { Id = EntityId.New(), Tag = "X1" },
        };
    }

    [Fact]
    public void Instantiate_changes_only_project_id_and_name()
    {
        var src = Sample(out _);
        var newId = EntityId.New();
        var res = ProjectTemplates.Instantiate(src, "Neuf", newId);
        res.Should().HaveCount(src.Count);
        var info = res.OfType<ProjectInfo>().Single();
        info.Id.Should().Be(newId);
        info.Name.Should().Be("Neuf");
        info.Should().Be(((ProjectInfo)src[0]) with { Id = newId, Name = "Neuf" });
        res.Where(e => e is not ProjectInfo).Should().Equal(src.Where(e => e is not ProjectInfo));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a\u0001")]
    public void Instantiate_refuses_invalid_name(string name)
    {
        var act = () => ProjectTemplates.Instantiate(Sample(out _), name, EntityId.New());
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Instantiate_refuses_template_without_project_info_or_with_several()
    {
        var f = new Folio { Id = EntityId.New() };
        ((Action)(() => ProjectTemplates.Instantiate(new Entity[] { f }, "X", EntityId.New()))).Should().Throw<ArgumentException>();
        var two = new Entity[] { new ProjectInfo { Id = EntityId.New() }, new ProjectInfo { Id = EntityId.New() } };
        ((Action)(() => ProjectTemplates.Instantiate(two, "X", EntityId.New()))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Strip_without_folio_content_keeps_only_project_and_folios()
    {
        var src = Sample(out var folio);
        var res = ProjectTemplates.Strip(src, keepFolioContent: false);
        res.Should().HaveCount(2);
        res.OfType<ProjectInfo>().Should().HaveCount(1);
        res.OfType<Folio>().Single().Should().Be(folio);
    }

    [Fact]
    public void Strip_with_folio_content_keeps_everything()
    {
        var src = Sample(out _);
        ProjectTemplates.Strip(src, true).Should().Equal(src);
    }

    [Fact]
    public void Strip_does_not_modify_input()
    {
        var src = Sample(out _);
        var copy = src.ToList();
        ProjectTemplates.Strip(src, false);
        src.Should().Equal(copy);
    }

    [Fact]
    public void Builtin_templates_are_documented_and_have_expected_formats()
    {
        var all = ProjectTemplates.BuiltIn;
        all.Select(t => t.Info.Id).Should().Equal("iec-a3", "ansi-b");
        all.Should().OnlyContain(t => t.Info.BuiltIn && t.Info.Source.Length > 0);
        var iec = all[0].Entities;
        iec.OfType<ProjectInfo>().Single().Standard.Should().Be("IEC");
        var f = iec.OfType<Folio>().Single();
        (f.Width, f.Height, f.GridSpacing, f.Columns, f.Rows).Should().Be((420.0, 297.0, 5.0, 20, 8));
        var ansi = all[1].Entities;
        ansi.OfType<ProjectInfo>().Single().Standard.Should().Be("ANSI");
        var g = ansi.OfType<Folio>().Single();
        (g.Width, g.Height).Should().Be((431.8, 279.4));
    }

    [Fact]
    public void Builtin_default_settings_match_their_folio()
    {
        foreach (var (_, ents) in ProjectTemplates.BuiltIn)
        {
            var info = ents.OfType<ProjectInfo>().Single();
            var f = ents.OfType<Folio>().Single();
            var nf = ProjectDefaults.NewFolio(info, EntityId.New(), "n", 2);
            (nf.Width, nf.Height, nf.GridSpacing, nf.Columns, nf.Rows).Should().Be((f.Width, f.Height, f.GridSpacing, f.Columns, f.Rows));
        }
    }
}
