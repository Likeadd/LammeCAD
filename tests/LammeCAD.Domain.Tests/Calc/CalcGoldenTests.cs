using FluentAssertions;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Calc.Tables;
using Xunit;

namespace LammeCAD.Domain.Tests.Calc;

/// <summary>
/// Cas dorés du module de calcul (spec docs/specs/phase-7-calc.md § 6). Convention :
/// - « Source » = publication précise dont provient la valeur attendue. Les valeurs de table sont citées d'après IEC 60364-5-52 / 60364-4-43 /
///   60898-1 telles que l'auteur les connaît : elles n'ont PAS été relues ligne à ligne contre le texte (cf. Confidence de chaque table).
/// - « Calcul manuel, non vérifié contre une publication » = valeur obtenue à la main à partir de formules publiées, recalculée
///   indépendamment par tests/LammeCAD.Domain.Tests/Calc/golden_recalc.py (versionné), sans exemple chiffré publié correspondant.
/// AUCUN cas n'est confronté à une valeur publiée : ces tests prouvent que le code applique les formules énoncées, pas que ces
/// formules et tables sont celles des normes (relecture BE exigée, spec § 7).
/// Tolérance : valeurs de table exactes ; valeurs calculées à 0,1 % relatif (Rel). Tout écart fait échouer le test.
/// </summary>
public class CalcGoldenTests
{
    private const double Rel = 1e-3;
    private const double Rho1Cu = 1.25 * 0.01851; // 0,0231375 Ω·mm²/m

    private static void Near(double actual, double expected) => actual.Should().BeApproximately(expected, Math.Abs(expected) * Rel);

    // ---------- Courants admissibles (lecture de table) ----------

    // Source : IEC 60364-5-52:2009 tableaux B.52.2 à B.52.5 (cohérents avec le tableau B.52.1 repris par le Schneider Electric
    // Electrical Installation Guide, chapitre G). Valeurs non confrontées ligne à ligne au texte de la norme.
    [Theory]
    [InlineData(Conductor.Copper, Insulation.Pvc, InstallationMethod.B1, LoadedConductors.Three, 2.5, 21)]   // G01 B.52.4
    [InlineData(Conductor.Copper, Insulation.Pvc, InstallationMethod.C, LoadedConductors.Two, 1.5, 19.5)]    // G02 B.52.2
    [InlineData(Conductor.Copper, Insulation.Xlpe, InstallationMethod.C, LoadedConductors.Three, 16, 96)]    // G03 B.52.5
    [InlineData(Conductor.Copper, Insulation.Xlpe, InstallationMethod.B1, LoadedConductors.Two, 10, 75)]     // G04 B.52.3
    [InlineData(Conductor.Copper, Insulation.Pvc, InstallationMethod.A1, LoadedConductors.Three, 4, 24)]     // G05 B.52.4
    [InlineData(Conductor.Aluminium, Insulation.Pvc, InstallationMethod.C, LoadedConductors.Three, 25, 73)]  // G06 B.52.4 (aluminium : confiance moyenne)
    public void G01_06_tabulated_current(Conductor c, Insulation i, InstallationMethod m, LoadedConductors l, double s, double expected) =>
        CurrentCarryingCapacity.Get(c, i, m, l, s).Should().Be(expected);

    [Fact]
    public void G07_aluminium_1_5_is_not_tabulated() =>
        // Source : IEC 60364-5-52 tableaux B.52.2-B.52.5 (les colonnes aluminium commencent à 2,5 mm²).
        CurrentCarryingCapacity.Get(Conductor.Aluminium, Insulation.Pvc, InstallationMethod.C, LoadedConductors.Three, 1.5).Should().BeNull();

    // Source : IEC 60364-5-52:2009 tableau B.52.14 (air) et B.52.17 ligne 1 (groupement).
    [Theory]
    [InlineData(Insulation.Pvc, 40, 0.87)]   // G08
    [InlineData(Insulation.Xlpe, 40, 0.91)]  // G09
    [InlineData(Insulation.Pvc, 37, 0.87)]   // G10 : 37 °C non tabulé → ligne 40 °C (règle conservatrice de la spec § 3.2)
    [InlineData(Insulation.Xlpe, 25, 1.04)]  // G11
    public void G08_11_ambient_factor(Insulation i, double t, double expected) => CorrectionFactors.AmbientAir(i, t).Should().Be(expected);

