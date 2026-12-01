using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>P26 armoire : plaques de tailles différentes, points de liaison, vues de côté et plan de perçage, réglages thermiques (une transaction chacun, annulables).</summary>
public class ArmoireP26CommandTests
{
    private static (LayoutEnv Env, Enclosure Enc) Env(Enclosure? enc = null)
    {
        var env = new LayoutEnv(false);
        enc ??= Cabinet() with { Plates = 2, Doors = 2 };
        env.Add(enc);
        return (env, enc);
    }

    [Fact]
    public void A_plate_size_is_set_in_one_undo_step_with_no_new_member()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var updated = env.Cmd.SetPlateSize(enc.Id, 2, 400, 300);
        updated.PlateSize(2).Should().Be((400, 300));
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Cmd.SetPlateSize(enc.Id, 2, 400, 300);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1, "rien d'écrit sans changement");
        env.Doc.Undo();
        env.Get<Enclosure>(enc.Id).HasOwnPlateSize(2).Should().BeFalse();
    }

    [Theory]
    [InlineData(1, 400, 300)]       // la plaque 1 a les dimensions de l'armoire
    [InlineData(3, 400, 300)]       // plaque inexistante
    [InlineData(2, 0, 300)]
    [InlineData(2, double.NaN, 300)]
    [InlineData(2, 700, 300)]       // plus large que l'armoire
    public void Invalid_plate_sizes_are_refused(int sheet, double w, double h)
    {
        var (env, enc) = Env();
        var act = () => env.Cmd.SetPlateSize(enc.Id, sheet, w, h);
        act.Should().Throw<Exception>();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
    }

    [Fact]
    public void An_item_overflowing_a_smaller_plate_is_reported_by_the_check()
    {
        var (env, enc) = Env();
        var comp = Comp(1, "K1", Contactor);
        env.Add(comp);
        var item = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comp.Id, new Point2(300, 100));
        env.Cmd.MoveToSheet(new[] { item.Id }, LayoutFace.MountingPlate, 2);
        env.Cmd.SetPlateSize(enc.Id, 2, 300, 300);
        env.Service.Report.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.OutsideFace && i.Subject == item.Id);
    }

    [Fact]
    public void A_link_point_is_set_and_removed_in_one_undo_step()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var u = env.Cmd.SetSheetLink(enc.Id, LayoutFace.Front, 1, new Point2(580, 400), 120);
        SheetLinks.Get(u, LayoutFace.Front, 1).Should().Be(new Point2(580, 400));
        SheetLinks.Gap(u).Should().Be(120);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var removed = env.Cmd.SetSheetLink(enc.Id, LayoutFace.Front, 1, null);
        SheetLinks.Get(removed, LayoutFace.Front, 1).Should().BeNull();
        SheetLinks.Gap(removed).Should().Be(120, "longueur de passage inchangée quand elle n'est pas fournie");
        env.Doc.Undo();
        SheetLinks.Get(env.Get<Enclosure>(enc.Id), LayoutFace.Front, 1).Should().Be(new Point2(580, 400));
    }

    [Theory]
    [InlineData(LayoutFace.MountingPlate, 3, 10, 10, null)]     // plaque absente
    [InlineData(LayoutFace.MountingPlate, 1, 9999, 10, null)]   // hors de la face
    [InlineData(LayoutFace.MountingPlate, 1, double.NaN, 10, null)]
    [InlineData(LayoutFace.MountingPlate, 1, 10, 10, -1.0)]     // passage négatif
    public void Invalid_link_points_are_refused_and_nothing_is_written(LayoutFace face, int sheet, double x, double y, double? gap)
    {
        var (env, enc) = Env();
        var act = () => env.Cmd.SetSheetLink(enc.Id, face, sheet, new Point2(x, y), gap);
        act.Should().Throw<Exception>();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
    }

    [Fact]
    public void Side_views_and_drilling_plans_are_placed_in_one_undo_step_at_a_scale_that_fits()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var views = env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Left, LayoutProjection.Right, LayoutProjection.Top }, env.Folio.Id);
        views.Select(v => v.Projection).Should().Equal(LayoutProjection.Left, LayoutProjection.Right, LayoutProjection.Top);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        views.Select(v => v.ScaleDenominator).Distinct().Should().ContainSingle();
        views.Select(v => v.Origin.X).Should().BeInAscendingOrder();
        env.Doc.All<LayoutView>().Count().Should().Be(3);
        env.Doc.Undo();
        env.Doc.All<LayoutView>().Should().BeEmpty();

        var drill = env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Drilling }, env.Folio.Id, sheet: 2);
        (drill[0].Face, drill[0].Sheet, drill[0].Projection).Should().Be((LayoutFace.Front, 2, LayoutProjection.Drilling));
    }

    [Fact]
    public void Projection_views_refuse_a_missing_door_a_bad_scale_and_a_non_layout_folio()
    {
        var (env, enc) = Env();
        FluentActions.Invoking(() => env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Drilling }, env.Folio.Id, sheet: 3)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Left }, env.Folio.Id, scale: 3)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Face }, env.Folio.Id)).Should().Throw<ArgumentException>();
        env.Doc.All<LayoutView>().Should().BeEmpty();
    }

    [Fact]
    public void Side_views_do_not_count_as_face_views_for_the_sheet_checks()
    {
        var (env, enc) = Env(Cabinet() with { Plates = 2, Doors = 1 });
        env.Cmd.PlaceProjectionViews(enc.Id, new[] { LayoutProjection.Left }, env.Folio.Id);
        // la vue de côté ne porte aucune plaque : réduire le nombre de plaques reste possible
        env.Cmd.SetSheetCount(enc.Id, plates: 1).Plates.Should().Be(1);
    }

    [Fact]
    public void Removing_a_plate_prunes_its_size_and_link_attributes()
    {
        var (env, enc) = Env();
        env.Cmd.SetPlateSize(enc.Id, 2, 400, 300);
        env.Cmd.SetSheetLink(enc.Id, LayoutFace.MountingPlate, 2, new Point2(10, 10));
        env.Cmd.SetSheetLink(enc.Id, LayoutFace.Front, 1, new Point2(10, 10));
        var after = env.Cmd.SetSheetCount(enc.Id, plates: 1);
        after.Error().Should().BeNull();
        after.Attributes.Keys.Should().BeEquivalentTo("link.F.1");
    }

    [Fact]
    public void Thermal_settings_are_stored_on_the_enclosure_and_undoable()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var u = env.Cmd.SetThermalSettings(enc.Id, 5.5, EnclosureInstall.WallMounted);
        (ThermalEstimate.KOf(u), ThermalEstimate.InstallOf(u)).Should().Be((5.5, EnclosureInstall.WallMounted));
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        FluentActions.Invoking(() => env.Cmd.SetThermalSettings(enc.Id, -1, EnclosureInstall.FreeStanding)).Should().Throw<ArgumentOutOfRangeException>();
        env.Cmd.SetThermalSettings(enc.Id, null, EnclosureInstall.FreeStanding).Attributes.Count.Should().Be(0);
        env.Doc.Undo();
        ThermalEstimate.KOf(env.Get<Enclosure>(enc.Id)).Should().Be(5.5);
    }
}
