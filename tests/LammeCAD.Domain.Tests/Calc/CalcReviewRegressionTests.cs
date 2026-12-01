using FluentAssertions;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Calc.Tables;
using Xunit;

namespace LammeCAD.Domain.Tests.Calc;

/// <summary>
/// Cas dorés de non-régression de la revue P7 (docs/reviews/review-p7-calc.md), numérotés G50-G59 à la suite de
/// <see cref="CalcGoldenTests"/>. Mêmes conventions : « calcul manuel, non vérifié contre une publication », valeurs attendues
/// recalculées par tests/LammeCAD.Domain.Tests/Calc/golden_recalc.py ; tolérance 0,1 % relative.
/// </summary>
public class CalcReviewRegressionTests
{
    private static void Near(double actual, double expected) => actual.Should().BeApproximately(expected, Math.Abs(expected) * 1e-3);

    [Fact]
    public void G50_power_factor_is_required_and_traced_M2()
    {
        // Calcul manuel, non vérifié contre une publication (scénario chiffré de la revue, M2).
        // Triphasé, Cu 240 mm², 200 m, 350 A : R = 0,0231375 × 200 / 240 = 0,019281 Ω ; X = 0,016 Ω.
        // cos φ = 1 : u = 6,7484 V = 2,9341 % ; cos φ = 0,8 : u = (0,019281 × 0,8 + 0,016 × 0,6) × 350 = 8,7588 V = 3,8082 %.
        VoltageDropInput In(double cos) => new()
        {
            System = SupplySystem.ThreePhase, Conductor = Conductor.Copper, Section = 240, Length = 200, Current = 350, PowerFactor = cos, LimitPercent = 3,
        };
        var unity = VoltageDrop.Compute(In(1));
        Near(unity.Value!.Percent, 2.934103);
        unity.Verdict.Should().Be(Verdict.Compliant);
        unity.Assumptions.Should().Contain(a => a.Contains("cos φ = 1"));
        var real = VoltageDrop.Compute(In(0.8));
        Near(real.Value!.Percent, 3.808152);
        real.Verdict.Should().Be(Verdict.NonCompliant);
        real.Assumptions.Should().Contain(a => a.Contains("cos φ = 0,8") && a.Contains("U0 = 230 V"));
    }

