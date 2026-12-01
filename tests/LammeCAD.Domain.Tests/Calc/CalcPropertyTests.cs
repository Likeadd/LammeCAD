using System.Diagnostics;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Calc.Tables;
using Xunit;

namespace LammeCAD.Domain.Tests.Calc;

/// <summary>Propriétés (monotonie, encadrement, déterminisme), robustesse des entrées, domaine de validité, performance.</summary>
public class CalcPropertyTests
{
    private static double Map(PositiveInt p, double max) => 0.5 + (p.Get % 10000 / 10000.0 * max);

    [Property(MaxTest = 300)]
    public Property Section_is_non_decreasing_with_design_current(PositiveInt a, PositiveInt b, bool xlpe, bool fuse, PositiveInt method)
    {
        // Toutes les méthodes couvertes (revue P7, m10 : seule la méthode C était explorée).
        var m = (InstallationMethod)(method.Get % 6);
        double ib1 = Map(a, 120), ib2 = Map(b, 120);
        if (ib1 > ib2) (ib1, ib2) = (ib2, ib1);
        CableSizingInput In(double ib) => new()
        {
            DesignCurrent = ib, Insulation = xlpe ? Insulation.Xlpe : Insulation.Pvc, Method = m,
            Protection = fuse ? ProtectionKind.FuseGG : ProtectionKind.CircuitBreaker60898,
        };
        var s1 = CableSizing.Size(In(ib1)).Value?.Section ?? double.MaxValue;
        var s2 = CableSizing.Size(In(ib2)).Value?.Section ?? double.MaxValue;
        return (s1 <= s2).Label($"{m} : Ib {ib1} → {s1} ; Ib {ib2} → {s2}");
    }

    [Property(MaxTest = 300)]
    public Property Voltage_drop_decreases_with_section(PositiveInt length, PositiveInt current, PositiveInt pf, bool three)
    {
        double cos = 0.05 + (pf.Get % 96 / 100.0);
        double prev = double.MaxValue;
        foreach (var s in StandardValues.Sections)
        {
            var v = VoltageDrop.Compute(new VoltageDropInput
            {
                System = three ? SupplySystem.ThreePhase : SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = s,
                Length = Map(length, 500), Current = Map(current, 400), PowerFactor = cos, LimitPercent = 5,
            }).Value!.Volts;
            if (!(v < prev)) return false.Label($"section {s} : {v} ≥ {prev}");
            prev = v;
        }
        return true.ToProperty();
    }

