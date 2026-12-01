using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using Xunit;
using static LammeCAD.Domain.Tests.Power.PowerKit;

namespace LammeCAD.Domain.Tests.Power;

public class PowerEntityAndTableTests
{
    [Fact]
    public void Board_and_circuit_round_trip_through_json_without_loss()
    {
        var td = B("TD1", ks: 0.7, rated: 100, supply: EntityId.New()) with
        {
            Location = "+LT1", Description = "Atelier", Earthing = EarthingSystem.TNCS, Source = "Transfo", Voltage = 410, PhaseVoltage = 237,
            Attributes = ValueMap.Empty.With("k", "v"),
        };
        var c = C(td, "Q3", 7.5, n: 2, pf: 0.86, ku: 0.75, eta: 0.9, ph: PhaseSet.L1 | PhaseSet.L3, locked: true, kind: LoadKind.Motor, imposed: 14.2) with
        {
            Order = 4, LoadRef = EntityId.New(),
            Protection = new CircuitProtection { Kind = ProtectionKind.ResidualCurrentBreaker, Rating = 20, Curve = "D", BreakingCapacity = 10, ResidualCurrent = 300 },
            Cable = new CircuitCable { Reference = "AR2V", CrossSection = 16, Length = 42.5, InstallationMethod = "E", Conductor = ConductorMaterial.Aluminium, Insulation = InsulationKind.Xlpe },
        };
        foreach (Entity e in new Entity[] { td, c, B("vide"), new Circuit { Id = EntityId.New(), BoardId = td.Id } })
        {
            var json = DomainJson.Serialize(e);
            DomainJson.Deserialize(json).Should().Be(e);
        }
        DomainJson.Serialize(td).Should().Contain("\"$kind\":\"board\"");
        DomainJson.Serialize(c).Should().Contain("\"$kind\":\"circuit\"").And.Contain("\"L1, L3\"");
    }

    public static IEnumerable<object[]> InvalidCircuits()
    {
        var b = B("TD");
        var ok = C(b, "A", 1);
        return new[]
        {
            ok with { Tag = null! }, ok with { Designation = null! }, ok with { Load = null! }, ok with { Protection = null! }, ok with { Cable = null! },
            ok with { PhaseCount = 0 }, ok with { PhaseCount = 4 }, ok with { Phases = (PhaseSet)8 }, ok with { Phases = PhaseSet.L1 | PhaseSet.L2 },
            ok with { PhasesLocked = true }, ok with { PhaseCount = 3, Phases = PhaseSet.L1 },
            ok with { Load = ok.Load with { Power = -1 } }, ok with { Load = ok.Load with { Power = double.NaN } }, ok with { Load = ok.Load with { Power = 2e6 } },
            ok with { Load = ok.Load with { PowerFactor = 0 } }, ok with { Load = ok.Load with { PowerFactor = 1.01 } }, ok with { Load = ok.Load with { Ku = 1.5 } },
            ok with { Load = ok.Load with { Efficiency = 0.01 } }, ok with { Load = ok.Load with { DesignCurrent = double.PositiveInfinity } },
            ok with { Load = ok.Load with { Kind = (LoadKind)42 } },
            ok with { Protection = ok.Protection with { Kind = (ProtectionKind)42 } }, ok with { Protection = ok.Protection with { Curve = null! } },
            ok with { Protection = ok.Protection with { Rating = -1 } }, ok with { Protection = ok.Protection with { ResidualCurrent = double.NaN } },
            ok with { Cable = ok.Cable with { Reference = null! } }, ok with { Cable = ok.Cable with { CrossSection = -2 } },
            ok with { Cable = ok.Cable with { Length = double.NaN } }, ok with { Cable = ok.Cable with { Conductor = (ConductorMaterial)9 } },
            ok with { Cable = ok.Cable with { InstallationMethod = null! } }, ok with { Cable = ok.Cable with { Insulation = (InsulationKind)9 } },
        }.Select(c => new object[] { c });
    }

    [Theory]
    [MemberData(nameof(InvalidCircuits))]
    public void Invalid_circuits_are_described(Circuit c) => c.Error().Should().NotBeNullOrEmpty();

