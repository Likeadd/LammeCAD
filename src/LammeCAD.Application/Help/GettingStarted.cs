namespace LammeCAD.Application.Help;

/// <summary>Ligne de la mise en route : textes <c>&lt;Key&gt;</c> et <c>&lt;Key&gt;.text</c>, commande lancée par son bouton.</summary>
public sealed record GettingStartedItem(string Key, string CommandId);

/// <summary>
/// Contenu de la mise en route (panneau affiché à l'ouverture tant que l'utilisateur ne l'a pas désactivé) : étapes du premier schéma, zones de
/// l'écran, automatismes et réglages utiles à un débutant. Données seulement ; l'avancement vient de <see cref="Tutorial"/>.
/// </summary>
public static class GettingStarted
{
    /// <summary>Commande du bouton de chaque étape du <see cref="Tutorial"/> (clés <c>gs.step.&lt;étape&gt;</c>), dans le même ordre.</summary>
    public static IReadOnlyList<GettingStartedItem> Steps { get; } = new GettingStartedItem[]
    {
        new("gs.step.folio", "folio.add"),
        new("gs.step.symbol", "window.panel.library"),
        new("gs.step.wire", "draw.wire"),
        new("gs.step.tag", "tag.auto"),
        new("gs.step.strip", "terminal.strip.new"),
    };

    /// <summary>Zones de la fenêtre (clés <c>gs.zone.&lt;zone&gt;</c>), dans l'ordre de lecture.</summary>
    public static IReadOnlyList<string> Zones { get; } = new[] { "canvas", "dock", "rail", "card", "folios", "search", "menu" };

    public static IReadOnlyList<GettingStartedItem> Automations { get; } = new GettingStartedItem[]
    {
        new("gs.auto.tag", "tag.auto"),
        new("gs.auto.wire", "wire.number.auto"),
        new("gs.auto.check", "check.conformity"),
        new("gs.auto.sim", "sim.toggle"),
        new("gs.auto.layout", "layout.generate"),
        new("gs.auto.dossier", "report.dossier.generate"),
    };

    /// <summary>Sections des paramètres proposées (clés <c>gs.settings.&lt;section&gt;</c>).</summary>
    public static IReadOnlyList<string> Settings { get; } = new[] { "general", "draw", "project", "tagging", "files" };
}
