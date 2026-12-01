using System.Numerics;

namespace LammeCAD.Domain.Entities;

/// <summary>Schéma des liaisons à la terre (IEC 60364-1 § 312.2).</summary>
public enum EarthingSystem { TT, TNC, TNS, TNCS, IT }

/// <summary>Phases d'alimentation d'un circuit.</summary>
[Flags]
public enum PhaseSet { None = 0, L1 = 1, L2 = 2, L3 = 4, All = 7 }

public enum LoadKind { Other, Motor, Lighting, Socket, Heating }

public enum ProtectionKind { None, CircuitBreaker, ResidualCurrentBreaker, MotorCircuitBreaker, Fuse, SwitchDisconnector }

public enum ConductorMaterial { Copper, Aluminium }

public enum InsulationKind { Pvc, Xlpe }

/// <summary>Bornes de validation communes (spec phase 7 § Intégrité) : tout résultat de bilan reste fini.</summary>
internal static class PowerLimits
{
    public const double Max = 1e6, MinFactor = 0.05;

    public static string? Range(double v, double min, double max, string what) =>
        double.IsFinite(v) && v >= min && v <= max ? null : $"{what} hors [{min}, {max}] : {v}";

    public static string? Text(string? s, string what) => s == null ? $"{what} nul" : null;
}

/// <summary>
/// Tableau électrique (TGBT, TD…). <see cref="Voltage"/> = U entre phases, <see cref="PhaseVoltage"/> = V phase-neutre (V).
/// <see cref="SupplyCircuit"/> : circuit amont qui l'alimente (lien faible, ADR-0009 § 2).
/// </summary>
public sealed record Board : Entity
{
    public string Tag { get; init; } = "";
    public string Location { get; init; } = "";
    public string Description { get; init; } = "";
    public double Voltage { get; init; } = 400;
    public double PhaseVoltage { get; init; } = 230;
    /// <summary>1 (tableau monophasé) ou 3.</summary>
    public int PhaseCount { get; init; } = 3;
    public EarthingSystem Earthing { get; init; } = EarthingSystem.TT;
    /// <summary>Coefficient de simultanéité ]0, 1].</summary>
    public double Ks { get; init; } = 1;
    /// <summary>Courant assigné (A) ; 0 = non contrôlé.</summary>
    public double RatedCurrent { get; init; }
    /// <summary>Description de la source (« Transformateur 630 kVA », « Réseau public »).</summary>
    public string Source { get; init; } = "";
    public EntityId? SupplyCircuit { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;

    /// <summary>Message d'erreur, ou nul si le tableau est valide (hors références).</summary>
    public string? Error() =>
        PowerLimits.Text(Tag, "repère") ?? PowerLimits.Text(Location, "localisation") ?? PowerLimits.Text(Description, "description")
        ?? PowerLimits.Text(Source, "source")
        ?? (Enum.IsDefined(Earthing) ? null : $"schéma de liaison à la terre invalide : {(int)Earthing}")
        ?? (PhaseCount is 1 or 3 ? null : $"nombre de phases d'un tableau ∉ {{1, 3}} : {PhaseCount}")
        ?? PowerLimits.Range(Voltage, 1, PowerLimits.Max, "tension entre phases")
        ?? PowerLimits.Range(PhaseVoltage, 1, PowerLimits.Max, "tension phase-neutre")
        ?? (double.IsFinite(Ks) && Ks > 0 && Ks <= 1 ? null : $"Ks hors ]0, 1] : {Ks}")
        ?? PowerLimits.Range(RatedCurrent, 0, PowerLimits.Max, "courant assigné");
}

/// <summary>Charge d'un circuit. <see cref="Power"/> en kW (puissance nominale : utile pour un moteur).</summary>
public sealed record CircuitLoad
{
    public LoadKind Kind { get; init; }
    public double Power { get; init; }
    public double PowerFactor { get; init; } = 1;
    /// <summary>Facteur d'utilisation [0, 1].</summary>
    public double Ku { get; init; } = 1;
    public double Efficiency { get; init; } = 1;
    /// <summary>Courant d'emploi imposé (A) : remplace le calcul.</summary>
    public double? DesignCurrent { get; init; }

