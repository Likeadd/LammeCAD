using static LammeCAD.Domain.Calc.Fmt;

namespace LammeCAD.Domain.Calc;

/// <param name="MaxLength">Longueur maximale protégée (m).</param>
/// <param name="FaultCurrent">Courant de défaut conventionnel à la longueur réelle (A).</param>
/// <param name="TouchVoltage">Tension de contact présumée (V) ; nulle en IT (non calculée).</param>
public sealed record EarthFaultValue(double MaxLength, double FaultCurrent, double? TouchVoltage);

/// <param name="MaxEarthResistance">RA max = UL / IΔn (Ω).</param>
/// <param name="FaultCurrent">Id = U0 / (RA + RB) (A) ; nul si RB inconnue.</param>
/// <param name="TouchVoltage">Uc = RA · Id (V) ; nulle si RB inconnue.</param>
public sealed record TtValue(double MaxEarthResistance, double? FaultCurrent, double? TouchVoltage);

/// <summary>Protection contre les contacts indirects par coupure automatique (IEC 60364-4-41 § 411 ; NF C 15-100 § 411).
/// Longueurs maximales : méthode conventionnelle (guide UTE C 15-105 ; Schneider Electrical Installation Guide, chapitre F).</summary>
public static class EarthFaultProtection
{
    /// <summary>Schéma TN : Lmax = 0,8 U0 Sph / (ρ (1+m) Ia), m = Sph/SPE. <paramref name="tripCurrent"/> = Ia, courant assurant
    /// la coupure dans le temps du tableau 41.1 (disjoncteur : borne haute du déclenchement instantané, cf. <see cref="Tables.TripCharacteristics"/>).</summary>
    public static CalcResult<EarthFaultValue> Tn(Conductor conductor, double phaseSection, double peSection, double length, double tripCurrent,
        double phaseVoltage = 230, double? resistivity = null)
    {
        ValidateLoop(conductor, phaseSection, peSection, length, tripCurrent, phaseVoltage, resistivity);
        var n = new Notes();
        n.Assume($"TN, U0 = {N(phaseVoltage)} V : la coupure à Ia est supposée respecter le temps du tableau 41.1 (0,4 s pour les circuits terminaux " +
            "— ≤ 63 A avec socles de prise et ≤ 32 A en alimentation fixe selon IEC 60364-4-41:2005/A1:2017, à valider — ; 5 s pour la distribution).");
        var loop = ShortCircuit.Loop(conductor, phaseSection, peSection, 1.0, resistivity, n);
        if (loop is not { } r) return n.Result<EarthFaultValue>(null);
        double u = 0.8 * phaseVoltage;
        double touch = u * phaseSection / (phaseSection + peSection);
        return Judge(n, "TN", u / (r.R * tripCurrent), u / (r.R * length), length, tripCurrent, touch);
    }

    /// <summary>Schéma IT, second défaut. Neutre non distribué : Lmax = 0,8 U0 √3 Sph / (2 ρ (1+m) Ia), m = Sph/SPE.
    /// Neutre distribué : Lmax = 0,8 U0 S1 / (2 ρ (1+m) Ia), S1 = min(Sneutre, Sphase), m = S1/SPE (la formule suppose S1 ≤ Sphase ;
    /// prendre Sneutre &gt; Sphase surestimerait Lmax, revue P7 M4).</summary>
    public static CalcResult<EarthFaultValue> It(Conductor conductor, double phaseSection, double peSection, double length, double tripCurrent,
        bool neutralDistributed, double? neutralSection = null, double phaseVoltage = 230, double? resistivity = null)
    {
        ValidateLoop(conductor, phaseSection, peSection, length, tripCurrent, phaseVoltage, resistivity);
        if (neutralDistributed && neutralSection is null) throw new ArgumentException("IT avec neutre distribué : neutralSection est requis.", nameof(neutralSection));
        Guard.Positive(neutralSection, nameof(neutralSection));
        var n = new Notes();
        n.Assume($"IT, U0 = {N(phaseVoltage)} V, second défaut sur un autre circuit de même section et même longueur (hypothèse de la méthode conventionnelle) ; coupure à Ia dans le temps du tableau 41.1.");
        double s1 = neutralDistributed ? Math.Min(neutralSection!.Value, phaseSection) : phaseSection;
        if (neutralDistributed && neutralSection > phaseSection)
            n.Assume($"Section du neutre {N(neutralSection!.Value)} mm² > section de phase {N(phaseSection)} mm² : S1 = Sphase (conservateur, la formule suppose Sneutre ≤ Sphase).");
        var loop = ShortCircuit.Loop(conductor, phaseSection, peSection, 1.0, resistivity, n);
        if (loop is not { } r) return n.Result<EarthFaultValue>(null);
        // Boucle rapportée à S1 : la majoration (fonction de Sph) est conservée.
        double r1 = r.R / ((1 / phaseSection) + (1 / peSection)) * ((1 / s1) + (1 / peSection));
        double u = 0.8 * phaseVoltage * (neutralDistributed ? 1 : Math.Sqrt(3)) / 2;
        return Judge(n, "IT", u / (r1 * tripCurrent), u / (r1 * length), length, tripCurrent, null);
    }

