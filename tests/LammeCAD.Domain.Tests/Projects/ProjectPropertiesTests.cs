using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using Xunit;

namespace LammeCAD.Domain.Tests.Projects;

/// <summary>Spec P14 L4-a : validation des propriétés du projet et réglages par défaut des folios.</summary>
public class ProjectPropertiesTests
{
    private static ProjectInfo Info(ValueMap? settings = null) =>
        new() { Id = EntityId.New(), Name = "P", Client = "C", Job = "J", Settings = settings ?? ValueMap.Empty };

    private static ProjectProperties Wanted(ProjectInfo i, string? name = null, ValueMap? settings = null, string? standard = null, string? language = null) =>
        new(name ?? i.Name, i.Client, i.Job, standard ?? i.Standard, language ?? i.Language, settings ?? i.Settings);

    private static ValueMap Map(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));

    [Fact]
    public void Identical_plan_changes_nothing()
    {
        var i = Info();
        var p = ProjectPropertiesRules.Plan(i, Wanted(i));
        p.IsRefused.Should().BeFalse();
        p.After.Should().Be(i);
        p.Before.Should().Be(i);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0007b")]
    public void Invalid_name_is_refused(string name)
    {
        var i = Info();
        ProjectPropertiesRules.Plan(i, Wanted(i, name)).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Name_of_257_chars_is_refused_and_256_accepted()
    {
        var i = Info();
        ProjectPropertiesRules.Plan(i, Wanted(i, new string('a', 257))).IsRefused.Should().BeTrue();
        ProjectPropertiesRules.Plan(i, Wanted(i, new string('a', 256))).IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Foreign_settings_keys_are_preserved_and_only_project_keys_are_written()
    {
        var i = Info(Map(("tag.pattern", "=A"), ("titleblock.company", "ACME")));
        var wanted = Wanted(i, settings: Map((ProjectKeys.Author, "Moi"), (ProjectKeys.FolioWidth, "594"), ("tag.pattern", "HACK"), ("other", "x")));
        var p = ProjectPropertiesRules.Plan(i, wanted);
        p.IsRefused.Should().BeFalse();
        p.After.Settings["tag.pattern"].Should().Be("=A");
        p.After.Settings["titleblock.company"].Should().Be("ACME");
        p.After.Settings.ContainsKey("other").Should().BeFalse();
        p.After.Settings[ProjectKeys.Author].Should().Be("Moi");
        p.After.Settings[ProjectKeys.FolioWidth].Should().Be("594");
    }

    [Fact]
    public void Wanted_without_project_keys_removes_them_and_keeps_foreign_keys()
    {
        var i = Info(Map((ProjectKeys.Author, "Moi"), ("tag.pattern", "=A")));
        var p = ProjectPropertiesRules.Plan(i, Wanted(i, settings: Map((ProjectKeys.Author, ""))));
        p.After.Settings.ContainsKey(ProjectKeys.Author).Should().BeFalse();
        p.After.Settings["tag.pattern"].Should().Be("=A");
    }

    [Theory]
    [InlineData("defaults.folio.width", "49")]
    [InlineData("defaults.folio.width", "5001")]
    [InlineData("defaults.folio.width", "abc")]
    [InlineData("defaults.folio.width", "NaN")]
    [InlineData("defaults.folio.height", "0")]
    [InlineData("defaults.folio.grid", "0.4")]
    [InlineData("defaults.folio.grid", "51")]
    [InlineData("defaults.folio.columns", "0")]
    [InlineData("defaults.folio.columns", "101")]
    [InlineData("defaults.folio.rows", "1.5")]
    [InlineData("project.author", "a\nb")]
    public void Out_of_range_or_invalid_values_are_refused(string key, string value)
    {
        var i = Info();
        var p = ProjectPropertiesRules.Plan(i, Wanted(i, settings: Map((key, value))));
        p.IsRefused.Should().BeTrue();
        p.Refusals.Should().NotBeEmpty();
    }

    [Fact]
    public void Description_over_256_is_refused()
    {
        var i = Info();
        ProjectPropertiesRules.Plan(i, Wanted(i, settings: Map((ProjectKeys.Description, new string('x', 257))))).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Standard_and_language_must_be_in_lists_for_a_new_input_but_unchanged_unknown_value_is_kept()
    {
        var i = Info() with { Standard = "XYZ", Language = "zz" };
        ProjectPropertiesRules.Plan(i, Wanted(i)).IsRefused.Should().BeFalse("valeur lue d'un fichier conservée (I16)");
        ProjectPropertiesRules.Plan(i, Wanted(i)).After.Standard.Should().Be("XYZ");
        ProjectPropertiesRules.Plan(i, Wanted(i, standard: "QQQ")).IsRefused.Should().BeTrue();
        ProjectPropertiesRules.Plan(i, Wanted(i, language: "qq")).IsRefused.Should().BeTrue();
        ProjectPropertiesRules.Plan(i, Wanted(i, standard: "ANSI", language: "en")).IsRefused.Should().BeFalse();
        ProjectKeys.Standards.Should().Equal("IEC", "ANSI", "JIC");
        ProjectKeys.Languages.Should().Equal("fr", "en", "de", "es");
    }

    [Fact]
    public void Plan_is_pure_and_deterministic()
    {
        var i = Info();
        var w = Wanted(i, "Nouveau");
        ProjectPropertiesRules.Plan(i, w).After.Should().Be(ProjectPropertiesRules.Plan(i, w).After);
        i.Name.Should().Be("P");
    }

    [Fact]
    public void NewFolio_applies_defaults_and_falls_back_on_unreadable_values()
    {
        var id = EntityId.New();
        ProjectDefaults.NewFolio(null, id, "F", 3).Should().Be(new Folio { Id = id, Name = "F", Number = 3 });
        var info = Info(Map((ProjectKeys.FolioWidth, "594"), (ProjectKeys.FolioHeight, "abc"), (ProjectKeys.FolioGrid, "2,5"),
            (ProjectKeys.FolioColumns, "12"), (ProjectKeys.FolioRows, "-3")));
        var f = ProjectDefaults.NewFolio(info, id, "F", 2);
        f.Width.Should().Be(594);
        f.Height.Should().Be(297);
        f.GridSpacing.Should().Be(5);
        f.Columns.Should().Be(12);
        f.Rows.Should().Be(8);
        f.Number.Should().Be(2);
    }

    [Fact]
    public void NewFolio_reads_values_with_invariant_culture()
    {
        var info = Info(Map((ProjectKeys.FolioGrid, "2.5"), (ProjectKeys.FolioWidth, "1e3")));
        var f = ProjectDefaults.NewFolio(info, EntityId.New(), "F", 1);
        f.GridSpacing.Should().Be(2.5);
        f.Width.Should().Be(420, "notation exponentielle non acceptée");
    }
}
