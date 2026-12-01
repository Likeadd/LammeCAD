using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Lot A armoire : dimensions propres des portes (une transaction, annulable, refus sans écriture), vue posée à la taille de la porte.</summary>
public class ArmoireLotACommandTests
{
    private static (LayoutEnv Env, Enclosure Enc) Env()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet() with { Plates = 2, Doors = 2 };
        env.Add(enc);
        return (env, enc);
    }

    [Fact]
    public void A_door_size_is_set_in_one_undo_step_and_reset_to_the_enclosure_size()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var updated = env.Cmd.SetDoorSize(enc.Id, 2, 300, 800);
        updated.DoorSize(2).Should().Be((300, 800));
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Cmd.SetDoorSize(enc.Id, 2, 300, 800);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1, "rien d'écrit sans changement");
        env.Cmd.SetDoorSize(enc.Id, 2, 600, 800).HasOwnDoorSize(2).Should().BeFalse("dimensions de l'armoire : attribut retiré");
        env.Doc.Undo();
        env.Get<Enclosure>(enc.Id).DoorSize(2).Should().Be((300, 800));
        env.Doc.Undo();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
    }

    [Theory]
    [InlineData(0, 300, 300)]
    [InlineData(3, 300, 300)]       // porte inexistante
    [InlineData(1, 0, 300)]
    [InlineData(1, double.NaN, 300)]
    [InlineData(1, 700, 300)]       // plus large que l'armoire
    public void Invalid_door_sizes_are_refused_and_nothing_is_written(int door, double w, double h)
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var act = () => env.Cmd.SetDoorSize(enc.Id, door, w, h);
        act.Should().Throw<Exception>();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
        env.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void An_item_overflowing_a_smaller_door_is_reported_and_shrinking_the_enclosure_below_a_door_is_refused()
    {
        var (env, enc) = Env();
        var comp = Comp(1, "S1", Contactor);
        env.Add(comp);
        var item = env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, comp.Id, new Point2(300, 100));
        env.Cmd.SetDoorSize(enc.Id, 1, 320, 800);
        env.Service.Report.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.OutsideFace && i.Subject == item.Id);
        var shrink = () => env.Cmd.SetDoorSize(enc.Id, 1, 320, 900);
        shrink.Should().Throw<ArgumentException>().WithMessage("*dépasse l'armoire*");
    }

    [Fact]
    public void Removing_a_door_prunes_its_size()
    {
        var (env, enc) = Env();
        env.Cmd.SetDoorSize(enc.Id, 2, 300, 800);
        var fewer = env.Cmd.SetSheetCount(enc.Id, doors: 1);
        fewer.Attributes.ContainsKey(Enclosure.DoorSizeKey + "2").Should().BeFalse();
        fewer.Error().Should().BeNull();
    }
}
