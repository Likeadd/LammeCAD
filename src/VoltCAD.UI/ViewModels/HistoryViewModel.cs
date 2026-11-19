using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoltCAD.UI.ViewModels;

/// <summary>Une étape de la pile d'annulation (ChangeSet.Name) ; le modèle ne porte pas d'heure, aucune colonne d'heure n'est donc affichée.</summary>
public sealed record HistoryRow(int Number, string Action);

/// <summary>Panneau Historique : pile d'annulation du document courant (la dernière ligne est l'état courant). Le rétablissement n'est pas listé (la pile de rétablissement n'est pas exposée).</summary>
public sealed class HistoryViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public HistoryViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<HistoryRow> Rows { get; } = new();

    public void Rebuild()
    {
        var steps = _main.Doc.UndoHistory;
        bool same = Rows.Count == steps.Count;
        for (int i = 0; same && i < Rows.Count; i++) same = Rows[i].Action == steps[i].Name;
        if (same) return;
        Rows.Clear();
        for (int i = 0; i < steps.Count; i++) Rows.Add(new HistoryRow(i + 1, steps[i].Name));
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
