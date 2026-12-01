using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>P25 : fichiers forgés refusés au chargement (indice de plaque/porte, empreintes de révision).</summary>
public class RobustnessP25Tests
{
    private static Enclosure Cabinet(int plates = 1, int doors = 1) => new()
    {
        Id = EntityId.New(), Width = 800, Height = 2000, Depth = 300, PlateWidth = 700, PlateHeight = 1900, Plates = plates, Doors = doors,
    };

    private static LayoutItem Rail(Enclosure e, LayoutFace face, int sheet) => new()
    {
        Id = EntityId.New(), EnclosureId = e.Id, Face = face, Sheet = sheet, Kind = LayoutItemKind.Rail, Size = new Dimensions(200, 35, 7.5),
    };

    [Fact]
    public void Item_on_a_missing_plate_or_door_is_refused_at_load_but_valid_indices_load()
    {
        var enc = Cabinet(plates: 2, doors: 1);
        new ProjectDocument().Invoking(d => d.Load(new Entity[] { enc, Rail(enc, LayoutFace.MountingPlate, 2), Rail(enc, LayoutFace.Front, 1) })).Should().NotThrow();
        new ProjectDocument().Invoking(d => d.Load(new Entity[] { enc, Rail(enc, LayoutFace.MountingPlate, 3) }))
            .Should().Throw<InvalidDataException>().WithMessage("*hors des 2 plaques*");
        new ProjectDocument().Invoking(d => d.Load(new Entity[] { enc, Rail(enc, LayoutFace.Front, 2) }))
            .Should().Throw<InvalidDataException>().WithMessage("*hors des 1 portes*");
        var one = Cabinet();
        new ProjectDocument().Invoking(d => d.Load(new Entity[] { one, Rail(one, LayoutFace.MountingPlate, 3) })).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Forged_revision_fingerprints_are_refused_but_genuine_ones_load()
    {
        var folio = EntityId.New();
        var good = ValueMap.Empty.With(folio.ToString(), "0123456789ABCDEF");
        Info(good).Invoking(i => ProjectDocument.ValidateWhole(new Entity[] { i })).Should().NotThrow();
        foreach (var bad in new[]
        {
            ValueMap.Empty.With("pas-un-guid", "0123456789ABCDEF"),
            ValueMap.Empty.With(folio.ToString(), "0123"),
            ValueMap.Empty.With(folio.ToString(), "ZZZZZZZZZZZZZZZZ"),
        })
            Info(bad).Invoking(i => ProjectDocument.ValidateWhole(new Entity[] { i })).Should().Throw<InvalidDataException>().WithMessage("*empreintes*");

        var many = Enumerable.Range(0, DrawingRevisions.MaxFingerprints + 1).Aggregate(ValueMap.Empty, (m, _) => m.With(Guid.NewGuid().ToString(), "0123456789ABCDEF"));
        Info(many).Invoking(i => ProjectDocument.ValidateWhole(new Entity[] { i })).Should().Throw<InvalidDataException>().WithMessage("*empreintes*");
    }

    private static ProjectInfo Info(ValueMap prints) => new()
    {
        Id = EntityId.New(),
        Revisions = ValueList.Of(new DrawingRevision("A", "2026-01-01", "", "", prints)),
    };
}