    internal string? Error() =>
        (Enum.IsDefined(Kind) ? null : $"type de charge invalide : {(int)Kind}")
        ?? PowerLimits.Range(Power, 0, PowerLimits.Max, "puissance")
        ?? PowerLimits.Range(PowerFactor, PowerLimits.MinFactor, 1, "cos φ")
        ?? PowerLimits.Range(Ku, 0, 1, "Ku")
        ?? PowerLimits.Range(Efficiency, PowerLimits.MinFactor, 1, "rendement")
        ?? (DesignCurrent is { } i ? PowerLimits.Range(i, 0, PowerLimits.Max, "courant d'emploi imposé") : null);
}

/// <summary>Protection de tête d'un circuit. <see cref="Rating"/> A, <see cref="BreakingCapacity"/> kA, <see cref="ResidualCurrent"/> mA (0 = sans DR).</summary>
public sealed record CircuitProtection
{
    public ProtectionKind Kind { get; init; } = ProtectionKind.CircuitBreaker;
    public double Rating { get; init; }
    /// <summary>Courbe ou classe (B, C, D, gG, aM…).</summary>
    public string Curve { get; init; } = "";
    public double BreakingCapacity { get; init; }
    public double ResidualCurrent { get; init; }

    internal string? Error() =>
        (Enum.IsDefined(Kind) ? null : $"type de protection invalide : {(int)Kind}")
        ?? PowerLimits.Text(Curve, "courbe")
        ?? PowerLimits.Range(Rating, 0, PowerLimits.Max, "calibre")
        ?? PowerLimits.Range(BreakingCapacity, 0, PowerLimits.Max, "pouvoir de coupure")
        ?? PowerLimits.Range(ResidualCurrent, 0, PowerLimits.Max, "sensibilité différentielle");
}

/// <summary>Câble d'un circuit. <see cref="CrossSection"/> mm² (phase), <see cref="Length"/> m.</summary>
public sealed record CircuitCable
{
    /// <summary>Désignation du câble (« U1000 R2V »).</summary>
    public string Reference { get; init; } = "";
    public double CrossSection { get; init; }
    public double Length { get; init; }
    /// <summary>Méthode de référence de pose (IEC 60364-5-52 : A1, B1, C, E…).</summary>
    public string InstallationMethod { get; init; } = "";
    public ConductorMaterial Conductor { get; init; }
    public InsulationKind Insulation { get; init; }

