using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Calc;

namespace LammeCAD.Domain.Automation;

/// <summary>Usage d'un circuit terminal. <see cref="ThreePhaseSocket"/> : prise 3P+N+T ; les autres sont en phase et neutre.</summary>
public enum CircuitUse { Lighting, Sockets, Heating, ThreePhaseSocket }

/// <summary>
/// Demande : usage, puissance (kW), tension entre phases, fabricant préféré ; <see cref="NameplateCurrent"/> prime sur la puissance.
/// <see cref="Length"/> : longueur du câble (m), nulle si inconnue.
/// </summary>
public sealed record CircuitRequest(CircuitUse Use, double Power, double Voltage = 400, string Manufacturer = "", double? NameplateCurrent = null, double? Length = null);

public enum CircuitNote { NoCatalog, NoProtection, Overload, SectionUnknown, PowerFactor, LengthUnknown, CableRaised, DropTooHigh }

/// <summary>
/// Circuit dimensionné. <see cref="Residual"/> nul : <see cref="Protection"/> est un disjoncteur différentiel (ou rien n'a été trouvé) ; sinon
/// <see cref="Protection"/> est un disjoncteur placé sous l'interrupteur différentiel <see cref="Residual"/>.
/// </summary>
public sealed record CircuitDesign(CircuitRequest Request, double Current, double Rating, ReferenceProfile? Protection, ReferenceProfile? Residual,
    double? Section, IReadOnlyList<CircuitNote> Notes, CableDropResult? Drop = null)
{
    public bool ThreePhase => Request.Use == CircuitUse.ThreePhaseSocket;
}

