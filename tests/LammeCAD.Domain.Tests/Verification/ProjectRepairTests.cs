using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

/// <summary>Réparation automatique : seuls les liens vers un symbole ou un fil absent sont levés ; plan pur et déterministe.</summary>
public class ProjectRepairTests
{
    private static EntityId I(int n) => VerificationFixtures.Id(n);

    private static List<Entity> Healthy() => new()
    {
        new ProjectInfo { Id = I(1) }, new Folio { Id = I(2), Number = 1 },
        new SymbolInstance { Id = I(3), FolioId = I(2), SymbolKey = VerificationFixtures.Term, Position = new Point2(0, 0) },
        new Wire { Id = I(4), FolioId = I(2), Points = ValueList.Of(new Point2(0, 5), new Point2(0, 50)) },
        new TerminalStrip { Id = I(10), Tag = "X1" },
        new Terminal { Id = I(11), StripId = I(10), Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(I(3), ""), Bridge = "A" }, new TerminalLevel()) },
        new Cable { Id = I(20), Tag = "W1" },
        new CableCore { Id = I(21), CableId = I(20), Color = "BN", Wire = I(4), From = new SymbolLink(I(3), "1"), To = new SymbolLink(I(3), "2") },
        new PlcDevice { Id = I(30), Tag = "PLC" },
        new IoModule { Id = I(31), PlcId = I(30) },
        new IoPoint { Id = I(32), ModuleId = I(31), Address = "I0.0", Symbol = new SymbolLink(I(3), "") },
    };

    [Fact]
    public void A_consistent_project_needs_no_repair()
    {
        ProjectRepair.Plan(Healthy()).Should().BeEmpty();
    }

    [Fact]
    public void Links_to_a_missing_symbol_or_wire_are_cleared_and_nothing_else_changes()
    {
        var es = Healthy();
        es.RemoveAll(e => e.Id == I(3) || e.Id == I(4));   // symbole et fil supprimés hors de l'application

        var plan = ProjectRepair.Plan(es);
        plan.Select(a => (a.Kind, a.Subject, a.Detail)).Should().Equal(
            (RepairKind.MissingSymbolLink, I(11), "1"),
            (RepairKind.MissingSymbolLink, I(32), "I0.0"),
            (RepairKind.MissingWire, I(21), "BN"));

        var t = (Terminal)plan[0].Updated;
        t.Levels.Should().HaveCount(2);
        t.Levels[0].Should().Be(new TerminalLevel { Bridge = "A" }, "seul le lien est levé, le pont reste");
        t.Should().Be((Terminal)es.Single(e => e.Id == I(11)) with { Levels = t.Levels });
        ((IoPoint)plan[1].Updated).Should().Be((IoPoint)es.Single(e => e.Id == I(32)) with { Symbol = null });
        ((CableCore)plan[2].Updated).Should().Be((CableCore)es.Single(e => e.Id == I(21)) with { Wire = null, From = null, To = null });

        for (int k = 1; k <= 5; k++)
        {
            var shuffled = es.OrderBy(e => (e.Id.Value.GetHashCode() * k) % 17).ToList();
            ProjectRepair.Plan(shuffled).Should().Equal(plan);
        }
    }

    [Fact]
    public void A_link_to_an_entity_of_the_wrong_kind_counts_as_missing()
    {
        var es = Healthy();
        es.Add(new CableCore { Id = I(22), CableId = I(20), Color = "BK", Wire = I(3), To = new SymbolLink(I(4), "1") });
        var a = ProjectRepair.Plan(es).Should().ContainSingle().Which;
        a.Kind.Should().Be(RepairKind.MissingWire);
        ((CableCore)a.Updated).Should().Match<CableCore>(c => c.Wire == null && c.To == null);
    }
}
