using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Layout;

/// <summary>Mode de pose de l'armoire pour la surface d'échange : au sol (le dessous n'échange pas) ou murale (dessous et fond n'échangent pas).</summary>
public enum EnclosureInstall { FreeStanding, WallMounted }

/// <summary>Ligne du bilan : appareil, puissance dissipée connue (W) et nombre d'articles dont la puissance dissipée est absente ou illisible.</summary>
public sealed record ThermalRow(EntityId Item, EntityId Enclosure, string Tag, string Article, double Power, int MissingArticles, string Detail)
{
    /// <summary>Puissance dissipée entièrement connue (au moins un article, aucun manquant).</summary>
    public bool Complete => MissingArticles == 0 && Detail.Length == 0;
}

/// <summary>
/// Bilan d'une armoire : somme des puissances <b>connues</b> (W) — borne inférieure si <see cref="Unknown"/> &gt; 0 —, surface d'échange et échauffement estimé.
/// <see cref="Rise"/> est nul si <c>k</c> ou le mode de pose n'est pas renseigné (aucune valeur par défaut) ou si une donnée manque.
/// </summary>
public sealed record ThermalSummary(
    EntityId Enclosure, string Location, double Power, int Devices, int Unknown, double? Area, double? K, EnclosureInstall? Install, double? Rise, string Note)
{
    /// <summary>La somme est une borne inférieure : au moins un appareil a une puissance inconnue.</summary>
    public bool LowerBound => Unknown > 0;
    /// <summary>Température ambiante autour de l'armoire et température intérieure maximale admise (°C), saisies ; nulles = non renseignées.</summary>
    public double? Ambient { get; init; }
    public double? MaxInside { get; init; }
    /// <summary>Besoin de refroidissement (voir <see cref="ThermalEstimate.Cooling"/>) ; nul = non estimé.</summary>
    public ThermalCooling? Cooling { get; init; }
}

/// <summary>
/// Besoin de refroidissement : <see cref="Needed"/> faux = la convection naturelle suffit. <see cref="Airflow"/> : débit d'air d'un ventilateur
/// filtrant (m³/h), nul si l'air ambiant est trop chaud pour refroidir (ambiante ≥ maximum intérieur). <see cref="Power"/> : puissance frigorifique
/// d'un climatiseur (W) qui tient le maximum intérieur.
/// </summary>
public sealed record ThermalCooling(bool Needed, double? Airflow, double Power);

/// <summary>Estimation thermique de toutes les armoires : lignes, bilans, bandeau et source.</summary>
public sealed record ThermalReport(ValueList<ThermalRow> Rows, ValueList<ThermalSummary> Summaries)
{
    public const string Disclaimer = "ESTIMATION SIMPLIFIEE NON CONFORME : ni IEC/TR 60890 ni IEC 61439-1 § 10.10 — À VALIDER par un électricien/BE avant usage réel";
}

