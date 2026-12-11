using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Layout;

/// <summary>Famille d'un appareil pour le graphisme générique d'implantation (primitives simples dessinées dans l'emprise, aucun graphisme de constructeur).</summary>
public enum LayoutFamily { Generic, Breaker, Contactor, Relay, TerminalBlock, PowerSupply, Plc, Pushbutton, Pilot, Hmi, Disconnector, EarthBar, Handle }

/// <summary>
/// Détermination de la famille graphique d'un élément placé. Ordre : nature de l'élément (bornier, automate), puis clé de vue de l'article
/// (<see cref="Article.LayoutKey"/> : breaker, contactor, relay, terminal, powersupply, plc), puis mots de sa famille ou de sa désignation
/// (disjoncteur, contacteur, relais, borne, alimentation, automate). Sans article ou sans correspondance : <see cref="LayoutFamily.Generic"/> (simple rectangle).
/// Le graphisme est indicatif : il n'a aucune valeur normative.
/// </summary>
public static class LayoutGlyphs
{
    public static LayoutFamily FamilyOf(LayoutItem item, LayoutContext ctx)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(ctx);
        if (LayoutAccessories.IsEarthBar(item)) return LayoutFamily.EarthBar;
        if (LayoutAccessories.IsHandle(item)) return LayoutFamily.Handle;
        if (item.IsOwn) return LayoutFamily.Generic;
        if (item.Kind == LayoutItemKind.TerminalStrip) return LayoutFamily.TerminalBlock;
        if (item.Kind == LayoutItemKind.Plc) return LayoutFamily.Plc;
        foreach (var entry in ctx.Resolve(item).Entries)
        {
            if (ctx.Articles.Find(entry.Reference) is not { } a || a.Unit == ArticleUnit.Meter) continue;
            var f = FromText(a.LayoutKey, exact: true);
            if (f == LayoutFamily.Generic) f = FromText(a.Family + " " + a.Designation, exact: false);
            if (f != LayoutFamily.Generic) return f;
        }
        return LayoutFamily.Generic;
    }

    private static readonly (string Key, LayoutFamily Family)[] Keys =
    {
        ("BREAKER", LayoutFamily.Breaker), ("CONTACTOR", LayoutFamily.Contactor), ("RELAY", LayoutFamily.Relay),
        ("TERMINAL", LayoutFamily.TerminalBlock), ("POWERSUPPLY", LayoutFamily.PowerSupply), ("PLC", LayoutFamily.Plc),
        ("PUSHBUTTON", LayoutFamily.Pushbutton), ("PILOT", LayoutFamily.Pilot), ("HMI", LayoutFamily.Hmi),
        ("DISCONNECTOR", LayoutFamily.Disconnector), ("SWITCHDISCONNECTOR", LayoutFamily.Disconnector),
    };

    private static readonly (string Prefix, LayoutFamily Family)[] Words =
    {
        // sectionneur avant disjoncteur : « interrupteur-sectionneur » se lit en un seul mot sur le jeton « SECTIONNEUR »
        ("SECTIONN", LayoutFamily.Disconnector), ("DISCONNECT", LayoutFamily.Disconnector), ("ISOLATOR", LayoutFamily.Disconnector),
        ("DISJONCT", LayoutFamily.Breaker), ("MCB", LayoutFamily.Breaker), ("BREAKER", LayoutFamily.Breaker),
        ("CONTACTEUR", LayoutFamily.Contactor), ("CONTACTOR", LayoutFamily.Contactor),
        ("RELAIS", LayoutFamily.Relay), ("RELAY", LayoutFamily.Relay),
        ("BORNE", LayoutFamily.TerminalBlock), ("BORNIER", LayoutFamily.TerminalBlock), ("TERMINAL", LayoutFamily.TerminalBlock),
        ("ALIMENTATION", LayoutFamily.PowerSupply), ("POWER", LayoutFamily.PowerSupply),
        ("AUTOMATE", LayoutFamily.Plc), ("PLC", LayoutFamily.Plc), ("API", LayoutFamily.Plc),
        ("BOUTON", LayoutFamily.Pushbutton), ("POUSSOIR", LayoutFamily.Pushbutton), ("PUSHBUTTON", LayoutFamily.Pushbutton),
        ("VOYANT", LayoutFamily.Pilot), ("PILOT", LayoutFamily.Pilot),
        ("IHM", LayoutFamily.Hmi), ("HMI", LayoutFamily.Hmi), ("AFFICHEUR", LayoutFamily.Hmi),
    };

    /// <summary>Famille posée en face avant (porte) par la disposition automatique : boutons, voyants, IHM.</summary>
    public static bool IsFrontPanel(LayoutFamily f) => f is LayoutFamily.Pushbutton or LayoutFamily.Pilot or LayoutFamily.Hmi;

    private static LayoutFamily FromText(string? text, bool exact)
    {
        var folded = CatalogText.Fold(text);
        if (folded.Length == 0) return LayoutFamily.Generic;
        if (exact)
        {
            var compact = folded.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);
            foreach (var (key, family) in Keys) if (compact == key) return family;
            return LayoutFamily.Generic;
        }
        var tokens = folded.Split(new[] { ' ', '-', '_', '/', ',', ';', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var t in tokens)
            foreach (var (prefix, family) in Words)
                if (prefix.Length <= 4 ? t == prefix : t.StartsWith(prefix, StringComparison.Ordinal)) return family;
        return LayoutFamily.Generic;
    }
}