    internal string? Error() =>
        PowerLimits.Text(Reference, "référence de câble") ?? PowerLimits.Text(InstallationMethod, "mode de pose")
        ?? (Enum.IsDefined(Conductor) ? null : $"nature d'âme invalide : {(int)Conductor}")
        ?? (Enum.IsDefined(Insulation) ? null : $"isolant invalide : {(int)Insulation}")
        ?? PowerLimits.Range(CrossSection, 0, PowerLimits.Max, "section")
        ?? PowerLimits.Range(Length, 0, PowerLimits.Max, "longueur");
}

/// <summary>
/// Circuit (départ) d'un tableau : charge, protection, câble, phases. <see cref="Phases"/> vide = à affecter
/// (ignoré pour un circuit triphasé). <see cref="LoadRef"/> : composant ou symbole de la charge (lien faible).
/// </summary>
public sealed record Circuit : Entity
{
    public required EntityId BoardId { get; init; }
    public string Tag { get; init; } = "";
    public string Designation { get; init; } = "";
    /// <summary>Position imposée dans le tableau (croissante) ; à égalité, repère naturel.</summary>
    public int Order { get; init; }
    public CircuitLoad Load { get; init; } = new();
    public CircuitProtection Protection { get; init; } = new();
    public CircuitCable Cable { get; init; } = new();
    /// <summary>1 (phase-neutre), 2 (entre phases) ou 3.</summary>
    public int PhaseCount { get; init; } = 1;
    public PhaseSet Phases { get; init; }
    public bool PhasesLocked { get; init; }
    public EntityId? LoadRef { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;

    /// <summary>Message d'erreur, ou nul si le circuit est valide (hors références).</summary>
    public string? Error()
    {
        if ((PowerLimits.Text(Tag, "repère") ?? PowerLimits.Text(Designation, "désignation")) is { } t) return t;
        if (Load == null) return "charge nulle";
        if (Protection == null) return "protection nulle";
        if (Cable == null) return "câble nul";
        if ((Load.Error() ?? Protection.Error() ?? Cable.Error()) is { } e) return e;
        if (PhaseCount is < 1 or > 3) return $"nombre de phases ∉ {{1, 2, 3}} : {PhaseCount}";
        if ((Phases & ~PhaseSet.All) != 0) return $"phases invalides : {(int)Phases}";
        int n = BitOperations.PopCount((uint)Phases);
        if (n != 0 && n != PhaseCount) return $"{n} phase(s) affectée(s) pour un circuit à {PhaseCount} phase(s)";
        if (PhasesLocked && n != PhaseCount) return "phases verrouillées sans affectation complète";
        return null;
    }
}

/// <summary>
/// Données de réseau des calculs (singleton du projet, <see cref="SingletonId"/>). Aucune valeur par défaut : une donnée absente
/// (<c>null</c>) rend le calcul correspondant « non évaluable ». Unités : MVA, Ω, %, °C, kVA, W.
/// </summary>
public sealed record NetworkSettings : Entity
{
    /// <summary>Identifiant stable du singleton (un projet n'en porte qu'un).</summary>
    public static readonly EntityId SingletonId = new(new Guid("5e7d0c1a-4b3f-4c58-9a21-6d0f3b8e7a10"));

    /// <summary>Puissance de court-circuit du réseau amont (MVA).</summary>
    public double? NetworkShortCircuitPowerMva { get; init; }
    /// <summary>Transformateur amont (kVA, %, W).</summary>
    public LammeCAD.Domain.Calc.TransformerData? Transformer { get; init; }
    /// <summary>Résistance de la prise de terre des masses RA (Ω), régime TT.</summary>
    public double? EarthResistance { get; init; }
    /// <summary>Limite de chute de tension (%).</summary>
    public double? VoltageDropLimitPercent { get; init; }
    /// <summary>Température ambiante (°C).</summary>
    public double? AmbientTemperature { get; init; }
    /// <summary>Nombre de circuits jointifs.</summary>
    public int? Circuits { get; init; }

    /// <summary>Premier défaut de validation (message français) ou nul. Valeurs finies et bornes physiques raisonnables.</summary>
    public string? Error()
    {
        if (Id != SingletonId) return "identifiant des données de réseau invalide";
        const double max = PowerLimits.Max;
        static string? Opt(double? v, double min, double hi, string what, bool minExclusive = true) =>
            v is not { } x ? null
            : !double.IsFinite(x) || (minExclusive ? x <= min : x < min) || x > hi ? $"{what} hors {(minExclusive ? "]" : "[")}{min} ; {hi}] : {x}" : null;
        var err = Opt(NetworkShortCircuitPowerMva, 0, max, "puissance de court-circuit (MVA)")
            ?? Opt(EarthResistance, 0, max, "résistance de prise de terre (Ω)")
            ?? Opt(VoltageDropLimitPercent, 0, 100, "limite de chute de tension (%)")
            ?? (AmbientTemperature is { } t && !(double.IsFinite(t) && t >= -50 && t <= 100) ? $"température ambiante hors [-50 ; 100] °C : {t}" : null)
            ?? (Circuits is { } n && (n < 1 || n > 1000) ? $"nombre de circuits jointifs hors [1 ; 1000] : {n}" : null);
        if (err != null) return err;
        if (Transformer is { } tr)
            return Opt(tr.RatedPowerKva, 0, max, "puissance du transformateur (kVA)")
                ?? Opt(tr.ShortCircuitVoltagePercent, 0, 100, "tension de court-circuit du transformateur (%)")
                ?? Opt(tr.LoadLossesW, 0, 1e9, "pertes en charge du transformateur (W)", minExclusive: false);
        return null;
    }
}