/// <summary>
/// Estimation thermique simplifiée d'armoire (reports P8/P23). <b>Puissance</b> : somme des puissances dissipées lues sur les articles
/// (caractéristique « Puissance dissipée », « Pertes » ou « Dissipation », en W, « 12 », « 12,5 W »), × quantité ; article sans valeur = appareil signalé (la somme devient une borne
/// inférieure), jamais de valeur par défaut. <b>Échauffement</b> (si l'utilisateur renseigne <c>k</c>) : relation de bilan en régime établi
/// ΔT = P / (k × A) avec P = puissance totale (W), k = coefficient global d'échange de l'enveloppe (W/(m²·K), <b>à renseigner d'après la documentation
/// du fabricant d'armoire</b>, aucune valeur par défaut) et A = surface extérieure de l'armoire 2·(L·H + L·P + H·P) moins les faces qui n'échangent pas
/// (dessous seul pour une armoire au sol ; dessous et fond pour une armoire murale), en m². Convection naturelle uniquement : pas de ventilation, de climatisation,
/// de répartition de température sur la hauteur ni de rayonnement des appareils. Ce n'est PAS la méthode IEC/TR 60890 (surface effective, facteurs de forme et
/// de répartition, constantes tabulées non reproduites ici) ; sa valeur est un ordre de grandeur. // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class ThermalEstimate
{
    public const string Source = "Bilan simplifié ΔT = P / (k × A) (régime établi, convection naturelle) ; P lue sur les articles, k saisi par l'utilisateur, A = surface extérieure de l'armoire hors faces sans échange ; ni IEC/TR 60890 ni IEC 61439-1 § 10.10";

    public static readonly IReadOnlyList<string> Keys = new[] { "Puissance dissipée", "Pertes", "Dissipation" };

    public const string KKey = "thermal.k", InstallKey = "thermal.install", AmbientKey = "thermal.ambient", MaxInsideKey = "thermal.max";

    /// <summary>Bornes admises pour une température saisie (°C).</summary>
    public const double MinTemperature = -50, MaxTemperature = 80;

    /// <summary>
    /// 3600 / (ρ·cp) avec ρ = 1,2 kg/m³ et cp = 1005 J/(kg·K) (air sec vers 20 °C, niveau de la mer) : débit (m³/h) qui évacue 1 W pour 1 K d'écart.
    /// // À VALIDER par un électricien/BE avant usage réel (altitude, humidité et encrassement des filtres non pris en compte)
    /// </summary>
    public static readonly double AirFactor = 3600 / (1.2 * 1005);

    public const string CoolingSource = "Bilan en régime établi : chaleur évacuée par l'enveloppe Qe = k × A × (Tmax − Tamb) ; climatiseur Pf = P − Qe ; ventilateur V = 3600/(ρ·cp) × (P − Qe) / (Tmax − Tamb), ρ = 1,2 kg/m³, cp = 1005 J/(kg·K) ; ni IEC/TR 60890 ni IEC 61439-1 § 10.10";

    /// <summary>
    /// Besoin de refroidissement pour tenir <paramref name="maxInside"/> avec <paramref name="ambient"/> autour (°C) : chaleur évacuée par l'enveloppe
    /// Qe = k × A × (Tmax − Tamb) (négative si l'ambiante est plus chaude : l'enveloppe fait alors entrer de la chaleur). Climatiseur : P − Qe.
    /// Ventilateur (seulement si Tamb &lt; Tmax) : V = 3600/(ρ·cp) × (P − Qe) / (Tmax − Tamb). Rien n'est nécessaire si P ≤ Qe.
    /// // À VALIDER par un électricien/BE avant usage réel
    /// </summary>
    public static ThermalCooling Cooling(double power, double k, double area, double ambient, double maxInside)
    {
        double dt = maxInside - ambient, through = k * area * dt, rest = power - through;
        if (rest <= 0) return new ThermalCooling(false, 0, 0);
        return new ThermalCooling(true, dt > 0 ? AirFactor * rest / dt : null, rest);
    }

    /// <summary>Température lue dans les attributs (°C, virgule ou point) ; nulle si absente, illisible ou hors [<see cref="MinTemperature"/>, <see cref="MaxTemperature"/>].</summary>
    public static double? TemperatureOf(Enclosure enc, string key) =>
        enc.Attributes.TryGetValue(key, out var raw) && raw.Length <= 32
        && double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t >= MinTemperature && t <= MaxTemperature ? t : null;

    /// <summary>Attributs portant les températures (nulle = retirée) ; hors bornes → <see cref="ArgumentOutOfRangeException"/>.</summary>
    public static ValueMap WithTemperatures(ValueMap attributes, double? ambient, double? maxInside)
    {
        ValueMap Set(ValueMap m, string key, double? v)
        {
            if (v is not { } t) return m.Without(key);
            if (!(t >= MinTemperature && t <= MaxTemperature)) throw new ArgumentOutOfRangeException(key, t, $"température hors [{MinTemperature}, {MaxTemperature}] °C");
            return m.With(key, t.ToString("R", CultureInfo.InvariantCulture));
        }
        return Set(Set(attributes, AmbientKey, ambient), MaxInsideKey, maxInside);
    }
    public const double MaxPower = 1_000_000, MaxK = 100;

    /// <summary>Puissance dissipée d'un texte (« 12 », « 12,5 W », « 12.5 w ») ; faux si illisible, négative ou au-delà de <see cref="MaxPower"/> W. Zéro admis.</summary>
    public static bool TryParsePower(string? raw, out double watts)
    {
        watts = 0;
        if (raw == null || raw.Length > 32) return false;
        var s = raw.Trim();
        if (s.EndsWith('W') || s.EndsWith('w')) s = s[..^1].TrimEnd();
        // « 1,234 » : séparateur de milliers ou décimale à trois chiffres, indécidable → illisible (jamais deviné) ; « 0,500 » reste lisible
        if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^[1-9]\d{0,2},\d{3}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return false;
        return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out watts)
            && double.IsFinite(watts) && watts >= 0 && watts <= MaxPower;
    }

    /// <summary>Surface d'échange (m²) : surface extérieure moins les faces qui n'échangent pas.</summary>
    public static double ExchangeArea(Enclosure enc, EnclosureInstall install)
    {
        ArgumentNullException.ThrowIfNull(enc);
        double w = enc.Width / 1000, h = enc.Height / 1000, d = enc.Depth / 1000;
        double total = 2 * ((w * h) + (w * d) + (h * d));
        return total - (w * d) - (install == EnclosureInstall.WallMounted ? w * h : 0);
    }

    /// <summary>Échauffement ΔT (K) = P / (k × A) ; nul si k ou A n'est pas strictement positif.</summary>
    public static double? Rise(double power, double k, double area) => k > 0 && area > 0 ? power / (k * area) : null;

    public static double? KOf(Enclosure enc) =>
        enc.Attributes.TryGetValue(KKey, out var raw) && raw.Length <= 32
        && double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var k) && double.IsFinite(k) && k > 0 && k <= MaxK ? k : null;

    public static EnclosureInstall? InstallOf(Enclosure enc) =>
        enc.Attributes.TryGetValue(InstallKey, out var raw) ? raw switch { "free" => EnclosureInstall.FreeStanding, "wall" => EnclosureInstall.WallMounted, _ => null } : null;

    /// <summary>Attributs portant k et le mode de pose (k nul : les deux sont retirés).</summary>
    public static ValueMap WithSettings(Enclosure enc, double? k, EnclosureInstall install)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (k is not { } kk) return enc.Attributes.Without(KKey).Without(InstallKey);
        if (!double.IsFinite(kk) || kk <= 0 || kk > MaxK) throw new ArgumentOutOfRangeException(nameof(k), kk, $"k hors ]0, {MaxK}] W/(m²·K)");
        return enc.Attributes.With(KKey, kk.ToString("R", CultureInfo.InvariantCulture)).With(InstallKey, install == EnclosureInstall.WallMounted ? "wall" : "free");
    }

    public static ThermalReport Compute(LayoutContext layout, EntityId? enclosure = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var rows = new List<ThermalRow>();
        var summaries = new List<ThermalSummary>();
        foreach (var enc in layout.Enclosures.Where(e => e.Error() == null && (enclosure == null || e.Id == enclosure)).OrderBy(e => e.Location, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Id.Value))
        {
            var mine = new List<ThermalRow>();
            foreach (var it in layout.Items.Where(i => i.EnclosureId == enc.Id && !i.IsOwn && i.Error() == null))
            {
                var info = layout.Target(it);
                if (!info.Valid) continue;
                var entries = layout.Resolve(it).Entries;
                double power = 0;
                int missing = 0;
                string detail = entries.Count == 0 ? "aucun article" : "";
                foreach (var e in entries)
                {
                    var a = layout.Articles.Find(e.Reference);
                    if (a != null && DoorDrilling.Characteristic(a, Keys, out _, s => TryParsePower(s, out _)) is { } raw && TryParsePower(raw, out var w)) power += w * (double)e.Quantity;
                    else { missing++; detail = detail.Length > 0 ? detail : $"{e.Reference} : puissance dissipée absente ou illisible"; }
                }
                mine.Add(new ThermalRow(it.Id, enc.Id, info.Tag.Trim(), info.ArticleText, power, entries.Count == 0 ? 1 : missing, detail));
            }
            mine.Sort((x, y) => string.Compare(x.Tag, y.Tag, StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : x.Item.Value.CompareTo(y.Item.Value));
            rows.AddRange(mine);

            double total = mine.Sum(r => r.Power);
            int unknown = mine.Count(r => !r.Complete);
            double? k = KOf(enc);
            var install = InstallOf(enc);
            double? area = null, rise = null;
            string note;
            if (k is { } kv && install is { } inst)
            {
                area = ExchangeArea(enc, inst);
                rise = Rise(total, kv, area.Value);
                note = unknown > 0 ? "échauffement minimal (appareils à puissance inconnue non comptés)" : "";
            }
            else note = "échauffement non estimé : renseigner k et le mode de pose";
            double? ambient = TemperatureOf(enc, AmbientKey), maxInside = TemperatureOf(enc, MaxInsideKey);
            var cooling = area is { } ar && k is { } kc && ambient is { } ta && maxInside is { } tm ? Cooling(total, kc, ar, ta, tm) : null;
            summaries.Add(new ThermalSummary(enc.Id, enc.Location, total, mine.Count, unknown, area, k, install, rise, note) { Ambient = ambient, MaxInside = maxInside, Cooling = cooling });
        }
        return new ThermalReport(rows.ToValueList(), summaries.ToValueList());
    }
}