    [Property(MaxTest = 300)]
    public Property Icc_min_never_exceeds_icc_max(PositiveInt sk, PositiveInt kva, PositiveInt len, PositiveInt sec, bool withReturn, bool withTransformer)
    {
        var s = StandardValues.Sections[sec.Get % StandardValues.Sections.Count];
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = Map(sk, 1000),
            Transformer = withTransformer ? new TransformerData(50 + Map(kva, 2500), 4 + (kva.Get % 3), 1000) : null,
            Cables = ValueList.Of(new CableSegment(Conductor.Copper, s, Map(len, 300), withReturn ? s : null)),
        }).Value!;
        // IkMin est le vrai minimum (revue P7, M1) : IkMin ≤ Ik2Min et IkMin ≤ Ik1Min.
        return (r.IkMin <= r.Ik3Max && r.Ik2Min <= r.Ik3Max && (r.Ik1Min ?? 0) <= r.Ik3Max && r.IkMin > 0
                && r.IkMin <= r.Ik2Min && r.IkMin <= (r.Ik1Min ?? double.PositiveInfinity))
            .Label($"Ik3 {r.Ik3Max} Ik2 {r.Ik2Min} Ik1 {r.Ik1Min}");
    }

    [Property(MaxTest = 200)]
    public Property Results_are_deterministic(PositiveInt a)
    {
        var input = new CableSizingInput { DesignCurrent = Map(a, 100), AmbientTemperature = 35, Circuits = 1 + (a.Get % 12) };
        var r1 = CableSizing.Size(input);
        var r2 = CableSizing.Size(input with { });
        return (r1 == r2).Label("deux appels identiques doivent donner le même résultat");
    }

    [Fact]
    public void Non_finite_inputs_are_rejected_explicitly()
    {
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = bad })).Should().Throw<ArgumentOutOfRangeException>().WithMessage("*fini*");
            FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = 10, AmbientTemperature = bad })).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => CableSizing.Check(new CableSizingInput { DesignCurrent = 10 }, bad)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => VoltageDrop.Compute(new VoltageDropInput
            { System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 2.5, Length = bad, Current = 10, LimitPercent = 3, PowerFactor = 1 }))
                .Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => VoltageDrop.Compute(new VoltageDropInput
            { System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 2.5, Length = 10, Current = 10, LimitPercent = 3, PowerFactor = bad }))
                .Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = bad })).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput
            { NetworkShortCircuitPowerMva = 500, Cables = ValueList.Of(new CableSegment(Conductor.Copper, 2.5, bad)) })).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => ShortCircuit.Conventional(Conductor.Copper, 2.5, 2.5, bad)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => ThermalStress.Check(Conductor.Copper, Insulation.Pvc, 2.5, bad, 0.2)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => ThermalStress.CheckLetThrough(Conductor.Copper, Insulation.Pvc, bad, 1000)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => EarthFaultProtection.Tn(Conductor.Copper, 2.5, 2.5, 10, bad)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => EarthFaultProtection.It(Conductor.Copper, 2.5, 2.5, 10, 100, true, bad)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => EarthFaultProtection.Tt(bad, 0.03)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 10, MaxShortCircuitCurrent = bad })).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => Selectivity.Check(new ProtectiveDevice(ProtectionKind.FuseGG, bad), new ProtectiveDevice(ProtectionKind.FuseGG, 10), 100))
                .Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    [Fact]
    public void Invalid_physical_inputs_are_rejected()
    {
        FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = 0 })).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Circuits = 0 })).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Method = (InstallationMethod)42 })).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => VoltageDrop.Compute(new VoltageDropInput
        { System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 2.5, Length = 10, Current = 10, LimitPercent = 3, PowerFactor = 1.2 }))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(100, 1, 1e6) }))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, CMin = 1.15 })).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => EarthFaultProtection.It(Conductor.Copper, 4, 4, 10, 100, neutralDistributed: true)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 10, MaxShortCircuitCurrent = 100, MinShortCircuitCurrent = 200 }))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Out_of_domain_is_not_evaluable_with_a_reason()
    {
        void Ne<T>(CalcResult<T> r) where T : class
        {
            r.Verdict.Should().Be(Verdict.NotEvaluable);
            r.Value.Should().BeNull();
            r.Reasons.Should().NotBeEmpty();
        }
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 10, AmbientTemperature = 65 }));                     // PVC > 60 °C
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Circuits = 25 }));                                // > 20 circuits
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Method = InstallationMethod.D, Circuits = 2 }));   // groupement enterré
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Method = InstallationMethod.D, SoilResistivity = 3.5 }));
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Grouping = GroupingArrangement.SingleLayerOnWall, Circuits = 2 })); // B1 + ligne 2
        Ne(CableSizing.Size(new CableSizingInput { DesignCurrent = 700, Protection = ProtectionKind.CircuitBreaker60947 }));
        Ne(CableSizing.Check(new CableSizingInput { DesignCurrent = 10 }, 3));                                           // section non normalisée
        Ne(ThermalStress.Check(Conductor.Copper, Insulation.Pvc, 2.5, 1000, 6));
        Ne(ThermalStress.Check(Conductor.Copper, Insulation.Pvc, 2.5, 1000, 0.05));
        Ne(EarthFaultProtection.Tn(Conductor.Copper, 300, 150, 10, 1000));
    }

    [Fact]
    public void Too_large_current_has_no_section_and_is_non_compliant()
    {
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 600, Protection = ProtectionKind.CircuitBreaker60947 });
        r.Verdict.Should().Be(Verdict.NonCompliant);
        r.Value.Should().BeNull();
        r.Reasons.Should().ContainSingle(m => m.Contains("parallèle"));
    }

    [Fact]
    public void Imposed_rating_below_design_current_fails()
    {
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 20, RatedCurrent = 16 });
        r.Verdict.Should().Be(Verdict.NonCompliant);
        r.Reasons.Should().Contain(m => m.Contains("Ib ≤ In"));
    }

    [Fact]
    public void Aluminium_minimum_section_is_applied()
    {
        // Al PVC B1 3 chargés, Ib = 10 A : 2,5 mm² suffirait thermiquement mais le minimum (tableau 52.2) impose 16 mm².
        CableSizing.Size(new CableSizingInput { DesignCurrent = 10, Conductor = Conductor.Aluminium }).Value!.Section.Should().Be(16);
        CableSizing.Check(new CableSizingInput { DesignCurrent = 10, Conductor = Conductor.Aluminium }, 2.5).Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void Every_result_carries_disclaimer_and_assumptions()
    {
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 20 });
        r.Disclaimer.Should().Be("Calculs d'aide à la conception, à valider par une personne compétente.");
        r.Assumptions.Should().NotBeEmpty();
        r.Reasons.Should().OnlyContain(m => m.Length > 0);
    }

    [Fact]
    public void Tables_declare_their_source()
    {
        new[]
        {
            CurrentCarryingCapacity.Source, CorrectionFactors.AmbientAirSource, CorrectionFactors.GroundSource, CorrectionFactors.SoilResistivitySource,
            CorrectionFactors.GroupingSource, StandardValues.SectionsSource, StandardValues.BreakerRatingsSource, StandardValues.FuseRatingsSource,
            StandardValues.BreakingCapacitySource, StandardValues.VoltageDropLimitsSource, ConductorProperties.ResistivitySource,
            ConductorProperties.ReactanceSource, ConductorProperties.KSource, TripCharacteristics.Source,
            StandardValues.MinimumSectionSource, StandardValues.IndustrialBreakerRatingsSource, StandardValues.FuseBreakingCapacitySource,
            StandardValues.VoltageFactorSource, ConductorProperties.LargeSectionCorrectionSource, CurrentCarryingCapacity.Confidence,
            Selectivity.MinimumRatioSource,
        }.Should().OnlyContain(s => s.Length > 20);
        // Toutes les sections de la table sont croissantes et tous les courants croissent avec la section.
        foreach (Conductor c in Enum.GetValues<Conductor>())
        foreach (Insulation i in Enum.GetValues<Insulation>())
        foreach (InstallationMethod m in Enum.GetValues<InstallationMethod>())
        foreach (LoadedConductors l in Enum.GetValues<LoadedConductors>())
        {
            var values = StandardValues.Sections.Select(s => CurrentCarryingCapacity.Get(c, i, m, l, s)).Where(v => v is not null).Select(v => v!.Value).ToList();
            values.Should().BeInAscendingOrder($"{c}/{i}/{m}/{l}");
        }
    }

    [Fact]
    public void Two_loaded_conductors_carry_at_least_three_loaded()
    {
        // Contrôle de cohérence des tables saisies : à conditions égales, 2 conducteurs chargés ≥ 3 ; PRC ≥ PVC.
        foreach (Conductor c in Enum.GetValues<Conductor>())
        foreach (InstallationMethod m in Enum.GetValues<InstallationMethod>())
        foreach (var s in StandardValues.Sections)
        {
            var p2 = CurrentCarryingCapacity.Get(c, Insulation.Pvc, m, LoadedConductors.Two, s);
            var p3 = CurrentCarryingCapacity.Get(c, Insulation.Pvc, m, LoadedConductors.Three, s);
            var x3 = CurrentCarryingCapacity.Get(c, Insulation.Xlpe, m, LoadedConductors.Three, s);
            if (p2 is null) continue;
            p2.Value.Should().BeGreaterThanOrEqualTo(p3!.Value, $"{c} {m} {s}");
            x3!.Value.Should().BeGreaterThan(p3.Value, $"{c} {m} {s}");
        }
    }

    [Fact]
    public void Performance_is_trivial()
    {
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++)
        {
            CableSizing.Size(new CableSizingInput { DesignCurrent = 1 + (i % 120) });
            ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500),
                Cables = ValueList.Of(new CableSegment(Conductor.Copper, 95, 50, 50), new CableSegment(Conductor.Copper, 2.5, 30, 2.5)) });
        }
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2)); // ≈ 4 000 calculs ; seuil large (machine chargée)
    }
}
