namespace LammeCAD.UI.ViewModels;

public sealed partial class MainViewModel
{
    private GettingStartedViewModel? _gettingStarted;

    /// <summary>Mise en route des débutants (panneau de droite).</summary>
    public GettingStartedViewModel GettingStarted => _gettingStarted ??= new GettingStartedViewModel(this);

    private void RegisterGettingStartedCommands() =>
        Reg("help.gettingstarted.toggle", "Mise en route", "Aide", "F-17", null, _ => GettingStarted.IsOpen = !GettingStarted.IsOpen);

    internal void OpenFirstStepsPage() => OpenDocPage("premiers-pas.md");

    /// <summary>Montre la bibliothèque de symboles sans jamais la refermer.</summary>
    internal void RevealLibrary() => ShowLibraryRequested?.Invoke();
}
