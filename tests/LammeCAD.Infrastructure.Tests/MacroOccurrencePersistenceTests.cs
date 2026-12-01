using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P24 : occurrences de macro liées (entité <see cref="MacroOccurrence"/>) : aller-retour dans le fichier projet, fichier forgé refusé, projet sans occurrence inchangé.</summary>
public class MacroOccurrencePersistenceTests
{
    private static MacroOccurrence Occurrence(EntityId folio, EntityId content) => new()
    {
        Id = EntityId.New(), Macro = "bloc", Fingerprint = "0123456789abcdef", Folios = ValueList.Of(folio), Content = ValueList.Of(content),
        Offset = new Point2(10.5, -20), QuarterTurns = 3, Mirror = true, Values = ValueMap.Empty.With("NOM", "M1"),
        Keys = ValueMap.Empty.With("D:-K?#1", content.ToString()),
    };

    [Fact]
    public void Occurrences_round_trip_through_the_project_file_and_survive_a_deleted_content()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var folio = doc.Folios.First().Id;
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "iec.coil.contactor" };
        var occ = Occurrence(folio, sym.Id);
        using (var tx = doc.Begin("occ")) { tx.Add(sym); tx.Add(occ); tx.Commit(); }
        var path = t.File("occ.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.Get(occ.Id).Should().Be(occ);
        // l'entité visée supprimée à la main : le lien reste lisible (référence morte tolérée), jamais de refus du fichier
        using (var tx = back.Begin("suppression")) { tx.Remove(sym.Id); tx.Commit(); }
        ProjectStore.Save(back, path);
        ProjectStore.Open(path).All<MacroOccurrence>().Should().ContainSingle();
    }

    [Fact]
    public void A_project_without_linked_occurrence_has_no_occurrence_entity_in_its_file()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var path = t.File("plain.vcad");
        ProjectStore.Save(doc, path);
        ProjectStore.Open(path).All<MacroOccurrence>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("name")]
    [InlineData("turns")]
    [InlineData("keys")]
    [InlineData("offset")]
    [InlineData("toomany")]
    public void A_forged_file_is_refused_at_open(string kind)
    {
        using var t = new TempDir();
        var folio = EntityId.New();
        var good = Occurrence(folio, EntityId.New());
        var entities = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, new Folio { Id = folio } };
        switch (kind)
        {
            case "name": entities.Add(good with { Macro = "" }); break;
            case "turns": entities.Add(good with { QuarterTurns = 9 }); break;
            case "keys": entities.Add(good with { Keys = ValueMap.Empty.With("D:x", "pas un guid") }); break;
            case "offset": entities.Add(good with { Offset = new Point2(1e9, 0) }); break;
            default:
                for (int i = 0; i < ProjectDocument.MaxMacroOccurrences + 1; i++) entities.Add(good with { Id = EntityId.New() });
                break;
        }
        var path = t.File("hostile.vcad");
        ProjectStore.WriteAtomic(entities, path, null, null);   // contourne la validation d'édition : fichier forgé
        var act = () => ProjectStore.Open(path);
        act.Should().Throw<Exception>();
    }

    [Fact]
    public void A_file_with_an_invalid_identity_key_opens_with_the_key_dropped_and_a_warning()
    {
        using var t = new TempDir();
        var folio = EntityId.New();
        var content = EntityId.New();
        // clé écrite par une version antérieure : position de pose hors bornes (symbole posé au-delà de 1 km)
        var bad = MacroOccurrence.IdentityKey(EntityId.New(), new Point2(1500000, 200));
        var good = MacroOccurrence.IdentityKey(EntityId.New(), new Point2(300, 200));
        var occ = Occurrence(folio, content) with { Keys = ValueMap.Empty.With("D:-K?#1", content.ToString()).With(bad, content.ToString()).With(good, content.ToString()) };
        var entities = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, new Folio { Id = folio }, occ };
        var path = t.File("ancien.vcad");
        ProjectStore.WriteAtomic(entities, path, null, null);

        var opened = ProjectStore.OpenProject(path);

        var keys = opened.Document.Get<MacroOccurrence>(occ.Id)!.Keys;
        keys.Should().ContainKey(good).And.ContainKey("D:-K?#1").And.NotContainKey(bad);
        opened.Warnings.Should().ContainSingle(w => w == LammeCAD.Application.Localization.Text.Format("p26b.read.identitydropped", 1));
        MacroOccurrence.Check(occ, strictIdentity: false).Should().BeNull("contrôle de lecture : clés d'identité indicatives");
        MacroOccurrence.Check(occ).Should().NotBeNull("contrôle d'écriture strict");
    }
}
