using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Projects;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Bases de symboles d'un projet (lecture, comparaison), liens d'un élément et renumérotation à partir d'un folio.</summary>
public sealed class SymbolBasesAndLinksTests
{
    private static SymbolDefinition Sym(string key, string name = "S") => UserSymbolFactory.New(_ => false, name) with { Key = key };

    [Fact]
    public void The_list_of_bases_round_trips_and_ignores_duplicates_and_empty_lines()
    {
        var list = new[] { new SymbolBaseRef("user", "Ma base"), new SymbolBaseRef("atelier-1", "Atelier | nord\n2") };
        var back = ProjectSymbolBases.Parse(ProjectSymbolBases.Format(list))!;
        back.Select(b => b.Id).Should().Equal("user", "atelier-1");
        back[1].Name.Should().NotContain("\n");
        ProjectSymbolBases.Parse("user|A\n\nuser|B").Should().ContainSingle();
        ProjectSymbolBases.Parse(null).Should().BeNull("aucun choix : toutes les bases sont actives");
    }

    [Fact]
    public void Comparing_two_bases_lists_only_the_differences()
    {
        var same = Sym("user.a");
        var diff = SymbolBaseComparer.Compare(new[] { same, Sym("user.b"), Sym("user.c", "v1") }, new[] { same, Sym("user.c", "v2"), Sym("user.d") }, s => s.Key);
        diff.Select(d => (d.Key, d.Kind)).Should().BeEquivalentTo(new[]
        {
            ("user.b", SymbolBaseDifference.OnlyLeft), ("user.c", SymbolBaseDifference.Changed), ("user.d", SymbolBaseDifference.OnlyRight),
        });
    }

    [Theory]
    [InlineData("https://example.org/fiche.pdf", true)]
    [InlineData("docs/notice.pdf", true)]
    [InlineData(@"C:\docs\notice.PDF", true)]
    [InlineData("notice.exe", false)]
    [InlineData("notice.pdf.bat", false)]
    [InlineData("file:///c:/notice.pdf", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("calc.exe:flux.pdf", false)]
    [InlineData("https://user:mdp@example.org/", false)]
    [InlineData("a\nb.pdf", false)]
    [InlineData("", false)]
    public void Only_web_pages_and_documents_can_be_linked(string target, bool ok) => ElementLinks.IsValid(target).Should().Be(ok);

    [Fact]
    public void A_document_next_to_the_project_is_stored_relative_and_resolved_back()
    {
        var project = Path.Combine(Path.GetTempPath(), "affaire");
        var doc = Path.Combine(project, "docs", "notice.pdf");
        var stored = ElementLinks.Shorten(doc, project);
        Path.IsPathRooted(stored).Should().BeFalse();
        ElementLinks.Resolve(stored, project).Should().Be(doc);
        ElementLinks.Resolve(stored, null).Should().BeNull("projet jamais enregistré");
        var elsewhere = Path.Combine(Path.GetTempPath(), "autre.pdf");
        ElementLinks.Shorten(elsewhere, project).Should().Be(elsewhere);
    }

    [Fact]
    public void Renumbering_from_a_folio_keeps_the_previous_ones_and_turns_automatic_numbering_off()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new FolioService(doc);
        using (var tx = doc.Begin("auto"))
        {
            for (int n = 2; n <= 5; n++) tx.Add(new Folio { Id = EntityId.New(), Name = "F" + n, Number = n });
            tx.Update(doc.Info! with { Settings = doc.Info!.Settings.With(ProjectKeys.FolioNumAuto, "auto") });
            tx.Commit();
        }
        var third = doc.Folios.ElementAt(2).Id;
        svc.CheckRenumberFrom(third, 2, 1).Should().NotBeNull("2 est déjà pris par le folio précédent");
        svc.CheckRenumberFrom(third, 10, 0).Should().NotBeNull();
        svc.RenumberFrom(third, 10, 5).Should().Be(3);
        doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 10, 15, 20);
        svc.Numbering.Auto.Should().BeFalse();
        doc.Undo();
        doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3, 4, 5);
        svc.Numbering.Auto.Should().BeTrue("une seule étape d'annulation");
    }
}
