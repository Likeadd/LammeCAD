using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Automation;

/// <summary>Plage de réglage (A) d'une protection.</summary>
public sealed record AmpRange(double Min, double Max)
{
    public bool Contains(double amps) => amps >= Min - 1e-9 && amps <= Max + 1e-9;
}

/// <summary>Tension de commande d'une bobine : valeur ou plage, nature (« AC », « DC », « AC/DC », vide si non précisée).</summary>
public sealed record CoilSupply(double Min, double Max, string Kind)
{
    /// <summary>Vrai si la bobine accepte cette tension ; une nature non précisée d'un côté ou de l'autre n'est pas un refus.</summary>
    public bool Accepts(double volts, string kind) =>
        volts >= Min - 1e-9 && volts <= Max + 1e-9 && (Kind.Length == 0 || kind.Length == 0 || Kind == "AC/DC" || kind == "AC/DC" || Kind == kind);
}

/// <summary>
/// Ce qu'une référence du catalogue dit du matériel, sous une forme exploitable par les automatismes. Une donnée absente ou illisible reste
/// nulle : elle n'est jamais devinée.
/// </summary>
public sealed record ReferenceProfile(Article Article, string Category)
{
    /// <summary>Calibre (A) : calibre d'une protection, courant AC-3 d'un contacteur, haut de la plage d'un disjoncteur moteur.</summary>
    public double? Rating { get; init; }
    public AmpRange? Range { get; init; }
    public string? Poles { get; init; }
    public CoilSupply? Coil { get; init; }
    /// <summary>Contacts du matériel ; nul si la fiche ne donne pas aussi bien les pôles que les contacts auxiliaires.</summary>
    public ContactCapacity? Contacts { get; init; }
    public double? MotorPower { get; init; }
    /// <summary>Sensibilité différentielle (mA) et type (« A », « AC », « B+ »).</summary>
    public double? Sensitivity { get; init; }
    public string? ResidualType { get; init; }
    /// <summary>Courbe de déclenchement d'un disjoncteur (« B », « C », « D »…).</summary>
    public string? Curve { get; init; }
}

/// <summary>Lecture d'une fiche article : caractéristiques, sinon canaux déclarés.</summary>
public static partial class ReferenceProfiles
{
    public static ReferenceProfile Read(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var cat = EquipmentCategories.Of(a);
        string? C(params string[] keys) => keys.Select(k => a.Characteristics.TryGetValue(k, out var v) ? v.Trim() : "").FirstOrDefault(v => v.Length > 0);
        var range = cat is "motorbreaker" or "thermalrelay" ? ParseRange(C("Plage de réglage")) : null;
        double? rating = cat switch
        {
            "motorbreaker" => range?.Max ?? BreakerSelector.ParseAmps(C("Calibre", "In")),
            // courant AC-3 seulement : le calibre AC-1 d'un contacteur ne vaut pas pour un moteur
            "contactor" => BreakerSelector.ParseAmps(C("Courant AC-3", "Ie AC-3")),
            "breaker" => BreakerSelector.Read(a)?.Rating ?? BreakerSelector.ParseAmps(C("Calibre", "In")),
            "rcbo" or "rccb" or "fuse" => BreakerSelector.ParseAmps(C("Calibre", "In")),
            _ => null,
        };
        var poles = BreakerSelector.NormalizePoles(C("Pôles"));
        return new ReferenceProfile(a, cat)
        {
            Rating = rating, Range = range, Poles = poles,
            Coil = ParseCoil(C("Tension bobine")),
            Contacts = CapacityOf(a, cat, poles, C("Contacts auxiliaires"), C("Contacts")),
            MotorPower = ParsePower(C("Puissance moteur", "Puissance AC-3 400 V", "Puissance moteur 400 V")),
            Sensitivity = cat is "rcbo" or "rccb" ? ParseSensitivity(C("Sensibilité")) : null,
            ResidualType = cat is "rcbo" or "rccb" ? C("Type")?.ToUpperInvariant() : null,
            Curve = cat is "rcbo" or "breaker" ? BreakerSelector.NormalizeCurve(C("Courbe")) : null,
        };
    }

