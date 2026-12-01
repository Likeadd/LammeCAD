using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 14 L3-a : application des plans de bornes en une transaction nommée, refus, plan périmé, modèle (A1, A2, A4, A8).</summary>
public class TerminalCommandsTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public TerminalService Terminals { get; }
        public TerminalStrip X1 { get; }
        public IReadOnlyList<Terminal> T { get; }

        public Rig(int terminals = 5)
        {
            var catalog = ElectricalScene.Catalog();
            Terminals = new TerminalService(Doc, catalog, new PotentialService(Doc, catalog));
            X1 = Terminals.CreateStrip("X1");
            T = Terminals.AddTerminals(X1.Id, terminals);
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
    }

    [Fact]
    public void A1_bridge_is_one_named_undo_step_and_undo_restores_the_initial_state()
    {
        var r = new Rig();
        var ids = r.T.Take(3).Select(t => t.Id).ToList();
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanBridge(ids, 1), "Ajouter un pont").Should().Be(3), "Ajouter un pont");
        r.Doc.All<Terminal>().Count(t => t.Levels[0].Bridge == "P1").Should().Be(3);
        r.Doc.All<Terminal>().Should().OnlyContain(t => t.Order > 0, "ordre inchangé");
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanBridgeRemove(r.X1.Id, "P1"), "Retirer le pont"), "Retirer le pont");
    }

    [Fact]
    public void A2_refused_plan_writes_nothing_and_throws_with_the_reason()
    {
        var r = new Rig();
        r.Terminals.Apply(r.Terminals.PlanBridge(new[] { r.T[0].Id, r.T[2].Id }, 1), "Ajouter un pont");
        int steps = r.Doc.UndoHistory.Count;
        var before = r.Snap();
        var plan = r.Terminals.PlanBridge(new[] { r.T[1].Id, r.T[3].Id }, 1);
        plan.IsRefused.Should().BeTrue();
        r.Terminals.Invoking(s => s.Apply(plan, "Ajouter un pont")).Should().Throw<InvalidOperationException>().WithMessage("*chevauche*");
        r.Doc.UndoHistory.Count.Should().Be(steps);
        r.Snap().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A_stale_plan_is_refused_and_an_empty_plan_gives_no_change_set()
    {
        var r = new Rig();
        var plan = r.Terminals.PlanBridge(new[] { r.T[0].Id, r.T[1].Id }, 1);
        r.Terminals.Link(r.T[0].Id, 1, null);                                     // ne change rien mais ...
        using (var tx = r.Doc.Begin("n")) { tx.Update(r.Doc.Get<Terminal>(r.T[0].Id)! with { Number = "99" }); tx.Commit(); }
        int steps = r.Doc.UndoHistory.Count;
        r.Terminals.Invoking(s => s.Apply(plan, "Ajouter un pont")).Should().Throw<StalePlanException>();
        r.Doc.UndoHistory.Count.Should().Be(steps);

        var move = r.Terminals.PlanMove(r.X1.Id, new[] { r.T[0].Id }, 0, false);
        r.Terminals.Apply(move, "Réordonner les bornes").Should().Be(5);
        r.Terminals.Apply(r.Terminals.PlanMove(r.X1.Id, new[] { r.T[0].Id }, 0, false), "Réordonner les bornes").Should().Be(0);
        r.Doc.UndoHistory.Count.Should().Be(steps + 1);
    }

    [Fact]
    public void A4_move_is_one_undo_step_with_orders_10_20_and_numbers_unchanged()
    {
        var r = new Rig();
        var numbers = r.Doc.All<Terminal>().ToDictionary(t => t.Id, t => t.Number);
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanMove(r.X1.Id, new[] { r.T[4].Id }, 0, false), "Réordonner les bornes"), "Réordonner les bornes");
        var ordered = TerminalNumbering.Ordered(r.Doc.Entities.ToList(), r.X1.Id);
        ordered.Select(t => t.Order).Should().Equal(10, 20, 30, 40, 50);
        ordered[0].Id.Should().Be(r.T[4].Id);
        r.Doc.All<Terminal>().ToDictionary(t => t.Id, t => t.Number).Should().BeEquivalentTo(numbers);
    }

    [Fact]
    public void A4_move_that_breaks_bridges_is_refused_then_applies_with_drop_and_one_step()
    {
        var r = new Rig();
        r.Terminals.Apply(r.Terminals.PlanBridge(new[] { r.T[0].Id, r.T[1].Id }, 1), "Ajouter un pont");
        r.Terminals.Apply(r.Terminals.PlanBridge(new[] { r.T[2].Id, r.T[3].Id }, 1), "Ajouter un pont");
        r.Terminals.PlanMove(r.X1.Id, new[] { r.T[2].Id }, 1, false).IsRefused.Should().BeTrue();
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanMove(r.X1.Id, new[] { r.T[2].Id }, 1, true), "Réordonner les bornes"), "Réordonner les bornes");
        r.Doc.Undo();
        r.Doc.All<Terminal>().Count(t => t.Levels[0].Bridge.Length > 0).Should().Be(4, "l'annulation rend les ponts");
    }

    [Fact]
    public void Jumper_is_one_undo_step_and_scoped_auto_numbering_touches_only_the_chosen_strip()
    {
        var r = new Rig(4);
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanJumper(new[] { (r.T[0].Id, 1), (r.T[3].Id, 1) }), "Ajouter un cavalier"), "Ajouter un cavalier");
        var x2 = r.Terminals.CreateStrip("X2");
        var t2 = r.Terminals.AddTerminals(x2.Id, 3);
        foreach (var t in r.Doc.All<Terminal>().ToList())
        {
            using var tx = r.Doc.Begin("scramble");
            tx.Update(t with { Number = "Z" + t.Number });
            tx.Commit();
        }
        r.Terminals.AutoNumber(renumberExisting: true, new HashSet<EntityId> { x2.Id }).Should().Be(3);
        r.Doc.All<Terminal>().Where(t => t.StripId == r.X1.Id).Should().OnlyContain(t => t.Number.StartsWith('Z'));
        r.Doc.All<Terminal>().Where(t => t.StripId == x2.Id).Select(t => t.Number).Should().BeEquivalentTo("1", "2", "3");
        _ = t2;
    }

    [Fact]
    public void Selections_above_the_bound_are_refused()
    {
        var r = new Rig(2);
        var many = Enumerable.Range(0, TerminalService.MaxTerminalsPerCall + 1).Select(_ => EntityId.New()).ToList();
        r.Terminals.Invoking(s => s.PlanBridge(many, 1)).Should().Throw<ArgumentException>();
        r.Terminals.Invoking(s => s.PlanMove(r.X1.Id, many, 0, false)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Strip_report_and_coherence_are_read_only()
    {
        var r = new Rig(3);
        int steps = r.Doc.UndoHistory.Count;
        var rep = r.Terminals.BuildStripReport(r.X1.Id);
        rep.Rows.Should().HaveCount(3);
        rep.Header.Terminals.Should().Be(3);
        r.Terminals.CheckCoherence().Should().BeEmpty();
        r.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void A8_document_refuses_gender_on_a_terminal_block_self_mating_and_long_jumper_but_tolerates_a_missing_mate()
    {
        var r = new Rig(1);
        void Update(Func<TerminalStrip, TerminalStrip> f)
        {
            using var tx = r.Doc.Begin("x");
            tx.Update(f(r.Doc.Get<TerminalStrip>(r.X1.Id)!));
            tx.Commit();
        }
        r.Invoking(_ => Update(s => s with { Gender = ConnectorGender.Male })).Should().Throw<ArgumentException>("bornier avec genre");
        r.Invoking(_ => Update(s => s with { Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male, MateId = s.Id })).Should().Throw<ArgumentException>("auto-appariement");
        Update(s => s with { Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male, MateId = EntityId.New() });   // cible absente tolérée (I8)
        var t = r.Doc.Get<Terminal>(r.T[0].Id)!;
        foreach (var bad in new[] { new string('j', 65), "a\nb" })
        {
            var update = () => { using var tx = r.Doc.Begin("x"); tx.Update(t with { Levels = ValueList.Of(new TerminalLevel { Jumper = bad }) }); tx.Commit(); };
            update.Should().Throw<ArgumentException>();
        }
        var all = r.Doc.Entities.Select(e => e is TerminalStrip s ? s with { Kind = TerminalStripKind.TerminalBlock, Gender = ConnectorGender.Female } : e).ToList();
        FluentActions.Invoking(() => ProjectDocument.ValidateWhole(all)).Should().Throw<InvalidDataException>();
    }
}
