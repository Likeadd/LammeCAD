using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Accessoires de bornier et construction de câble : une étape d'annulation, saisie invalide refusée sans écriture.</summary>
public class ProjectExtrasServiceTests
{
    [Fact]
    public void Strip_and_project_accessories_are_written_in_one_undo_step_and_bad_text_writes_nothing()
    {
        var doc = ProjectDocument.CreateNew("T");
        var cat = ElectricalScene.Catalog();
        var svc = new TerminalService(doc, cat, new PotentialService(doc, cat));
        var strip = svc.CreateStrip("X1");

        int steps = doc.UndoHistory.Count;
        svc.SetAccessories(null, "2*BUTEE");
        svc.SetAccessories(strip.Id, "-");
        doc.UndoHistory.Count.Should().Be(steps + 2);
        StripAccessories.Text(doc.Get<TerminalStrip>(strip.Id)!, doc.Info).Should().BeEmpty();
        svc.SetAccessories(strip.Id, "");
        StripAccessories.Text(doc.Get<TerminalStrip>(strip.Id)!, doc.Info).Should().Be("2*BUTEE");

        steps = doc.UndoHistory.Count;
        FluentActions.Invoking(() => svc.SetAccessories(strip.Id, "x*BUTEE")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetAccessories(null, "-")).Should().Throw<ArgumentException>();
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Cable_construction_is_kept_unless_given_and_unknown_values_are_refused()
    {
        var doc = ProjectDocument.CreateNew("T");
        var cat = ElectricalScene.Catalog();
        var cables = new CableService(doc, cat, new PotentialService(doc, cat));
        var c = cables.Create(new CableSpec("W1", 4, 1.5, false));

        cables.UpdateProperties(c.Id, CableProperties.Of(doc.Get<Cable>(c.Id)!) with { Construction = CableConstruction.Shielded });
        CableConstruction.Of(doc.Get<Cable>(c.Id)!).Should().Be(CableConstruction.Shielded);
        cables.UpdateProperties(c.Id, CableProperties.Of(doc.Get<Cable>(c.Id)!) with { Construction = null, Length = 12 });
        CableConstruction.Of(doc.Get<Cable>(c.Id)!).Should().Be(CableConstruction.Shielded);
        FluentActions.Invoking(() => cables.UpdateProperties(c.Id, CableProperties.Of(doc.Get<Cable>(c.Id)!) with { Construction = "armé" }))
            .Should().Throw<ArgumentException>();
        doc.Undo();
        doc.Undo();
        CableConstruction.Of(doc.Get<Cable>(c.Id)!).Should().Be(CableConstruction.Standard);
    }
}
