using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Navigation;

namespace LammeCAD.UI.ViewModels;

/// <summary>Accueil des débutants : affichage simple (menus, barre et rail réduits) et projet d'exemple.</summary>
public sealed partial class MainViewModel
{
    private void RegisterSimpleCommands()
    {
        Reg("view.simple.toggle", "Affichage simple", "Affichage", "F-17", null, _ => SimpleView = !SimpleView, sep: true);
        Reg("file.sample", "Ouvrir le projet d'exemple", "Fichier", "F-01", null, _ => RunProject(OpenSample));
    }

    /// <summary>Affichage simple enregistré dans les préférences d'interface ; désactivé tant que rien n'est choisi (l'application l'active au premier lancement).</summary>
    public bool SimpleView
    {
        get => UiPrefs.PrefBool(PrefKeys.SimpleView, false);
        set
        {
            if (value == SimpleView) return;
            StorePref(PrefKeys.SimpleView, value);
            if (value)
            {
                if (!VisibleDomains.Any(d => d.Id == ActiveDomain)) ActiveDomain = "schematic";
                if (Chrome.OpenSpaceId is { } open && !SimpleCommands.Spaces.Contains(open)) Chrome.Close();
            }
            OnPropertyChanged();
            MenusChanged?.Invoke();
        }
    }

    /// <summary>La commande est montrée par les menus et la barre (elle reste toujours exécutable et trouvable par la recherche).</summary>
    public bool IsShown(string commandId) => !SimpleView || SimpleCommands.Ids.Contains(commandId);

    /// <summary>Domaines de la barre qui ont au moins une commande montrée.</summary>
    public IReadOnlyList<NavDomain> VisibleDomains =>
        SimpleView ? NavigationCatalog.Domains.Where(d => DomainCommandIds(d).Count > 0).ToList() : NavigationCatalog.Domains;

    private void OpenSample()
    {
        var built = SampleProject.Build(Catalog, Text.Get("sample.name"), Text.Get);
        if (!built.IsOk) { Ui.Warn(Text.Format("sample.failed", built.Error)); return; }
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(built.Value!, null, null, false);
        Log(Text.Get("sample.opened"));
    }
}
