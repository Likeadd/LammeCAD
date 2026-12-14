using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>« Générer l'implantation » (réglages choisis d'après le matériel, goulottes latérales) et « Coter le matériel ».</summary>
public class LayoutGenerateTests
{
    private static (LayoutEnv Env, Enclosure Enc) Env(int n)
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        env.Add(new Entity[] { enc }.Concat(Enumerable.Range(1, n).Select(i => Comp(i, "K" + i, Contactor))).ToArray());
        return (env, enc);
    }

    [Theory]
    [InlineData(1, 40, 40)]
    [InlineData(8, 40, 40)]
    [InlineData(9, 60, 60)]
    [InlineData(20, 60, 60)]
    [InlineData(40, 80, 80)]
    [InlineData(41, 100, 80)]
    public void Duct_section_grows_with_the_number_of_devices(int devices, double width, double depth) =>
        LayoutAutoSettings.DuctFor(devices).Should().Be((width, depth));

    [Fact]
    public void Generate_places_everything_between_side_ducts_dimensions_it_and_is_one_undo_step()
    {
        var (env, enc) = Env(12);
        int before = env.Doc.Count, steps = env.Doc.UndoHistory.Count;
        var plan = env.Cmd.PlanGeneration(enc.Id);
        var (options, plate) = plan.Single(s => !s.Options.FrontPanel);
        options.SideDucts.Should().BeTrue();
        (options.DuctHeight, options.DuctDepth).Should().Be((60, 60), "12 appareils");
        (options.RailHeight, options.RailDepth).Should().Be((35, 7.5), "rail TH35-7,5");
        plate.Devices.Should().HaveCount(12);
        plate.NotPlaced.Should().BeEmpty();

        int dims = env.Cmd.Generate(enc.Id, plan);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Doc.UndoName.Should().Be("Générer l'implantation");
        dims.Should().BeGreaterThan(0);
        var ducts = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Duct).ToList();
        ducts.Count(d => d.Rotation == Rotation90.R90).Should().Be(2, "une goulotte verticale de chaque côté");
        var devices = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).ToList();
        devices.Should().HaveCount(12).And.OnlyContain(i => i.MountedOn != null);
        devices.Should().OnlyContain(d => d.Position.X >= 20 + 60 + 10 - 1e-9 && d.Position.X + 45 <= 550 - 20 - 60 - 10 + 1e-9, "entre les goulottes latérales");
        env.Service.Report.Issues.Should().BeEmpty();
        env.Doc.All<LayoutDimension>().Should().HaveCount(dims).And.OnlyContain(d => d.Auto && d.Face == LayoutFace.MountingPlate);
        env.Service.ToPlace.Should().BeEmpty();
        env.Doc.Undo();
        env.Doc.Count.Should().Be(before);
    }

    [Fact]
    public void Side_ducts_are_skipped_on_a_plate_that_already_has_equipment()
    {
        var (env, enc) = Env(3);
        env.Add(RailItem(100, enc, 25, 100));
        var plan = LayoutArranger.Plan(env.Service.Context, enc.Id, new ArrangeOptions { Gap = 10, RailHeight = 35, RailDepth = 7.5, DuctHeight = 40, DuctDepth = 40, SideDucts = true });
        plan.Ducts.Should().NotContain(d => d.Vertical);
    }

    [Fact]
    public void A_crowded_plate_keeps_the_settings_that_place_the_most_devices()
    {
        var (env, enc) = Env(70);
        var ctx = env.Service.Context;
        var (options, plan) = LayoutAutoSettings.Plate(ctx, enc.Id);
        var comfortable = LayoutArranger.Plan(ctx, enc.Id, options with { DuctHeight = 100, DuctDepth = 80, SideDucts = true });
        plan.Devices.Count.Should().BeGreaterThan(comfortable.Devices.Count, "goulottes latérales de 100 mm : moins de place ; un réglage plus serré est retenu");
        LayoutArranger.Plan(ctx, enc.Id, options).Devices.Should().HaveCount(plan.Devices.Count, "le plan rendu est celui des réglages rendus");
    }

    [Fact]
    public void Auto_dimensions_chain_each_row_and_the_rail_axes_and_replace_only_the_previous_automatic_ones()
    {
        var (env, enc) = Env(2);
        env.Cmd.AutoArrange(enc.Id, new ArrangeOptions { Gap = 10, RailHeight = 35, RailDepth = 7.5 });
        var manual = env.Cmd.AddDimension(enc.Id, LayoutFace.MountingPlate, new Point2(0, 0), new Point2(100, 0));
        int n = env.Cmd.ReplaceAutoDimensions(enc.Id, LayoutFace.MountingPlate, 1, 2);
        var devices = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).OrderBy(i => i.Position.X).ToList();
        var auto = env.Doc.All<LayoutDimension>().Where(d => d.Auto).ToList();
        n.Should().Be(auto.Count);
        var row = auto.Where(d => d.Start.Y == d.End.Y).Select(d => (d.Start.X, d.End.X)).OrderBy(x => x.Item1).ToList();
        double a = devices[0].Position.X, b = devices[1].Position.X;
        row.Should().Equal(new[] { (0.0, a), (a, b), (b, b + 45), (b + 45, 550.0) }, "bord gauche, pas des appareils, dernier bord droit, bord droit de la face");
        auto.Where(d => d.Start.X == d.End.X).Should().HaveCount(2, "axe du rail depuis le haut, puis jusqu'au bas").And.OnlyContain(d => d.Offset < 0, "à droite, hors de la face");
        auto.Where(d => d.Start.Y == d.End.Y).Should().OnlyContain(d => d.Offset < 0, "au-dessus de la rangée");

        env.Cmd.ReplaceAutoDimensions(enc.Id, LayoutFace.MountingPlate, 1, 2).Should().Be(n);
        env.Doc.All<LayoutDimension>().Should().HaveCount(n + 1).And.Contain(d => d.Id == manual.Id);
        env.Doc.All<LayoutDimension>().Where(d => d.Auto).Select(d => d.Id).Should().NotIntersectWith(auto.Select(d => d.Id));
    }

    [Fact]
    public void Steps_too_small_to_read_at_the_view_scale_are_merged()
    {
        var (env, enc) = Env(0);
        env.Add(Enumerable.Range(1, 6).Select(i => (Entity)Comp(i, "X" + i, TermBlock)).ToArray());
        env.Cmd.AutoArrange(enc.Id, new ArrangeOptions { Gap = 0, RailHeight = 35, RailDepth = 7.5 });
        env.Cmd.ReplaceAutoDimensions(enc.Id, LayoutFace.MountingPlate, 1, 10);
        env.Doc.All<LayoutDimension>().Should().OnlyContain(d => d.Start.DistanceTo(d.End) >= LayoutAutoDimensions.MinPaperStep * 10 - 1e-9,
            "6 bornes de 5,2 mm jointives : aucune cote de moins de 4 mm sur le papier à 1:10");
    }

    [Fact]
    public void Auto_flag_round_trips_and_is_omitted_for_hand_made_dimensions()
    {
        var d = new LayoutDimension { Id = Id(9), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(10, 0) };
        DomainJson.Serialize(d).Should().NotContain("auto", "fichiers antérieurs inchangés");
        var auto = d with { Auto = true };
        ((LayoutDimension)DomainJson.Deserialize(DomainJson.Serialize(auto))).Auto.Should().BeTrue();
    }

    [Fact]
    public void Ducts_too_full_of_wires_get_the_next_section()
    {
        var (env, enc) = Env(4);
        LayoutAutoSettings.SectionIndex(60, 60).Should().Be(1);
        LayoutAutoSettings.SectionIndex(55, 60).Should().Be(-1);
        // remplissage simulé : toute goulotte de moins de 80 mm est trop pleine
        env.Service.DuctFillSource = ctx => new DuctFillReport(
            ctx.Items.Where(i => i.Kind == LayoutItemKind.Duct).Select(d => new DuctFillRow(d.Id, d.EnclosureId, d.Face, d.Sheet, 10, 0, 1, 1,
                (d.Size?.Height ?? 0) < 80 ? 2 : 0.5, (d.Size?.Height ?? 0) < 80)).ToValueList(), 0.7, 1.5, 10, 0, 0, "test");
        var (options, plate) = env.Cmd.PlanGeneration(enc.Id).Single(s => !s.Options.FrontPanel);
        (options.DuctHeight, options.DuctDepth).Should().Be((80, 80), "4 appareils proposent 40×40, les fils imposent 80×80");
        plate.NotPlaced.Should().BeEmpty();

        env.Service.DuctFillSource = _ => throw new FormatException("réglage illisible");
        env.Cmd.PlanGeneration(enc.Id).Single(s => !s.Options.FrontPanel).Options.DuctHeight.Should().Be(40, "réglages illisibles : section d'après le nombre d'appareils");
        LayoutAutoSettings.Plate(env.Service.Context, enc.Id, minSection: 99).Options.DuctHeight.Should().Be(100, "indice borné à la dernière section");
    }
}
