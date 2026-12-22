using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Étape du premier schéma : cochée d'après le contenu du projet, « courante » si c'est la première non faite.</summary>
public sealed class GettingStartedStep : ObservableObject
{
    private bool _isDone, _isCurrent;

    public GettingStartedStep(GettingStartedItem item) => Item = item;

    public GettingStartedItem Item { get; }
    public string Title => Text.Get(Item.Key);
    public string Body => Text.Get(Item.Key + ".text");
    public string ActionLabel => Text.Get(Item.Key + ".do");
    public bool IsDone { get => _isDone; internal set => SetProperty(ref _isDone, value); }
    public bool IsCurrent { get => _isCurrent; internal set => SetProperty(ref _isCurrent, value); }
}

/// <summary>
/// Panneau « Mise en route » : montré à chaque ouverture tant que <see cref="ShowAtStartup"/> est vrai. État de vue et préférence seulement : le projet
/// n'est modifié que par les commandes que l'utilisateur lance.
/// </summary>
public sealed class GettingStartedViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _isOpen;

    public GettingStartedViewModel(MainViewModel main) => _main = main;

    public IReadOnlyList<GettingStartedStep> Steps { get; } = GettingStarted.Steps.Select(s => new GettingStartedStep(s)).ToList();

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!SetProperty(ref _isOpen, value)) return;
            if (value) Refresh();
        }
    }

    /// <summary>Panneau montré à l'ouverture (préférence, vraie par défaut) ; faux après « Ne plus afficher à l'ouverture ».</summary>
    public bool ShowAtStartup
    {
        get => _main.UiPrefs.PrefBool(PrefKeys.GettingStarted, true);
        set
        {
            if (ShowAtStartup == value) return;
            _main.StorePreference(PrefKeys.GettingStarted, value);
            OnPropertyChanged();
        }
    }

    public int DoneCount => Steps.Count(s => s.IsDone);
    public bool IsFinished => DoneCount == Steps.Count;
    public string ProgressText => IsFinished ? Text.Get("gs.draw.done") : Text.Format("gs.draw.progress", DoneCount, Steps.Count);

    /// <summary>Premier folio affiché : le panneau s'ouvre si l'utilisateur ne l'a pas désactivé et si le projet est modifiable.</summary>
    public void OpenAtStartup()
    {
        if (ShowAtStartup && !_main.Doc.IsReadOnly) IsOpen = true;
    }

    /// <summary>Relit l'avancement dans le projet ; sans effet panneau fermé.</summary>
    public void Refresh()
    {
        if (!IsOpen) return;
        var entities = _main.Doc.Entities.ToList();
        bool current = false;
        for (int i = 0; i < Steps.Count; i++)
        {
            Steps[i].IsDone = Tutorial.Steps[i].Done(entities);
            Steps[i].IsCurrent = !Steps[i].IsDone && !current;
            current |= Steps[i].IsCurrent;
        }
        OnPropertyChanged(nameof(DoneCount));
        OnPropertyChanged(nameof(IsFinished));
        OnPropertyChanged(nameof(ProgressText));
    }

    /// <summary>Bouton d'une ligne : lance la commande, ou dit pourquoi rien ne se passe.</summary>
    public void Run(GettingStartedItem item)
    {
        if (item.CommandId == "window.panel.library") { _main.RevealLibrary(); return; }   // toujours montrée : la commande, elle, bascule
        if (_main.Registry.CanExecute(item.CommandId)) _main.Registry.Execute(item.CommandId);
        else _main.Ui.Info(Text.Format("gs.auto.unavailable", Text.Get(item.Key)));
    }

    /// <summary>Page « Premiers pas » de l'aide.</summary>
    public void OpenGuide() => _main.OpenFirstStepsPage();

    public void OpenSettings(string section) => _main.Ui.ShowSettingsWindow(_main, section);
}