    /// <summary>
    /// Contacts d'un appareil à bobine. Les canaux déclarés priment. Sinon : contacteur = pôles ET contacts auxiliaires (l'un sans l'autre serait
    /// une capacité fausse) ; relais = contacts seuls.
    /// </summary>
    private static ContactCapacity? CapacityOf(Article a, string cat, string? poles, string? aux, string? contacts)
    {
        if (cat is not ("contactor" or "relay" or "timerrelay" or "impulserelay" or "safetyrelay" or "auxcontact")) return null;
        if (FromChannels(a) is { } declared) return declared;
        var parsed = ParseContacts(aux ?? contacts);
        if (parsed == null) return null;
        if (cat != "contactor") return parsed;
        return poles is { Length: > 0 } p && char.IsAsciiDigit(p[0]) ? parsed with { Power = p[0] - '0' + (p.EndsWith("+N", StringComparison.Ordinal) ? 1 : 0) } : null;
    }

    private static ContactCapacity? FromChannels(Article a)
    {
        int power = 0, no = 0, nc = 0, co = 0;
        foreach (var c in a.Channels)
        {
            var key = c.SymbolKey.Trim();
            var m = PowerContactRx().Match(key);
            if (m.Success) power += c.Count * int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            else if (c.Role == SymbolRole.ContactNo || key.Contains(".contact_no", StringComparison.Ordinal) || key.EndsWith("contact.no", StringComparison.Ordinal)) no += c.Count;
            else if (c.Role == SymbolRole.ContactNc || key.Contains(".contact_nc", StringComparison.Ordinal) || key.EndsWith("contact.nc", StringComparison.Ordinal)) nc += c.Count;
            else if (c.Role == SymbolRole.ContactCo || key.Contains(".contact_co", StringComparison.Ordinal)) co += c.Count;
        }
        return power + no + nc + co == 0 ? null : new ContactCapacity(power, no, nc, co);
    }

    /// <summary>« 1 NO + 1 NC », « 1F+1O », « 2 CO », « 4 RT » ; nul dès qu'un terme n'est pas reconnu.</summary>
    public static ContactCapacity? ParseContacts(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int no = 0, nc = 0, co = 0;
        foreach (var t in text.Split('+'))
        {
            var m = ContactRx().Match(t.Trim().ToUpperInvariant());
            if (!m.Success) return null;
            int n = m.Groups[1].Value.Length > 0 ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            switch (m.Groups[2].Value)
            {
                case "NO" or "F": no += n; break;
                case "NC" or "NF" or "O": nc += n; break;
                default: co += n; break;
            }
        }
        return new ContactCapacity(0, no, nc, co);
    }

    /// <summary>« 0,16..0,25A », « 4-6,3 A », « 2…10 A ».</summary>
    public static AmpRange? ParseRange(string? text)
    {
        var m = RangeRx().Match(text?.Trim() ?? "");
        return m.Success && Number(m.Groups[1].Value) is { } a && Number(m.Groups[2].Value) is { } b && a > 0 && b >= a ? new AmpRange(a, b) : null;
    }

    /// <summary>« 24 V DC », « 230Vca », « 24Vcc », « 24…230 V AC/DC ».</summary>
    public static CoilSupply? ParseCoil(string? text)
    {
        var m = CoilRx().Match(text?.Trim() ?? "");
        if (!m.Success || Number(m.Groups[1].Value) is not { } a || a <= 0) return null;
        double b = m.Groups[2].Value.Length > 0 && Number(m.Groups[2].Value) is { } x ? x : a;
        var kind = m.Groups[3].Value.ToUpperInvariant() switch
        {
            "AC" or "CA" => "AC", "DC" or "CC" => "DC", "AC/DC" or "UC" => "AC/DC", _ => "",
        };
        return b >= a ? new CoilSupply(a, b, kind) : null;
    }

