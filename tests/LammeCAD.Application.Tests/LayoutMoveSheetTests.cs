using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>P25 : déplacement d'éléments d'une plaque/porte à une autre, rattachement manuel d'un fil à une goulotte.</summary>
public class LayoutMoveSheetTests
{
    private static (LayoutEnv Env, Enclosure Enc, List<Component> Comps) Env(int n, Enclosure? enc = null)
    {
        var env = new LayoutEnv(false);
        enc ??= Cabinet() with { Plates = 2, Doors = 2 };
        var comps = Enumerable.Range(1, n).Select(i => Comp(i, "K" + i, Contactor)).ToList();
        env.Add(new Entity[] { enc }.Concat(comps).ToArray());
        return (env, enc, comps);
    }

    [Fact]
    public void An_item_moves_to_another_plate_in_one_undo_step_and_the_checks_follow()
    {
        var (env, enc, comps) = Env(2);
        var a = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(100, 100));
        var b = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[1].Id, new Point2(100, 100));
        env.Service.Report.Issues.Should().NotBeEmpty("deux appareils superposés sur la plaque 1");
        env.Cmd.MoveToSheet(new[] { b.Id }, LayoutFace.MountingPlate, 2).Should().Be(1);
        var moved = env.Get<LayoutItem>(b.Id);
        (moved.Face, moved.Sheet, moved.Position).Should().Be((LayoutFace.MountingPlate, 2, new Point2(100, 100)));
        env.Get<LayoutItem>(a.Id).Sheet.Should().Be(1);
        env.Service.Report.Issues.Should().BeEmpty("plus de chevauchement : contrôles recalculés");
        env.Doc.Undo();
        env.Get<LayoutItem>(b.Id).Sheet.Should().Be(1, "une seule étape d'annulation");
    }

    [Fact]
    public void Moving_to_a_door_changes_the_face_and_a_rail_takes_its_devices_along()
    {
        var (env, enc, comps) = Env(1);
        var rail = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5));
        var dev = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(30, 90), mountedOn: rail.Id);
        env.Cmd.MoveToSheet(new[] { rail.Id }, LayoutFace.Front, 2).Should().Be(2);
        foreach (var id in new[] { rail.Id, dev.Id })
            (env.Get<LayoutItem>(id).Face, env.Get<LayoutItem>(id).Sheet).Should().Be((LayoutFace.Front, 2));
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().Be(rail.Id, "l'appareil suit son rail");
    }

    [Fact]
    public void A_device_leaving_its_rail_behind_is_unmounted()
    {
        var (env, enc, comps) = Env(1);
        var rail = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5));
        var dev = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(30, 90), mountedOn: rail.Id);
        env.Cmd.MoveToSheet(new[] { dev.Id }, LayoutFace.MountingPlate, 2);
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().BeNull();
        env.Get<LayoutItem>(rail.Id).Sheet.Should().Be(1);
    }

    [Fact]
    public void Refusals_write_nothing()
    {
        var (env, enc, comps) = Env(1, Cabinet());
        var dev = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(100, 100));
        var revision = env.Doc.Revision;
        FluentActions.Invoking(() => env.Cmd.MoveToSheet(new[] { dev.Id }, LayoutFace.MountingPlate, 2)).Should().Throw<InvalidOperationException>().WithMessage("*plaque 2 absente*");
        FluentActions.Invoking(() => env.Cmd.MoveToSheet(new[] { EntityId.New() }, LayoutFace.MountingPlate, 1)).Should().Throw<InvalidOperationException>();
        env.Cmd.MoveToSheet(new[] { dev.Id }, LayoutFace.MountingPlate, 1).Should().Be(0, "déjà sur la plaque 1");
        env.Doc.Revision.Should().Be(revision);
    }

    [Fact]
    public void Attaching_a_wire_is_idempotent_undoable_and_validated()
    {
        var (env, enc, _) = Env(0);
        var duct = env.Cmd.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(20, 200), new Dimensions(300, 40, 60));
        env.Cmd.AttachWire(duct.Id, " 101 ");
        DuctWires.Attached(env.Get<LayoutItem>(duct.Id)).Should().Equal("101");
        var revision = env.Doc.Revision;
        env.Cmd.AttachWire(duct.Id, "101");
        env.Doc.Revision.Should().Be(revision, "déjà rattaché : rien n'est écrit");
        env.Cmd.AttachWire(duct.Id, "102");
        DuctWires.Attached(env.Get<LayoutItem>(duct.Id)).Should().Equal("101", "102");
        env.Doc.Undo();
        DuctWires.Attached(env.Get<LayoutItem>(duct.Id)).Should().Equal("101");
        env.Cmd.AttachWire(duct.Id, "101", attach: false);
        env.Get<LayoutItem>(duct.Id).Attributes.ContainsKey(DuctWires.Key).Should().BeFalse();
        FluentActions.Invoking(() => env.Cmd.AttachWire(duct.Id, "A;B")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.AttachWire(EntityId.New(), "1")).Should().Throw<InvalidOperationException>();
        var rail = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5));
        FluentActions.Invoking(() => env.Cmd.AttachWire(rail.Id, "1")).Should().Throw<InvalidOperationException>("seule une goulotte reçoit un fil");
    }
}
