using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI.ViewModels;

/// <summary>Une étape de la pile d'annulation (ChangeSet.Name) ; le modèle ne porte pas d'heure, aucune colonne d'heure n'est donc affichée.</summary>
public sealed record HistoryRow(int Number, string Action, bool IsUnsaved = false)
{
    public string State => Text.Get(IsUnsaved ? "history.unsaved" : "history.saved");
}

/// <summary>Panneau Historique : pile d'annulation du document courant (la dernière ligne est l'état courant). Le rétablissement n'est pas listé (la pile de rétablissement n'est pas exposée).</summary>
public sealed class HistoryViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private ProjectDocument? _doc;
    /// <summary>Étapes présentes lors du dernier état enregistré : l'annulation puis le rétablissement conservent leur identifiant.</summary>
    private HashSet<Guid> _savedSteps = new();

    public HistoryViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<HistoryRow> Rows { get; } = new();

    public void Rebuild()
    {
        var doc = _main.Doc;
        if (!ReferenceEquals(doc, _doc)) { _doc = doc; _savedSteps = new(); }
        var steps = doc.UndoHistory;
        if (!doc.IsDirty) _savedSteps = steps.Select(s => s.Id).ToHashSet();
        var fresh = new List<HistoryRow>(steps.Count);
        for (int i = 0; i < steps.Count; i++) fresh.Add(new HistoryRow(i + 1, steps[i].Name, !_savedSteps.Contains(steps[i].Id)));

        int common = 0;
        while (common < Rows.Count && common < fresh.Count && Rows[common] == fresh[common]) common++;
        while (Rows.Count > common) Rows.RemoveAt(Rows.Count - 1);
        for (int i = common; i < fresh.Count; i++) Rows.Add(fresh[i]);
    }

    /// <summary>Annule les étapes postérieures à <paramref name="number"/> (1 = première étape conservée). Faux si le numéro est hors pile.</summary>
    public bool UndoTo(int number)
    {
        var doc = _main.Doc;
        if (number < 1 || number > doc.UndoHistory.Count) return false;
        while (doc.CanUndo && doc.UndoHistory.Count > number) doc.Undo();
        return doc.UndoHistory.Count == number;
    }
}
