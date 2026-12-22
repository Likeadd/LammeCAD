using System.Globalization;
using FluentAssertions;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

public class SampleProjectTests
{
    [Fact]
    public void Sample_is_a_tagged_and_numbered_project_that_fits_its_folios()
    {
        var catalog = RealSymbols.FullIec();
        var built = SampleProject.Build(catalog, "Exemple", k => k);
        built.IsOk.Should().BeTrue(built.Error);
        var doc = built.Value!;
        doc.IsDirty.Should().BeFalse("un exemple fermé sans rien changer ne demande pas à être enregistré");
        doc.CanUndo.Should().BeFalse();

        var folios = doc.All<Folio>().OrderBy(f => f.Number).ToList();
        folios.Select(f => f.Title).Should().Equal(SampleProject.Folios.Select(f => f.TitleKey));
        var tags = doc.All<Component>().Select(c => c.Tag).Where(t => t.Length > 0).ToList();
        tags.Should().OnlyHaveUniqueItems().And.OnlyContain(t => !t.Contains('?'), "tous les repères sont attribués");
        doc.All<Wire>().Should().NotBeEmpty();
        doc.All<Wire>().Where(w => !string.IsNullOrEmpty(w.Number)).Should().NotBeEmpty("les fils sont numérotés");

        foreach (var folio in folios)
        {
            var points = doc.All<SymbolInstance>().Where(s => s.FolioId == folio.Id).Select(s => s.Position)
                .Concat(doc.All<Wire>().Where(w => w.FolioId == folio.Id).SelectMany(w => w.Points)).ToList();
            points.Should().NotBeEmpty(folio.Title);
            points.Should().OnlyContain(p => p.X >= 20 && p.X <= folio.Width - 20 && p.Y >= 20 && p.Y <= folio.Height - 45, "rien ne sort du cadre ni ne couvre le cartouche ({0})", folio.Title);
        }
    }

    [Fact]
    public void Sample_reports_a_missing_symbol_instead_of_an_incomplete_project()
    {
        var built = SampleProject.Build(new InMemorySymbolCatalog(Array.Empty<SymbolDefinition>()), "Exemple", k => k);
        built.IsOk.Should().BeFalse();
        built.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void Every_sample_folio_has_a_title(string language) =>
        SampleProject.Folios.Should().OnlyContain(f => Text.Has(f.TitleKey, CultureInfo.GetCultureInfo(language)));

    [Fact]
    public void Simple_view_keeps_existing_spaces_and_every_command_of_the_getting_started_panel()
    {
        SimpleCommands.Spaces.Should().BeSubsetOf(RailCatalog.Spaces.Select(s => s.Id));
        SimpleCommands.Ids.Should().Contain(GettingStarted.Steps.Concat(GettingStarted.Automations).Select(i => i.CommandId).Where(id => !id.StartsWith("window.", StringComparison.Ordinal)));
    }
}
