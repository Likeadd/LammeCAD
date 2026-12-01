namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Crochets d'enregistrement de commandes propres à chaque lot de la refonte UI (spec 18 § 2). Chaque méthode est implémentée au plus une fois,
/// dans le fichier du lot propriétaire ; non implémentée, elle est supprimée à la compilation (aucun effet).
/// </summary>
public sealed partial class MainViewModel
{
    partial void RegisterShellCommands();
    partial void RegisterExplorerCommands();
    partial void RegisterInspectorCommands();
    partial void RegisterCanvasCommands();
    partial void RegisterAdapterCommands();
    partial void RegisterLayoutPresetCommands();

    /// <summary>Appelle tous les crochets, dans l'ordre des lots.</summary>
    private void RegisterRedesignCommands()
    {
        RegisterShellCommands();
        RegisterExplorerCommands();
        RegisterInspectorCommands();
        RegisterCanvasCommands();
        RegisterAdapterCommands();
        RegisterLayoutPresetCommands();
    }
}
