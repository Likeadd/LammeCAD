using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using Xunit;

namespace LammeCAD.Application.Tests;

public sealed class FolioPropertiesTests
{
    [Fact]
    public void Properties_are_written_in_one_undo_step_and_the_location_feeds_tagging()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new FolioService(doc);
        var f = doc.Folios.First();
        svc.SetProperties(f.Id, new FolioProperties(" Commande ", "Circuits de commande", FolioKind.Plc, "3a", "+EXT", "=POMPE")).Should().BeTrue();
        var after = doc.Get<Folio>(f.Id)!;
        (after.Name, after.Title, after.Kind, after.Properties[FolioProps.Label]).Should().Be(("Commande", "Circuits de commande", FolioKind.Plc, "3a"));
        svc.Aspects(f.Id).Should().Be(("EXT", "POMPE"));
        TagSettings.FromSettings(doc.Info!.Settings).FolioAspects(f.Id).Should().Be(("POMPE", "EXT"));

        svc.SetProperties(f.Id, new FolioProperties("Commande", "Circuits de commande", FolioKind.Plc, "3a", "EXT", "POMPE")).Should().BeFalse("rien ne change");
        doc.Undo();
        doc.Get<Folio>(f.Id)!.Name.Should().Be(f.Name, "une seule étape d'annulation");
        svc.Aspects(f.Id).Should().Be(("", ""));
    }

    [Fact]
    public void Clearing_the_location_removes_the_key_and_bad_input_writes_nothing()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new FolioService(doc);
        var f = doc.Folios.First();
        svc.SetProperties(f.Id, new FolioProperties("F", "", FolioKind.Multiwire, "", "A2", ""));
        svc.SetProperties(f.Id, new FolioProperties("F", "", FolioKind.Multiwire, "", "", ""));
        doc.Info!.Settings.Keys.Should().NotContain(k => k.StartsWith(TagSettings.FolioPrefix, StringComparison.Ordinal));

        var before = DomainJson.Serialize(doc.Get<Folio>(f.Id)!);
        var act = () => svc.SetProperties(f.Id, new FolioProperties("F", "", FolioKind.Multiwire, "", "local pompe", ""));
        act.Should().Throw<ArgumentException>();
        ((Action)(() => svc.SetProperties(f.Id, new FolioProperties("  ", "", FolioKind.Multiwire, "", "", "")))).Should().Throw<ArgumentException>();
        ((Action)(() => svc.SetProperties(f.Id, new FolioProperties("F", "", (FolioKind)99, "", "", "")))).Should().Throw<ArgumentException>();
        DomainJson.Serialize(doc.Get<Folio>(f.Id)!).Should().Be(before);
    }
}
