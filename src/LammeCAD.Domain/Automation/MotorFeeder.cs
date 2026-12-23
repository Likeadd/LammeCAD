using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Calc;

namespace LammeCAD.Domain.Automation;

/// <summary>Courants assignés usuels des moteurs asynchrones triphasés à cage, 4 pôles.</summary>
public static class MotorCurrents
{
    public const string Source = "Valeurs indicatives d'IEC 60947-4-1 annexe G (moteur 4 pôles, 50 Hz, 400 V). La plaque du moteur prime.";

    // À VALIDER par un électricien/BE avant usage réel
    public static IReadOnlyList<(double Power, double Amps)> Table400V { get; } = new[]
    {
        (0.06, 0.2), (0.09, 0.3), (0.12, 0.44), (0.18, 0.6), (0.25, 0.85), (0.37, 1.1), (0.55, 1.5), (0.75, 1.9), (1.1, 2.7), (1.5, 3.6),
        (2.2, 4.9), (3.0, 6.5), (4.0, 8.5), (5.5, 11.5), (7.5, 15.5), (11.0, 22.0), (15.0, 29.0), (18.5, 35.0), (22.0, 41.0), (30.0, 55.0),
        (37.0, 66.0), (45.0, 80.0), (55.0, 97.0), (75.0, 132.0), (90.0, 160.0),
    };

    /// <summary>
    /// Courant (A) pour une puissance (kW) : ligne du tableau, sinon ligne supérieure (jamais sous-estimé), ramené à la tension à puissance égale.
    /// Nul au-delà du tableau.
    /// </summary>
    public static double? At(double kilowatts, double volts = 400)
    {
        if (!(kilowatts > 0) || !(volts > 0)) return null;
        foreach (var (p, a) in Table400V)
            if (p >= kilowatts - 1e-9) return Math.Round(a * 400 / volts, 2);
        return null;
    }
}

public enum MotorStart { Direct, Reversing, StarDelta, Soft, Drive }

/// <summary>
/// Demande : puissance, démarrage, tension de réseau et de commande ; <see cref="NameplateCurrent"/> prime sur le tableau. <see cref="Length"/> :
/// longueur du câble (m), nulle si inconnue.
/// </summary>
public sealed record MotorFeederRequest(double Power, MotorStart Start = MotorStart.Direct, double Voltage = 400, double CoilVoltage = 24, string CoilKind = "DC",
    string Manufacturer = "", double? NameplateCurrent = null, double? Length = null);

public enum FeederNote { CurrentUnknown, NoCatalog, NoBreaker, NoContactor, NoDrive, SectionUnknown, StarDeltaCurrents, DriveNotice, LengthUnknown, CableRaised, DropTooHigh }

/// <summary>Départ dimensionné. Une référence nulle = aucun article du catalogue ne convient (motif dans <see cref="Notes"/>). <see cref="Drop"/> : chute de tension du câble, nulle sans longueur.</summary>
public sealed record MotorFeederDesign(MotorFeederRequest Request, double? Current, ReferenceProfile? Breaker, ReferenceProfile? Contactor, ReferenceProfile? Drive,
    double? Section, IReadOnlyList<FeederNote> Notes, CableDropResult? Drop = null);

