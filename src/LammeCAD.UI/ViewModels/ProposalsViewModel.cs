using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Automation;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Automation;

namespace LammeCAD.UI.ViewModels;

/// <summary>Proposition affichée : texte, libellé du bouton, correction directe ou non.</summary>
public sealed record ProposalRow(Advice Advice, string Message, string Action, bool IsAutomatic);

/// <summary>Fenêtre des propositions : liste relue après chaque modification du projet.</summary>
public sealed class ProposalsViewModel : ObservableObject
{
    public ProposalsViewModel(MainViewModel main) { Main = main; Refresh(); }

    public MainViewModel Main { get; }
    public IReadOnlyList<ProposalRow> Rows { get; private set; } = Array.Empty<ProposalRow>();
    public int AutomaticCount => Rows.Count(r => r.IsAutomatic);
    public string Summary => Rows.Count == 0 ? Text.Get("auto.proposals.none") : Text.Format("auto.proposals.count", Rows.Count, AutomaticCount);
    public bool IsReadOnly => Main.Doc.IsReadOnly;

    public event Action? Changed;

    public void Refresh()
    {
        Rows = Main.Automation.Proposals().Select(a => new ProposalRow(a, AutomationTexts.Describe(a), AutomationTexts.Action(a), a.IsAutomatic)).ToList();
        Changed?.Invoke();
    }

    public void Run(ProposalRow row) { Main.RunAdvice(row.Advice); Refresh(); }

    public void Show(ProposalRow row) => Main.ShowAdvice(row.Advice);

    /// <summary>Applique toutes les corrections directes en une étape d'annulation.</summary>
    public void ApplyAll()
    {
        int n = Main.Automation.Apply(Rows.Where(r => r.IsAutomatic).Select(r => r.Advice));
        Main.Log(Text.Format("auto.log.applied", n));
        Refresh();
    }
}
