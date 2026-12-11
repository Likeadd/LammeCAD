using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Wiring;

/// <summary>Nature d'un conducteur : détermine son aspect à l'écran et sur papier, et les contrôles de cohérence d'un potentiel.</summary>
public enum WireKind
{
    /// <summary>Puissance (réseau, départs moteur).</summary>
    Power,
    /// <summary>Commande en alternatif (230 V AC…).</summary>
    ControlAc,
    /// <summary>Commande en continu, polarité + (24 V DC…).</summary>
    ControlDc,
    /// <summary>Commande en continu, 0 V.</summary>
    ZeroVolt,
    /// <summary>Neutre.</summary>
    Neutral,
    /// <summary>Conducteur de protection (PE).</summary>
    ProtectiveEarth,
    /// <summary>Haute tension (HTA, au-delà de 1 kV AC).</summary>
    HighVoltage,
    /// <summary>Signal, mesure, bus de communication.</summary>
    Signal,
}

/// <summary>
/// Classe de conducteur : nom, nature, tension indicative, aspect (couleur d'affichage ARGB, épaisseur en mm, trait) et couleur de conducteur
/// IEC 60757 proposée. L'aspect est une convention de dessin, pas une prescription : couleurs usuelles en France à valider par le BE.
/// </summary>
public sealed record WireClass(string Id, string Name, WireKind Kind, string Voltage, uint DisplayColor, double Width, DashStyle Dash, string ConductorColor);

/// <summary>
/// Classes de conducteurs du projet : jeu par défaut, surchargé par projet (<see cref="ProjectInfo.Settings"/> : <c>wire.class.&lt;id&gt;.color</c>
/// en #RRGGBB, <c>.width</c> en mm, <c>.dash</c>, <c>.voltage</c>, <c>.name</c>). Un fil sans classe (<see cref="Wire.Class"/> vide) garde l'aspect
/// historique (couleur de fil du thème). Une classe inconnue (fichier plus récent) est tolérée et dessinée comme un fil sans classe.
/// </summary>
public static class WireClasses
{
    public const string SettingPrefix = "wire.class.";
    public const int MaxIdLength = 32;

    // À VALIDER par un électricien/BE avant usage réel : couleurs d'affichage usuelles des schémas (puissance noire, commande AC rouge, commande TBT AC ≤ 50 V orange,
    // commande DC bleu foncé, 0 V bleu clair, neutre bleu clair, PE vert-jaune), source : pratique courante, aucune norme de dessin imposée.
    public static IReadOnlyList<WireClass> Defaults { get; } = new WireClass[]
    {
        new("power", "Puissance", WireKind.Power, "400 V AC", 0xFF000000, 0.5, DashStyle.Solid, "BK"),
        new("control-ac", "Commande AC", WireKind.ControlAc, "230 V AC", 0xFFC62828, 0.3, DashStyle.Solid, "RD"),
        new("control-dc", "Commande DC +", WireKind.ControlDc, "24 V DC", 0xFF1A3FA6, 0.3, DashStyle.Solid, "BU"),
        new("zero-volt", "0 V DC", WireKind.ZeroVolt, "0 V", 0xFF3D8BD9, 0.3, DashStyle.Solid, "BU"),
        new("neutral", "Neutre", WireKind.Neutral, "N", 0xFF4FA3E0, 0.4, DashStyle.Solid, "BU"),
        new("pe", "Protection PE", WireKind.ProtectiveEarth, "PE", 0xFF2E8B3A, 0.4, DashStyle.Dash, "GNYE"),
        new("hv", "Haute tension", WireKind.HighVoltage, "20 kV AC", 0xFFE65100, 0.7, DashStyle.Solid, ""),
        new("signal", "Signal / bus", WireKind.Signal, "", 0xFF7B1FA2, 0.25, DashStyle.Dot, ""),
        // TBT (≤ 50 V AC, ex. secondaire de transformateur de commande 24 V AC) : orange, distinct de la commande 230 V AC (rouge).
        new("elv-ac", "Commande TBT AC (≤ 50 V)", WireKind.ControlAc, "24 V AC", 0xFFF08C00, 0.3, DashStyle.Solid, "OG"),
        // liaisons de communication : réseau cuivre (Ethernet, bus de terrain) et fibre optique (non conductrice, aqua des fibres multimodes OM3/OM4)
        new("network", "Réseau / bus de terrain", WireKind.Signal, "", 0xFF3949AB, 0.3, DashStyle.DashDot, ""),
        new("fiber", "Fibre optique", WireKind.Signal, "", 0xFF00ACC1, 0.35, DashStyle.Dash, ""),
    };

    /// <summary>Identifiant valide : vide (aucune classe) ou <c>[a-z0-9-]{1,32}</c>.</summary>
    public static bool IsValidId(string? id) =>
        id != null && (id.Length == 0 || (id.Length <= MaxIdLength && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')));

    /// <summary>Classes du projet : défauts surchargés par les réglages du projet (valeurs illisibles ignorées une à une).</summary>
    public static IReadOnlyList<WireClass> Of(ProjectInfo? info)
    {
        if (info == null || !info.Settings.Any(kv => kv.Key.StartsWith(SettingPrefix, StringComparison.Ordinal))) return Defaults;
        return Defaults.Select(c =>
        {
            string? S(string k) => info.Settings.TryGetValue(SettingPrefix + c.Id + "." + k, out var v) ? v.Trim() : null;
            var r = c;
            if (S("name") is { Length: > 0 and <= 64 } n && !n.Any(char.IsControl)) r = r with { Name = n };
            if (S("voltage") is { Length: <= 32 } v && !v.Any(char.IsControl)) r = r with { Voltage = v };
            if (ParseColor(S("color")) is { } col) r = r with { DisplayColor = col };
            if (S("width") is { } w && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var wd) && wd is >= 0.1 and <= 2) r = r with { Width = wd };
            if (S("dash") is { } d && Enum.TryParse<DashStyle>(d, true, out var ds) && Enum.IsDefined(ds)) r = r with { Dash = ds };
            return r;
        }).ToList();
    }

    public static WireClass? Find(IReadOnlyList<WireClass> classes, string? id) =>
        string.IsNullOrEmpty(id) ? null : classes.FirstOrDefault(c => c.Id == id);

    /// <summary>#RRGGBB → ARGB opaque ; nul si illisible.</summary>
    public static uint? ParseColor(string? s)
    {
        if (s is not { Length: 7 } || s[0] != '#') return null;
        return uint.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) ? 0xFF000000 | rgb : null;
    }

    public static string FormatColor(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
}