    [Fact]
    public void Valid_values_and_invalid_boards()
    {
        var b = B("TD");
        b.Error().Should().BeNull();
        C(b, "A", 1).Error().Should().BeNull();
        C(b, "T", 1, n: 3, ph: PhaseSet.All, locked: true).Error().Should().BeNull();
        C(b, "T", 1, n: 2, ph: PhaseSet.L2 | PhaseSet.L3, locked: true).Error().Should().BeNull();
        foreach (var bad in new[] { b with { Ks = 0 }, b with { Ks = 1.1 }, b with { Voltage = 0 }, b with { PhaseVoltage = double.NaN }, b with { PhaseCount = 2 },
                     b with { Earthing = (EarthingSystem)9 }, b with { RatedCurrent = -1 }, b with { Tag = null! }, b with { Source = null! } })
            bad.Error().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Table_rows_follow_canonical_order_and_carry_calc_results()
    {
        var (es, td, c) = GoldenTd();
        var td2 = B("TD2", supply: c["C12"].Id);
        es.Add(td2);
        es.Add(C(td2, "X1", 1, ph: PhaseSet.L1));
        var calc = new[] { new CircuitCalcResult(c["C1"].Id, 1.5, 1.234, CalcVerdict.Ok, ValueList.Of("θ = 30 °C"), "IEC 60364-5-52"), new CircuitCalcResult(EntityId.New(), 4) };
        var t = CircuitTable.Build(es, calc: calc);
        t.Rows.Select(r => r.Tag).Should().Equal("C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9", "C12", "M1", "M2", "X1");
        var c1 = t.Rows[0];
        c1.Cells().Should().Equal("TD1", "C1", "Départ C1", "Disj. C 10 A", "6 kA", "U1000 R2V", "C", "2,5", "20", "1,2", "?", "5,22", "1,23", "1,5", "OK", "");
        c1.Cells().Should().HaveCount(CircuitTable.Columns.Count);
        t.Rows.Single(r => r.Tag == "C12").Feeds.Should().Be("TD2");
        t.Rows.Single(r => r.Tag == "C9").Phases.Should().Be("L2");
        t.Rows.Single(r => r.Tag == "M1").Phases.Should().Be("Tri");
        CircuitTable.Build(es, board: td2.Id).Rows.Should().ContainSingle(r => r.Tag == "X1");
        CircuitTable.Build(es, PowerBalance.Compute(es), calc).Should().Be(t);
        FluentActions.Invoking(() => CircuitTable.Build(es, calc: new[] { calc[0], calc[0] })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Protection_and_breaking_texts()
    {
        CircuitTable.ProtectionText(new CircuitProtection { Kind = ProtectionKind.Fuse, Curve = " gG ", Rating = 32 }).Should().Be("Fus. gG 32 A");
        CircuitTable.ProtectionText(new CircuitProtection { Kind = ProtectionKind.SwitchDisconnector }).Should().Be("Inter.");
        CircuitTable.ProtectionText(new CircuitProtection { Kind = ProtectionKind.None, Rating = 10 }).Should().BeEmpty();
        CircuitTable.ProtectionText(new CircuitProtection { Kind = ProtectionKind.ResidualCurrentBreaker, Curve = "C", Rating = 16 }).Should().Be("DD C 16 A");
        CircuitTable.BreakingText(new CircuitProtection { BreakingCapacity = 4.5, ResidualCurrent = 30 }).Should().Be("4,5 kA / 30 mA");
        CircuitTable.BreakingText(new CircuitProtection()).Should().BeEmpty();
        // m5 : arrondi au plus loin de zéro (0,125 → 0,13, pas « au pair »)
        CircuitTable.ProtectionText(new CircuitProtection { Kind = ProtectionKind.Fuse, Rating = 0.125 }).Should().Be("Fus. 0,13 A");
    }

    [Fact]
    public void Single_phase_board_shows_L1_for_a_circuit_without_phase()
    {
        var m = B("M", phases: 1);
        var a = C(m, "A", 2.3);
        CircuitTable.Build(new Entity[] { m, a }).Rows.Single().Phases.Should().Be("L1", "compté sur L1 par le bilan (m6)");
        var t = B("T");
        CircuitTable.Build(new Entity[] { t, C(t, "A", 2.3) }).Rows.Single().Phases.Should().Be("?");
    }
}