/// <summary>
/// Choix du matériel d'un départ-moteur dans le catalogue de l'utilisateur. Aide au choix : la coordination (type 1 ou 2), le pouvoir de coupure et
/// la chute de tension au démarrage ne sont pas vérifiés.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public sealed class EquipmentSelector
{
    private readonly List<ReferenceProfile> _breakers, _contactors, _drives;

    /// <summary>Lit une fois les catégories utiles du catalogue (coûteux : garder l'objet tant que le catalogue ne change pas).</summary>
    public EquipmentSelector(IEnumerable<Article> articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var all = articles.Where(a => !a.Obsolete).AsParallel().AsOrdered()
            .Where(a => EquipmentCategories.Of(a) is "motorbreaker" or "contactor" or "drive" or "breaker" or "rcbo" or "rccb").Select(ReferenceProfiles.Read).ToList();
        _breakers = all.Where(p => p.Category == "motorbreaker" && p.Range != null && p.Poles is null or "3P").ToList();
        _contactors = all.Where(p => p.Category == "contactor" && p.Poles == "3P" && (p.Rating != null || p.MotorPower != null)).ToList();
        _drives = all.Where(p => p.Category == "drive" && p.MotorPower != null).ToList();
        Circuits = new CircuitSelector(all);
    }

    /// <summary>Protections des circuits terminaux du même catalogue.</summary>
    public CircuitSelector Circuits { get; }

    /// <summary>Fabricants du matériel de départ-moteur et de circuits terminaux, triés.</summary>
    public IReadOnlyList<string> AllManufacturers => Manufacturers.Concat(Circuits.Manufacturers).Select(m => m.Trim())
        .Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Vrai sans matériel de départ-moteur.</summary>
    public bool IsEmpty => _breakers.Count + _contactors.Count + _drives.Count == 0;

    /// <summary>Fabricants du matériel de départ-moteur, triés.</summary>
    public IReadOnlyList<string> Manufacturers => _breakers.Concat(_contactors).Concat(_drives).Select(p => p.Article.Manufacturer.Trim())
        .Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static ReferenceProfile? Best(IEnumerable<ReferenceProfile> matches, Func<ReferenceProfile, double> size, string manufacturer)
    {
        var m = CatalogText.Fold(manufacturer);
        return matches.OrderBy(p => m.Length > 0 && CatalogText.Fold(p.Article.Manufacturer) == m ? 0 : 1).ThenBy(size)
            .ThenBy(p => p.Article.Key, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>Disjoncteur moteur dont la plage contient le courant ; la plage la plus basse, donc la plus fine, d'abord.</summary>
    public ReferenceProfile? Breaker(double amps, string manufacturer = "") => Best(_breakers.Where(p => p.Range!.Contains(amps)), p => p.Range!.Max, manufacturer);

    /// <summary>Contacteur tripolaire : courant AC-3 suffisant (à défaut puissance AC-3 à 400 V) et bobine à la tension de commande.</summary>
    public ReferenceProfile? Contactor(double amps, double coilVolts, string coilKind, string manufacturer = "") =>
        Best(_contactors.Where(p => p.Coil?.Accepts(coilVolts, coilKind) == true && Capacity(p) >= amps - 1e-9), p => Capacity(p), manufacturer);

    /// <summary>Courant moteur admissible d'un contacteur (A) ; 0 si inconnu.</summary>
    public static double Capacity(ReferenceProfile p) => p.Rating ?? (p.MotorPower is { } kw ? MotorCurrents.At(kw) ?? 0 : 0);

    /// <summary>Variateur triphasé 400 V de puissance suffisante.</summary>
    public ReferenceProfile? Drive(double kilowatts, double volts, string manufacturer = "") =>
        Best(_drives.Where(p => p.MotorPower >= kilowatts - 1e-9 && Supplies(p.Article, volts)), p => p.MotorPower!.Value, manufacturer);

    /// <summary>Tensions de la fiche (« 380/500V tri », « 400/480V ») encadrant le réseau ; fiche muette = accepté.</summary>
    private static bool Supplies(Article a, double volts)
    {
        if (!a.Characteristics.TryGetValue("Tension", out var t)) return true;
        var n = System.Text.RegularExpressions.Regex.Matches(t, @"\d{2,4}").Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return n.Count == 0 || (n.Min() <= volts + 1e-9 && (n.Count == 1 ? n[0] >= volts * 0.95 : n.Max() >= volts - 1e-9));
    }

    /// <summary>
    /// Départ dimensionné. Sans fabricant préféré, un départ complet d'un seul fabricant passe avant un mélange : les coordinations publiées le
    /// sont entre appareils d'une même marque.
    /// </summary>
    public MotorFeederDesign Design(MotorFeederRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Manufacturer.Trim().Length > 0) return DesignWith(r);
        var single = Manufacturers.Select(m => (Name: CatalogText.Fold(m), Design: DesignWith(r with { Manufacturer = m })))
            .Where(x => x.Design.Breaker is { } b && x.Design.Contactor is { } c && (r.Start != MotorStart.Drive || x.Design.Drive != null)
                && new[] { b, c, x.Design.Drive }.All(p => p == null || CatalogText.Fold(p.Article.Manufacturer) == x.Name))
            .OrderBy(x => x.Design.Breaker!.Range!.Max).ThenBy(x => Capacity(x.Design.Contactor!)).Select(x => x.Design).FirstOrDefault();
        return (single ?? DesignWith(r)) with { Request = r };
    }

    private MotorFeederDesign DesignWith(MotorFeederRequest r)
    {
        var notes = new List<FeederNote>();
        var current = r.NameplateCurrent ?? MotorCurrents.At(r.Power, r.Voltage);
        if (current is not { } amps) return new MotorFeederDesign(r, null, null, null, null, null, new[] { FeederNote.CurrentUnknown });
        if (IsEmpty) notes.Add(FeederNote.NoCatalog);
        var breaker = Breaker(amps, r.Manufacturer);
        if (breaker == null && !IsEmpty) notes.Add(FeederNote.NoBreaker);
        ReferenceProfile? drive = null;
        if (r.Start == MotorStart.Drive)
        {
            drive = Drive(r.Power, r.Voltage, r.Manufacturer);
            if (drive == null && !IsEmpty) notes.Add(FeederNote.NoDrive);
            notes.Add(FeederNote.DriveNotice);
        }
        // variateur : contacteur de ligne, pour que l'arrêt d'urgence coupe sa puissance
        // étoile-triangle : contacteurs de ligne et de triangle parcourus par In / √3 (celui d'étoile, In / 3, reprend le même calibre)
        var contactor = Contactor(r.Start == MotorStart.StarDelta ? amps / Math.Sqrt(3) : amps, r.CoilVoltage, r.CoilKind, r.Manufacturer);
        if (contactor == null && !IsEmpty) notes.Add(FeederNote.NoContactor);
        if (r.Start == MotorStart.StarDelta) notes.Add(FeederNote.StarDeltaCurrents);
        var section = Section(amps, breaker?.Range?.Max);
        if (section == null) notes.Add(FeederNote.SectionUnknown);
        CableDropResult? drop = null;
        if (r.Length is not { } length) notes.Add(FeederNote.LengthUnknown);
        else if (section is { } s)
        {
            drop = CableDrop.Motor(s, length, amps, r.Voltage);
            if (!drop.Fits) notes.Add(FeederNote.DropTooHigh);
            else if (drop.Section > s) notes.Add(FeederNote.CableRaised);
            section = drop.Section;
        }
        return new MotorFeederDesign(r, amps, breaker, contactor, drive, section, notes, drop);
    }

    /// <summary>
    /// Section du câble moteur (mm²) : cuivre PVC, câble multiconducteur sous conduit (méthode B2), 30 °C, circuit seul, calibre = haut de la plage
    /// du disjoncteur. Chute de tension : <see cref="CableDrop"/>.
    /// </summary>
    public static double? Section(double amps, double? protection = null) =>
        CableSizing.Size(new CableSizingInput
        {
            DesignCurrent = amps, RatedCurrent = Math.Max(protection ?? amps, amps), Protection = ProtectionKind.CircuitBreaker60947, Method = InstallationMethod.B2,
        }).Value?.Section;
}
