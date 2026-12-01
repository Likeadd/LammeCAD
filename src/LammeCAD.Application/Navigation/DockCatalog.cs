namespace LammeCAD.Application.Navigation;

/// <summary>
/// Dock d'outils flottant (spec 19 § 4) : outils proposés par défaut, identifiants de commandes EXISTANTES du registre. « Renvoi » n'a pas de commande
/// dans le registre (les renvois sont calculés, jamais posés par un outil) : il n'est donc pas proposé tant qu'aucune commande n'existe.
/// </summary>
public static class DockCatalog
{
    /// <summary>Sélection, Symbole, Fil, Câble, Texte, Repérer.</summary>
    public static readonly IReadOnlyList<string> Defaults = new[] { "draw.select", "symbol.insert", "draw.wire", "cable.new", "draw.text", "tag.auto" };

    /// <summary>Nombre maximal d'outils (le dock reste une barre courte).</summary>
    public const int MaxTools = 14;

    /// <summary>Identifiants d'outils (<c>Tool.Id</c>) qui diffèrent de l'identifiant de leur commande.</summary>
    private static readonly Dictionary<string, string> ToolToCommand = new() { ["select"] = "draw.select", ["insert.symbol"] = "symbol.insert", ["layout.place"] = "layout.component.place" };

    /// <summary>Commande du dock qui correspond à l'outil actif (nulle si aucun outil).</summary>
    public static string? CommandOfTool(string? toolId) => toolId == null ? null : ToolToCommand.GetValueOrDefault(toolId, toolId);

    /// <summary>
    /// Liste enregistrée assainie : identifiants connus (<paramref name="exists"/>), sans doublon, bornée à <see cref="MaxTools"/> ; nulle, ou sans aucun identifiant
    /// valide = valeurs par défaut (existantes).
    /// </summary>
    public static IReadOnlyList<string> Sanitize(IEnumerable<string>? saved, Func<string, bool> exists)
    {
        var list = (saved ?? Defaults).Where(id => !string.IsNullOrEmpty(id) && exists(id)).Distinct(StringComparer.Ordinal).Take(MaxTools).ToList();
        return list.Count == 0 && saved != null && saved.Any() ? Defaults.Where(exists).ToList() : list;
    }
}