    /// <summary>Schéma TT avec dispositif différentiel : condition RA · IΔn ≤ UL (IEC 60364-4-41 § 411.5.3).</summary>
    public static CalcResult<TtValue> Tt(double earthResistance, double residualCurrent, double contactVoltageLimit = 50, double phaseVoltage = 230,
        double? sourceEarthResistance = null)
    {
        Guard.NonNegative(earthResistance, nameof(earthResistance));
        Guard.Positive(residualCurrent, nameof(residualCurrent));
        Guard.Positive(contactVoltageLimit, nameof(contactVoltageLimit));
        Guard.Positive(phaseVoltage, nameof(phaseVoltage));
        if (sourceEarthResistance is { } rbv) Guard.NonNegative(rbv, nameof(sourceEarthResistance));
        var n = new Notes();
        n.Assume($"UL = {N(contactVoltageLimit)} V (50 V conditions normales ; 25 V locaux mouillés selon NF C 15-100) ; U0 = {N(phaseVoltage)} V ; RA = prise de terre + conducteur de protection des masses.");
        n.Assume("Longueur maximale protégée non pertinente en TT avec différentiel : la condition porte sur RA.");
        double raMax = contactVoltageLimit / residualCurrent;
        double? id = null, uc = null;
        if (sourceEarthResistance is { } rb && earthResistance + rb > 0)
        {
            id = phaseVoltage / (earthResistance + rb);
            uc = earthResistance * id;
        }
        double product = earthResistance * residualCurrent;
        if (product <= contactVoltageLimit) n.Ok($"RA·IΔn = {N(product)} V ≤ UL = {N(contactVoltageLimit)} V (IEC 60364-4-41 § 411.5.3).");
        else n.Fail($"RA·IΔn = {N(product)} V > UL = {N(contactVoltageLimit)} V : RA doit être ≤ {N(raMax)} Ω (IEC 60364-4-41 § 411.5.3).");
        return n.Result(new TtValue(raMax, id, uc));
    }

    private static CalcResult<EarthFaultValue> Judge(Notes n, string system, double lmax, double id, double length, double ia, double? touch)
    {
        Guard.Output(lmax, "Lmax");
        Guard.Output(id, "Id");
        if (length <= lmax) n.Ok($"{system} : L = {N(length)} m ≤ Lmax = {N(lmax)} m (Id = {N(id)} A ≥ Ia = {N(ia)} A).");
        else n.Fail($"{system} : L = {N(length)} m > Lmax = {N(lmax)} m (Id = {N(id)} A < Ia = {N(ia)} A) : protection contre les contacts indirects non assurée (IEC 60364-4-41 § 411).");
        return n.Result(new EarthFaultValue(lmax, id, touch));
    }

    private static void ValidateLoop(Conductor conductor, double sph, double spe, double length, double ia, double u0, double? rho)
    {
        Guard.Defined(conductor, nameof(conductor));
        Guard.Positive(sph, "phaseSection");
        Guard.Positive(spe, "peSection");
        Guard.Positive(length, nameof(length));
        Guard.Positive(ia, "tripCurrent");
        Guard.Positive(u0, "phaseVoltage");
        Guard.Positive(rho, "resistivity");
    }
}
