using System.Globalization;

namespace LammeCAD.Domain.Calc;

/// <summary>Textes communs du module de calcul (F-11). Spec : docs/specs/phase-7-calc.md, ADR-0008.</summary>
public static class CalcConstants
{
    public const string CalcDisclaimer = "Calculs d'aide à la conception, à valider par une personne compétente.";
}

/// <summary>Conforme : toutes les règles vérifiées sont satisfaites. Non conforme : au moins une règle échoue.
/// Non évaluable : hors domaine de validité des tables/méthodes, ou critère absent.</summary>
public enum Verdict { Compliant, NonCompliant, NotEvaluable }

/// <summary>Résultat d'un calcul. <see cref="Value"/> est nul seulement si le calcul n'a pas pu être mené.
/// <see cref="Reasons"/> : messages en français citant la règle ; <see cref="Assumptions"/> : hypothèses prises.</summary>
public sealed record CalcResult<T>(T? Value, Verdict Verdict, ValueList<string> Reasons, ValueList<string> Assumptions) where T : class
{
    public string Disclaimer => CalcConstants.CalcDisclaimer;
}

public enum Conductor { Copper, Aluminium }

/// <summary>PVC : âme à 70 °C en service. Xlpe : PRC/EPR, âme à 90 °C.</summary>
public enum Insulation { Pvc, Xlpe }

/// <summary>Méthodes de référence d'IEC 60364-5-52 (tableau B.52.1) couvertes par les tables. E, F, G : non couvertes.</summary>
public enum InstallationMethod { A1, A2, B1, B2, C, D }

public enum LoadedConductors { Two = 2, Three = 3 }

/// <summary>Lignes 1 et 2 du tableau B.52.17 (IEC 60364-5-52).</summary>
public enum GroupingArrangement { Bunched, SingleLayerOnWall }

/// <summary>Disjoncteur domestique (IEC 60898-1), disjoncteur industriel (IEC 60947-2), fusible gG (IEC 60269).</summary>
public enum ProtectionKind { CircuitBreaker60898, CircuitBreaker60947, FuseGG }

public enum TripCurve { B, C, D }

public enum SupplySystem { SinglePhase, ThreePhase }

/// <summary>Dispositif de protection. <see cref="Curve"/> est ignorée pour un fusible.</summary>
public sealed record ProtectiveDevice(ProtectionKind Kind, double Rating, TripCurve Curve = TripCurve.C);

/// <summary>Accumulateur interne de messages ; le verdict est le pire rencontré.</summary>
internal sealed class Notes
{
    private readonly List<string> _reasons = new();
    private readonly List<string> _assumptions = new();
    private bool _fail;
    private bool _notEvaluable;

    public void Fail(string reason) { _fail = true; _reasons.Add(reason); }
    public void NotEvaluable(string reason) { _notEvaluable = true; _reasons.Add(reason); }
    public void Ok(string reason) => _reasons.Add(reason);
    public void Assume(string assumption) => _assumptions.Add(assumption);
    public bool Blocked => _notEvaluable;

    public CalcResult<T> Result<T>(T? value) where T : class =>
        new(_notEvaluable ? null : value,
            _notEvaluable ? Verdict.NotEvaluable : _fail ? Verdict.NonCompliant : Verdict.Compliant,
            _reasons.ToValueList(), _assumptions.ToValueList());

    /// <summary>Résultat calculé mais sans critère : non évaluable, valeurs conservées.</summary>
    public CalcResult<T> Informational<T>(T value, string reason) where T : class
    {
        _reasons.Add(reason);
        return new(value, Verdict.NotEvaluable, _reasons.ToValueList(), _assumptions.ToValueList());
    }
}

/// <summary>Validation des entrées : une valeur non finie ou hors bornes physiques est une erreur de l'appelant (exception),
/// pas un cas « non évaluable ».</summary>
internal static class Guard
{
    public static double Finite(double v, string name) =>
        double.IsFinite(v) ? v : throw new ArgumentOutOfRangeException(name, v, $"{name} doit être un nombre fini (NaN et infini refusés).");

    public static double Positive(double v, string name) =>
        Finite(v, name) > 0 ? v : throw new ArgumentOutOfRangeException(name, v, $"{name} doit être strictement positif.");

    public static double NonNegative(double v, string name) =>
        Finite(v, name) >= 0 ? v : throw new ArgumentOutOfRangeException(name, v, $"{name} doit être positif ou nul.");

    public static double? Positive(double? v, string name) => v is { } x ? Positive(x, name) : null;

    /// <summary>Borne de vraisemblance physique (erreur d'unité ou de saisie).</summary>
    public static double Range(double v, double min, double max, string name) =>
        Finite(v, name) >= min && v <= max ? v
            : throw new ArgumentOutOfRangeException(name, v, $"{name} doit être compris entre {Fmt.N(min)} et {Fmt.N(max)}.");

    /// <summary>Sortie calculée : des entrées finies mais extrêmes peuvent déborder ; c'est une erreur de l'appelant (I1).</summary>
    public static double Output(double v, string what) =>
        double.IsFinite(v) ? v : throw new ArgumentOutOfRangeException(what, v, $"{what} : résultat non fini, entrées hors des ordres de grandeur physiques.");

    public static T Defined<T>(T value, string name) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(name, value, $"{name} : valeur d'énumération inconnue.");

    public static ProtectiveDevice Device(ProtectiveDevice d, string name)
    {
        ArgumentNullException.ThrowIfNull(d, name);
        Defined(d.Kind, name + ".Kind");
        Defined(d.Curve, name + ".Curve");
        Positive(d.Rating, name + ".Rating");
        return d;
    }
}

internal static class Fmt
{
    public static string N(double v, int decimals = 2) => v.ToString("0." + new string('#', decimals), CultureInfo.GetCultureInfo("fr-FR"));
}
