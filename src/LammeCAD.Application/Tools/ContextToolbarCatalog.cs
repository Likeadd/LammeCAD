namespace LammeCAD.Application.Tools;

/// <summary>Barre contextuelle du canevas (spec 18 § 7) : identifiant d'outil → identifiants de commandes existantes. Pur.</summary>
public static class ContextToolbarCatalog
{
    /// <summary>Commandes présentes quel que soit l'outil : vue, grille, accrochage, apparence du folio.</summary>
    private static readonly string[] Common = { "view.zoom.fit", "view.grid.toggle", "view.snap.toggle", "appearance.folio.set" };

    private static readonly string[] Drawing = { "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "draw.select" };

    private static readonly Dictionary<string, string[]> ByTool = new(StringComparer.Ordinal)
    {
        ["select"] = new[] { "edit.rotate", "edit.mirror", "edit.duplicate", "edit.delete", "macro.create" },
        ["insert.symbol"] = new[] { "edit.rotate", "edit.rotate.ccw", "edit.mirror", "draw.select" },
        ["draw.wire"] = new[] { "wire.break", "wire.number.auto", "wire.color.assign", "draw.select" },
        ["wire.break"] = new[] { "draw.wire", "draw.select" },
        ["paste"] = new[] { "edit.rotate", "edit.mirror", "draw.select" },
        ["layout.place"] = new[] { "edit.rotate", "draw.select" },
        ["draw.line"] = Drawing, ["draw.rect"] = Drawing, ["draw.circle"] = Drawing, ["draw.arc"] = Drawing, ["draw.polyline"] = Drawing, ["draw.text"] = Drawing,
    };

    /// <summary>Mini-barre flottante de l'habillage épuré (spec 19 § 5) : seulement les actions de l'outil ou de la sélection, sans les commandes de vue, de grille et d'accrochage (celles-ci vivent dans la surimpression bas-gauche).</summary>
    public static IReadOnlyList<string> ForFloating(string toolId) => For(toolId).Where(id => !Common.Contains(id)).ToArray();

    /// <summary>Commandes de la barre pour l'outil donné ; outil inconnu : retour à la sélection et commandes communes.</summary>
    public static IReadOnlyList<string> For(string toolId) =>
        (ByTool.TryGetValue(toolId, out var own) ? own : new[] { "draw.select" }).Concat(Common).ToArray();
}
