using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Cables;

/// <summary>Spec P13 L3-c (critères C1 à C5, C7, C8) : plan d'affectation de fils aux âmes d'un câble existant.</summary>
public class CableAssignmentTests
{
    private sealed class Scene
    {
        public Folio Fo = F();
        public List<Entity> Es = new();
        public Cable Cable = null!;
        public CableCore[] Cores = null!;

        public Scene(int cores = 5, bool pe = true, string[]? colors = null)
        {
            Es.Add(Fo);
            Cable = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = cores, CrossSection = 1.5, HasProtectiveCore = pe };
            var seq = colors ?? CoreColors.DefaultSequence(cores, pe).ToArray();
            Cores = Enumerable.Range(0, cores).Select(i => new CableCore { Id = EntityId.New(), CableId = Cable.Id, Index = i + 1, Color = seq[i] }).ToArray();
            Es.Add(Cable);
            Es.AddRange(Cores);
        }

        /// <summary>Fil vertical isolé de 20 mm ; potentiel PE si <paramref name="earth"/> (symbole de terre à son origine).</summary>
        public Wire Lone(double x, double y, bool earth = false, string? color = null)
        {
            var w = W(Fo, x, y, x, y + 20) with { Color = color ?? "" };
            Es.Add(w);
            if (earth) Es.Add(S(Fo, Pe, x, y));
            return w;
        }

        public PotentialResult Potentials() => Pots(Es);

        public void Set(CableCore core, EntityId? wire)
        {
            int i = Es.FindIndex(e => e.Id == core.Id);
            Es[i] = ((CableCore)Es[i]) with { Wire = wire };
        }

        public CableAssignmentPlan Plan(IEnumerable<Wire> wires, bool whole = false, IReadOnlyDictionary<EntityId, EntityId>? explicitCores = null, bool release = false) =>
            CableAssignment.Plan(Es, Potentials(), Cable.Id, wires.Select(w => w.Id).ToList(), whole, explicitCores, release);

