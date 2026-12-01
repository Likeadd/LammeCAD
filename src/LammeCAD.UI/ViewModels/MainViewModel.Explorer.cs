namespace LammeCAD.UI.ViewModels;

/// <summary>Explorateur de projet (spec 18 § 5, L7-d). Aucune commande nouvelle : les actions de l'explorateur sont des commandes existantes.</summary>
public sealed partial class MainViewModel
{
    public ProjectExplorerViewModel ProjectExplorer { get; private set; } = null!;

    partial void RegisterExplorerCommands()
    {
        ProjectExplorer = new ProjectExplorerViewModel(this);
        // le crochet précède le premier document : le suivi s'attache à la première notification du titre, puis à chaque nouveau document
        PropertyChanged += (_, e) => ProjectExplorer.OnMainPropertyChanged(e.PropertyName);
    }
}
