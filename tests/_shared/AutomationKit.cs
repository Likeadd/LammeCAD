using LammeCAD.Domain;
using LammeCAD.Domain.Articles;

namespace LammeCAD.TestSupport;

/// <summary>Matériel de départ-moteur entièrement fictif, écrit comme une fiche importée : caractéristiques seules, aucun symbole ni canal.</summary>
public static class AutomationKit
{
    public static Article A(string reference, string family, string manufacturer, params (string K, string V)[] c) => new()
    {
        Reference = reference, Family = family, Manufacturer = manufacturer, Designation = family + " " + reference,
        Characteristics = c.Aggregate(ValueMap.Empty, (m, x) => m.With(x.K, x.V)),
    };

    public static Article Breaker(string range, string man = "FICTIF A") =>
        A($"{man[^1]}-DM-{range.Replace("..", "-", StringComparison.Ordinal).Replace(',', '.')}", "Disjoncteur moteur", man, ("Pôles", "3P"), ("Plage de réglage", range.Replace("..", "...", StringComparison.Ordinal) + " A"));

    public static Article Contactor(int amps, string coil = "24Vcc", string man = "FICTIF A", string? aux = "1 NO + 1 NC") =>
        A($"{man[^1]}-CT-{amps}-{coil}", "Contacteur", man, new[] { ("Pôles", "3P"), ("Courant AC-3", amps + "A"), ("Tension bobine", coil) }
            .Concat(aux == null ? Array.Empty<(string, string)>() : new[] { ("Contacts auxiliaires", aux) }).ToArray());

    public static Article Drive(string kw, string man = "FICTIF A") => A($"{man[^1]}-VF-{kw}", "Variateur", man, ("Puissance moteur", kw + " kW"), ("Tension", "380/500V tri"));

    public static InMemoryArticleCatalog Catalog() => new(new[]
    {
        Breaker("1..1,6"), Breaker("1,6..2,5"), Breaker("2,5..4"), Breaker("4..6,3"), Breaker("6..10"), Breaker("9..14"), Breaker("13..18"), Breaker("2,5..4", "FICTIF B"),
        Contactor(9), Contactor(12), Contactor(18), Contactor(9, "230Vca"), Contactor(18, "230Vca"), Contactor(9, man: "FICTIF B"), Contactor(9, "48Vcc", aux: null),
        Drive("1,5"), Drive("4"), Drive("7,5"),
    });
}
