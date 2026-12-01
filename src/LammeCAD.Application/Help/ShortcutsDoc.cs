using System.Text;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;

namespace LammeCAD.Application.Help;

/// <summary>Génère la page des raccourcis clavier (<c>docs/user/fr/raccourcis.md</c>) depuis le registre de commandes (raccourcis par défaut, français).</summary>
public static class ShortcutsDoc
{
    public static string Generate(CommandRegistry registry)
    {
        var sb = new StringBuilder();
        sb.Append("# Raccourcis clavier\n\n");
        sb.Append("<!-- Fichier généré depuis le registre de commandes (CommandRegistry) : ne pas modifier à la main. -->\n\n");
        sb.Append("Raccourcis par défaut ; ils se modifient dans Paramètres › Raccourcis (`settings.open`) ou par « Configurer les raccourcis » (`env.shortcuts.config`). Aide-mémoire imprimable : `help.shortcuts.sheet`. Détail des touches de dessin rapide : [Paramètres et raccourcis de dessin](parametres.md).\n");
        var withShortcut = registry.All.Where(d => !string.IsNullOrWhiteSpace(d.DefaultShortcut));
        foreach (var g in withShortcut.GroupBy(d => d.Menu).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            sb.Append($"\n## {g.Key}\n\n| Commande | Identifiant | Raccourci |\n|---|---|---|\n");
            foreach (var d in g.OrderBy(d => registry.Title(d.Id, Text.French), StringComparer.Ordinal))
                sb.Append($"| {registry.Title(d.Id, Text.French)} | `{d.Id}` | `{d.DefaultShortcut}` |\n");
        }
        return sb.ToString();
    }

    /// <summary>Liste en texte brut des raccourcis courants (redéfinitions comprises), pour l'affichage dans l'application.</summary>
    public static string PlainText(CommandRegistry registry)
    {
        var sb = new StringBuilder();
        foreach (var d in registry.All)
        {
            var s = registry.ShortcutOf(d.Id);
            if (s != null) sb.Append(registry.Title(d.Id)).Append(" : ").Append(s).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>Une ligne de l'aide-mémoire : commande, identifiant et raccourci effectif.</summary>
    public sealed record SheetEntry(string Id, string Title, string Shortcut);

    /// <summary>Un groupe (menu) de l'aide-mémoire.</summary>
    public sealed record SheetGroup(string Menu, IReadOnlyList<SheetEntry> Entries);

    /// <summary>Aide-mémoire des raccourcis EFFECTIFS (redéfinitions comprises) dans la langue courante (ou celle demandée), groupés par menu et triés par titre.</summary>
    public static IReadOnlyList<SheetGroup> Sheet(CommandRegistry registry, System.Globalization.CultureInfo? culture = null)
    {
        var c = culture ?? Text.Current;
        var cmp = StringComparer.Create(c, false);
        return registry.All
            .Select(d => (Def: d, Shortcut: registry.ShortcutOf(d.Id)))
            .Where(x => !string.IsNullOrWhiteSpace(x.Shortcut))
            .GroupBy(x => x.Def.Menu)
            .OrderBy(g => registry.MenuTitle(g.Key, c), cmp)
            .Select(g => new SheetGroup(registry.MenuTitle(g.Key, c),
                g.OrderBy(x => registry.Title(x.Def.Id, c), cmp).Select(x => new SheetEntry(x.Def.Id, registry.Title(x.Def.Id, c), x.Shortcut!)).ToList()))
            .ToList();
    }
}
