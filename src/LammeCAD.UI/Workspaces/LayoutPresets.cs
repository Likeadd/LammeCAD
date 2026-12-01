using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Workspaces;

/// <summary>
/// Préréglage de disposition intégré (spec 18 § 9) : disposition AvalonDock embarquée, vues à montrer et commande existante à ouvrir.
/// </summary>
/// <param name="Id">Identifiant stable, aussi nom réservé (jamais écrasé par un espace de l'utilisateur).</param>
/// <param name="ExplorerView">Vue de l'explorateur à montrer, nulle = inchangée.</param>
/// <param name="DiagnosticsTab">Onglet du diagnostic à montrer, nul = inchangé.</param>
/// <param name="Command">Commande existante exécutée après la disposition, nulle = aucune.</param>
/// <param name="Interface">Habillage appliqué avec la disposition : « Épuré » (rail, panneau volant, éléments flottants) ou « Classique » (panneaux ancrés, deux rangées, barre d'état).</param>
public sealed record LayoutPreset(string Id, ExplorerView? ExplorerView = null, int? DiagnosticsTab = null, string? Command = null, InterfaceMode Interface = InterfaceMode.Classic)
{
    public string TitleKey => "layouts.preset." + Id;
}

public static class LayoutPresets
{
    /// <summary>Panneaux ancrés (<c>ContentId</c>), chacun avec sa commande <c>window.panel.&lt;id&gt;</c>.</summary>
    public static readonly IReadOnlyList<string> PanelIds = new[] { "explorer", "history", "layers", "results", "properties", "library", "preview" };

    private const int ConnectionsTab = 3, VerificationTab = 4;

    public static readonly IReadOnlyList<LayoutPreset> All = new LayoutPreset[]
    {
        new("epure", Interface: InterfaceMode.Epure),
        new("classic"),
        new("schematic"),
        new("layout", ViewModels.ExplorerView.Components, Command: "window.layout"),
        new("verification", DiagnosticsTab: VerificationTab),
        new("wiring", ViewModels.ExplorerView.Cables, ConnectionsTab),
    };

    public static LayoutPreset? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    public static bool IsReservedName(string name) => All.Any(p => string.Equals(p.Id, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Disposition embarquée du préréglage, contrôlée comme une disposition de fichier (<see cref="WorkspaceStore.CheckXml"/>).</summary>
    public static string Xml(string id)
    {
        if (Find(id) == null) throw new ArgumentException(id, nameof(id));
        using var stream = typeof(LayoutPresets).Assembly.GetManifestResourceStream($"LammeCAD.UI.Workspaces.Presets.{(id == "classic" ? "schematic" : id)}.xml")   // « Classique » = la disposition P17 par défaut
            ?? throw new InvalidOperationException("préréglage absent de l'assemblage : " + id);
        using var reader = new StreamReader(stream);
        var xml = reader.ReadToEnd();
        return WorkspaceStore.CheckXml(xml) is { } bad ? throw new InvalidOperationException(bad) : xml;
    }
}