    /// <summary>« 1,5 kW », « 0.75 », « 750 W » → kW ; nul si illisible ou hors ]0 ; 1 000].</summary>
    public static double? ParsePower(string? text)
    {
        var m = PowerRx().Match(text?.Trim() ?? "");
        if (!m.Success || Number(m.Groups[1].Value) is not { } v) return null;
        if (m.Groups[2].Value.Equals("W", StringComparison.OrdinalIgnoreCase)) v /= 1000;
        return v is > 0 and <= 1000 ? v : null;
    }

    /// <summary>« 30 mA », « 0,03 A » → mA.</summary>
    public static double? ParseSensitivity(string? text)
    {
        var m = SensitivityRx().Match(text?.Trim() ?? "");
        return m.Success && Number(m.Groups[1].Value) is { } v && v > 0 ? m.Groups[2].Value.Equals("A", StringComparison.OrdinalIgnoreCase) ? v * 1000 : v : null;
    }

    private static double? Number(string s) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Nombre court, virgule décimale (« 6,3 »).</summary>
    public static string Format(double v) => v.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');

    // ---------- symbole de schéma ----------

    /// <summary>
    /// Symbole IEC de la bibliothèque qui représente cette référence quand la fiche n'en déclare aucun (catalogue importé sans dessins) ;
    /// nul si la catégorie ou les pôles ne permettent pas de trancher.
    /// </summary>
    public static string? SymbolFor(Article a)
    {
        var p = Read(a);
        int poles = p.Poles is { Length: > 0 } s ? s[0] - '0' : 0;
        bool neutral = p.Poles?.EndsWith("+N", StringComparison.Ordinal) == true;
        int wires = poles + (neutral ? 1 : 0);
        return p.Category switch
        {
            "motorbreaker" => poles is 0 or 3 ? "iec.prot.breaker_motor3p" : null,
            "breaker" => (poles, neutral) switch { (1, true) => "iec.prot.breaker1pn", _ when wires is >= 1 and <= 4 => $"iec.prot.breaker{wires}p", _ => null },
            "rcbo" => (poles, neutral) switch { (1, true) => "iec.prot.rcbo1pn", _ when wires is 2 or 4 => $"iec.prot.rcbo{wires}p", _ => null },
            "rccb" => wires is 2 or 4 ? $"iec.prot.rcd{wires}p" : null,
            "switch" => wires is >= 1 and <= 4 ? $"iec.prot.switch_disconnector{wires}p" : null,
            "thermalrelay" => "iec.prot.thermal_relay3p",
            "contactor" => "iec.coil.contactor",
            "relay" => p.Coil?.Kind == "DC" ? "iec.relay.coil_dc" : p.Coil?.Kind == "AC" ? "iec.relay.coil_ac" : p.Coil != null ? "iec.relay.coil_aux" : null,
            "impulserelay" => "iec.relay.coil_impulse",
            "drive" => p.MotorPower != null ? "iec.mach.vfd" : null,
            _ => null,
        };
    }

    [GeneratedRegex(@"(?:contact_power_|contact\.power)([1-4])p$", RegexOptions.CultureInvariant)]
    private static partial Regex PowerContactRx();
    [GeneratedRegex(@"^(\d{0,2})\s*(NO|NC|NF|F|O|CO|OF|RT)$", RegexOptions.CultureInvariant)]
    private static partial Regex ContactRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(?:\.{2,3}|…|-|à)\s*(\d+(?:[.,]\d+)?)\s*A$", RegexOptions.CultureInvariant)]
    private static partial Regex RangeRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)(?:\s*(?:\.{2,3}|…|-)\s*(\d+(?:[.,]\d+)?))?\s*V\s*(AC/DC|UC|AC|DC|CA|CC)?(?:\s*50(?:/60)?\s*HZ)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CoilRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(mA|A)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SensitivityRx();
    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(kW|W)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PowerRx();
}
