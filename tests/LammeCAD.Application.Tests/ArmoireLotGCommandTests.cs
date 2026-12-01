using FluentAssertions;
using LammeCAD.Domain.Entities;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Lot G armoire : position d'une porte dans l'armoire (une transaction, annulable, refus sans écriture, élaguée avec la porte).</summary>
public class ArmoireLotGCommandTests
{
    private static (LayoutEnv Env, Enclosure Enc) Env()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet() with { Doors = 2 };
        env.Add(enc);
        env.Cmd.SetDoorSize(enc.Id, 2, 300, 800);
        return (env, env.Get<Enclosure>(enc.Id));
    }

    [Fact]
    public void A_door_position_is_set_in_one_undo_step_and_reset_at_the_origin()
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        env.Cmd.SetDoorPosition(enc.Id, 2, 300, 0).DoorPosition(2).Should().Be(new LammeCAD.Domain.Geometry.Point2(300, 0));
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Cmd.SetDoorPosition(enc.Id, 2, 300, 0);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1, "rien d'écrit sans changement");
        env.Cmd.SetDoorPosition(enc.Id, 2, 0, 0).HasOwnDoorPosition(2).Should().BeFalse("(0 ; 0) : attribut retiré");
        env.Doc.Undo();
        env.Get<Enclosure>(enc.Id).DoorPosition(2).Should().Be(new LammeCAD.Domain.Geometry.Point2(300, 0));
        env.Doc.Undo();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 0)]           // porte inexistante
    [InlineData(2, -1, 0)]
    [InlineData(2, double.NaN, 0)]
    [InlineData(2, 301, 0)]         // 301 + 300 > 600
    [InlineData(1, 10, 0)]          // porte 1 aux dimensions de l'armoire
    public void Invalid_door_positions_are_refused_and_nothing_is_written(int door, double x, double y)
    {
        var (env, enc) = Env();
        int steps = env.Doc.UndoHistory.Count;
        var act = () => env.Cmd.SetDoorPosition(enc.Id, door, x, y);
        act.Should().Throw<Exception>();
        env.Get<Enclosure>(enc.Id).Should().Be(enc);
        env.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Enlarging_a_positioned_door_beyond_the_enclosure_is_refused_and_removing_the_door_prunes_its_position()
    {
        var (env, enc) = Env();
        env.Cmd.SetDoorPosition(enc.Id, 2, 300, 0);
        var grow = () => env.Cmd.SetDoorSize(enc.Id, 2, 400, 800);
        grow.Should().Throw<ArgumentException>().WithMessage("*sort de l'armoire*");
        var fewer = env.Cmd.SetSheetCount(enc.Id, doors: 1);
        fewer.Attributes.ContainsKey(Enclosure.DoorPositionKey + "2").Should().BeFalse();
        fewer.Error().Should().BeNull();
    }

    [Fact]
    public void A_command_that_creates_a_door_overlap_is_refused_with_a_reason_and_writes_nothing()
    {
        var (env, enc) = Env();                                    // porte 2 : 300 x 800 en (0 ; 0) ; porte 1 = face pleine non placée
        env.Cmd.SetDoorPosition(enc.Id, 2, 300, 0);                // porte 2 à droite
        env.Cmd.SetDoorSize(enc.Id, 1, 300, 800);                  // porte 1 placée en (0 ; 0) : côte à côte
        var before = env.Get<Enclosure>(enc.Id);
        int steps = env.Doc.UndoHistory.Count;
        var move = () => env.Cmd.SetDoorPosition(enc.Id, 2, 200, 0);
        move.Should().Throw<ArgumentException>().WithMessage("*chevauchement*portes 1 et 2*");
        var grow = () => env.Cmd.SetDoorSize(enc.Id, 1, 400, 800);
        grow.Should().Throw<ArgumentException>().WithMessage("*chevauchement*");
        env.Get<Enclosure>(enc.Id).Should().Be(before);
        env.Doc.UndoHistory.Count.Should().Be(steps);
        env.Cmd.SetDoorPosition(enc.Id, 2, 300, 0).Should().Be(before, "inchangé : accepté");
    }
}
