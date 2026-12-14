namespace LammeCAD.Application.Navigation;

/// <summary>
/// Espace de travail du rail (spec 19 § 2-3) : <see cref="TileCommands"/> = identifiants de commandes EXISTANTES du registre (une tuile dont la commande
/// n'existe pas n'est pas montrée), <see cref="List"/> = liste propre à l'espace sous les tuiles (<see cref="RailLists"/>), nulle si aucune.
/// </summary>
public sealed record RailSpace(string Id, IReadOnlyList<string> TileCommands, string? List)
{
    public string LabelKey => "chrome.space." + Id;
    public string TitleKey => "chrome.space." + Id + ".title";
}

/// <summary>Listes qu'un espace peut montrer, réutilisant les vues existantes.</summary>
public static class RailLists
{
    public const string Folios = "folios", Library = "library", Terminals = "terminals", Cables = "cables", Plcs = "plcs", Diagnostics = "diagnostics", Macros = "macros";
}

public static class RailCatalog
{
    public static readonly IReadOnlyList<RailSpace> Spaces = new RailSpace[]
    {
        new("project", new[] { "folio.add", "view.layers.panel", "titleblock.settings", "file.import.assistant" }, RailLists.Folios),
        new("symbols", new[] { "symbol.editor.new", "symbol.bases", "symbol.user.import" }, RailLists.Library),
        new("macros", new[] { "macro.create", "macro.import" }, RailLists.Macros),
        new("terminals", new[] { "terminal.strip.new", "terminal.strip.generate", "report.connections" }, RailLists.Terminals),
        new("cables", new[] { "cable.new", "cable.wire.assign", "cable.list.report" }, RailLists.Cables),
        new("plcs", new[] { "plc.module.add", "plc.address.auto", "plc.io.list.report" }, RailLists.Plcs),
        new("layout", new[] { "layout.panel.place", "layout.generate", "layout.component.place", "layout.rail.add", "layout.duct.add", "layout.dimension.add", "layout.check" }, null),
        new("reports", new[] { "report.bom", "report.run", "report.insert", "report.endfolios.generate", "report.endfolios.update", "report.dossier.generate", "report.dossier.update", "file.export.pdf" }, null),
        new("check", new[] { "check.project", "check.duplicate.tags" }, RailLists.Diagnostics),
    };

    public static RailSpace? Find(string? id) => Spaces.FirstOrDefault(s => s.Id == id);
}
