using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Application.Tests;

/// <summary>Données de réseau persistées dans le document : une étape d'annulation, calculs lisant le document, aucun défaut inventé.</summary>
public class NetworkSettingsTests
{
    private static (ProjectDocument Doc, NetworkSettingsService Net, CircuitCalcService Calc) Scene()
    {
        var d = ProjectDocument.CreateNew("T");
        var svc = new PowerService(d);
        var td = svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        svc.CreateCircuit(new Circuit
        {
            Id = EntityId.New(), BoardId = td.Id, Tag = "C1", PhaseCount = 3, Phases = PhaseSet.All, Designation = "Départ",
            Load = new CircuitLoad { Power = 3 },
            Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = 16, Curve = "C", BreakingCapacity = 6 },
            Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
        });
        return (d, new NetworkSettingsService(d), new CircuitCalcService(d));
    }

    private static CalcLine ShortCircuitLine(CircuitCalcService calc) =>
        calc.Calculate().Single().Lines.Single(l => l.Name == "Court-circuit et pouvoir de coupure");

    [Fact]
    public void Document_without_settings_reads_all_absent_and_is_not_evaluable()
    {
        var (d, net, calc) = Scene();
        net.Read().Should().Be(new CalcSettings());
        d.All<NetworkSettings>().Should().BeEmpty();
        ShortCircuitLine(calc).Verdict.Should().Be(Verdict.NotEvaluable);
    }

    [Fact]
    public void Write_is_one_exact_undo_step_and_a_no_op_write_adds_none()
    {
        var (d, net, _) = Scene();
        var s1 = new CalcSettings { NetworkShortCircuitPowerMva = 50, EarthResistance = 10, Transformer = new TransformerData(630, 4, 6500) };
        int steps = d.UndoHistory.Count;
        net.Write(s1).Should().BeTrue();
        d.UndoHistory.Count.Should().Be(steps + 1);
        net.Read().Should().Be(s1);
        net.Write(s1).Should().BeFalse("inchangé");
        d.UndoHistory.Count.Should().Be(steps + 1);

        var s2 = s1 with { NetworkShortCircuitPowerMva = 100 };
        net.Write(s2).Should().BeTrue();
        d.UndoHistory.Count.Should().Be(steps + 2);
        d.All<NetworkSettings>().Should().ContainSingle().Which.Id.Should().Be(NetworkSettings.SingletonId);

        d.Undo(); net.Read().Should().Be(s1);
        d.Undo(); net.Read().Should().Be(new CalcSettings()); d.All<NetworkSettings>().Should().BeEmpty();
        d.Redo(); net.Read().Should().Be(s1);
        d.Redo(); net.Read().Should().Be(s2);
    }

    [Fact]
    public void Writing_all_absent_settings_on_a_fresh_document_changes_nothing()
    {
        var (d, net, _) = Scene();
        int steps = d.UndoHistory.Count;
        net.Write(new CalcSettings()).Should().BeFalse();
        d.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Invalid_settings_are_refused_in_french_and_nothing_is_written()
    {
        var (d, net, _) = Scene();
        int steps = d.UndoHistory.Count;
        var act = () => net.Write(new CalcSettings { NetworkShortCircuitPowerMva = double.NaN });
        act.Should().Throw<ArgumentException>().WithMessage("Données de réseau invalides*");
        d.UndoHistory.Count.Should().Be(steps);
        d.All<NetworkSettings>().Should().BeEmpty();
    }

    [Fact]
    public void A_second_network_settings_entity_is_refused()
    {
        var (d, net, _) = Scene();
        net.Write(new CalcSettings { NetworkShortCircuitPowerMva = 50 });
        using var tx = d.Begin("x");
        var act = () => tx.Add(new NetworkSettings { Id = EntityId.New() });
        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Short_circuit_becomes_evaluable_once_the_source_power_is_entered_and_not_before()
    {
        var (d, net, calc) = Scene();
        ShortCircuitLine(calc).Verdict.Should().Be(Verdict.NotEvaluable);
        net.Write(new CalcSettings { NetworkShortCircuitPowerMva = 50 });
        var line = ShortCircuitLine(calc);
        line.Value.Should().Contain("Ik3max");
        line.Reasons.Should().NotContain(x => x.Contains("MVA", StringComparison.Ordinal));
        d.Undo();
        ShortCircuitLine(calc).Verdict.Should().Be(Verdict.NotEvaluable);
    }

    /// <summary>
    /// Cas doré, calcul manuel, non vérifié contre une publication : source seule, Un = 400 V, SkQ = 50 MVA, cmax 1,10, cmin 0,95.
    /// ZQ = 400²/50e6 = 3,2 mΩ ; XQ = 0,995 ZQ ; RQ = 0,1 XQ ; |Z| = 3,19988 mΩ.
    /// Ik3max = 1,10 × 400 / (√3 × 3,19988e-3) = 79 389 A ; Ik2min = 0,95 × 400 / (2 × 3,19988e-3) = 59 377 A.
    /// </summary>
    [Fact]
    public void Golden_source_only_Icc_from_document_settings_manual_calculation_unverified()
    {
        var (_, net, _) = Scene();
        net.Write(new CalcSettings { NetworkShortCircuitPowerMva = 50 });
        var s = net.Read();
        var r = ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = s.NetworkShortCircuitPowerMva!.Value, NominalVoltage = 400 });
        r.Value!.Ik3Max.Should().BeApproximately(79388.6, 79388.6 * 1e-3);
        r.Value.Ik2Min.Should().BeApproximately(59377.2, 59377.2 * 1e-3);
        r.Value.IkMin.Should().BeApproximately(59377.2, 59377.2 * 1e-3, "sans retour, IkMin = Ik2min");
    }
}
