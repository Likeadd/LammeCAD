using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Power;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Verification;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.SingleLine;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Application.Tests;

/// <summary>L5-d : GenerateSynoptic = une transaction, idempotente, sans effet électrique ni sur les rapports (I21).</summary>
public class SynopticServiceTests
{
    private static Circuit Feeder(EntityId board, string tag) => new()
    {
        Id = EntityId.New(), BoardId = board, Tag = tag, PhaseCount = 3, Load = new CircuitLoad { Kind = LoadKind.Other, Power = 0 },
        Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = 63, Curve = "C", BreakingCapacity = 10 },
        Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 16, Length = 20, InstallationMethod = "E" },
    };

    private static (TestEnv T, PowerService S, Board Tgbt, Circuit Q1) Project()
    {
        var t = new TestEnv();
        var s = new PowerService(t.Doc);
        var tgbt = s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TGBT" });
        var q1 = s.CreateCircuit(Feeder(tgbt.Id, "Q1"));
        s.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", SupplyCircuit = q1.Id });
        return (t, s, tgbt, q1);
    }

    private static Dictionary<EntityId, string> Snap(ProjectDocument d) => d.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void Generation_is_one_undo_step_idempotent_and_undo_is_exact()
    {
        var (t, s, _, _) = Project();
        var d = t.Doc;
        var before = Snap(d);
        int steps = d.UndoHistory.Count;

        var r = s.GenerateSynoptic();
        r.Success.Should().BeTrue(r.Message);
        r.Changes.Should().BeGreaterThan(0);
        d.UndoHistory.Count.Should().Be(steps + 1);
        d.Folios.Count(f => f.Kind == FolioKind.Synoptic).Should().Be(1);
        d.EntitiesOf(d.Folios.Single(f => f.Kind == FolioKind.Synoptic).Id).Should().OnlyContain(e => e is GraphicShape || e is TextItem);
        var generated = Snap(d);

        s.GenerateSynoptic().Should().Be(new SingleLineOutcome(true, 0, "Synoptique déjà à jour."));
        d.UndoHistory.Count.Should().Be(steps + 1, "aucune étape d'annulation supplémentaire");
        Snap(d).Should().BeEquivalentTo(generated);

        d.Undo();
        Snap(d).Should().BeEquivalentTo(before);
        d.Redo();
        Snap(d).Should().BeEquivalentTo(generated);
    }

    [Fact]
    public void Too_small_format_is_a_message_not_an_exception_and_writes_nothing()
    {
        var (t, s, _, _) = Project();
        int steps = t.Doc.UndoHistory.Count;
        var r = s.GenerateSynoptic(new SynopticOptions(250, 210));
        r.Success.Should().BeFalse();
        r.Message.Should().Contain("297");
        t.Doc.UndoHistory.Count.Should().Be(steps);
        t.Doc.Folios.Count(f => f.Kind == FolioKind.Synoptic).Should().Be(0);
    }

    [Fact]
    public void Removing_every_board_removes_the_generated_pages_in_one_step()
    {
        var (t, s, tgbt, _) = Project();
        s.GenerateSynoptic();
        int steps = t.Doc.UndoHistory.Count;
        foreach (var b in s.Boards.OrderByDescending(b => b.Tag).ToList()) s.RemoveBoard(b.Id);
        t.Doc.Folios.Count(f => f.Kind == FolioKind.Synoptic).Should().Be(1, "RemoveBoard ne gère que l'unifilaire : le synoptique reste jusqu'à régénération");
        var r = s.GenerateSynoptic();
        r.Success.Should().BeTrue();
        t.Doc.Folios.Count(f => f.Kind == FolioKind.Synoptic).Should().Be(0);
        t.Doc.UndoHistory.Count.Should().Be(steps + 2 + 1);
        tgbt.Tag.Should().Be("TGBT");
    }

    [Fact]
    public void S7_generation_changes_neither_potentials_bom_reports_nor_verification()
    {
        var (t, s, _, _) = Project();
        t.Wire(1, (0, 0), (50, 0)); t.Wire(2, (50, 0), (50, 40));
        t.Sym(0, 10); t.Sym(60, 10);
        var pots = new PotentialService(t.Doc, t.Catalog);
        var reports = new ReportService(t.Doc, t.Catalog, pots);
        var verif = new VerificationService(t.Doc, () => t.Catalog, () => null, () => pots.Result);
        object Snapshot() => new
        {
            Potentials = pots.Result,
            Bom = reports.BuildBom(),
            Wires = reports.Run(ReportTemplates.Wires),
            Errors = reports.Run(ReportTemplates.Errors),
            Verification = verif.Run(),
            CrossRefs = CrossReferenceEngine.Build(t.Doc.Entities.ToList(), t.Catalog, pots.Result),
        };
        var before = Snapshot();
        s.GenerateSynoptic().Success.Should().BeTrue();
        Snapshot().Should().BeEquivalentTo(before, o => o.WithStrictOrdering());
        pots.Result.Issues.Should().NotContain(i => i.Kind == IssueKind.UnconnectedPin && i.FolioId == t.Doc.Folios.Single(f => f.Kind == FolioKind.Synoptic).Id);
    }
}
