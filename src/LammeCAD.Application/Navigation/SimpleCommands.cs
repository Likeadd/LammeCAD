namespace LammeCAD.Application.Navigation;

/// <summary>
/// Affichage simple : seules ces commandes sont montrées dans les menus et la barre, et seuls ces espaces dans le rail. Elle contient
/// tout ce que citent la mise en route et la page « Votre premier schéma ». Rien n'est désactivé :
/// les raccourcis et la recherche globale donnent toujours accès à toutes les commandes.
/// </summary>
public static class SimpleCommands
{
    public static IReadOnlySet<string> Ids { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "file.new", "file.sample", "file.open", "file.open.web", "file.home", "file.save", "file.save.as", "file.print", "file.export.pdf", "file.exit",
        "edit.undo", "edit.redo", "edit.copy", "edit.paste", "edit.delete", "edit.rotate", "edit.mirror",
        "view.simple.toggle", "view.zoom.fit", "view.grid.toggle", "view.theme.toggle",
        "tools.search", "settings.open",
        "help.gettingstarted.toggle", "help.docs.open", "help.shortcuts.show", "help.about",
        "draw.select", "symbol.insert", "draw.wire", "draw.wire.multi", "draw.text", "folio.add", "folio.add.power", "folio.add.control", "macro.insert",
        "auto.motor.feeder", "auto.installation", "auto.proposals",
        "component.edit.properties", "contact.from.coil", "tag.auto",
        "terminal.strip.new", "terminal.add",
        "wire.number.auto",
        "layout.generate",
        "report.bom", "report.dossier.generate",
        "check.conformity", "sim.toggle",
    };

    /// <summary>Espaces du rail gardés (identifiants de <see cref="RailCatalog"/>).</summary>
    public static IReadOnlySet<string> Spaces { get; } = new HashSet<string>(StringComparer.Ordinal) { "project", "symbols", "macros", "check" };
}
