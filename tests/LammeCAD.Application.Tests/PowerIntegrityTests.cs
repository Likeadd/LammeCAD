using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Règles d'intégrité des tableaux et circuits (spec phase 7 § Intégrité, ADR-0009 § 2-3) et application des plans au document.</summary>
public class PowerIntegrityTests
{
    private static readonly Board Td = new() { Id = EntityId.New(), Tag = "TD1", Ks = 0.8 };

    private static Circuit Circ(string tag, double kw = 1, PhaseSet ph = PhaseSet.None) => new()
    {
        Id = EntityId.New(), BoardId = Td.Id, Tag = tag, Phases = ph, Load = new CircuitLoad { Power = kw },
        Cable = new CircuitCable { Reference = "R2V", CrossSection = 2.5, Length = 10 },
    };

    private static ProjectDocument WithBoard()
    {
        var doc = ProjectDocument.CreateNew("T");
        using var tx = doc.Begin("tableau");
        tx.Add(Td);
        tx.Commit();
        return doc;
    }

    private static void Run(ProjectDocument doc, Action<Transaction> a)
    {
        using var tx = doc.Begin("op");
        a(tx);
        tx.Commit();
    }

    public static IEnumerable<object[]> Invalid() => new[]
    {
        new object[] { new Circuit { Id = EntityId.New(), BoardId = EntityId.New() } },
        new object[] { Circ("A") with { PhaseCount = 5 } },
        new object[] { Circ("A") with { Load = null! } },
        new object[] { Circ("A") with { Load = new CircuitLoad { PowerFactor = double.NaN } } },
        new object[] { Circ("A") with { PhasesLocked = true } },
        new object[] { Circ("A") with { Phases = PhaseSet.L1 | PhaseSet.L2 } },
        new object[] { Circ("A") with { Cable = new CircuitCable { Length = -1 } } },
        new object[] { Circ("A") with { Protection = new CircuitProtection { Kind = (ProtectionKind)77 } } },
        new object[] { Td with { Id = EntityId.New(), Ks = 0 } },
        new object[] { Td with { Id = EntityId.New(), Voltage = double.PositiveInfinity } },
        new object[] { Td with { Id = EntityId.New(), Tag = null! } },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Invalid_boards_and_circuits_are_refused_on_add_and_on_load(Entity e)
    {
        var doc = WithBoard();
        var ex = FluentActions.Invoking(() => Run(doc, tx => tx.Add(e))).Should().Throw<Exception>().Which;
        (ex is ArgumentException or InvalidOperationException).Should().BeTrue(ex.GetType().Name);
        doc.Contains(e.Id).Should().BeFalse();
        FluentActions.Invoking(() => doc.Load(doc.Entities.Append(e).ToList())).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Circuit_requires_its_board_removal_is_refused_and_cascade_removes_circuits_with_exact_undo()
    {
        var doc = WithBoard();
        var a = Circ("A");
        var b = Circ("B");
        Run(doc, tx => { tx.Add(a); tx.Add(b); });
        FluentActions.Invoking(() => Run(doc, tx => tx.Update(a with { BoardId = EntityId.New() }))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => Run(doc, tx => tx.Remove(Td.Id))).Should().Throw<InvalidOperationException>();
        Run(doc, tx => tx.RemoveCascade(Td.Id));
        doc.Contains(a.Id).Should().BeFalse();
        doc.Contains(Td.Id).Should().BeFalse();
        doc.Undo();
        doc.Get(a.Id).Should().Be(a);
        doc.Get(b.Id).Should().Be(b);
        doc.Get(Td.Id).Should().Be(Td);
    }

    [Fact]
    public void Dangling_weak_links_are_accepted_by_the_document()
    {
        var doc = WithBoard();
        var a = Circ("A") with { LoadRef = EntityId.New() };
        Run(doc, tx => { tx.Add(a); tx.Add(new Board { Id = EntityId.New(), Tag = "TD2", SupplyCircuit = EntityId.New() }); });
        PowerBalance.Compute(doc.Entities).Issues.Select(i => i.Kind).Should().Contain(new[] { PowerIssueKind.MissingLoadRef, PowerIssueKind.MissingSupplyCircuit });
    }

    private static void Apply(ProjectDocument doc, GeneratedFolioPlan plan) => Run(doc, tx =>
    {
        foreach (var id in plan.Removed) tx.Remove(id);
        foreach (var e in plan.Added) tx.Add(e);
        foreach (var e in plan.Updated) tx.Update(e);
    });

    [Fact]
    public void Phase_and_single_line_plans_apply_to_the_document_without_integrity_violation()
    {
        var doc = WithBoard();
        var cs = Enumerable.Range(1, 10).Select(i => Circ($"C{i}", i)).ToList();
        Run(doc, tx => cs.ForEach(tx.Add));
        var phases = PhaseBalancer.Plan(doc.Entities);
        Run(doc, tx => { foreach (var ch in phases.Changes) tx.Update<Circuit>(ch.Circuit, c => PhasePlan.Apply(c, ch)); });
        PhaseBalancer.Plan(doc.Entities).IsEmpty.Should().BeTrue();

        var o = new SingleLineOptions(Width: 200);                         // 3 départs par page → 4 pages
        Apply(doc, SingleLineGenerator.Plan(doc.Entities, Td.Id, o));
        doc.Folios.Count(f => f.Kind == FolioKind.SingleLine).Should().Be(4);
        SingleLineGenerator.Plan(doc.Entities, Td.Id, o).IsEmpty.Should().BeTrue();

        // annotation utilisateur sur la page 3, puis 8 circuits supprimés → 1 page ; pages 2 et 4 retirées, page 3 conservée
        var page3 = doc.Folios.Where(f => f.Kind == FolioKind.SingleLine).OrderBy(f => f.Number).ElementAt(2);
        var note = new TextItem { Id = EntityId.New(), FolioId = page3.Id, Text = "à vérifier" };
        Run(doc, tx => { tx.Add(note); foreach (var c in cs.Skip(2)) tx.Remove(c.Id); });
        Apply(doc, SingleLineGenerator.Plan(doc.Entities, Td.Id, o));
        doc.Folios.Where(f => f.Kind == FolioKind.SingleLine).Select(f => f.Id).Should().HaveCount(2).And.Contain(page3.Id);
        doc.EntitiesOf(page3.Id).Should().Equal(note);
        SingleLineGenerator.Plan(doc.Entities, Td.Id, o).IsEmpty.Should().BeTrue();

        // tableau supprimé en cascade : la régénération retire la page générée, garde la page annotée ; annulation exacte
        var before = doc.Entities.ToDictionary(e => e.Id);
        Run(doc, tx => tx.RemoveCascade(Td.Id));
        Apply(doc, SingleLineGenerator.Plan(doc.Entities, Td.Id, o));
        doc.Folios.Should().Contain(f => f.Id == page3.Id).And.HaveCount(2, "folio initial + page annotée");
        doc.Undo();
        doc.Undo();
        doc.Entities.ToDictionary(e => e.Id).Should().BeEquivalentTo(before);
    }
}