    [Fact]
    public void G51_aluminium_voltage_drop()
    {
        // Calcul manuel, non vérifié contre une publication. ρ1 Al = 1,25 × 0,02941 = 0,0367625 Ω·mm²/m.
        // Monophasé, Al 16 mm², 50 m, 40 A, cos φ 0,9 : u = 2 × (0,0367625 × 50 / 16 × 0,9 + 0,08e-3 × 50 × 0,43589) × 40 = 8,4110 V = 3,6570 %.
        var r = VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.SinglePhase, Conductor = Conductor.Aluminium, Section = 16, Length = 50, Current = 40, PowerFactor = 0.9, LimitPercent = 3,
        });
        Near(r.Value!.Volts, 8.411047);
        Near(r.Value.Percent, 3.656977);
        r.Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G52_it_neutral_larger_than_phase_uses_phase_section_M4()
    {
        // Calcul manuel, non vérifié contre une publication (scénario chiffré de la revue, M4).
        // Cu, Sph 4, SPE 4, Sn 10, Ia 200 A. S1 = min(Sn, Sph) = 4, m = 1 : Lmax = 0,8 × 230 × 4 / (2 × 0,0231375 × 2 × 200) = 39,762 m.
        // Ancien code (S1 = Sn = 10) : 56,80 m ; boucle réelle selon le relecteur : 46,78 m ≥ 39,76 m, donc conservateur.
        var r = EarthFaultProtection.It(Conductor.Copper, 4, 4, 50, 200, neutralDistributed: true, neutralSection: 10);
        Near(r.Value!.MaxLength, 39.762291);
        r.Verdict.Should().Be(Verdict.NonCompliant);
        r.Assumptions.Should().Contain(a => a.Contains("S1 = Sphase"));
    }

    [Fact]
    public void G53_aluminium_tn_max_length()
    {
        // Calcul manuel, non vérifié contre une publication. Al 16/16, C16 (Ia = 160 A) : Lmax = 0,8 × 230 × 16 / (0,0367625 × 2 × 160) = 250,255 m.
        var r = EarthFaultProtection.Tn(Conductor.Aluminium, 16, 16, 260, 160);
        Near(r.Value!.MaxLength, 250.255015);
        r.Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G54_ik_min_is_the_true_minimum_near_the_source_M1()
    {
        // Calcul manuel, non vérifié contre une publication (scénario chiffré de la revue, M1).
        // Source de G24 + 10 m de Cu 240 mm², retour 240 mm² : Ik2min = 16 498,94 A ; Ik1min = 17 418,13 A ⇒ IkMin = Ik2min.
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500),
            Cables = ValueList.Of(new CableSegment(Conductor.Copper, 240, 10, ReturnSection: 240)),
        });
        Near(r.Value!.Ik2Min, 16498.94);
        Near(r.Value.Ik1Min!.Value, 17418.13);
        r.Value.IkMin.Should().Be(r.Value.Ik2Min);
    }

    [Fact]
    public void G55_voltage_factor_default_is_conservative_and_traced_M3()
    {
        // Calcul manuel, non vérifié contre une publication. Source de G24 : Ik3max = 24,25 kA (cmax 1,10) ; 23,15 kA (cmax 1,05).
        // Pouvoir de coupure 24 kA : non conforme avec le défaut, conforme si l'appelant justifie cmax = 1,05.
        var input = new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500), BreakingCapacityKa = 24 };
        var r = ShortCircuit.Impedance(input);
        r.Verdict.Should().Be(Verdict.NonCompliant);
        r.Assumptions.Should().Contain(a => a.Contains("cmax = 1,1") && a.Contains("cmin = 0,95") && a.Contains("Un = 400 V"));
        ShortCircuit.Impedance(input with { CMax = 1.05 }).Verdict.Should().Be(Verdict.Compliant);
        StandardValues.DefaultCMax.Should().Be(1.10);
    }

    [Fact]
    public void G56_cable_sizing_defaults_are_traced_M2()
    {
        // Revue P7, M2 : nombre de circuits, température et résistivité du sol pris par défaut figurent dans les hypothèses.
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 20 });
        r.Assumptions.Should().Contain(a => a.Contains("1 circuit(s) groupé(s) (défaut)") && a.Contains("θ air = 30 °C (défaut)") && a.Contains("méthode B1"));
        var explicitInput = CableSizing.Size(new CableSizingInput { DesignCurrent = 20, Circuits = 9, AmbientTemperature = 30 });
        explicitInput.Assumptions.Should().Contain(a => a.Contains("9 circuit(s) groupé(s), disposition Bunched") && !a.Contains("(défaut)"));
        var buried = CableSizing.Size(new CableSizingInput { DesignCurrent = 20, Method = InstallationMethod.D });
        buried.Assumptions.Should().Contain(a => a.Contains("θ sol = 20 °C (défaut)") && a.Contains("2,5 K·m/W (défaut)"));
    }

    [Fact]
    public void G57_thermal_max_duration_out_of_domain_is_flagged_m1()
    {
        // Calcul manuel : G30, tmax = (115 × 2,5 / 3000)² = 0,009184 s < 0,1 s ⇒ signalé comme hors domaine.
        var r = ThermalStress.Check(Conductor.Copper, Insulation.Pvc, 2.5, 3000, 0.2);
        Near(r.Value!.MaximumDuration!.Value, 0.009184);
        r.Assumptions.Should().Contain(a => a.Contains("hors du domaine"));
        ThermalStress.Check(Conductor.Copper, Insulation.Xlpe, 16, 5000, 0.2).Assumptions.Should().NotContain(a => a.Contains("hors du domaine"));
    }

    [Fact]
    public void G58_selectivity_review_cases_m6()
    {
        // Règle simplifiée de la spec § 4.7 (indicative). C40 / C25, Icc aval 150 A < seuil bas amont 200 A ⇒ totale (avant : « aucune »).
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 40), new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 25), 150)
            .Value!.Level.Should().Be(SelectivityLevel.Total);
        // gG 10 / 6 A : rapport 1,6 non usuel sous 16 A ⇒ non évaluable.
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.FuseGG, 10), new ProtectiveDevice(ProtectionKind.FuseGG, 6), 1000)
            .Verdict.Should().Be(Verdict.NotEvaluable);
    }

    [Fact]
    public void G59_imposed_rating_outside_series_is_flagged_m4()
    {
        // IEC 60898-1 : 17 A n'est pas un calibre préférentiel.
        CableSizing.Check(new CableSizingInput { DesignCurrent = 15, RatedCurrent = 17 }, 4).Assumptions.Should().Contain(a => a.Contains("hors de la série"));
        CableSizing.Check(new CableSizingInput { DesignCurrent = 15, RatedCurrent = 16 }, 4).Assumptions.Should().NotContain(a => a.Contains("hors de la série"));
        CableSizing.Check(new CableSizingInput { DesignCurrent = 150, RatedCurrent = 160, Protection = ProtectionKind.CircuitBreaker60947 }, 70)
            .Assumptions.Should().Contain(StandardValues.IndustrialBreakerRatingsSource);
    }

    [Fact]
    public void Implausible_inputs_are_rejected_m2_m3_m5()
    {
        // m5 : kA / A confondus.
        FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, BreakingCapacityKa = 6000 }))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 17, MaxShortCircuitCurrent = 6 }))
            .Should().Throw<ArgumentOutOfRangeException>();
        // m2 : facteur c hors [0,8 ; 1,2] ; sortie non finie.
        FluentActions.Invoking(() => ShortCircuit.Impedance(new ShortCircuitInput { NetworkShortCircuitPowerMva = 500, CMax = 50 }))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 1e-300, Length = 1e300, Current = 1e300, PowerFactor = 1, LimitPercent = 3,
        })).Should().Throw<ArgumentOutOfRangeException>().WithMessage("*non fini*");
        // m3 : température absurde.
        FluentActions.Invoking(() => CableSizing.Size(new CableSizingInput { DesignCurrent = 10, AmbientTemperature = -300 }))
            .Should().Throw<ArgumentOutOfRangeException>();
    }
}