/// <summary>
/// Choix de la protection d'un circuit terminal (éclairage, prises, chauffage), différentiel 30 mA dans tous les cas. Aide au choix : pouvoir de
/// coupure, sélectivité et nombre de points par circuit ne sont pas vérifiés.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public sealed class CircuitSelector
{
    public const string Source = "Calibres et sections usuels de NF C 15-100 ; différentiel 30 mA (IEC 60364-4-41 § 411.3.3).";

    /// <summary>Sensibilité maximale (mA).</summary>
    public const double Sensitivity = 30;

    // À VALIDER par un électricien/BE avant usage réel
    private static (double Min, double Max, double Section) Limits(CircuitUse use) => use switch
    {
        CircuitUse.Lighting => (10, 16, 1.5),
        CircuitUse.Sockets => (16, 20, 2.5),
        CircuitUse.ThreePhaseSocket => (16, 63, 2.5),
        _ => (10, 32, 1.5),
    };

    private static readonly double[] Ratings = { 10, 13, 16, 20, 25, 32, 40, 50, 63 };

    private readonly List<ReferenceProfile> _breakers, _rcbos, _rccbs;

    public CircuitSelector(IEnumerable<ReferenceProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var all = profiles.Where(p => p.Rating != null && p.Poles != null).ToList();
        _breakers = all.Where(p => p.Category == "breaker").ToList();
        _rcbos = all.Where(p => p.Category == "rcbo" && p.Sensitivity <= Sensitivity).ToList();
        _rccbs = all.Where(p => p.Category == "rccb" && p.Sensitivity <= Sensitivity).ToList();
    }

    public bool IsEmpty => _rcbos.Count == 0 && (_breakers.Count == 0 || _rccbs.Count == 0);

    internal IEnumerable<string> Manufacturers => _rcbos.Concat(_breakers).Concat(_rccbs).Select(p => p.Article.Manufacturer);

    /// <summary>Courant (A) à cos φ = 1 : phase et neutre sous U / √3 (230 V en 400 V), prise triphasée équilibrée.</summary>
    public static double CurrentOf(CircuitRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.NameplateCurrent is { } amps) return amps;
        double volts = r.Use == CircuitUse.ThreePhaseSocket ? r.Voltage * Math.Sqrt(3) : CableDrop.PhaseVoltage(r.Voltage);
        return Math.Round(r.Power * 1000 / volts, 2);
    }

    public CircuitDesign Design(CircuitRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var notes = new List<CircuitNote>();
        var (min, max, minSection) = Limits(r.Use);
        double amps = CurrentOf(r), wanted = Math.Max(amps, min);
        // calibre visé quand rien n'est trouvé : le câble reste dimensionné
        double rating = Ratings.FirstOrDefault(x => x >= wanted - 1e-9);
        ReferenceProfile? protection = null, residual = null;
        if (wanted > max + 1e-9) notes.Add(CircuitNote.Overload);
        else if (IsEmpty) notes.Add(CircuitNote.NoCatalog);
        else
        {
            var man = CatalogText.Fold(r.Manufacturer);
            bool Ours(ReferenceProfile p) => man.Length == 0 || CatalogText.Fold(p.Article.Manufacturer) == man;
            // la marque préférée d'abord, en un appareil puis en deux ; à défaut toutes les marques
            (protection, residual) = Find(r.Use, wanted, max, Ours) ?? (man.Length > 0 ? Find(r.Use, wanted, max, _ => true) : null) ?? (null, null);
            if (protection == null) notes.Add(CircuitNote.NoProtection);
            else rating = protection.Rating!.Value;
        }
        double? section = wanted > max + 1e-9 ? null : SectionOf(amps, rating, r.Use == CircuitUse.ThreePhaseSocket, minSection);
        if (section == null && !notes.Contains(CircuitNote.Overload)) notes.Add(CircuitNote.SectionUnknown);
        if (r.NameplateCurrent == null) notes.Add(CircuitNote.PowerFactor);
        CableDropResult? drop = null;
        if (r.Length is not { } length) notes.Add(CircuitNote.LengthUnknown);
        else if (section is { } s)
        {
            drop = CableDrop.Circuit(r.Use, s, length, amps, r.Voltage);
            if (!drop.Fits) notes.Add(CircuitNote.DropTooHigh);
            else if (drop.Section > s) notes.Add(CircuitNote.CableRaised);
            section = drop.Section;
        }
        return new CircuitDesign(r, amps, rating, protection, residual, section, notes, drop);
    }

    private (ReferenceProfile? Protection, ReferenceProfile? Residual)? Find(CircuitUse use, double wanted, double max, Func<ReferenceProfile, bool> allowed)
    {
        bool three = use == CircuitUse.ThreePhaseSocket;
        bool Poles(ReferenceProfile p) => three ? p.Poles is "3P+N" or "4P" : p.Poles == "1P+N";
        IEnumerable<ReferenceProfile> Sized(IEnumerable<ReferenceProfile> list) => list
            .Where(p => allowed(p) && Poles(p) && p.Rating >= wanted - 1e-9 && p.Rating <= max + 1e-9 && (p.Curve is null or "B" or "C"))
            .OrderBy(p => p.Rating).ThenBy(p => p.Curve == "C" ? 0 : 1);
        if (Sized(_rcbos).ThenByResidual().FirstOrDefault() is { } one) return (one, null);
        foreach (var b in Sized(_breakers))
        {
            // un interrupteur différentiel porte au moins le calibre du disjoncteur qu'il précède ; même marque de préférence
            var up = _rccbs.Where(p => allowed(p) && p.Poles == (three ? "4P" : "2P") && p.Rating >= b.Rating)
                .OrderBy(p => CatalogText.Fold(p.Article.Manufacturer) == CatalogText.Fold(b.Article.Manufacturer) ? 0 : 1).ThenBy(p => p.Rating).ThenByResidual().FirstOrDefault();
            if (up != null) return (b, up);
        }
        return null;
    }

    /// <summary>Section (mm²) : cuivre PVC, câble multiconducteur sous conduit (méthode B2), 30 °C, circuit seul, jamais sous la section usuelle de l'usage.</summary>
    private static double? SectionOf(double amps, double rating, bool three, double minimum) =>
        CableSizing.Size(new CableSizingInput
        {
            DesignCurrent = amps, RatedCurrent = rating, Method = InstallationMethod.B2, Loaded = three ? LoadedConductors.Three : LoadedConductors.Two, MinimumSection = minimum,
        }).Value?.Section;

    /// <summary>
    /// Phase de chaque circuit monophasé (1 à 3 ; 0 = triphasé) : du plus chargé au moins chargé, toujours sur la phase la moins chargée.
    /// </summary>
    public static IReadOnlyList<int> Balance(IReadOnlyList<CircuitDesign> circuits)
    {
        ArgumentNullException.ThrowIfNull(circuits);
        var load = new double[3];
        var phase = new int[circuits.Count];
        foreach (var i in Enumerable.Range(0, circuits.Count).Where(i => !circuits[i].ThreePhase).OrderByDescending(i => circuits[i].Current))
        {
            int p = Array.IndexOf(load, load.Min());
            load[p] += circuits[i].Current;
            phase[i] = p + 1;
        }
        return phase;
    }
}

internal static class ResidualOrder
{
    /// <summary>Sensibilité de 30 mA avant une plus fine, type A avant les autres, puis ordre stable du catalogue.</summary>
    public static IOrderedEnumerable<ReferenceProfile> ThenByResidual(this IEnumerable<ReferenceProfile> list) =>
        (list as IOrderedEnumerable<ReferenceProfile> ?? list.OrderBy(_ => 0)).ThenByDescending(p => p.Sensitivity)
            .ThenBy(p => p.ResidualType switch { "A" => 0, "F" => 1, "AC" => 2, _ => 3 }).ThenBy(p => p.Article.Key, StringComparer.Ordinal);
}
