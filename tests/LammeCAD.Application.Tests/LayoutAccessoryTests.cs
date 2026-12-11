using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Barrette de terre (PE) et poignée de sectionneur en porte : pose, report plaque → porte, suivi du sectionneur, contrôle d'alignement.</summary>
public class LayoutAccessoryTests
{
    // armoire 600 × 800, plaque 550 × 750 centrée : décalage plaque → porte (25 ; 25)
    private static (LayoutEnv Env, Enclosure Enc, LayoutItem Q1) Scene()
    {
        var env = new LayoutEnv(g2: false);
        var enc = Cabinet();
        var q1 = Comp(10, "-Q1");
        var dev = Dev(20, enc, q1, 100, 200, new Dimensions(90, 100, 80));
        env.Add(enc, q1, dev);
        return (env, enc, dev);
    }

    private static LayoutItem HandleOf(LayoutEnv env) => env.Doc.All<LayoutItem>().Single(LayoutAccessories.IsHandle);

    private static IEnumerable<LayoutIssue> HandleIssues(LayoutEnv env) =>
        LayoutChecker.Check(env.Service.Context).Issues.Where(i => i.Kind == LayoutIssueKind.HandleMisaligned);

    [Fact]
    public void The_handle_is_centred_on_the_disconnector_axis_carried_onto_the_door_in_one_step()
    {
        var (env, _, q1) = Scene();
        int steps = env.Doc.UndoHistory.Count;

        var h = env.Cmd.AddHandle(q1.Id);

        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        h.Face.Should().Be(LayoutFace.Front);
        h.Sheet.Should().Be(1);
        h.Label.Should().Be("-Q1");
        h.Position.Should().Be(new Point2(145 + 25 - 30, 250 + 25 - 30), "axe (145 ; 250) sur la plaque + décalage (25 ; 25), poignée de 60 centrée");
        HandleIssues(env).Should().BeEmpty();
        ((Action)(() => env.Cmd.AddHandle(q1.Id))).Should().Throw<InvalidOperationException>().WithMessage("*-Q1*poignée*");
    }

    [Fact]
    public void The_handle_follows_its_disconnector_and_is_deleted_with_it()
    {
        var (env, _, q1) = Scene();
        var h = env.Cmd.AddHandle(q1.Id);

        env.Cmd.Move(new[] { q1.Id }, new Vector2(40, -20));
        env.Get<LayoutItem>(h.Id).Position.Should().Be(new Point2(h.Position.X + 40, h.Position.Y - 20));
        HandleIssues(env).Should().BeEmpty();

        env.Cmd.DeleteItems(new[] { q1.Id }).Should().Be(2);
        env.Doc.All<LayoutItem>().Should().BeEmpty();
    }

    [Fact]
    public void A_handle_moved_alone_is_flagged_and_realigned()
    {
        var (env, _, q1) = Scene();
        var h = env.Cmd.AddHandle(q1.Id);
        env.Cmd.Move(new[] { h.Id }, new Vector2(15, 0));

        HandleIssues(env).Should().ContainSingle().Which.Other.Should().Be(q1.Id);
        env.Cmd.AlignHandles().Should().Be(1);
        env.Get<LayoutItem>(h.Id).Position.Should().Be(h.Position);
        HandleIssues(env).Should().BeEmpty();
        env.Cmd.AlignHandles().Should().Be(0, "rien à corriger : aucune transaction");
    }

    [Fact]
    public void A_handle_needs_a_plate_device_of_known_size()
    {
        var (env, enc, _) = Scene();
        var q2 = Comp(11, "-Q2");
        var unknown = Dev(21, enc, q2, 300, 200, null);
        env.Add(q2, unknown);
        ((Action)(() => env.Cmd.AddHandle(unknown.Id))).Should().Throw<InvalidOperationException>().WithMessage("*-Q2*");
        var bar = env.Cmd.AddEarthBar(enc.Id, 6);
        ((Action)(() => env.Cmd.AddHandle(bar.Id))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_earth_bar_is_sized_from_its_points_and_placed_at_the_bottom_of_the_plate()
    {
        var (env, enc, _) = Scene();
        int steps = env.Doc.UndoHistory.Count;

        var bar = env.Cmd.AddEarthBar(enc.Id, 8, pitch: 12);

        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        bar.Size.Should().Be(new Dimensions((8 * 12) + 20, 15, 20));
        bar.Position.Should().Be(new Point2((550 - 116) / 2.0, 750 - 15 - 20));
        LayoutAccessories.IsEarthBar(bar).Should().BeTrue();
        LayoutAccessories.PointsOf(bar).Should().Be(8);
        LayoutGlyphs.FamilyOf(bar, env.Service.Context).Should().Be(LayoutFamily.EarthBar);
        ((Action)(() => env.Cmd.AddEarthBar(enc.Id, 60, pitch: 10))).Should().Throw<InvalidOperationException>().WithMessage("*plus longue que la plaque*");
    }

    [Fact]
    public void Suggested_earth_points_count_cables_with_a_pe_core_ending_in_the_cabinet()
    {
        var (env, enc, _) = Scene();
        env.Cmd.SuggestEarthPoints(enc.Id).Should().Be(4, "arrivée + 1 porte + 1 plaque = 3, +20 % → 4 (minimum 4)");
        env.Add(
            new Cable { Id = Id(30), Tag = "W1", CoreCount = 5, HasProtectiveCore = true, To = Id(1010) },
            new Cable { Id = Id(31), Tag = "W2", CoreCount = 3, HasProtectiveCore = true, From = Id(1010) },
            new Cable { Id = Id(32), Tag = "W3", CoreCount = 2, HasProtectiveCore = false, To = Id(1010) },
            new Cable { Id = Id(33), Tag = "W4", CoreCount = 3, HasProtectiveCore = true, To = Id(99) });
        env.Cmd.CablesWithPeInto(enc.Id).Should().Be(2);
        env.Cmd.SuggestEarthPoints(enc.Id).Should().Be(6, "3 + 2 câbles = 5, +20 % → 6");
    }
}