        public void Apply(CableAssignmentPlan plan)
        {
            foreach (var c in plan.Changes)
            {
                int i = Es.FindIndex(e => e.Id == c.Core);
                Es[i] = ((CableCore)Es[i]) with { Wire = c.NewWire };
            }
        }
    }

    private static Dictionary<EntityId, EntityId> Map(params (EntityId W, EntityId C)[] pairs) => pairs.ToDictionary(p => p.W, p => p.C);

    [Fact]
    public void C1_pe_goes_on_the_green_yellow_core_and_other_potentials_follow_the_drawing_order()
    {
        var s = new Scene();
        var l1 = s.Lone(300, 40);          // colonne 14
        var l2 = s.Lone(100, 40);          // colonne 4 : lu avant L1
        var pe = s.Lone(50, 40, earth: true);
        var plan = s.Plan(new[] { l1, l2, pe });
        plan.Refusals.Should().BeEmpty();
        plan.Changes.Select(c => (c.Core, c.NewWire, c.OldWire)).Should().Equal(
            (s.Cores[0].Id, (EntityId?)pe.Id, (EntityId?)null), (s.Cores[1].Id, (EntityId?)l2.Id, (EntityId?)null), (s.Cores[2].Id, (EntityId?)l1.Id, (EntityId?)null));
        plan.Changes.Select(c => c.Color).Should().Equal("GNYE", "BU", "BN");
        plan.Issues.Should().NotContain(i => i.Kind == CableIssueKind.ProtectiveColorMisuse || i.Kind == CableIssueKind.ProtectiveCoreMissing);
    }

    [Fact]
    public void Plan_is_independent_of_the_order_of_selection_and_of_insertion()
    {
        var s = new Scene();
        var a = s.Lone(300, 40);
        var b = s.Lone(100, 40);
        var c = s.Lone(100, 120);          // même colonne que b, rangée plus basse
        var expected = s.Plan(new[] { a, b, c }).Changes.Select(x => (x.Core, x.NewWire)).ToList();
        expected.Select(x => x.NewWire).Should().Equal((EntityId?)b.Id, (EntityId?)c.Id, (EntityId?)a.Id);
        s.Plan(new[] { c, a, b }).Changes.Select(x => (x.Core, x.NewWire)).Should().Equal(expected);
        s.Es.Reverse();
        s.Plan(new[] { b, c, a }).Changes.Select(x => (x.Core, x.NewWire)).Should().Equal(expected);
    }

    [Fact]
    public void C2_not_enough_free_cores_refuses_everything()
    {
        var s = new Scene(3, pe: false);
        var taken = s.Lone(10, 10);
        s.Set(s.Cores[0], taken.Id);
        s.Set(s.Cores[1], taken.Id);
        var plan = s.Plan(new[] { s.Lone(100, 40), s.Lone(140, 40) });
        plan.Changes.Should().BeEmpty();
        plan.Refusals.Should().ContainSingle().Which.Should().Contain("2").And.Contain("1");
        var four = new Scene(3, pe: false);
        var p4 = four.Plan(Enumerable.Range(0, 4).Select(i => four.Lone(40 + (40 * i), 40)).ToList());
        p4.Changes.Should().BeEmpty();
        p4.Refusals.Should().NotBeEmpty();
    }

    [Fact]
    public void C3_two_segments_of_one_potential_use_a_single_core_and_the_first_wire_by_folio_then_id_is_stored()
    {
        var s = new Scene(3, pe: false);
        var a = s.Lone(100, 40);
        var b = W(s.Fo, 100, 60, 100, 80);
        s.Es.Add(b);
        var pots = s.Potentials();
        pots.OfWire(a.Id)!.Id.Should().Be(pots.OfWire(b.Id)!.Id, "segments contigus");
        var plan = s.Plan(new[] { b, a });
        plan.Changes.Should().ContainSingle();
        plan.Changes[0].NewWire.Should().Be(new[] { a.Id, b.Id }.OrderBy(i => i.Value).First());
    }

    [Fact]
    public void WholePotential_adds_every_wire_of_the_designated_potentials_without_using_more_cores()
    {
        var s = new Scene(3, pe: false);
        var a = s.Lone(100, 40);
        s.Es.Add(W(s.Fo, 100, 60, 100, 80));
        s.Plan(new[] { a }, whole: true).Changes.Should().ContainSingle();
        s.Plan(new[] { a }, whole: false).Changes.Should().ContainSingle();
    }

    [Fact]
    public void C4_a_wire_already_on_another_cable_is_refused_unless_confirmed_which_frees_the_old_core()
    {
        var s = new Scene(3, pe: false);
        var other = new Cable { Id = EntityId.New(), Tag = "W2", CoreCount = 2 };
        var w = s.Lone(100, 40);
        var oc = new CableCore { Id = EntityId.New(), CableId = other.Id, Index = 1, Color = "BU", Wire = w.Id };
        s.Es.AddRange(new Entity[] { other, oc });
        var refused = s.Plan(new[] { w });
        refused.Changes.Should().BeEmpty();
        refused.Refusals.Should().ContainSingle().Which.Should().Contain("W2");
        refused.NeedsConfirmation.Should().BeTrue();
        var ok = s.Plan(new[] { w }, release: true);
        ok.Refusals.Should().BeEmpty();
        ok.Changes.Should().HaveCount(2);
        ok.Changes.Should().Contain(c => c.Core == oc.Id && c.OldWire == w.Id && c.NewWire == null);
        ok.Changes.Should().Contain(c => c.Core == s.Cores[0].Id && c.NewWire == w.Id);
    }

    [Fact]
    public void C5_replaying_the_plan_on_the_resulting_state_gives_an_empty_plan()
    {
        var s = new Scene();
        var wires = new[] { s.Lone(300, 40), s.Lone(100, 40), s.Lone(50, 40, earth: true) };
        var plan = s.Plan(wires);
        plan.Changes.Should().HaveCount(3);
        s.Apply(plan);
        var again = s.Plan(wires);
        again.Changes.Should().BeEmpty();
        again.Refusals.Should().BeEmpty();
    }

    [Fact]
    public void Pe_without_a_free_green_yellow_core_is_refused_and_green_yellow_is_never_given_to_another_potential()
    {
        var noPe = new Scene(3, pe: false);
        var plan = noPe.Plan(new[] { noPe.Lone(50, 40, earth: true) });
        plan.Changes.Should().BeEmpty();
        plan.Refusals.Should().ContainSingle();

        var onlyGnye = new Scene(2, pe: false, colors: new[] { "GNYE", "GNYE" });
        var p = onlyGnye.Plan(new[] { onlyGnye.Lone(100, 40) });
        p.Changes.Should().BeEmpty("jamais d'âme vert-jaune pour un potentiel non PE");
        p.Refusals.Should().NotBeEmpty();
    }

    [Fact]
    public void Explicit_cores_are_honoured_and_checked()
    {
        var s = new Scene();
        var a = s.Lone(100, 40);
        var pe = s.Lone(50, 40, earth: true);
        var plan = s.Plan(new[] { a }, explicitCores: Map((a.Id, s.Cores[4].Id)));
        plan.Changes.Should().ContainSingle().Which.Should().Match<CoreAssignment>(c => c.Core == s.Cores[4].Id && c.NewWire == a.Id);

        s.Plan(new[] { a }, explicitCores: Map((a.Id, s.Cores[0].Id))).Refusals.Should().NotBeEmpty("vert-jaune hors PE");
        s.Plan(new[] { a, pe }, explicitCores: Map((a.Id, s.Cores[1].Id), (pe.Id, s.Cores[1].Id))).Refusals.Should().NotBeEmpty("même âme deux fois");

        var foreign = new CableCore { Id = EntityId.New(), CableId = EntityId.New(), Index = 1 };
        s.Es.Add(foreign);
        s.Plan(new[] { a }, explicitCores: Map((a.Id, foreign.Id))).Refusals.Should().NotBeEmpty("âme d'un autre câble");

        var busy = s.Lone(200, 40);
        s.Set(s.Cores[2], busy.Id);
        s.Plan(new[] { a }, explicitCores: Map((a.Id, s.Cores[2].Id))).Refusals.Should().NotBeEmpty("âme occupée");
        s.Plan(new[] { a }, explicitCores: Map((busy.Id, s.Cores[3].Id))).Refusals.Should().NotBeEmpty("fil non sélectionné");

        // revue m2 : PE sur une âme explicite non vert-jaune = refus symétrique
        var peOnBlue = s.Plan(new[] { pe }, explicitCores: Map((pe.Id, s.Cores[1].Id)));
        peOnBlue.Refusals.Should().ContainSingle().Which.Should().Contain("PE");
        peOnBlue.Changes.Should().BeEmpty();
        s.Plan(new[] { pe }, explicitCores: Map((pe.Id, s.Cores[0].Id))).Refusals.Should().BeEmpty();
    }

    [Fact]
    public void Review_m1_confirmation_is_not_offered_when_the_cores_are_insufficient_anyway()
    {
        var s = new Scene(1, pe: false);
        var other = new Cable { Id = EntityId.New(), Tag = "W2", CoreCount = 2 };
        var a = s.Lone(100, 40);
        var b = s.Lone(150, 40);
        s.Es.AddRange(new Entity[] { other, new CableCore { Id = EntityId.New(), CableId = other.Id, Index = 1, Color = "BU", Wire = a.Id } });
        var plan = s.Plan(new[] { a, b });
        plan.Changes.Should().BeEmpty();
        plan.NeedsConfirmation.Should().BeFalse("2 fils pour 1 âme : confirmer serait refusé");
        s.Plan(new[] { a, b }, release: true).Refusals.Should().NotBeEmpty();
        s.Plan(new[] { a }).NeedsConfirmation.Should().BeTrue("1 fil, 1 âme : la confirmation aboutit");
    }

    [Fact]
    public void Review_m3_cores_beyond_core_count_are_not_offered()
    {
        var s = new Scene(1, pe: false);
        s.Set(s.Cores[0], s.Lone(300, 40).Id);                       // âme 1 occupée
        var extra = new CableCore { Id = EntityId.New(), CableId = s.Cable.Id, Index = 9, Color = "BU" };
        s.Es.Add(extra);
        var plan = s.Plan(new[] { s.Lone(100, 40) });
        plan.Changes.Should().BeEmpty();
        plan.Refusals.Should().NotBeEmpty("seule l'âme 1 (occupée) est visible dans la liste des conducteurs");
    }

    [Fact]
    public void Unknown_cable_unknown_wire_and_too_many_wires_are_refused()
    {
        var s = new Scene();
        var w = s.Lone(100, 40);
        var pots = s.Potentials();
        CableAssignment.Plan(s.Es, pots, EntityId.New(), new[] { w.Id }, false).Refusals.Should().NotBeEmpty();
        CableAssignment.Plan(s.Es, pots, s.Cable.Id, new[] { EntityId.New() }, false).Refusals.Should().NotBeEmpty();
        CableAssignment.Plan(s.Es, pots, s.Cable.Id, Enumerable.Range(0, 1001).Select(_ => w.Id).ToList(), false).Refusals.Should().NotBeEmpty();
        CableAssignment.Plan(s.Es, pots, s.Cable.Id, Array.Empty<EntityId>(), false).Changes.Should().BeEmpty();
    }

    [Fact]
    public void Wire_color_differing_from_the_core_is_a_warning_and_nothing_else_is_written()
    {
        var s = new Scene(3, pe: false);
        var red = s.Lone(100, 40, color: "RD");
        var plan = s.Plan(new[] { red });
        plan.Refusals.Should().BeEmpty();
        plan.Issues.Should().Contain(i => i.Kind == CableIssueKind.WireColorMismatch);
        plan.Changes.Select(c => c.Core).Should().OnlyContain(id => s.Cores.Any(k => k.Id == id), "seules les âmes sont écrites (I2)");
        var s2 = new Scene(3, pe: false);
        var same = s2.Lone(140, 40, color: s2.Cores[0].Color);
        s2.Plan(new[] { same }).Issues.Should().NotContain(i => i.Kind == CableIssueKind.WireColorMismatch);
    }

    [Fact]
    public void Unassign_frees_only_the_assigned_cores_of_the_cable()
    {
        var s = new Scene(3, pe: false);
        var w = s.Lone(100, 40);
        s.Set(s.Cores[0], w.Id);
        var plan = CableAssignment.Unassign(s.Es, s.Cable.Id, s.Cores.Select(c => c.Id).ToList());
        plan.Changes.Should().ContainSingle().Which.Should().Match<CoreAssignment>(c => c.Core == s.Cores[0].Id && c.OldWire == w.Id && c.NewWire == null);
        CableAssignment.Unassign(s.Es, s.Cable.Id, new[] { EntityId.New() }).Refusals.Should().NotBeEmpty();
        var other = new CableCore { Id = EntityId.New(), CableId = EntityId.New(), Index = 1, Wire = w.Id };
        s.Es.Add(other);
        CableAssignment.Unassign(s.Es, s.Cable.Id, new[] { other.Id }).Refusals.Should().NotBeEmpty("âme d'un autre câble");
    }

    [Fact]
    public void C7_core_end_on_another_strip_is_a_warning_only_when_the_cable_end_is_a_strip()
    {
        var f = F();
        var x1 = Strip("X1");
        var x2 = Strip("X2");
        var sym = S(f, Term, 50, 100);
        var other = S(f, Term, 90, 100);
        var t1 = T(x1, L(sym));
        var t2 = T(x2, L(other));
        var cable = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 2, From = x1.Id, To = x2.Id };
        var good = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 1, Color = "BU", From = new SymbolLink(sym.Id, "1"), To = new SymbolLink(other.Id, "1") };
        var bad = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 2, Color = "BN", From = new SymbolLink(other.Id, "1") };
        var es = new List<Entity> { f, x1, x2, sym, other, t1, t2, cable, good, bad };
        var issues = CableCheck.Run(es, Pots(es)).Where(i => i.Kind == CableIssueKind.CoreEndStripMismatch).ToList();
        issues.Should().ContainSingle().Which.Subject.Should().Be(bad.Id);
        issues[0].Detail.Should().Contain("X2").And.Contain("X1");
        // câble dont les extrémités ne sont pas des borniers : aucun constat
        es[es.IndexOf(cable)] = cable with { From = null, To = null };
        CableCheck.Run(es, Pots(es)).Should().NotContain(i => i.Kind == CableIssueKind.CoreEndStripMismatch);
    }

    [Property(MaxTest = 60)]
    public Property Never_a_green_yellow_core_outside_pe_and_never_pe_on_another_color(NonNegativeInt seed)
    {
        var rnd = new System.Random(seed.Get);
        var palette = new[] { "GNYE", "BU", "BN", "BK", "GY", "RD" };
        int n = rnd.Next(1, 8);
        var s = new Scene(n, pe: false, colors: Enumerable.Range(0, n).Select(_ => palette[rnd.Next(palette.Length)]).ToArray());
        var wires = new List<Wire>();
        int count = rnd.Next(1, 8);
        for (int i = 0; i < count; i++) wires.Add(s.Lone(30 + (40 * i), 40 + (rnd.Next(3) * 40), earth: rnd.Next(4) == 0));
        var plan = s.Plan(wires);
        var pots = s.Potentials();
        bool ok = plan.Refusals.Count > 0 ? plan.Changes.Count == 0
            : plan.Changes.All(c => c.NewWire is not { } w || (pots.OfWire(w)!.Names.Contains("PE") == CoreColors.IsProtective(c.Color)));
        bool distinct = plan.Changes.Select(c => c.Core).Distinct().Count() == plan.Changes.Count;
        return (ok && distinct).ToProperty();
    }
}
