using System.Text;
using VoltCAD.Application.Commands;
using VoltCAD.Application.Localization;

namespace VoltCAD.Application.Help;

/// <summary>Génère la page des raccourcis clavier (<c>docs/user/fr/raccourcis.md</c>) depuis le registre de commandes (raccourcis par défaut, français).</summary>
public static class ShortcutsDoc
{
    public static string Generate(CommandRegistry registry)
    {
        var sb = new StringBuilder();
        sb.Append("# Raccourcis clavier\n\n");
        sb.Append("<!-- Fichier généré depuis le registre de commandes (CommandRegistry) : ne pas modifier à la main. -->\n\n");
        sb.Append("Raccourcis par défaut ; ils se modifient par « Configurer les raccourcis » (`env.shortcuts.config`).\n");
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
}
