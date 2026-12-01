using LammeCAD.Application.Commands;

namespace LammeCAD.Application.Revisions;

/// <summary>Commandes de révision (F-14) : ids <c>project.revision.*</c>, créer/supprimer hors historique, restaurer en une étape.</summary>
public static class RevisionCommands
{
    public const string Menu = "Révisions";

    public static readonly CommandDef Create = new("project.revision.create", "Créer une révision…", Menu, "F-14");
    public static readonly CommandDef List = new("project.revision.list", "Liste des révisions…", Menu, "F-14");
    public static readonly CommandDef Compare = new("project.revision.compare", "Comparer des révisions…", Menu, "F-14");
    public static readonly CommandDef Restore = new("project.revision.restore", "Restaurer une révision…", Menu, "F-14");
    public static readonly CommandDef Delete = new("project.revision.delete", "Supprimer une révision…", Menu, "F-14");

    public static IReadOnlyList<CommandDef> All { get; } = new[] { Create, List, Compare, Restore, Delete };
}
