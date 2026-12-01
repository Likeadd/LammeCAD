using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;
using Random = System.Random;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 14 L3-b [CRITIQUE] : création, genre, appariement en une transaction, symétrie sous undo/redo et suppression (B1-B4, B7).</summary>
public class ConnectorServiceTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public ConnectorService Svc { get; }
        public TerminalService Terminals { get; }

        public Rig()
        {
            var catalog = ElectricalScene.Catalog();
            var pots = new PotentialService(Doc, catalog);
            Svc = new ConnectorService(Doc, catalog, pots);
            Terminals = new TerminalService(Doc, catalog, pots);
        }

        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

        public void OneStep(Action action, string name)
        {
            var before = Snap();
            int steps = Doc.UndoHistory.Count;
            action();
            Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
            Doc.UndoHistory[^1].Name.Should().Be(name);
            var after = Snap();
            after.Should().NotEqual(before);
            Doc.Undo();
            Snap().Should().BeEquivalentTo(before);
            Doc.Redo();
            Snap().Should().BeEquivalentTo(after);
        }

        /// <summary>Symétrie : cible présente et connecteur reconnaît l'appariement ; cible absente = MateMissing signalé.</summary>
        public List<string> SymmetryErrors()
        {
            var errs = new List<string>();
            var issues = ConnectorMating.Check(Doc.Entities.ToList());
            foreach (var a in Doc.All<TerminalStrip>().Where(s => s.MateId != null))
            {
                var b = Doc.Get<TerminalStrip>(a.MateId!.Value);
                if (b == null) { if (!issues.Any(i => i.Kind == ConnectorIssueKind.MateMissing && i.Subject == a.Id)) errs.Add($"{a.Tag} : MateMissing non signalé"); }
                else if (b.Kind == TerminalStripKind.Connector && b.MateId != a.Id) errs.Add($"{a.Tag} → {b.Tag} asymétrique");
            }
            return errs;
        }
    }

    [Fact]
    public void Create_is_one_named_undo_step_and_makes_locked_named_pins()
    {
        var r = new Rig();
        TerminalStrip? c = null;
        r.OneStep(() => c = r.Svc.Create("X10", ConnectorGender.Male, 4, "A1"), "Nouveau connecteur");
        c = r.Doc.Get<TerminalStrip>(c!.Id)!;
        c.Kind.Should().Be(TerminalStripKind.Connector);
        c.Gender.Should().Be(ConnectorGender.Male);
        var pins = TerminalNumbering.Ordered(r.Doc.Entities.ToList(), c.Id);
        pins.Select(p => p.Number).Should().Equal("A1", "A2", "A3", "A4");
        pins.Should().OnlyContain(p => p.NumberLocked && p.Levels.Count == 1);
        r.Terminals.AutoNumber(renumberExisting: true).Should().Be(0, "les noms de broches sont verrouillés");
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData("  ", 4)]
    [InlineData("X1\u0001", 4)]
    [InlineData("X10", 0)]
    [InlineData("X10", 1001)]
    public void Create_refuses_invalid_input_without_a_change_set(string tag, int pins)
    {
        var r = new Rig();
        int steps = r.Doc.UndoHistory.Count;
        r.Svc.Invoking(s => s.Create(tag, ConnectorGender.None, pins)).Should().Throw<ArgumentException>();
        r.Doc.UndoHistory.Count.Should().Be(steps);
        r.Doc.All<TerminalStrip>().Should().BeEmpty();
    }

    [Fact]
    public void Create_refuses_a_tag_already_used_by_any_strip_and_a_text_longer_than_256()
    {
        var r = new Rig();
        r.Terminals.CreateStrip("X1");
        r.Svc.Invoking(s => s.Create("X1", ConnectorGender.None, 2)).Should().Throw<InvalidOperationException>().WithMessage("*existe déjà*");
        r.Svc.Invoking(s => s.Create(new string('X', 257), ConnectorGender.None, 2)).Should().Throw<ArgumentException>();
        r.Svc.Invoking(s => s.Create("X2", ConnectorGender.None, 2, new string('1', 257))).Should().Throw<ArgumentException>();
        r.Doc.All<TerminalStrip>().Should().ContainSingle();
    }

    [Fact]
    public void SetGender_is_one_step_keeps_the_mate_and_is_refused_on_a_terminal_block()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.None, 1);
        var block = r.Terminals.CreateStrip("X1");
        r.OneStep(() => r.Svc.SetGender(a.Id, ConnectorGender.Female), "Genre du connecteur");
        r.Svc.Invoking(s => s.SetGender(block.Id, ConnectorGender.Male)).Should().Throw<InvalidOperationException>();
        r.Svc.Invoking(s => s.SetGender(EntityId.New(), ConnectorGender.Male)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Setting_the_same_gender_writes_no_change_set()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.Male, 1);
        int steps = r.Doc.UndoHistory.Count;
        r.Svc.SetGender(a.Id, ConnectorGender.Male);
        r.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Setting_a_gender_equal_to_the_mate_is_allowed_and_reported_by_the_check()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.Male, 1);
        var b = r.Svc.Create("X11", ConnectorGender.Female, 1);
        r.Svc.Apply(r.Svc.PlanMate(a.Id, b.Id), "Apparier les connecteurs");
        r.Svc.SetGender(b.Id, ConnectorGender.Male);
        r.Svc.BuildConnections().Issues.Should().Contain(i => i.Kind == ConnectorIssueKind.SameGender);
    }

    [Fact]
    public void B1_mate_is_one_named_step_updates_two_connectors_and_undo_restores_exactly()
    {
        var r = new Rig();
        var x10 = r.Svc.Create("X10", ConnectorGender.Male, 2);
        var x11 = r.Svc.Create("X11", ConnectorGender.Female, 2);
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanMate(x10.Id, x11.Id), "Apparier les connecteurs").Should().Be(2), "Apparier les connecteurs");
        r.Doc.Get<TerminalStrip>(x10.Id)!.MateId.Should().Be(x11.Id);
        r.Doc.Get<TerminalStrip>(x11.Id)!.MateId.Should().Be(x10.Id);
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanUnmate(x11.Id), "Désapparier les connecteurs").Should().Be(2), "Désapparier les connecteurs");
        r.SymmetryErrors().Should().BeEmpty();
    }

    [Fact]
    public void B2_mating_elsewhere_releases_the_former_partner_in_the_same_undo_step()
    {
        var r = new Rig();
        var x10 = r.Svc.Create("X10", ConnectorGender.Male, 1);
        var x11 = r.Svc.Create("X11", ConnectorGender.Female, 1);
        var x12 = r.Svc.Create("X12", ConnectorGender.Female, 1);
        r.Svc.Apply(r.Svc.PlanMate(x10.Id, x11.Id), "Apparier les connecteurs");
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanMate(x10.Id, x12.Id), "Apparier les connecteurs").Should().Be(3), "Apparier les connecteurs");
        r.Doc.Get<TerminalStrip>(x11.Id)!.MateId.Should().BeNull();
        r.SymmetryErrors().Should().BeEmpty();
        r.Doc.Undo();
        r.Doc.Get<TerminalStrip>(x11.Id)!.MateId.Should().Be(x10.Id);
        r.Doc.Get<TerminalStrip>(x12.Id)!.MateId.Should().BeNull();
        r.SymmetryErrors().Should().BeEmpty();
    }

    [Fact]
    public void B4_refused_plans_throw_with_the_reason_and_write_nothing()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.Male, 1);
        var b = r.Svc.Create("X11", ConnectorGender.Male, 1);
        var before = r.Snap();
        int steps = r.Doc.UndoHistory.Count;
        var plan = r.Svc.PlanMate(a.Id, b.Id);
        plan.IsRefused.Should().BeTrue();
        r.Svc.Invoking(s => s.Apply(plan, "Apparier les connecteurs")).Should().Throw<InvalidOperationException>().WithMessage("*genre*");
        r.Doc.UndoHistory.Count.Should().Be(steps);
        r.Snap().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void An_empty_plan_writes_no_change_set()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.None, 1);
        int steps = r.Doc.UndoHistory.Count;
        r.Svc.Apply(r.Svc.PlanUnmate(a.Id), "Désapparier les connecteurs").Should().Be(0);
        r.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void A_stale_plan_is_refused_and_writes_nothing()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.None, 1);
        var b = r.Svc.Create("X11", ConnectorGender.None, 1);
        var c = r.Svc.Create("X12", ConnectorGender.None, 1);
        var plan = r.Svc.PlanMate(a.Id, b.Id);
        r.Svc.Apply(r.Svc.PlanMate(a.Id, c.Id), "Apparier les connecteurs");
        var before = r.Snap();
        r.Svc.Invoking(s => s.Apply(plan, "Apparier les connecteurs")).Should().Throw<StalePlanException>();
        r.Snap().Should().BeEquivalentTo(before);
        r.SymmetryErrors().Should().BeEmpty();
    }

    [Fact]
    public void Review_M1_plan_then_removal_undo_then_apply_is_stale_and_keeps_symmetry()
    {
        var r = new Rig();
        var xa = r.Svc.Create("XA", ConnectorGender.None, 1);
        var xb = r.Svc.Create("XB", ConnectorGender.None, 1);
        var xc = r.Svc.Create("XC", ConnectorGender.None, 1);
        r.Svc.Apply(r.Svc.PlanMate(xa.Id, xc.Id), "Apparier les connecteurs");
        r.Terminals.RemoveStrip(xc.Id);
        var plan = r.Svc.PlanMate(xa.Id, xb.Id);
        r.Doc.Undo();                                           // XC revient avec MateId = XA
        var before = r.Snap();
        r.Svc.Invoking(s => s.Apply(plan, "Apparier les connecteurs")).Should().Throw<StalePlanException>();
        r.Snap().Should().BeEquivalentTo(before);
        r.SymmetryErrors().Should().BeEmpty();
        var unmate = r.Svc.PlanUnmate(xa.Id);
        r.Terminals.AddTerminals(xb.Id, 1);
        r.Svc.Invoking(s => s.Apply(unmate, "Désapparier les connecteurs")).Should().Throw<StalePlanException>();
    }

    [Fact]
    public void B7_deleting_a_mated_connector_leaves_the_other_dangling_then_MateMissing_and_undo_restores_symmetry()
    {
        var r = new Rig();
        var x10 = r.Svc.Create("X10", ConnectorGender.Male, 2);
        var x11 = r.Svc.Create("X11", ConnectorGender.Female, 2);
        r.Svc.Apply(r.Svc.PlanMate(x10.Id, x11.Id), "Apparier les connecteurs");
        r.Terminals.RemoveStrip(x11.Id);
        r.Doc.Get<TerminalStrip>(x10.Id)!.MateId.Should().Be(x11.Id);
        r.Svc.BuildConnections().Issues.Should().Contain(i => i.Kind == ConnectorIssueKind.MateMissing && i.Subject == x10.Id);
        r.SymmetryErrors().Should().BeEmpty();
        r.Doc.Undo();
        r.SymmetryErrors().Should().BeEmpty();
        r.Svc.BuildConnections().Issues.Should().NotContain(i => i.Kind == ConnectorIssueKind.MateMissing);
        r.Svc.BuildConnections().Pairs.Should().ContainSingle();
        // l'ancien appariement pendant ne bloque pas un nouvel appariement
        r.Doc.Redo();
        var x12 = r.Svc.Create("X12", ConnectorGender.Female, 1);
        r.Svc.Apply(r.Svc.PlanMate(x10.Id, x12.Id), "Apparier les connecteurs");
        r.SymmetryErrors().Should().BeEmpty();
        r.Doc.Get<TerminalStrip>(x12.Id)!.MateId.Should().Be(x10.Id);
    }

    [Fact]
    public void AssignPin_links_level_one_in_one_step_clears_with_null_and_refuses_non_connector_pins_and_unknown_symbols()
    {
        var r = new Rig();
        var folio = r.Doc.All<Folio>().First();
        var c = r.Svc.Create("X10", ConnectorGender.Male, 2);
        var pin = TerminalNumbering.Ordered(r.Doc.Entities.ToList(), c.Id)[0];
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = ElectricalScene.Term };
        using (var tx = r.Doc.Begin("scène")) { tx.Add(sym); tx.Commit(); }
        r.OneStep(() => r.Svc.AssignPin(pin.Id, new SymbolLink(sym.Id)), "Affecter la broche du connecteur");
        r.Doc.Get<Terminal>(pin.Id)!.Levels[0].Symbol.Should().Be(new SymbolLink(sym.Id));
        r.OneStep(() => r.Svc.AssignPin(pin.Id, null), "Affecter la broche du connecteur");
        var block = r.Terminals.CreateStrip("X1");
        var bt = r.Terminals.AddTerminals(block.Id, 1)[0];
        r.Svc.Invoking(s => s.AssignPin(bt.Id, new SymbolLink(sym.Id))).Should().Throw<InvalidOperationException>().WithMessage("*connecteur*");
        r.Svc.Invoking(s => s.AssignPin(pin.Id, new SymbolLink(EntityId.New()))).Should().Throw<InvalidOperationException>();
        r.Svc.Invoking(s => s.AssignPin(EntityId.New(), null)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void BuildConnections_lists_the_pairs_of_the_document()
    {
        var r = new Rig();
        var a = r.Svc.Create("X10", ConnectorGender.Male, 3);
        var b = r.Svc.Create("X11", ConnectorGender.Female, 3);
        r.Svc.Apply(r.Svc.PlanMate(a.Id, b.Id), "Apparier les connecteurs");
        var list = r.Svc.BuildConnections();
        list.Pairs.Should().ContainSingle().Which.Pins.Should().HaveCount(3);
        list.Issues.Should().BeEmpty();
    }

    /// <summary>B3 côté document : suite aléatoire de création, appariement, désappariement, suppression, undo et redo.</summary>
    [Property(MaxTest = 120)]
    public Property B3_symmetry_holds_or_MateMissing_is_reported_through_the_document_with_undo_and_redo(DoNotSize<int> graine)
    {
        var r = new Rig();
        var rnd = new Random(graine.Item);
        var genders = new[] { ConnectorGender.None, ConnectorGender.Male, ConnectorGender.Female };
        for (int i = 0; i < 4; i++) r.Svc.Create("X" + i, genders[rnd.Next(3)], 1);
        int next = 4;
        var errs = new List<string>();
        for (int step = 0; step < 25 && errs.Count == 0; step++)
        {
            var ids = r.Doc.All<TerminalStrip>().Select(s => s.Id).OrderBy(i => i.Value).ToList();
            EntityId Pick() => ids.Count == 0 ? EntityId.New() : ids[rnd.Next(ids.Count)];
            try
            {
                switch (rnd.Next(7))
                {
                    case 0 or 1:
                        var plan = r.Svc.PlanMate(Pick(), Pick());
                        if (!plan.IsRefused) r.Svc.Apply(plan, "Apparier les connecteurs");
                        break;
                    case 2: r.Svc.Apply(r.Svc.PlanUnmate(Pick()), "Désapparier les connecteurs"); break;
                    case 3: if (ids.Count > 0) r.Terminals.RemoveStrip(Pick()); break;
                    case 4: if (r.Doc.CanUndo) r.Doc.Undo(); break;
                    case 5: if (r.Doc.CanRedo) r.Doc.Redo(); break;
                    default: r.Svc.Create("X" + next++, genders[rnd.Next(3)], 1); break;
                }
            }
            catch (InvalidOperationException)
            {
                // refus attendu (cible absente) : rien n'a été écrit ; la symétrie est vérifiée juste après
            }
            errs.AddRange(r.SymmetryErrors());
        }
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(" ; ", errs.Take(3))}");
    }
}