    [Fact]
    public void G12_grouping_factors()
    {
        // Source : IEC 60364-5-52:2009 tableau B.52.17 ligne 1 (3 circuits : 0,70 ; 9 : 0,50 ; 20 : 0,38) et ligne 2 (au-delà de 9 : 0,70).
        CorrectionFactors.Grouping(GroupingArrangement.Bunched, 3).Should().Be(0.70);
        CorrectionFactors.Grouping(GroupingArrangement.Bunched, 9).Should().Be(0.50);
        CorrectionFactors.Grouping(GroupingArrangement.Bunched, 20).Should().Be(0.38);
        CorrectionFactors.Grouping(GroupingArrangement.Bunched, 21).Should().BeNull();
        CorrectionFactors.Grouping(GroupingArrangement.SingleLayerOnWall, 15).Should().Be(0.70);
    }

    [Fact]
    public void G13_corrected_iz_xlpe_c_6mm2_40C_three_circuits()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Itab = 52 A (B.52.5, Cu PRC 3 chargés, C, 6 mm²) ; f = 0,91 (B.52.14, 40 °C PRC) × 0,70 (B.52.17, 3 circuits) = 0,637 ;
        // Iz = 52 × 0,637 = 33,124 A.
        var r = CableSizing.Check(new CableSizingInput
        {
            DesignCurrent = 20, Insulation = Insulation.Xlpe, Method = InstallationMethod.C, AmbientTemperature = 40, Circuits = 3,
        }, 6);
        Near(r.Value!.Iz, 33.124);
        Near(r.Value.CorrectionFactor, 0.637);
        r.Value.RatedCurrent.Should().Be(20);
        r.Verdict.Should().Be(Verdict.Compliant);
    }

    // ---------- Dimensionnement (section minimale) ----------

    [Fact]
    public void G14_ib20_mcb_pvc_b1_gives_2_5()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Ib = 20 A → In = 20 A (IEC 60898-1) ; I2 = 1,45 In → condition I2 ≤ 1,45 Iz ⇔ In ≤ Iz.
        // Cu PVC B1 3 chargés : 1,5 mm² → 15,5 A < 20 ; 2,5 mm² → 21 A ≥ 20 ⇒ S = 2,5 mm², Iz = 21 A.
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 20 });
        r.Verdict.Should().Be(Verdict.Compliant);
        r.Value!.Section.Should().Be(2.5);
        r.Value.Iz.Should().Be(21);
        r.Value.RatedCurrent.Should().Be(20);
    }

    [Fact]
    public void G15_ib23_rounds_up_to_25A_and_4mm2()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Ib = 23 A → In = 25 A ; 2,5 mm² : 21 A < 25 ; 4 mm² : 28 A ≥ 25 ⇒ S = 4 mm².
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 23 });
        r.Value!.Section.Should().Be(4);
        r.Value.RatedCurrent.Should().Be(25);
        r.Value.Iz.Should().Be(28);
    }

    [Fact]
    public void G16_xlpe_c_40C_two_circuits()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Ib = 30 A → In = 32 A ; f = 0,91 × 0,80 = 0,728 ; Itab requis ≥ 32 / 0,728 = 43,96 A ;
        // Cu PRC C 3 chargés : 4 mm² → 40 A ; 6 mm² → 52 A ⇒ S = 6 mm², Iz = 52 × 0,728 = 37,856 A.
        var r = CableSizing.Size(new CableSizingInput
        {
            DesignCurrent = 30, Insulation = Insulation.Xlpe, Method = InstallationMethod.C, AmbientTemperature = 40, Circuits = 2,
        });
        r.Value!.Section.Should().Be(6);
        Near(r.Value.Iz, 37.856);
    }

    [Fact]
    public void G17_fuse_gG_needs_extra_margin()
    {
        // Calcul manuel, non vérifié contre une publication. Règle : IEC 60364-4-43 § 433.1 ; I2 = 1,6 In (IEC 60269-1, In ≥ 16 A).
        // Ib = 14 A → In = 16 A ; I2 = 25,6 A ; I2 ≤ 1,45 Iz ⇒ Iz ≥ 17,655 A.
        // Cu PVC B1 3 chargés : 1,5 mm² → 15,5 A (insuffisant) ; 2,5 mm² → 21 A ⇒ S = 2,5 mm².
        var r = CableSizing.Size(new CableSizingInput { DesignCurrent = 14, Protection = ProtectionKind.FuseGG });
        r.Value!.Section.Should().Be(2.5);
        Near(r.Value.I2, 25.6);
        // 1,5 mm² refusé : In = 16 > 15,5 et I2 = 25,6 > 1,45 × 15,5 = 22,475 :
        CableSizing.Check(new CableSizingInput { DesignCurrent = 14, Protection = ProtectionKind.FuseGG }, 1.5).Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G18_industrial_breaker_160A()
    {
        // Calcul manuel, non vérifié contre une publication. I2 = 1,30 Ir (IEC 60947-2).
        // Ib = 150 A → In = 160 A ; I2 = 208 A ⇒ Iz ≥ 143,4 A et Iz ≥ 160 A.
        // Cu PRC C 3 chargés : 35 mm² → 147 A < 160 ; 50 mm² → 179 A ⇒ S = 50 mm².
        var r = CableSizing.Size(new CableSizingInput
        {
            DesignCurrent = 150, Protection = ProtectionKind.CircuitBreaker60947, Insulation = Insulation.Xlpe, Method = InstallationMethod.C,
        });
        r.Value!.Section.Should().Be(50);
        Near(r.Value.I2, 208);
    }

    [Fact]
    public void G19_buried_method_d()
    {
        // Calcul manuel, non vérifié contre une publication (colonne D : confiance faible).
        // Cu PVC D 3 chargés 16 mm² : 67 A ; sol 30 °C : 0,89 (B.52.15) ; 1,5 K·m/W : 1,10 (B.52.16) ⇒ Iz = 67 × 0,979 = 65,593 A.
        var r = CableSizing.Check(new CableSizingInput { DesignCurrent = 50, Method = InstallationMethod.D, AmbientTemperature = 30, SoilResistivity = 1.5 }, 16);
        Near(r.Value!.Iz, 65.593);
        r.Assumptions.Should().Contain(a => a.Contains("confiance faible"));
    }

    // ---------- Chute de tension ----------

    [Fact]
    public void G20_single_phase_2_5mm2_30m_16A()
    {
        // Calcul manuel, non vérifié contre une publication. Formule NF C 15-100 annexe G : u = b (ρ1 L/S cos φ + λ L sin φ) Ib.
        // b = 2, ρ1 = 0,0231375, cos φ = 1 : u = 2 × 0,0231375 × 30 / 2,5 × 16 = 8,8848 V ; 8,8848 / 230 = 3,863 %.
        var r = VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 2.5, Length = 30, Current = 16, LimitPercent = 5, PowerFactor = 1,
        });
        Near(r.Value!.Volts, 8.8848);
        Near(r.Value.Percent, 3.86296);
        r.Verdict.Should().Be(Verdict.Compliant);
    }

    [Fact]
    public void G21_same_circuit_fails_lighting_limit()
    {
        // Même calcul que G20 ; limite éclairage 3 % (NF C 15-100 § 525, réseau BT public) ⇒ 3,86 % > 3 % non conforme.
        var r = VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 2.5, Length = 30, Current = 16, PowerFactor = 1,
            LimitPercent = StandardValues.DropLimitPublicLighting,
        });
        r.Verdict.Should().Be(Verdict.NonCompliant);
        r.Reasons.Should().Contain(m => m.Contains("§ 525"));
    }

    [Fact]
    public void G22_three_phase_35mm2_100m_100A_cos085()
    {
        // Calcul manuel, non vérifié contre une publication.
        // b = 1 ; R = 0,0231375 × 100 / 35 = 0,066107 Ω ; X = 0,08e-3 × 100 = 0,008 Ω ; sin φ = 0,526783 ;
        // u = (0,066107 × 0,85 + 0,008 × 0,526783) × 100 = 6,0405 V ; 6,0405 / 230 = 2,6263 %.
        var r = VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.ThreePhase, Conductor = Conductor.Copper, Section = 35, Length = 100, Current = 100, PowerFactor = 0.85, LimitPercent = 5,
        });
        Near(r.Value!.Volts, 6.04053);
        Near(r.Value.Percent, 2.62632);
        r.Verdict.Should().Be(Verdict.Compliant); // 2,63 % ≤ 5 %
    }

    [Fact]
    public void G23_resistivity_override_nfc15100_annex_g()
    {
        // Calcul manuel, non vérifié contre une publication ; ρ1 = 0,0225 Ω·mm²/m (valeur arrondie de NF C 15-100 annexe G).
        // u = 2 × 0,0225 × 20 / 1,5 × 10 = 6,0 V ; 6 / 230 = 2,6087 % ; avec 1,5 % en amont : 4,1087 % ≤ 5 %.
        var r = VoltageDrop.Compute(new VoltageDropInput
        {
            System = SupplySystem.SinglePhase, Conductor = Conductor.Copper, Section = 1.5, Length = 20, Current = 10, LimitPercent = 5,
            Resistivity = 0.0225, UpstreamPercent = 1.5, PowerFactor = 1,
        });
        Near(r.Value!.Volts, 6.0);
        Near(r.Value.TotalPercent, 4.10870);
        r.Verdict.Should().Be(Verdict.Compliant);
    }

    // ---------- Courants de court-circuit ----------

    [Fact]
    public void G24_transformer_630kVA_terminals()
    {
        // Calcul manuel, non vérifié contre une publication (données de transformateur choisies, pas d'un catalogue).
        // Réseau 500 MVA : ZQ = 400² / 500e6 = 0,32 mΩ ; XQ = 0,3184 ; RQ = 0,03184 mΩ.
        // Transformateur 630 kVA, ukr 4 %, Pkr 6 500 W : ZT = 0,04 × 400² / 630e3 = 10,1587 mΩ ; RT = 6500 × 400² / 630e3² = 2,6203 mΩ ;
        // XT = √(ZT² − RT²) = 9,8150 mΩ. R = 2,6521 ; X = 10,1334 mΩ ; |Z| = 10,4747 mΩ.
        // Ik3max = 1,10 × 400 / (√3 × |Z|) = 24 252,17 A (cmax par défaut 1,10 depuis la revue P7, M3) ; avec cmax = 1,05 : 23 149,80 A.
        // Ik2min = 0,95 × 400 / (2 |Z|) = 18 138,95 A ; Ik1min = 0,95 × 400 / (√3 |Z|) = 20 945,06 A > Ik2min ⇒ IkMin = Ik2min (revue P7, M1).
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500),
        });
        Near(r.Value!.RMax, 2.652147);
        Near(r.Value.XMax, 10.133378);
        Near(r.Value.Ik3Max, 24252.17);
        Near(r.Value.Ik2Min, 18138.95);
        Near(r.Value.Ik1Min!.Value, 20945.06);
        Near(r.Value.IkMin, 18138.95);
        r.Verdict.Should().Be(Verdict.NotEvaluable); // valeurs seules : aucun pouvoir de coupure fourni
        Near(ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500), CMax = 1.05,
        }).Value!.Ik3Max, 23149.80);
    }

    [Fact]
    public void G25_transformer_plus_95mm2_50m_with_pe50()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Icc max (ρ0 = 0,01851, cmax 1,10) : R = 2,6521 + 0,01851 × 50 / 95 × 1000 = 12,3943 mΩ ; X = 10,1334 + 4 = 14,1334 mΩ ; Ik3 = 13 513,8 A.
        // Icc min (ρ1) : boucle R = 2,6521 + 0,0231375 × 50 × (1/95 + 1/50) × 1000 ; X = 10,1334 + 8 ; Ik1 = 0,95 × 400/√3 / |Z| = 5 214,3 A.
        // Ik2 (phases seules, ρ1) = 9 274,6 A.
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500),
            Cables = ValueList.Of(new CableSegment(Conductor.Copper, 95, 50, ReturnSection: 50)), BreakingCapacityKa = 15,
        });
        Near(r.Value!.Ik3Max, 13513.79);
        Near(r.Value.Ik1Min!.Value, 5214.29);
        Near(r.Value.Ik2Min, 9274.64);
        r.Value.IkMin.Should().Be(r.Value.Ik1Min!.Value);
        r.Verdict.Should().Be(Verdict.Compliant); // 15 kA ≥ 13,5 kA
    }

    [Fact]
    public void G26_breaking_capacity_too_low()
    {
        // Même réseau que G25 ; pouvoir de coupure 10 kA < 13,5 kA ⇒ non conforme (IEC 60364-4-43 § 434.5.1).
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Transformer = new TransformerData(630, 4, 6500),
            Cables = ValueList.Of(new CableSegment(Conductor.Copper, 95, 50, ReturnSection: 50)), BreakingCapacityKa = 10,
        });
        r.Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G27_network_only_small_cable()
    {
        // Calcul manuel, non vérifié contre une publication.
        // Réseau 500 MVA seul + 20 m de Cu 2,5 mm² avec retour 2,5 mm² : Ik3max (cmax 1,10) = 1 715,01 A ; Ik2min = 1 026,24 A ; Ik1min = 592,56 A.
        var r = ShortCircuit.Impedance(new ShortCircuitInput
        {
            NetworkShortCircuitPowerMva = 500, Cables = ValueList.Of(new CableSegment(Conductor.Copper, 2.5, 20, ReturnSection: 2.5)),
        });
        Near(r.Value!.Ik3Max, 1715.007);
        Near(r.Value.Ik2Min, 1026.241);
        Near(r.Value.Ik1Min!.Value, 592.556);
    }

    [Fact]
    public void G28_conventional_method_2_5mm2_50m()
    {
        // Calcul manuel, non vérifié contre une publication ; formule : méthode conventionnelle (guide UTE C 15-105 ;
        // Schneider Electrical Installation Guide ch. F) Id = 0,8 U0 / (ρ1 L (1/Sph + 1/SPE)).
        // Id = 0,8 × 230 / (0,0231375 × 50 × 0,8) = 184 / 0,92550 = 198,81 A.
        var r = ShortCircuit.Conventional(Conductor.Copper, 2.5, 2.5, 50);
        Near(r.Value!.FaultCurrent, 198.8115);
    }

    [Fact]
    public void G29_conventional_method_150mm2_majoration()
    {
        // Calcul manuel, non vérifié contre une publication. Majoration 1,15 pour 150 mm² (méthode conventionnelle).
        // Id = 184 / (1,15 × 0,0231375 × 100 × (1/150 + 1/95)) = 4 022,10 A.
        Near(ShortCircuit.Conventional(Conductor.Copper, 150, 95, 100).Value!.FaultCurrent, 4022.095);
        ShortCircuit.Conventional(Conductor.Copper, 300, 150, 100).Verdict.Should().Be(Verdict.NotEvaluable);
    }

    // ---------- Contrainte thermique ----------

    [Fact]
    public void G30_thermal_stress_insufficient_2_5mm2()
    {
        // Calcul manuel, non vérifié contre une publication. k = 115 (IEC 60364-4-43 tableau 43A, Cu PVC).
        // k²S² = 115² × 2,5² = 82 656,25 A²s ; I²t = 3000² × 0,2 = 1 800 000 A²s ⇒ non conforme ; Smin = √1,8e6 / 115 = 11,666 mm².
        var r = ThermalStress.Check(Conductor.Copper, Insulation.Pvc, 2.5, 3000, 0.2);
        r.Verdict.Should().Be(Verdict.NonCompliant);
        Near(r.Value!.Withstand, 82656.25);
        Near(r.Value.MinimumSection, 11.66644);
    }

    [Fact]
    public void G31_thermal_stress_xlpe_16mm2_ok()
    {
        // Calcul manuel, non vérifié contre une publication. k = 143 (tableau 43A, Cu PRC).
        // k²S² = 143² × 16² = 5 234 944 ≥ 5000² × 0,2 = 5 000 000 ⇒ conforme ; t max = (143 × 16 / 5000)² = 0,209398 s.
        var r = ThermalStress.Check(Conductor.Copper, Insulation.Xlpe, 16, 5000, 0.2);
        r.Verdict.Should().Be(Verdict.Compliant);
        Near(r.Value!.MaximumDuration!.Value, 0.2093978);
    }

    [Fact]
    public void G32_let_through_energy()
    {
        // Calcul manuel, non vérifié contre une publication. I²t limité (donnée constructeur supposée) = 40 000 A²s.
        // 1,5 mm² : 115² × 1,5² = 29 756 < 40 000 ⇒ non conforme ; 2,5 mm² : 82 656 ⇒ conforme.
        ThermalStress.CheckLetThrough(Conductor.Copper, Insulation.Pvc, 1.5, 40000).Verdict.Should().Be(Verdict.NonCompliant);
        ThermalStress.CheckLetThrough(Conductor.Copper, Insulation.Pvc, 2.5, 40000).Verdict.Should().Be(Verdict.Compliant);
    }

    [Theory]
    // Source : IEC 60364-4-43:2008 tableau 43A.
    [InlineData(Conductor.Copper, Insulation.Pvc, 240, 115)]      // G33
    [InlineData(Conductor.Copper, Insulation.Pvc, 400, 103)]      // G34
    [InlineData(Conductor.Aluminium, Insulation.Pvc, 400, 68)]    // G35
    [InlineData(Conductor.Aluminium, Insulation.Xlpe, 50, 94)]    // G36
    public void G33_36_k_values(Conductor c, Insulation i, double s, double k) => ConductorProperties.K(c, i, s).Should().Be(k);

    // ---------- Longueurs maximales protégées / TT ----------

    [Fact]
    public void G37_tn_2_5mm2_c16()
    {
        // Calcul manuel, non vérifié contre une publication. Formule : méthode conventionnelle (Schneider Electrical Installation Guide
        // ch. F ; guide UTE C 15-105) Lmax = 0,8 U0 Sph / (ρ (1+m) Ia), Ia = 10 In (courbe C, IEC 60898-1).
        // Lmax = 0,8 × 230 × 2,5 / (0,0231375 × 2 × 160) = 460 / 7,404 = 62,129 m ; Uc = 0,8 × 230 × 1/2 = 92 V ;
        // à 50 m : Id = 198,81 A ≥ 160 A ⇒ conforme.
        var ia = TripCharacteristics.InstantaneousMax(TripCurve.C, 16);
        ia.Should().Be(160);
        var r = EarthFaultProtection.Tn(Conductor.Copper, 2.5, 2.5, 50, ia);
        Near(r.Value!.MaxLength, 62.12858);
        Near(r.Value.TouchVoltage!.Value, 92);
        Near(r.Value.FaultCurrent, 198.8115);
        r.Verdict.Should().Be(Verdict.Compliant);
    }

    [Fact]
    public void G38_tn_with_rounded_resistivity()
    {
        // Calcul manuel, non vérifié contre une publication. ρ = 0,0225 (valeur du Schneider Electrical Installation Guide, ch. F).
        // Lmax = 460 / (0,0225 × 2 × 160) = 63,889 m. (La table publiée du guide n'est pas citée : valeur non confrontée.)
        Near(EarthFaultProtection.Tn(Conductor.Copper, 2.5, 2.5, 10, 160, resistivity: 0.0225).Value!.MaxLength, 63.8889);
    }

    [Fact]
    public void G39_tn_reduced_pe_too_long()
    {
        // Calcul manuel, non vérifié contre une publication. Sph 16, SPE 10 ⇒ m = 1,6 ; B32 ⇒ Ia = 5 × 32 = 160 A.
        // Lmax = 0,8 × 230 × 16 / (0,0231375 × 2,6 × 160) = 2944 / 9,6252 = 305,864 m ; L = 320 m ⇒ non conforme.
        var r = EarthFaultProtection.Tn(Conductor.Copper, 16, 10, 320, TripCharacteristics.InstantaneousMax(TripCurve.B, 32));
        Near(r.Value!.MaxLength, 305.8638);
        r.Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G40_tn_large_section_majoration()
    {
        // Calcul manuel, non vérifié contre une publication. Sph 150, SPE 95, Ia = 2000 A, majoration 1,15.
        // Lmax = 0,8 × 230 × 150 / (1,15 × 0,0231375 × (1 + 150/95) × 2000) = 201,105 m.
        Near(EarthFaultProtection.Tn(Conductor.Copper, 150, 95, 100, 2000).Value!.MaxLength, 201.1048);
    }

    [Fact]
    public void G41_it_second_fault()
    {
        // Calcul manuel, non vérifié contre une publication. Formules IT de la méthode conventionnelle (Schneider EIG ch. F).
        // Neutre non distribué : Lmax = 0,8 × 230 × √3 × 4 / (2 × 0,0231375 × 2 × 200) = 68,870 m.
        // Neutre distribué (S1 = 4) : Lmax = 0,8 × 230 × 4 / (2 × 0,0231375 × 2 × 200) = 39,762 m.
        Near(EarthFaultProtection.It(Conductor.Copper, 4, 4, 30, 200, neutralDistributed: false).Value!.MaxLength, 68.87031);
        var withN = EarthFaultProtection.It(Conductor.Copper, 4, 4, 45, 200, neutralDistributed: true, neutralSection: 4);
        Near(withN.Value!.MaxLength, 39.76229);
        withN.Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G42_tt_condition()
    {
        // Source : IEC 60364-4-41 § 411.5.3 (RA × IΔn ≤ 50 V). Calcul manuel :
        // IΔn 500 mA : RA max = 50 / 0,5 = 100 Ω (100 Ω conforme, limite incluse ; 101 Ω non conforme) ; IΔn 30 mA : 1 666,67 Ω.
        EarthFaultProtection.Tt(100, 0.5).Verdict.Should().Be(Verdict.Compliant);
        EarthFaultProtection.Tt(101, 0.5).Verdict.Should().Be(Verdict.NonCompliant);
        Near(EarthFaultProtection.Tt(30, 0.03).Value!.MaxEarthResistance, 1666.667);
    }

    [Fact]
    public void G43_tt_touch_voltage()
    {
        // Calcul manuel, non vérifié contre une publication. RA 30 Ω, RB 10 Ω : Id = 230 / 40 = 5,75 A ; Uc = 30 × 5,75 = 172,5 V.
        var r = EarthFaultProtection.Tt(30, 0.03, sourceEarthResistance: 10);
        Near(r.Value!.FaultCurrent!.Value, 5.75);
        Near(r.Value.TouchVoltage!.Value, 172.5);
        r.Verdict.Should().Be(Verdict.Compliant); // 30 × 0,03 = 0,9 V ≤ 50 V
    }

    // ---------- Choix du calibre ----------

    [Fact]
    public void G44_breaker_c20_6kA()
    {
        // Source : IEC 60898-1 (calibres préférentiels, Icn normalisés, courbe C 5-10 In). Calcul manuel :
        // Ib = 17 A → In = 20 A ; Icc max 5 kA → Icn 6 kA ; seuils 100-200 A ; I2 = 29 A.
        var r = BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 17, MaxShortCircuitCurrent = 5000 });
        r.Value!.Device.Rating.Should().Be(20);
        r.Value.StandardBreakingCapacity.Should().Be(6000);
        r.Value.InstantaneousMin.Should().Be(100);
        r.Value.InstantaneousMax.Should().Be(200);
        Near(r.Value.I2, 29);
        r.Verdict.Should().Be(Verdict.Compliant);
    }

    [Fact]
    public void G45_breaker_boundaries()
    {
        // Calcul manuel : Icc 4,5 kA exactement → Icn 4,5 kA ; Ib 0,5 A → 6 A ; Ib 126 A hors IEC 60898-1 → non évaluable ; Icc 30 kA → non conforme.
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 10, MaxShortCircuitCurrent = 4500 }).Value!.StandardBreakingCapacity.Should().Be(4500);
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 0.5, MaxShortCircuitCurrent = 1000 }).Value!.Device.Rating.Should().Be(6);
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 126, MaxShortCircuitCurrent = 1000 }).Verdict.Should().Be(Verdict.NotEvaluable);
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 10, MaxShortCircuitCurrent = 30000 }).Verdict.Should().Be(Verdict.NonCompliant);
    }

    [Fact]
    public void G46_min_short_circuit_vs_curve()
    {
        // Calcul manuel : Icc min 150 A ; C16 → 160 A > 150 A non conforme ; B16 → 80 A ≤ 150 A conforme.
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 16, MaxShortCircuitCurrent = 3000, MinShortCircuitCurrent = 150 })
            .Verdict.Should().Be(Verdict.NonCompliant);
        BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 16, MaxShortCircuitCurrent = 3000, MinShortCircuitCurrent = 150, Curve = TripCurve.B })
            .Verdict.Should().Be(Verdict.Compliant);
    }

    [Fact]
    public void G47_fuse_ratings_and_iz()
    {
        // Source : IEC 60269-1 (calibres ; I2 = 1,9 In pour 4 < In < 16 A). Calcul manuel : Ib 11 A → 12 A ; I2 = 22,8 A ;
        // Iz = 15,5 A : 22,8 > 1,45 × 15,5 = 22,475 ⇒ non conforme.
        var r = BreakerSelection.Select(new BreakerSelectionInput { DesignCurrent = 11, MaxShortCircuitCurrent = 10000, Kind = ProtectionKind.FuseGG, Iz = 15.5 });
        r.Value!.Device.Rating.Should().Be(12);
        Near(r.Value.I2, 22.8);
        r.Verdict.Should().Be(Verdict.NonCompliant);
    }

    // ---------- Sélectivité (indicative) ----------

    [Fact]
    public void G48_selectivity_breakers()
    {
        // Règle simplifiée de la spec § 4.7 (indicative, pas de source chiffrée publiée).
        // C63 / C16 : rapport 3,94 ; seuil bas amont 315 A > seuil haut aval 160 A ; Icc aval 1 kA ⇒ partielle jusqu'à 315 A ; 300 A ⇒ totale.
        var up = new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 63);
        var down = new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 16);
        var partial = Selectivity.Check(up, down, 1000);
        partial.Value!.Level.Should().Be(SelectivityLevel.Partial);
        partial.Value.Limit.Should().Be(315);
        Selectivity.Check(up, down, 300).Value!.Level.Should().Be(SelectivityLevel.Total);
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 25), down, 100).Value!.Level.Should().Be(SelectivityLevel.None);
    }

    [Fact]
    public void G49_selectivity_fuses()
    {
        // Rapport 1,6 des fusibles gG (IEC 60269) : 63/32 = 1,97 totale ; 40/32 = 1,25 aucune ; fusible/disjoncteur non évaluable.
        var f32 = new ProtectiveDevice(ProtectionKind.FuseGG, 32);
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.FuseGG, 63), f32, 5000).Value!.Level.Should().Be(SelectivityLevel.Total);
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.FuseGG, 40), f32, 5000).Value!.Level.Should().Be(SelectivityLevel.None);
        Selectivity.Check(new ProtectiveDevice(ProtectionKind.FuseGG, 63), new ProtectiveDevice(ProtectionKind.CircuitBreaker60898, 16), 5000)
            .Verdict.Should().Be(Verdict.NotEvaluable);
    }
}
