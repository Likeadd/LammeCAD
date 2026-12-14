using FluentAssertions;
using LammeCAD.Application.Help;
using LammeCAD.Application.Units;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Application.Tests.Help;

/// <summary>Recherche dans l'aide, didacticiel vérifié sur le projet, unités d'affichage des longueurs.</summary>
public class HelpSearchAndTutorialTests
{
    private static readonly Dictionary<string, string> Pages = new()
    {
        ["bornes.md"] = "# Bornes\n\nIntro.\n\n## Ponts de bornes\n\n- Un **pont** relie deux bornes.\n\n```\n# pas un titre\n```\n",
        ["cables.md"] = "# Câbles\n\nLes âmes d'un câble.\n\n## Longueur\n\nLa longueur du câble se calcule par les goulottes ; un pont n'y change rien.\n",
    };

    [Fact]
    public void All_words_must_appear_in_one_section_accents_and_case_ignored_titles_first()
    {
        var hits = HelpSearch.Find(Pages, "PONT bornes");
        hits.Select(h => (h.File, h.Section)).Should().Equal(("bornes.md", "Ponts de bornes"));
        hits[0].Excerpt.Should().Be("Un pont relie deux bornes.");

        HelpSearch.Find(Pages, "cable").Select(h => h.Section).Should().Equal("Câbles", "Longueur");
        HelpSearch.Find(Pages, "pont").Select(h => h.File).Should().Equal("bornes.md", "cables.md");
        HelpSearch.Find(Pages, "  ").Should().BeEmpty();
        HelpSearch.Find(Pages, "titre").Select(h => h.Section).Should().Equal(new[] { "Ponts de bornes" }, "un « # » dans un bloc de code n'ouvre pas de section");
        HelpSearch.Fold("Ärger Straße ÉTÉ").Should().Be("arger strasse ete");
    }

    [Fact]
    public void The_tutorial_step_follows_what_the_project_contains()
    {
        var es = new List<Entity>();
        Tutorial.Current(es).Should().Be(0);
        var folio = new Folio { Id = EntityId.New(), Number = 1 };
        es.Add(folio);
        Tutorial.Current(es).Should().Be(1);
        es.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "k" });
        Tutorial.Current(es).Should().Be(1, "deux symboles sont demandés");
        es.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "k", Tag = "K1" });
        es.Add(new Wire { Id = EntityId.New(), FolioId = folio.Id, Points = ValueList.Of(new Point2(0, 0), new Point2(0, 5)) });
        Tutorial.Current(es).Should().Be(3);
        es[1] = ((SymbolInstance)es[1]) with { Tag = "S1" };
        Tutorial.Current(es).Should().Be(4);
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        es.Add(strip);
        Tutorial.Current(es).Should().Be(4, "un bornier vide ne suffit pas");
        es.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1" });
        Tutorial.Current(es).Should().Be(Tutorial.Steps.Count);
    }

    [Fact]
    public void Lengths_are_shown_in_millimetres_or_inches_without_changing_the_model()
    {
        LengthDisplay.Format(12.5, LengthUnit.Millimetre).Should().Be("12.5 mm");
        LengthDisplay.Format(25.4, LengthUnit.Inch).Should().Be("1 in");
        LengthDisplay.Format(12.5, LengthUnit.Inch).Should().Be("0.4921 in");
        LengthDisplay.Cursor(254, -12.7, LengthUnit.Inch).Should().Be("X 10.000  Y -0.500 in");
        LengthDisplay.Cursor(10, 2.25, LengthUnit.Millimetre).Should().Be("X 10.0  Y 2.3 mm");
        LengthDisplay.Parse(" IN ").Should().Be(LengthUnit.Inch);
        LengthDisplay.Parse("mm").Should().Be(LengthUnit.Millimetre);
        LengthDisplay.Parse("cm").Should().BeNull();
        LengthDisplay.Parse(null).Should().BeNull();
    }
}
